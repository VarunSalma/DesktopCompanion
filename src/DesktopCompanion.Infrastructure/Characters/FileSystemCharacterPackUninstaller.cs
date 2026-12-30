using DesktopCompanion.Core.Entities;
using DesktopCompanion.Core.Interfaces;
using Microsoft.Extensions.Logging;

namespace DesktopCompanion.Infrastructure.Characters;

/// <summary>
/// Removes externally installed character packs while preventing deletion of built-in characters
/// or any directory outside InstalledCharacterPacksDirectory.
/// </summary>
public sealed class FileSystemCharacterPackUninstaller : ICharacterPackUninstaller
{
    private readonly IStoragePathProvider _pathProvider;
    private readonly ILogger<FileSystemCharacterPackUninstaller> _logger;

    public FileSystemCharacterPackUninstaller(
        IStoragePathProvider pathProvider,
        ILogger<FileSystemCharacterPackUninstaller> logger)
    {
        _pathProvider = pathProvider;
        _logger = logger;
    }

    public Task<CharacterPackUninstallResult> UninstallAsync(
        CharacterDefinition character,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (character.IsBuiltIn)
        {
            return Task.FromResult(new CharacterPackUninstallResult(
                false,
                "Built-in characters cannot be uninstalled."));
        }

        if (string.IsNullOrWhiteSpace(character.RootDirectory))
        {
            return Task.FromResult(new CharacterPackUninstallResult(
                false,
                "Character directory path is missing."));
        }

        var normalizedRoot = Path.GetFullPath(_pathProvider.InstalledCharacterPacksDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

        var normalizedTarget = Path.GetFullPath(character.RootDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        if (!normalizedTarget.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning(
                "Refused uninstall outside installed packs directory: '{Target}' (root: '{Root}').",
                normalizedTarget,
                normalizedRoot);
            return Task.FromResult(new CharacterPackUninstallResult(
                false,
                "Refused to remove a directory outside the installed packs folder."));
        }

        if (!Directory.Exists(normalizedTarget))
        {
            return Task.FromResult(new CharacterPackUninstallResult(
                false,
                "Character pack directory was already removed."));
        }

        try
        {
            Directory.Delete(normalizedTarget, recursive: true);
            _logger.LogInformation("Uninstalled character '{CharacterId}' from '{Directory}'.", character.Id, normalizedTarget);
            return Task.FromResult(new CharacterPackUninstallResult(true));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Failed to uninstall character '{CharacterId}'.", character.Id);
            return Task.FromResult(new CharacterPackUninstallResult(false, ex.Message));
        }
    }
}
