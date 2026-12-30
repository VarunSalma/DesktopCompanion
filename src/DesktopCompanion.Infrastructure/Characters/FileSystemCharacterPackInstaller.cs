using System.IO.Compression;
using System.Text.Json;
using DesktopCompanion.Contracts.Characters;
using DesktopCompanion.Core.Entities;
using DesktopCompanion.Core.Enums;
using DesktopCompanion.Core.Interfaces;
using Microsoft.Extensions.Logging;

namespace DesktopCompanion.Infrastructure.Characters;

/// <summary>
/// Safely extracts and validates external character pack ZIP archives into the installed packs folder.
/// Protects against Zip-Slip path traversal, missing manifests, and broken asset references.
/// </summary>
public sealed class FileSystemCharacterPackInstaller : ICharacterPackInstaller
{
    private const long MaxArchiveEntries = 2000;
    private const long MaxUncompressedBytes = 256L * 1024L * 1024L;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IStoragePathProvider _pathProvider;
    private readonly ICharacterPackValidator _validator;
    private readonly ILogger<FileSystemCharacterPackInstaller> _logger;

    public FileSystemCharacterPackInstaller(
        IStoragePathProvider pathProvider,
        ICharacterPackValidator validator,
        ILogger<FileSystemCharacterPackInstaller> logger)
    {
        _pathProvider = pathProvider;
        _validator = validator;
        _logger = logger;
    }

    public async Task<CharacterPackInstallResult> InstallFromArchiveAsync(
        string archiveFilePath,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(archiveFilePath) || !File.Exists(archiveFilePath))
        {
            return new CharacterPackInstallResult(false, "Character pack archive was not found.");
        }

        _pathProvider.EnsureDirectoriesExist();

        var stagingRoot = Path.Combine(
            _pathProvider.InstalledCharacterPacksDirectory,
            $".staging-{Guid.NewGuid():N}");

