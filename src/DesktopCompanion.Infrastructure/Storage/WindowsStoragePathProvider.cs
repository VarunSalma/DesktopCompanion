using DesktopCompanion.Core.Interfaces;

namespace DesktopCompanion.Infrastructure.Storage;

/// <summary>
/// Resolves application data and external character asset directories on Windows.
/// Character assets remain outside compiled assemblies and can be updated independently.
/// </summary>
public sealed class WindowsStoragePathProvider : IStoragePathProvider
{
    public WindowsStoragePathProvider()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        AppDataRootDirectory = Path.Combine(localAppData, "DesktopCompanion");
        SettingsFilePath = Path.Combine(AppDataRootDirectory, "settings.json");
        LogsDirectory = Path.Combine(AppDataRootDirectory, "Logs");
        BuiltInCharactersDirectory = Path.Combine(AppContext.BaseDirectory, "assets", "characters");
        InstalledCharacterPacksDirectory = ResolveAppCharactersDirectory();
    }

    public string AppDataRootDirectory { get; }

    public string SettingsFilePath { get; }

    public string BuiltInCharactersDirectory { get; }

    public string InstalledCharacterPacksDirectory { get; }

    public string LogsDirectory { get; }

    public void EnsureDirectoriesExist()
    {
        Directory.CreateDirectory(AppDataRootDirectory);
        Directory.CreateDirectory(LogsDirectory);
    }

    private static string ResolveAppCharactersDirectory()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        for (var depth = 0; depth < 6 && current is not null; depth++)
        {
            var projectFile = Path.Combine(current.FullName, "DesktopCompanion.App.csproj");
            if (File.Exists(projectFile))
            {
                return Path.Combine(current.FullName, "Characters");
            }

            current = current.Parent;
        }

        // Standalone published build (no .csproj parent folder): keep Characters next to the exe.
        return Path.Combine(AppContext.BaseDirectory, "Characters");
    }
}
