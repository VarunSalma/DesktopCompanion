namespace DesktopCompanion.Core.Interfaces;

/// <summary>
/// Resolves filesystem directories for external character assets, settings, and logs
/// without hardcoding OS paths inside Core logic.
/// </summary>
public interface IStoragePathProvider
{
    string AppDataRootDirectory { get; }

    string SettingsFilePath { get; }

    string BuiltInCharactersDirectory { get; }

    string InstalledCharacterPacksDirectory { get; }

    string LogsDirectory { get; }

    void EnsureDirectoriesExist();
}
