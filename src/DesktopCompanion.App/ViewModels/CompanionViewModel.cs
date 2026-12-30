using System.Windows;
using DesktopCompanion.App.Mvvm;
using DesktopCompanion.Core.Entities;
using DesktopCompanion.Core.Interfaces;
using Microsoft.Extensions.Logging;

namespace DesktopCompanion.App.ViewModels;

/// <summary>
/// ViewModel driving the borderless desktop companion overlay window.
/// Synchronizes active character status, opacity, topmost, lock, and click-through flags.
/// </summary>
public sealed class CompanionViewModel : ObservableObject, IDisposable
{
    private readonly IActiveCharacterCoordinator _coordinator;
    private readonly ISettingsService _settingsService;
    private readonly ILive2DRenderer _renderer;
    private readonly ILogger<CompanionViewModel> _logger;

    private string _activeCharacterName = "No character selected";
    private string _rendererStatusText;
    private bool _alwaysOnTop = true;
    private bool _lockPosition;
    private bool _enableGravityAndSnap = true;
    private bool _isVisibleOnDesktop = true;
    private double _windowOpacity = 1.0;
    private double _characterScale = 1.0;
    private bool _disposed;

    public CompanionViewModel(
        IActiveCharacterCoordinator coordinator,
        ISettingsService settingsService,
        ILive2DRenderer renderer,
        ILogger<CompanionViewModel> logger)
    {
        _coordinator = coordinator;
        _settingsService = settingsService;
        _renderer = renderer;
        _logger = logger;

        _rendererStatusText = _renderer.Status.ToString();

        _coordinator.ActiveCharacterChanged += OnActiveCharacterChanged;
        _settingsService.SettingsChanged += OnSettingsChanged;

        ApplySettings(_settingsService.Current);
    }

    public string ActiveCharacterName
    {
        get => _activeCharacterName;
        private set => SetProperty(ref _activeCharacterName, value);
    }

    public string RendererStatusText
    {
        get => _rendererStatusText;
        private set => SetProperty(ref _rendererStatusText, value);
    }

    public bool AlwaysOnTop
    {
        get => _alwaysOnTop;
        private set => SetProperty(ref _alwaysOnTop, value);
    }

    public bool LockPosition
    {
        get => _lockPosition;
        private set => SetProperty(ref _lockPosition, value);
    }

    public bool EnableGravityAndSnap
    {
        get => _enableGravityAndSnap;
        private set => SetProperty(ref _enableGravityAndSnap, value);
    }

    public bool IsVisibleOnDesktop
    {
        get => _isVisibleOnDesktop;
        private set => SetProperty(ref _isVisibleOnDesktop, value);
    }

    public double WindowOpacity
    {
        get => _windowOpacity;
        private set => SetProperty(ref _windowOpacity, value);
    }

    public double CharacterScale
    {
        get => _characterScale;
        private set => SetProperty(ref _characterScale, value);
    }

    public async Task PersistPositionAsync(double left, double top)
    {
        if (!double.IsFinite(left) || !double.IsFinite(top))
        {
            return;
        }

        try
        {
            await _settingsService.UpdateAsync(settings => settings with
            {
                WindowLeft = Math.Round(left, 1),
                WindowTop = Math.Round(top, 1)
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to persist companion window position.");
        }
    }

    private void OnActiveCharacterChanged(object? sender, ActiveCharacterChangedEventArgs e)
    {
        RunOnUiThread(() =>
        {
            ActiveCharacterName = e.Character?.DisplayName ?? "No character selected";
            RendererStatusText = _renderer.Status.ToString();
        });
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        RunOnUiThread(() => ApplySettings(settings));
    }

    private void ApplySettings(AppSettings settings)
    {
        AlwaysOnTop = settings.AlwaysOnTop;
        LockPosition = settings.LockPosition;
        EnableGravityAndSnap = settings.EnableGravityAndSnap;
        IsVisibleOnDesktop = settings.ShowCompanionWindow;
        WindowOpacity = Math.Clamp(settings.Opacity, 0.2, 1.0);
        CharacterScale = Math.Clamp(settings.Scale, 0.5, 2.0);
    }

    private static void RunOnUiThread(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.Invoke(action);
        }
        else
        {
            action();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _coordinator.ActiveCharacterChanged -= OnActiveCharacterChanged;
        _settingsService.SettingsChanged -= OnSettingsChanged;
    }
}
