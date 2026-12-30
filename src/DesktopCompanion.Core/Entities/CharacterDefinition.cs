using DesktopCompanion.Core.Enums;

namespace DesktopCompanion.Core.Entities;

/// <summary>
/// Domain entity representing an independent character package discovered on disk.
/// </summary>
public sealed record CharacterDefinition
{
    public required string Id { get; init; }

    public required string DisplayName { get; init; }

    public string Description { get; init; } = string.Empty;

    public string Author { get; init; } = string.Empty;

    public string Version { get; init; } = "1.0.0";

    public CharacterTier Tier { get; init; } = CharacterTier.Free;

    public bool IsBuiltIn { get; init; }

    public string? PackId { get; init; }

    public string? RequiredEntitlementId { get; init; }

    /// <summary>
    /// Absolute directory path containing character.manifest.json and Live2D assets.
    /// </summary>
    public required string RootDirectory { get; init; }

    /// <summary>
    /// Relative path from RootDirectory to the Live2D model entry file (.model3.json).
    /// </summary>
    public required string ModelEntryFile { get; init; }

    public string? ThumbnailFile { get; init; }

    public double DefaultScale { get; init; } = 1.0;

    /// <summary>
    /// Optional mapping from logical reminder type names (e.g. "CoffeeTime")
    /// to character-specific animation identifiers (e.g. "DrinkCoffee").
    /// </summary>
    public IReadOnlyDictionary<string, string>? ReminderAnimations { get; init; }

    /// <summary>
    /// Computed absolute path to the Live2D model entry file.
    /// Callers must still validate path containment via ICharacterPackValidator before loading.
    /// </summary>
    public string ResolveModelEntryPath() =>
        Path.GetFullPath(Path.Combine(RootDirectory, ModelEntryFile));
}
