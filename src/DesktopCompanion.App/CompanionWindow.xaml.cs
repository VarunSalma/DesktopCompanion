using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DesktopCompanion.App.Platform;
using DesktopCompanion.App.ViewModels;
using DesktopCompanion.Contracts.Rendering;
using DesktopCompanion.Core.Interfaces;
using DesktopCompanion.Live2D.Direct3D11;
using Microsoft.Win32;

namespace DesktopCompanion.App;

/// <summary>
/// Transparent borderless WPF overlay window hosting real Direct3D 11 GPU-rendered Live2D frames
/// via a premultiplied BGRA8 WriteableBitmap (zero airspace conflicts with AllowsTransparency=True).
/// </summary>
public partial class CompanionWindow : Window, ILive2DRenderSurfaceHost, ILive2DFrameSink
{
    private const double BaseWindowWidth = 360.0;
    private const double BaseWindowHeight = 480.0;
    private const double GravityAcceleration = 1650.0; // DIP/s^2
    private const double HorizontalSnapMargin = 24.0;
    private const double TaskbarSnapThreshold = 28.0;

    private readonly CompanionViewModel _viewModel;
    private readonly IActiveCharacterCoordinator _coordinator;
    private readonly ICharacterCatalogService _catalogService;
    private readonly ISettingsService _settingsService;
    private readonly ILive2DRenderer _renderer;
    private readonly Live2DFrameSinkHub _frameSinkHub;

    private readonly DispatcherTimer _cursorPollTimer;
    private readonly DispatcherTimer _gravityTimer;
    private readonly Stopwatch _dragClock = Stopwatch.StartNew();
    private readonly Stopwatch _gravityClock = new();
    private WriteableBitmap? _writeableBitmap;
    private byte[] _frameStagingBuffer = [];
    private nint _hwnd;
    private int _framePending;
    private string? _thumbnailAttemptedCharacterId;
    private bool _isDragging;
    private double _lastDragLeft;
    private double _lastDragTop;
    private double _lastDragTimeSeconds;
    private double _lastVelocityX;
    private double _lastVelocityY;
    private int _reversalCount;
    private double _reversalWindowStart;
    private double _lastShakeTriggerSeconds = -10.0;

    // Taskbar snapping & gentle gravity state
    private double _gravityVelocityY;
    private double _gravityTargetTop;
    private double _gravityLastElapsed;
    private bool _gravityBounced;

    public event EventHandler? OpenControlPanelRequested;

    public event EventHandler? ExitRequested;

    public event EventHandler<string>? ThumbnailCaptured;

    public CompanionWindow(
        CompanionViewModel viewModel,
        IActiveCharacterCoordinator coordinator,
        ICharacterCatalogService catalogService,
        ISettingsService settingsService,
        ILive2DRenderer renderer,
        Live2DFrameSinkHub frameSinkHub)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _coordinator = coordinator;
        _catalogService = catalogService;
        _settingsService = settingsService;
        _renderer = renderer;
        _frameSinkHub = frameSinkHub;
        DataContext = _viewModel;

