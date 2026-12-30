using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using DesktopCompanion.App.Platform;
using DesktopCompanion.App.ViewModels;
using Microsoft.Win32;

namespace DesktopCompanion.App.Views;

/// <summary>
/// Floating WPF speech bubble positioned above the companion overlay window.
/// Follows the companion on move/resize and handles monitor bounds &amp; Windows DPI scaling.
/// </summary>
public partial class ReminderBubbleWindow : Window
{
    private const double VerticalGapDip = 4.0;
    private const double ScreenMarginDip = 8.0;

    private readonly ReminderBubbleViewModel _viewModel;
    private Window? _companionWindow;
    private bool _displayHooked;

    public ReminderBubbleWindow(ReminderBubbleViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;

        SizeChanged += OnBubbleSizeChanged;
    }

    public void AttachToCompanionWindow(Window companionWindow)
    {
        DetachCompanionWindow();
        _companionWindow = companionWindow;

        _companionWindow.LocationChanged += OnCompanionTransformChanged;
        _companionWindow.SizeChanged += OnCompanionTransformChanged;
        _companionWindow.IsVisibleChanged += OnCompanionVisibilityChanged;

        if (!_displayHooked)
        {
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            _displayHooked = true;
        }

        Reposition();
    }

    public void DetachCompanionWindow()
    {
        if (_companionWindow is not null)
        {
            _companionWindow.LocationChanged -= OnCompanionTransformChanged;
            _companionWindow.SizeChanged -= OnCompanionTransformChanged;
            _companionWindow.IsVisibleChanged -= OnCompanionVisibilityChanged;
            _companionWindow = null;
        }
    }

    public void SyncVisibility()
    {
        if (!_viewModel.HasActiveReminder)
        {
            Hide();
            return;
        }

        if (!IsVisible)
        {
            Show();
        }

        UpdateLayout();
        Reposition();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        Win32WindowStyles.SetToolWindow(hwnd, true);
        Win32WindowStyles.SetClickThrough(hwnd, false);
    }

    protected override void OnClosed(EventArgs e)
    {
        DetachCompanionWindow();
        SizeChanged -= OnBubbleSizeChanged;
        if (_displayHooked)
        {
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            _displayHooked = false;
        }

        base.OnClosed(e);
    }

    private void OnSnoozeButtonClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && button.ContextMenu is not null)
        {
            button.ContextMenu.DataContext = DataContext;
            button.ContextMenu.PlacementTarget = button;
            button.ContextMenu.Placement = PlacementMode.Bottom;
            button.ContextMenu.IsOpen = true;
        }
    }

    private void OnCompanionTransformChanged(object? sender, EventArgs e)
    {
        if (IsVisible)
        {
            Reposition();
        }
    }

    private void OnCompanionVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible)
        {
            Reposition();
        }
    }

    private void OnBubbleSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (IsVisible)
        {
            Reposition();
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(Reposition);
    }

    private void Reposition()
    {
        var bubbleWidth = ActualWidth > 0 ? ActualWidth : 260;
        var bubbleHeight = ActualHeight > 0 ? ActualHeight : 120;

        if (_companionWindow is null || !_companionWindow.IsVisible)
        {
            var fallbackArea = SystemParameters.WorkArea;
            BottomTail.Visibility = Visibility.Collapsed;
            TopTail.Visibility = Visibility.Collapsed;
            Left = Math.Max(fallbackArea.Left + ScreenMarginDip, fallbackArea.Right - bubbleWidth - ScreenMarginDip);
            Top = Math.Max(fallbackArea.Top + ScreenMarginDip, fallbackArea.Bottom - bubbleHeight - ScreenMarginDip);
            return;
        }

        var compLeft = _companionWindow.Left;
        var compTop = _companionWindow.Top;
        var compWidth = _companionWindow.ActualWidth > 0 ? _companionWindow.ActualWidth : _companionWindow.Width;
        var compHeight = _companionWindow.ActualHeight > 0 ? _companionWindow.ActualHeight : _companionWindow.Height;

        if (double.IsNaN(compWidth) || compWidth <= 0) compWidth = 300;
        if (double.IsNaN(compHeight) || compHeight <= 0) compHeight = 360;

        var workArea = Win32WindowStyles.GetMonitorWorkAreaDip(
            _companionWindow,
            compLeft,
            compTop,
            compWidth,
            compHeight);

        var desiredLeft = compLeft + ((compWidth - bubbleWidth) * 0.5);
        var desiredTop = compTop - bubbleHeight - VerticalGapDip;
        var flippedBelow = false;

        if (desiredTop < workArea.Top + ScreenMarginDip)
        {
            var belowTop = compTop + compHeight + VerticalGapDip;
            if (belowTop + bubbleHeight <= workArea.Bottom - ScreenMarginDip)
            {
                desiredTop = belowTop;
                flippedBelow = true;
            }
            else
            {
                desiredTop = workArea.Top + ScreenMarginDip;
            }
        }

        var maxLeft = Math.Max(workArea.Left + ScreenMarginDip, workArea.Right - bubbleWidth - ScreenMarginDip);
        var maxTop = Math.Max(workArea.Top + ScreenMarginDip, workArea.Bottom - bubbleHeight - ScreenMarginDip);

        Left = Math.Clamp(desiredLeft, workArea.Left + ScreenMarginDip, maxLeft);
        Top = Math.Clamp(desiredTop, workArea.Top + ScreenMarginDip, maxTop);

        BottomTail.Visibility = flippedBelow ? Visibility.Collapsed : Visibility.Visible;
        TopTail.Visibility = flippedBelow ? Visibility.Visible : Visibility.Collapsed;
    }
}
