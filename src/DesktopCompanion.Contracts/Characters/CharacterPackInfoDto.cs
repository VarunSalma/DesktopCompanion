namespace DesktopCompanion.Contracts.Characters;

/// <summary>
/// Metadata describing a discovered character pack container.
/// </summary>
public sealed record CharacterPackInfoDto
{
    public required string PackId { get; init; }

    public required string Name { get; init; }

    public string Version { get; init; } = "1.0.0";

    public bool IsBuiltIn { get; init; }

    public bool IsPremium { get; init; }

    public required string RootDirectory { get; init; }
}
