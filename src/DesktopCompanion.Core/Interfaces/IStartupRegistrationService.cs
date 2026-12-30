namespace DesktopCompanion.Core.Interfaces;

/// <summary>
/// Manages automatic launch with the Windows user session without requiring administrator rights.
/// </summary>
public interface IStartupRegistrationService
{
    bool IsEnabled();

    void SetEnabled(bool enabled, bool startMinimized);
}
