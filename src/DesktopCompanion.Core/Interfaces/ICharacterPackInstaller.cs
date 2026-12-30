using DesktopCompanion.Core.Entities;

namespace DesktopCompanion.Core.Interfaces;

/// <summary>
/// Installs external character pack archives (.zip) into the user's installed packs directory.
/// Supports future downloadable and paid premium character packs without modifying app binaries.
/// </summary>
public interface ICharacterPackInstaller
{
    Task<CharacterPackInstallResult> InstallFromArchiveAsync(
        string archiveFilePath,
        CancellationToken cancellationToken = default);
}

public sealed record CharacterPackInstallResult(
    bool Succeeded,
    string? ErrorMessage = null,
    CharacterDefinition? InstalledCharacter = null,
    string? InstalledDirectory = null);
