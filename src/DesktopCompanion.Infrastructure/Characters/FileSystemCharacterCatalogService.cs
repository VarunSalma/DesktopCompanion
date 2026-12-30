using System.Text;
using System.Text.Json;
using DesktopCompanion.Contracts.Characters;
using DesktopCompanion.Core.Entities;
using DesktopCompanion.Core.Enums;
using DesktopCompanion.Core.Interfaces;
using Microsoft.Extensions.Logging;

namespace DesktopCompanion.Infrastructure.Characters;

/// <summary>
/// Scans external character asset directories for character.manifest.json files and also
/// auto-discovers raw Live2D .model3.json folders dropped directly into those directories.
/// </summary>
public sealed class FileSystemCharacterCatalogService : ICharacterCatalogService
{
    public const string ManifestFileName = "character.manifest.json";
    private const string Model3Suffix = ".model3.json";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IStoragePathProvider _pathProvider;
    private readonly ILogger<FileSystemCharacterCatalogService> _logger;

    public FileSystemCharacterCatalogService(
        IStoragePathProvider pathProvider,
        ILogger<FileSystemCharacterCatalogService> logger)
    {
        _pathProvider = pathProvider;
        _logger = logger;
    }

    public async Task<IReadOnlyList<CharacterDefinition>> GetCharactersAsync(
        CancellationToken cancellationToken = default)
    {
        var characters = new List<CharacterDefinition>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        await ScanDirectoryAsync(
            _pathProvider.BuiltInCharactersDirectory,
            isBuiltIn: true,
            characters,
            seenIds,
            cancellationToken).ConfigureAwait(false);

        await ScanDirectoryAsync(
            _pathProvider.InstalledCharacterPacksDirectory,
            isBuiltIn: false,
            characters,
            seenIds,
            cancellationToken).ConfigureAwait(false);

        return characters
            .OrderBy(c => c.Tier)
            .ThenBy(c => c.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public async Task<CharacterDefinition?> GetCharacterByIdAsync(
        string characterId,
        CancellationToken cancellationToken = default)
    {
        var all = await GetCharactersAsync(cancellationToken).ConfigureAwait(false);
        return all.FirstOrDefault(c => string.Equals(c.Id, characterId, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<IReadOnlyList<CharacterPack>> GetPacksAsync(CancellationToken cancellationToken = default)
    {
        var characters = await GetCharactersAsync(cancellationToken).ConfigureAwait(false);

        return characters
            .GroupBy(c => c.PackId ?? (c.IsBuiltIn ? "builtin.default" : $"external.{c.Id}"), StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var first = group.First();
                return new CharacterPack
                {
                    PackId = group.Key,
                    Name = first.PackId ?? (first.IsBuiltIn ? "Built-In Characters" : first.DisplayName),
                    Version = first.Version,
                    Tier = group.Any(c => c.Tier == CharacterTier.Premium) ? CharacterTier.Premium : CharacterTier.Free,
                    IsBuiltIn = group.All(c => c.IsBuiltIn),
                    RootDirectory = first.RootDirectory,
                    Characters = group.ToArray()
                };
            })
            .ToArray();
    }

    private async Task ScanDirectoryAsync(
        string rootDirectory,
        bool isBuiltIn,
        List<CharacterDefinition> destination,
        HashSet<string> seenIds,
        CancellationToken cancellationToken)
    {
        if (!Directory.Exists(rootDirectory))
        {
            _logger.LogDebug("Character directory '{Directory}' does not exist yet.", rootDirectory);
            return;
        }

        var manifestDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        string[] manifestPaths;
        try
        {
            manifestPaths = Directory.GetFiles(rootDirectory, ManifestFileName, SearchOption.AllDirectories);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Unable to enumerate character directory '{Directory}'.", rootDirectory);
            return;
        }

        foreach (var manifestPath in manifestPaths)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                await using var stream = File.OpenRead(manifestPath);
                var dto = await JsonSerializer
                    .DeserializeAsync<CharacterManifestDto>(stream, SerializerOptions, cancellationToken)
                    .ConfigureAwait(false);

                if (dto is null || string.IsNullOrWhiteSpace(dto.Id))
                {
                    _logger.LogWarning("Skipping invalid character manifest at '{Path}'.", manifestPath);
                    continue;
                }

                var characterDirectory = Path.GetDirectoryName(manifestPath) ?? rootDirectory;
                manifestDirectories.Add(NormalizeDirectoryPath(characterDirectory));

                if (!seenIds.Add(dto.Id))
                {
                    _logger.LogWarning("Skipping duplicate character ID '{CharacterId}' at '{Path}'.", dto.Id, manifestPath);
                    continue;
                }

                var tier = string.Equals(dto.Tier, "premium", StringComparison.OrdinalIgnoreCase)
                    ? CharacterTier.Premium
                    : CharacterTier.Free;

                destination.Add(new CharacterDefinition
                {
                    Id = dto.Id,
                    DisplayName = dto.DisplayName,
                    Description = dto.Description,
                    Author = dto.Author,
                    Version = dto.Version,
                    Tier = tier,
                    IsBuiltIn = isBuiltIn,
                    PackId = dto.PackId,
                    RequiredEntitlementId = dto.RequiredEntitlementId,
                    RootDirectory = characterDirectory,
                    ModelEntryFile = dto.ModelEntryFile,
                    ThumbnailFile = dto.ThumbnailFile,
                    DefaultScale = dto.DefaultScale <= 0 ? 1.0 : dto.DefaultScale,
                    ReminderAnimations = NormalizeReminderAnimations(dto.ReminderAnimations)
                });
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "Failed to load character manifest '{Path}'.", manifestPath);
            }
        }

        // Fallback: auto-discover raw Live2D model folders (*.model3.json) without character.manifest.json.
        string[] modelPaths;
        try
        {
            modelPaths = Directory.GetFiles(rootDirectory, $"*{Model3Suffix}", SearchOption.AllDirectories);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Unable to scan raw Live2D models in '{Directory}'.", rootDirectory);
            return;
        }

        foreach (var modelPath in modelPaths)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var modelDirectory = Path.GetDirectoryName(modelPath) ?? rootDirectory;
            var normalizedModelDir = NormalizeDirectoryPath(modelDirectory);
            if (IsInsideAnyDirectory(normalizedModelDir, manifestDirectories))
            {
                continue;
            }

            var modelFileName = Path.GetFileName(modelPath);
            var baseName = modelFileName.EndsWith(Model3Suffix, StringComparison.OrdinalIgnoreCase)
                ? modelFileName[..^Model3Suffix.Length]
                : Path.GetFileNameWithoutExtension(modelFileName);

            var slug = CreateSlug(baseName);
            var prefix = isBuiltIn ? "builtin" : "local";
            var candidateId = $"{prefix}.{slug}";
            var suffix = 1;
            while (!seenIds.Add(candidateId))
            {
                suffix++;
                candidateId = $"{prefix}.{slug}-{suffix}";
            }

            var displayName = baseName.Replace('_', ' ').Replace('-', ' ').Trim();
            if (string.IsNullOrEmpty(displayName))
            {
                displayName = slug;
            }

            destination.Add(new CharacterDefinition
            {
                Id = candidateId,
                DisplayName = displayName,
                Description = $"Auto-discovered from {modelFileName}",
                Author = isBuiltIn ? "Built-in" : "Local Folder",
                Version = "1.0.0",
                Tier = CharacterTier.Free,
                IsBuiltIn = isBuiltIn,
                RootDirectory = modelDirectory,
                ModelEntryFile = modelFileName,
                DefaultScale = 1.0
            });
        }
    }

    private static string NormalizeDirectoryPath(string directoryPath) =>
        Path.GetFullPath(directoryPath)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

    private static bool IsInsideAnyDirectory(string candidateNormalizedDir, HashSet<string> parentNormalizedDirs)
    {
        foreach (var parent in parentNormalizedDirs)
        {
            if (candidateNormalizedDir.StartsWith(parent, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string CreateSlug(string input)
    {
        var sb = new StringBuilder(input.Length);
        var lastWasDash = false;

        foreach (var ch in input.ToLowerInvariant())
        {
            if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
            {
                sb.Append(ch);
                lastWasDash = false;
            }
            else if (!lastWasDash && sb.Length > 0)
            {
                sb.Append('-');
                lastWasDash = true;
            }
        }

        var slug = sb.ToString().Trim('-');
        return string.IsNullOrEmpty(slug) ? "model" : slug;
    }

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
}
