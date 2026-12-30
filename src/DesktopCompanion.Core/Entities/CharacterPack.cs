using DesktopCompanion.Core.Enums;

namespace DesktopCompanion.Core.Entities;

/// <summary>
/// Groups one or more characters distributed together (free built-in bundle or future paid pack).
/// </summary>
public sealed record CharacterPack
{
    public required string PackId { get; init; }

    public required string Name { get; init; }

    public string Version { get; init; } = "1.0.0";

    public CharacterTier Tier { get; init; } = CharacterTier.Free;

    public bool IsBuiltIn { get; init; }

    public required string RootDirectory { get; init; }

    public IReadOnlyList<CharacterDefinition> Characters { get; init; } = [];
}
