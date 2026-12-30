using DesktopCompanion.Core.Entities;
using DesktopCompanion.Core.Interfaces;

namespace DesktopCompanion.Infrastructure.Characters;

/// <summary>
/// Validates character metadata and ensures all referenced asset paths stay strictly within
/// the character's root directory (prevents path traversal from third-party/downloaded packs).
/// </summary>
public sealed class FileSystemCharacterPackValidator : ICharacterPackValidator
{
    public CharacterValidationResult Validate(CharacterDefinition character)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(character.Id))
        {
            errors.Add("Character ID is required.");
        }

        if (string.IsNullOrWhiteSpace(character.DisplayName))
        {
            errors.Add("Character display name is required.");
        }

        if (string.IsNullOrWhiteSpace(character.RootDirectory) || !Directory.Exists(character.RootDirectory))
        {
            errors.Add($"Character directory does not exist: '{character.RootDirectory}'.");
            return new CharacterValidationResult(false, errors);
        }

        if (string.IsNullOrWhiteSpace(character.ModelEntryFile))
        {
            errors.Add("ModelEntryFile is required.");
        }
        else if (!TryResolveContainedPath(character.RootDirectory, character.ModelEntryFile, out var modelPath))
        {
            errors.Add($"ModelEntryFile '{character.ModelEntryFile}' resolves outside the character directory.");
        }
        else if (!File.Exists(modelPath))
        {
            errors.Add($"ModelEntryFile was not found on disk: '{modelPath}'.");
        }

        if (!string.IsNullOrWhiteSpace(character.ThumbnailFile) &&
            !TryResolveContainedPath(character.RootDirectory, character.ThumbnailFile, out _))
        {
            errors.Add($"ThumbnailFile '{character.ThumbnailFile}' resolves outside the character directory.");
        }

        return errors.Count == 0
            ? CharacterValidationResult.Success
            : new CharacterValidationResult(false, errors);
    }

    private static bool TryResolveContainedPath(string rootDirectory, string relativePath, out string resolvedPath)
    {
        var normalizedRoot = Path.GetFullPath(rootDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

        resolvedPath = Path.GetFullPath(Path.Combine(normalizedRoot, relativePath));
        return resolvedPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase);
    }
}
