namespace DesktopCompanion.Core.Interfaces;

/// <summary>
/// Provides runtime version and platform diagnostics without leaking presentation dependencies into Core.
/// </summary>
public interface IAppVersionProvider
{
    string ApplicationName { get; }

    string Version { get; }

    string RuntimeDescription { get; }

    string Architecture { get; }
}