        _cursorPollTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(40)
        };
        _cursorPollTimer.Tick += OnCursorPollTick;

        _gravityTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16)
        };
        _gravityTimer.Tick += OnGravityTick;

        LocationChanged += OnOverlayLocationChanged;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _frameSinkHub.Attach(this);
        ApplyInitialPlacement();
        _cursorPollTimer.Start();
    }

    public RenderSurfaceConfig GetSurfaceConfig()
    {
        var handle = _hwnd != 0 ? _hwnd : new WindowInteropHelper(this).Handle;
        var dpi = VisualTreeHelper.GetDpi(this);
        var width = ActualWidth > 0 ? ActualWidth : Width;
        var height = ActualHeight > 0 ? ActualHeight : Height;

        return new RenderSurfaceConfig
        {
            NativeWindowHandle = handle,
            Width = (int)Math.Max(1, Math.Round(width * dpi.DpiScaleX)),
            Height = (int)Math.Max(1, Math.Round(height * dpi.DpiScaleY)),
            DpiScale = dpi.DpiScaleX,
            TransparentBackground = true
        };
    }

    public void OnFrameReady(int width, int height, ReadOnlySpan<byte> pbgraPixels, int stride)
    {
        if (width <= 0 || height <= 0 || stride <= 0 || pbgraPixels.IsEmpty)
        {
            return;
        }

        // Drop intermediate frame if UI thread is still presenting the prior one (prevents backlog).
        if (Interlocked.Exchange(ref _framePending, 1) == 1)
        {
            return;
        }

        var requiredBytes = stride * height;
        if (_frameStagingBuffer.Length < requiredBytes)
        {
            _frameStagingBuffer = new byte[requiredBytes];
        }

        pbgraPixels.Slice(0, Math.Min(requiredBytes, pbgraPixels.Length)).CopyTo(_frameStagingBuffer);

        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                if (_writeableBitmap is null ||
                    _writeableBitmap.PixelWidth != width ||
                    _writeableBitmap.PixelHeight != height)
                {
                    _writeableBitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Pbgra32, null);
                    RenderSurfaceImage.Source = _writeableBitmap;
                }

                _writeableBitmap.WritePixels(
                    new Int32Rect(0, 0, width, height),
                    _frameStagingBuffer,
                    stride,
                    0);

                if (RenderSurfaceImage.Visibility != Visibility.Visible)
                {
                    RenderSurfaceImage.Visibility = Visibility.Visible;
                    StandbyPanel.Visibility = Visibility.Collapsed;
                }

                TryCaptureThumbnailIfMissing(_writeableBitmap, width, height, stride);
            }
            finally
            {
                Volatile.Write(ref _framePending, 0);
            }
        });
    }

    private void TryCaptureThumbnailIfMissing(WriteableBitmap bitmap, int width, int height, int stride)
    {
        var active = _coordinator.ActiveCharacter;
        if (active is null ||
            string.Equals(_thumbnailAttemptedCharacterId, active.Id, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (CharacterCatalogItem.ResolveThumbnailPath(active) is not null)
        {
            _thumbnailAttemptedCharacterId = active.Id;
            return;
        }

        // Only save once the rendered frame actually contains visible pixels.
        var hasVisiblePixels = false;
        var sampleBytes = Math.Min(stride * height, _frameStagingBuffer.Length);
        for (var i = 3; i < sampleBytes; i += 16)
        {
            if (_frameStagingBuffer[i] > 16)
            {
                hasVisiblePixels = true;
                break;
            }
        }

        if (!hasVisiblePixels)
        {
            return;
        }

        _thumbnailAttemptedCharacterId = active.Id;
        try
        {
            var thumbnailPath = Path.Combine(active.RootDirectory, "thumbnail.png");
            var targetWidth = Math.Min(256, Math.Max(1, width));
            var scale = targetWidth / (double)Math.Max(1, width);
            BitmapSource source = scale < 0.99
                ? new TransformedBitmap(bitmap, new ScaleTransform(scale, scale))
                : bitmap;

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using (var stream = File.Create(thumbnailPath))
            {
                encoder.Save(stream);
            }

            ThumbnailCaptured?.Invoke(this, active.Id);
        }
        catch
        {
            // Non-critical preview snapshot failure should never interrupt rendering.
        }
    }

    protected override async void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        _hwnd = new WindowInteropHelper(this).Handle;
        Win32WindowStyles.SetToolWindow(_hwnd, true);
        Win32WindowStyles.SetClickThrough(_hwnd, false);
        ClampToCurrentWorkArea();

        try
        {
            await _renderer.InitializeAsync(GetSurfaceConfig());
        }
        catch
        {
            // Errors are captured and surfaced through ILive2DRenderer.Status / StatusMessage.
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        LocationChanged -= OnOverlayLocationChanged;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        StopGravity();
        _gravityTimer.Tick -= OnGravityTick;
        _cursorPollTimer.Stop();
        _cursorPollTimer.Tick -= OnCursorPollTick;
        _frameSinkHub.Detach(this);
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        base.OnClosed(e);
    }

    private void ApplyInitialPlacement()
    {
        var settings = _settingsService.Current;
        var scale = Math.Clamp(settings.Scale, 0.5, 2.0);
        Width = Math.Clamp(Math.Round(BaseWindowWidth * scale), 180, 1200);
        Height = Math.Clamp(Math.Round(BaseWindowHeight * scale), 240, 1400);

        if (settings.WindowLeft.HasValue && settings.WindowTop.HasValue &&
            double.IsFinite(settings.WindowLeft.Value) && double.IsFinite(settings.WindowTop.Value))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = settings.WindowLeft.Value;
            Top = settings.WindowTop.Value;
        }
        else
        {
            var workArea = SystemParameters.WorkArea;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = Math.Max(workArea.Left, workArea.Right - Width - 32);
            Top = Math.Max(workArea.Top, workArea.Bottom - Height);
        }

        Visibility = settings.ShowCompanionWindow ? Visibility.Visible : Visibility.Hidden;
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(ClampToCurrentWorkArea);
    }

    private void ClampToCurrentWorkArea()
    {
        var wa = Win32WindowStyles.GetMonitorWorkAreaDip(this, Left, Top, Width, Height);
        var maxLeft = Math.Max(wa.Left, wa.Right - Width);
        var maxTop = Math.Max(wa.Top, wa.Bottom - Height);
        var clampedLeft = Math.Clamp(Left, wa.Left, maxLeft);
        var clampedTop = Math.Clamp(Top, wa.Top, maxTop);

        if (Math.Abs(clampedLeft - Left) > 0.5)
        {
            Left = clampedLeft;
        }

        if (Math.Abs(clampedTop - Top) > 0.5)
        {
            Top = clampedTop;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CompanionViewModel.IsVisibleOnDesktop))
        {
            Visibility = _viewModel.IsVisibleOnDesktop ? Visibility.Visible : Visibility.Hidden;
        }
        else if (e.PropertyName == nameof(CompanionViewModel.CharacterScale))
        {
            ApplyCharacterScale(_viewModel.CharacterScale);
        }
        else if (e.PropertyName == nameof(CompanionViewModel.EnableGravityAndSnap))
        {
            if (!_viewModel.EnableGravityAndSnap)
            {
                StopGravity();
            }
            else
            {
                ApplyTaskbarSnapOrGravity(initialThrowVelocityY: 0.0);
            }
        }
        else if (e.PropertyName == nameof(CompanionViewModel.ActiveCharacterName) &&
                 string.Equals(_viewModel.ActiveCharacterName, "No character selected", StringComparison.Ordinal))
        {
            RenderSurfaceImage.Visibility = Visibility.Collapsed;
            StandbyPanel.Visibility = Visibility.Visible;
        }
    }

    private void ApplyCharacterScale(double scale)
    {
        var clamped = Math.Clamp(scale, 0.5, 2.0);
        var newWidth = Math.Clamp(Math.Round(BaseWindowWidth * clamped), 180, 1200);
        var newHeight = Math.Clamp(Math.Round(BaseWindowHeight * clamped), 240, 1400);

        if (Math.Abs(newWidth - Width) < 0.5 && Math.Abs(newHeight - Height) < 0.5)
        {
            return;
        }

        // Keep the bottom-center anchored so the character grows/shrinks naturally in place.
        var centerX = Left + (Width * 0.5);
        var bottomY = Top + Height;

        Width = newWidth;
        Height = newHeight;
        Left = centerX - (newWidth * 0.5);
        Top = bottomY - newHeight;
        ClampToCurrentWorkArea();
    }

    private void OnOverlaySizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_hwnd == 0)
        {
            return;
        }

        var config = GetSurfaceConfig();
        _renderer.ResizeSurface(config.Width, config.Height, config.DpiScale);
    }

    private void OnOverlayMouseMove(object sender, MouseEventArgs e)
    {
        if (ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        var pos = e.GetPosition(this);
        var nx = Math.Clamp(pos.X / ActualWidth, 0.0, 1.0);
        var ny = Math.Clamp(pos.Y / ActualHeight, 0.0, 1.0);
        _ = _renderer.HandleInteractionAsync(CompanionInteractionType.PointerHover, nx, ny);
    }

    private async void OnOverlayMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (ActualWidth > 0 && ActualHeight > 0)
        {
            var pos = e.GetPosition(this);
            var nx = Math.Clamp(pos.X / ActualWidth, 0.0, 1.0);
            var ny = Math.Clamp(pos.Y / ActualHeight, 0.0, 1.0);

            if (e.ClickCount >= 2)
            {
                _ = _renderer.HandleInteractionAsync(CompanionInteractionType.PointerDoubleTap, nx, ny);
                return;
            }

            if (_viewModel.LockPosition || e.ButtonState != MouseButtonState.Pressed)
            {
                _ = _renderer.HandleInteractionAsync(CompanionInteractionType.PointerTap, nx, ny);
                return;
            }

            StopGravity();

            var startLeft = Left;
            var startTop = Top;
            _isDragging = true;
            _lastDragLeft = startLeft;
            _lastDragTop = startTop;
            _lastDragTimeSeconds = _dragClock.Elapsed.TotalSeconds;
            _lastVelocityX = 0.0;
            _lastVelocityY = 0.0;
            _reversalCount = 0;
            _reversalWindowStart = _lastDragTimeSeconds;
            _ = _renderer.HandleInteractionAsync(CompanionInteractionType.DragStarted, nx, ny);

            try
            {
                DragMove();
                var moved = Math.Abs(Left - startLeft) > 3.0 || Math.Abs(Top - startTop) > 3.0;
                if (moved)
                {
                    if (_viewModel.EnableGravityAndSnap)
                    {
                        ApplyTaskbarSnapOrGravity(initialThrowVelocityY: Math.Clamp(_lastVelocityY * 0.25, -420.0, 600.0));
                    }
                    else
                    {
                        await _viewModel.PersistPositionAsync(Left, Top);
                    }
                }
                else
                {
                    _ = _renderer.HandleInteractionAsync(CompanionInteractionType.PointerTap, nx, ny);
                }
            }
            catch (InvalidOperationException)
            {
                // Occurs if the mouse button is released before DragMove initializes.
            }
            finally
            {
                _isDragging = false;
                _ = _renderer.HandleInteractionAsync(CompanionInteractionType.DragEnded, nx, ny);
            }
        }
    }

    private void ApplyTaskbarSnapOrGravity(double initialThrowVelocityY)
    {
        var wa = Win32WindowStyles.GetMonitorWorkAreaDip(this, Left, Top, Width, Height);
        var maxLeft = Math.Max(wa.Left, wa.Right - Width);
        var clampedLeft = Math.Clamp(Left, wa.Left, maxLeft);

        // Gently snap flush to left or right screen edges when dragged close.
        if (Math.Abs(clampedLeft - wa.Left) <= HorizontalSnapMargin)
        {
            clampedLeft = wa.Left;
        }
        else if (Math.Abs(maxLeft - clampedLeft) <= HorizontalSnapMargin)
        {
            clampedLeft = maxLeft;
        }

        Left = clampedLeft;

        var floorTop = Math.Max(wa.Top, wa.Bottom - Height);
        if (Top >= floorTop - TaskbarSnapThreshold)
        {
            // Snap cleanly onto the taskbar top edge.
            Top = floorTop;
            _ = _viewModel.PersistPositionAsync(Left, Top);
            return;
        }

        // Release above the taskbar -> start gentle gravity fall.
        _gravityTargetTop = floorTop;
        _gravityVelocityY = initialThrowVelocityY;
        _gravityBounced = false;
        _gravityClock.Restart();
        _gravityLastElapsed = 0.0;
        if (!_gravityTimer.IsEnabled)
        {
            _gravityTimer.Start();
        }
    }

    private void OnGravityTick(object? sender, EventArgs e)
    {
        if (_isDragging || !_viewModel.EnableGravityAndSnap)
        {
            StopGravity();
            return;
        }

        var now = _gravityClock.Elapsed.TotalSeconds;
        var dt = Math.Clamp(now - _gravityLastElapsed, 0.001, 0.05);
        _gravityLastElapsed = now;

        _gravityVelocityY += GravityAcceleration * dt;
        var nextTop = Top + (_gravityVelocityY * dt);

        if (nextTop >= _gravityTargetTop)
        {
            Top = _gravityTargetTop;

            if (!_gravityBounced && _gravityVelocityY > 220.0)
            {
                // Soft single bounce + subtle dress/hair physics impulse on landing.
                _gravityBounced = true;
                var impact = (float)Math.Clamp(_gravityVelocityY / 900.0, 0.25, 1.0);
                _gravityVelocityY = -_gravityVelocityY * 0.24;
                if (_renderer is D3D11CubismRenderer d3dRenderer)
                {
                    d3dRenderer.ApplyDragImpulse(0f, impact, shaken: false);
                }

                return;
            }

            StopGravity();
            _ = _viewModel.PersistPositionAsync(Left, Top);
            return;
        }

        Top = nextTop;
    }

    private void StopGravity()
    {
        if (_gravityTimer.IsEnabled)
        {
            _gravityTimer.Stop();
        }

        _gravityClock.Stop();
        _gravityVelocityY = 0.0;
        _gravityBounced = false;
    }

    private void OnOverlayLocationChanged(object? sender, EventArgs e)
    {
        if (!_isDragging || _renderer is not D3D11CubismRenderer d3dRenderer)
        {
            return;
        }

        var now = _dragClock.Elapsed.TotalSeconds;
        var dt = now - _lastDragTimeSeconds;
        if (dt < 0.008)
        {
            return;
        }

        var dx = Left - _lastDragLeft;
        var dy = Top - _lastDragTop;
        _lastDragLeft = Left;
        _lastDragTop = Top;
        _lastDragTimeSeconds = now;

        var vx = dx / dt; // DIPs per second
        var vy = dy / dt;
        _lastVelocityY = vy;

        // Detect rapid horizontal back-and-forth shaking (3+ fast direction reversals within 0.75s).
        var shaken = false;
        if (Math.Abs(vx) > 650.0)
        {
            if (_lastVelocityX != 0.0 && Math.Sign(vx) != Math.Sign(_lastVelocityX))
            {
                if (now - _reversalWindowStart > 0.75)
                {
                    _reversalCount = 1;
                    _reversalWindowStart = now;
                }
                else
                {
                    _reversalCount++;
                    if (_reversalCount >= 3 && (now - _lastShakeTriggerSeconds) > 1.8)
                    {
                        shaken = true;
                        _reversalCount = 0;
                        _lastShakeTriggerSeconds = now;
                    }
                }
            }

            _lastVelocityX = vx;
        }

        var normVx = (float)Math.Clamp(vx / 1400.0, -1.5, 1.5);
        var normVy = (float)Math.Clamp(vy / 1400.0, -1.5, 1.5);
        d3dRenderer.ApplyDragImpulse(normVx, normVy, shaken);
    }

    private void OnCursorPollTick(object? sender, EventArgs e)
    {
        if (!IsVisible || ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        if (!Win32WindowStyles.TryGetCursorScreenPosition(out var screenX, out var screenY))
        {
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        var centerX = (Left + (ActualWidth * 0.5)) * dpi.DpiScaleX;
        var centerY = (Top + (ActualHeight * 0.5)) * dpi.DpiScaleY;

        // Normalize cursor offset relative to a comfortable tracking radius around the character.
        var radiusX = Math.Max(220.0, ActualWidth * dpi.DpiScaleX * 1.1);
        var radiusY = Math.Max(220.0, ActualHeight * dpi.DpiScaleY * 1.1);

        var dx = Math.Clamp((screenX - centerX) / radiusX, -1.0, 1.0);
        var dy = Math.Clamp((screenY - centerY) / radiusY, -1.0, 1.0);

        var normalizedX = (dx + 1.0) * 0.5;
        var normalizedY = (dy + 1.0) * 0.5;
        _ = _renderer.HandleInteractionAsync(CompanionInteractionType.PointerHover, normalizedX, normalizedY);
    }

    private async void OnContextMenuOpened(object sender, RoutedEventArgs e)
    {
        PopulateExpressionsMenu();
        PopulateMotionsMenu();
        await PopulateCharactersMenuAsync();
    }

    private async Task PopulateCharactersMenuAsync()
    {
        SwitchCharacterMenuItem.Items.Clear();
        try
        {
            var characters = await _catalogService.GetCharactersAsync();
            var activeId = _coordinator.ActiveCharacter?.Id;

            if (characters.Count == 0)
            {
                SwitchCharacterMenuItem.Items.Add(new MenuItem { Header = "(No characters found)", IsEnabled = false });
                return;
            }

            foreach (var character in characters)
            {
                var label = character.IsBuiltIn ? $"{character.DisplayName} [Built-in]" : character.DisplayName;
                var item = new MenuItem
                {
                    Header = EscapeWpfMnemonic(label),
                    IsCheckable = true,
                    IsChecked = string.Equals(character.Id, activeId, StringComparison.OrdinalIgnoreCase)
                };

                var id = character.Id;
                item.Click += async (_, _) =>
                {
                    try
                    {
                        await _coordinator.ActivateCharacterAsync(id);
                    }
                    catch
                    {
                        // Errors are surfaced via StatusMessage and coordinator events.
                    }
                };

                SwitchCharacterMenuItem.Items.Add(item);
            }
        }
        catch
        {
            SwitchCharacterMenuItem.Items.Add(new MenuItem { Header = "(Unable to load catalog)", IsEnabled = false });
        }
    }

    private void PopulateExpressionsMenu()
    {
        ExpressionsMenuItem.Items.Clear();
        if (_renderer is not D3D11CubismRenderer d3dRenderer)
        {
            ExpressionsMenuItem.Items.Add(new MenuItem { Header = "(No active model)", IsEnabled = false });
            return;
        }

        var expressions = d3dRenderer.GetExpressionNames();
        if (expressions.Count == 0)
        {
            ExpressionsMenuItem.Items.Add(new MenuItem { Header = "(No expressions)", IsEnabled = false });
            return;
        }

        var activeName = d3dRenderer.GetActiveExpressionName();
        var defaultItem = new MenuItem
        {
            Header = "Default (Neutral)",
            IsCheckable = true,
            IsChecked = string.IsNullOrEmpty(activeName)
        };
        defaultItem.Click += (_, _) => d3dRenderer.SetExpression(null);
        ExpressionsMenuItem.Items.Add(defaultItem);
        ExpressionsMenuItem.Items.Add(new Separator());

        foreach (var expName in expressions)
        {
            var captured = expName;
            var item = new MenuItem
            {
                Header = EscapeWpfMnemonic(expName),
                IsCheckable = true,
                IsChecked = string.Equals(expName, activeName, StringComparison.OrdinalIgnoreCase)
            };
            item.Click += (_, _) => d3dRenderer.SetExpression(captured);
            ExpressionsMenuItem.Items.Add(item);
        }
    }

    private void PopulateMotionsMenu()
    {
        MotionsMenuItem.Items.Clear();
        if (_renderer is not D3D11CubismRenderer d3dRenderer)
        {
            MotionsMenuItem.Items.Add(new MenuItem { Header = "(No active model)", IsEnabled = false });
            return;
        }

        var motions = d3dRenderer.GetMotionItems();
        if (motions.Count == 0)
        {
            MotionsMenuItem.Items.Add(new MenuItem { Header = "(No motions)", IsEnabled = false });
            return;
        }

        foreach (var group in motions.GroupBy(m => m.Group, StringComparer.OrdinalIgnoreCase))
        {
            var groupItem = new MenuItem { Header = EscapeWpfMnemonic(group.Key) };
            foreach (var entry in group)
            {
                var capturedGroup = entry.Group;
                var capturedName = entry.Name;
                var clipItem = new MenuItem { Header = EscapeWpfMnemonic(entry.Name) };
                clipItem.Click += (_, _) => d3dRenderer.PlayMotion(capturedGroup, capturedName);
                groupItem.Items.Add(clipItem);
            }

            MotionsMenuItem.Items.Add(groupItem);
        }
    }

    private static string EscapeWpfMnemonic(string text) => text.Replace("_", "__");

    private void OnContextOpenControlPanel(object sender, RoutedEventArgs e) =>
        OpenControlPanelRequested?.Invoke(this, EventArgs.Empty);

    private void OnContextPlayAction(object sender, RoutedEventArgs e) =>
        _ = _renderer.HandleInteractionAsync(CompanionInteractionType.PointerTap, 0.5, 0.5);

    private void OnContextNextExpression(object sender, RoutedEventArgs e) =>
        _ = _renderer.HandleInteractionAsync(CompanionInteractionType.PointerDoubleTap, 0.5, 0.5);

    private void OnContextToggleGravityAndSnap(object sender, RoutedEventArgs e) =>
        _ = _settingsService.UpdateAsync(s => s with { EnableGravityAndSnap = !s.EnableGravityAndSnap });

    private void OnContextToggleAlwaysOnTop(object sender, RoutedEventArgs e) =>
        _ = _settingsService.UpdateAsync(s => s with { AlwaysOnTop = !s.AlwaysOnTop });

    private void OnContextToggleLockPosition(object sender, RoutedEventArgs e) =>
        _ = _settingsService.UpdateAsync(s => s with { LockPosition = !s.LockPosition });

    private void OnContextResetToTaskbar(object sender, RoutedEventArgs e)
    {
        StopGravity();
        var wa = Win32WindowStyles.GetMonitorWorkAreaDip(this, Left, Top, Width, Height);
        Left = Math.Max(wa.Left, wa.Right - Width - 32);
        Top = Math.Max(wa.Top, wa.Bottom - Height);
        _ = _viewModel.PersistPositionAsync(Left, Top);
    }

    private void OnContextExit(object sender, RoutedEventArgs e) =>
        ExitRequested?.Invoke(this, EventArgs.Empty);
}