        try
        {
            Directory.CreateDirectory(stagingRoot);
            ExtractArchiveSafely(archiveFilePath, stagingRoot, cancellationToken);

            var manifests = Directory.GetFiles(
                stagingRoot,
                FileSystemCharacterCatalogService.ManifestFileName,
                SearchOption.AllDirectories);

            if (manifests.Length != 1)
            {
                return new CharacterPackInstallResult(
                    false,
                    $"Archive must contain exactly one '{FileSystemCharacterCatalogService.ManifestFileName}' file (found {manifests.Length}).");
            }

            var manifestPath = manifests[0];
            CharacterManifestDto? dto;
            await using (var stream = File.OpenRead(manifestPath))
            {
                dto = await JsonSerializer
                    .DeserializeAsync<CharacterManifestDto>(stream, SerializerOptions, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (dto is null || string.IsNullOrWhiteSpace(dto.Id))
            {
                return new CharacterPackInstallResult(false, "Character manifest is invalid or missing an ID.");
            }

            var safeFolderName = SanitizeFolderName(dto.Id);
            var stagedCharacterDir = Path.GetDirectoryName(manifestPath) ?? stagingRoot;
            var candidate = MapDefinition(dto, stagedCharacterDir);

            var validation = _validator.Validate(candidate);
            if (!validation.IsValid)
            {
                return new CharacterPackInstallResult(false, string.Join("; ", validation.Errors));
            }

            var targetDirectory = Path.Combine(_pathProvider.InstalledCharacterPacksDirectory, safeFolderName);
            var backupDirectory = $"{targetDirectory}.bak-{Guid.NewGuid():N}";

            if (Directory.Exists(targetDirectory))
            {
                Directory.Move(targetDirectory, backupDirectory);
            }

            try
            {
                Directory.Move(stagedCharacterDir, targetDirectory);
                if (Directory.Exists(backupDirectory))
                {
                    Directory.Delete(backupDirectory, recursive: true);
                }
            }
            catch
            {
                if (Directory.Exists(backupDirectory) && !Directory.Exists(targetDirectory))
                {
                    Directory.Move(backupDirectory, targetDirectory);
                }

                throw;
            }

            var installedCharacter = candidate with { RootDirectory = targetDirectory };
            _logger.LogInformation(
                "Installed character pack '{CharacterId}' ({DisplayName}) to '{Directory}'.",
                installedCharacter.Id,
                installedCharacter.DisplayName,
                targetDirectory);

            return new CharacterPackInstallResult(
                Succeeded: true,
                ErrorMessage: null,
                InstalledCharacter: installedCharacter,
                InstalledDirectory: targetDirectory);
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Failed to install character pack from '{Archive}'.", archiveFilePath);
            return new CharacterPackInstallResult(false, ex.Message);
        }
        finally
        {
            TryDeleteDirectory(stagingRoot);
        }
    }

    private static void ExtractArchiveSafely(string archiveFilePath, string stagingRoot, CancellationToken cancellationToken)
    {
        var normalizedRoot = Path.GetFullPath(stagingRoot)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

        using var archive = ZipFile.OpenRead(archiveFilePath);
        if (archive.Entries.Count > MaxArchiveEntries)
        {
            throw new InvalidDataException($"Archive contains too many entries (limit: {MaxArchiveEntries}).");
        }

        long totalBytes = 0;
        foreach (var entry in archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var destinationPath = Path.GetFullPath(Path.Combine(normalizedRoot, entry.FullName));
            if (!destinationPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Blocked unsafe archive entry path: '{entry.FullName}'.");
            }

            if (string.IsNullOrEmpty(entry.Name))
            {
                Directory.CreateDirectory(destinationPath);
                continue;
            }

            totalBytes += entry.Length;
            if (totalBytes > MaxUncompressedBytes)
            {
                throw new InvalidDataException("Archive exceeds the maximum allowed uncompressed size (256 MB).");
            }

            var parentDir = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrEmpty(parentDir))
            {
                Directory.CreateDirectory(parentDir);
            }

            entry.ExtractToFile(destinationPath, overwrite: true);
        }
    }

    private static CharacterDefinition MapDefinition(CharacterManifestDto dto, string rootDirectory) =>
        new()
        {
            Id = dto.Id,
            DisplayName = dto.DisplayName,
            Description = dto.Description,
            Author = dto.Author,
            Version = dto.Version,
            Tier = string.Equals(dto.Tier, "premium", StringComparison.OrdinalIgnoreCase)
                ? CharacterTier.Premium
                : CharacterTier.Free,
            IsBuiltIn = false,
            PackId = dto.PackId,
            RequiredEntitlementId = dto.RequiredEntitlementId,
            RootDirectory = rootDirectory,
            ModelEntryFile = dto.ModelEntryFile,
            ThumbnailFile = dto.ThumbnailFile,
            DefaultScale = dto.DefaultScale <= 0 ? 1.0 : dto.DefaultScale,
            ReminderAnimations = NormalizeReminderAnimations(dto.ReminderAnimations)
        };

    private static IReadOnlyDictionary<string, string>? NormalizeReminderAnimations(
        Dictionary<string, string>? source)
    {
        if (source is null || source.Count == 0)
        {
            return null;
        }

        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in source)
        {
            if (!string.IsNullOrWhiteSpace(key) && !string.IsNullOrWhiteSpace(value))
            {
                map[key.Trim()] = value.Trim();
            }
        }

        return map.Count > 0 ? map : null;
    }

    private static string SanitizeFolderName(string characterId)
    {
        var invalidChars = Path.GetInvalidFileNameChars();
        var cleaned = new string(characterId
            .Trim()
            .Select(ch => invalidChars.Contains(ch) || ch == '.' ? '-' : ch)
            .ToArray());

        return string.IsNullOrWhiteSpace(cleaned) ? $"pack-{Guid.NewGuid():N}" : cleaned;
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // Best-effort cleanup of staging directory.
        }
    }
}
