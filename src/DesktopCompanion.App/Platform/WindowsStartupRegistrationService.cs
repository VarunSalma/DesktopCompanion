using DesktopCompanion.Core.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace DesktopCompanion.App.Platform;

/// <summary>
/// Registers or removes Desktop Companion in the current user's Windows Run registry key
/// (HKCU\Software\Microsoft\Windows\CurrentVersion\Run). Requires no elevation.
/// </summary>
public sealed class WindowsStartupRegistrationService : IStartupRegistrationService
{
    public const string MinimizedArgument = "--minimized";
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "DesktopCompanion";

    private readonly ILogger<WindowsStartupRegistrationService> _logger;

    public WindowsStartupRegistrationService(ILogger<WindowsStartupRegistrationService> logger)
    {
        _logger = logger;
    }

    public bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
        var value = key?.GetValue(ValueName) as string;
        return !string.IsNullOrWhiteSpace(value);
    }

    public void SetEnabled(bool enabled, bool startMinimized)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
            ?? Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);

        if (!enabled)
        {
            if (key.GetValue(ValueName) is not null)
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
                _logger.LogInformation("Removed Desktop Companion from Windows startup.");
            }

            return;
        }

        var executablePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            _logger.LogWarning("Could not determine process executable path for startup registration.");
            return;
        }

        var command = startMinimized
            ? $"\"{executablePath}\" {MinimizedArgument}"
            : $"\"{executablePath}\"";

        key.SetValue(ValueName, command, RegistryValueKind.String);
        _logger.LogInformation("Registered Desktop Companion for Windows startup: {Command}", command);
    }
}
