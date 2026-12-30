namespace DesktopCompanion.Contracts.Characters;

/// <summary>
/// Serialized manifest stored alongside each independent character pack
/// (character.manifest.json). Keeps asset metadata decoupled from code.
/// </summary>
public sealed record CharacterManifestDto
{
    public int SchemaVersion { get; init; } = 1;

    public required string Id { get; init; }

    public required string DisplayName { get; init; }

    public string Description { get; init; } = string.Empty;

    public string Author { get; init; } = string.Empty;

    public string Version { get; init; } = "1.0.0";

    /// <summary>
    /// Expected values: "free" or "premium".
    /// </summary>
    public string Tier { get; init; } = "free";

    public string? PackId { get; init; }

    public string? RequiredEntitlementId { get; init; }

    /// <summary>
    /// Relative path from the character root directory to the Live2D model entry file
    /// (for example, "model/sample.model3.json").
    /// </summary>
    public required string ModelEntryFile { get; init; }

    /// <summary>
    /// Optional relative path to a preview thumbnail image inside the character folder.
    /// </summary>
    public string? ThumbnailFile { get; init; }

    public double DefaultScale { get; init; } = 1.0;

    /// <summary>
    /// Optional mapping from logical reminder type names (e.g. "CoffeeTime")
    /// to character-specific Live2D motion keys or clip names (e.g. "DrinkCoffee").
    /// </summary>
    public Dictionary<string, string>? ReminderAnimations { get; init; }
}
