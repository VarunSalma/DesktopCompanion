namespace DesktopCompanion.App.Services;

/// <summary>
/// Manages the Windows system tray icon and quick companion controls.
/// </summary>
public interface ITrayIconService : IDisposable
{
    event EventHandler? ShowControlPanelRequested;

    event EventHandler? ExitRequested;

    void Initialize();
}
