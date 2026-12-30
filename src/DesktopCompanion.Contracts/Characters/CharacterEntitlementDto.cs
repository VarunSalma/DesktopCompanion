namespace DesktopCompanion.Contracts.Characters;

/// <summary>
/// Result contract representing whether the current user is entitled to activate a character.
/// </summary>
public sealed record CharacterEntitlementDto
{
    public required string CharacterId { get; init; }

    public required bool IsEntitled { get; init; }

    public required string Status { get; init; }

    public string? Reason { get; init; }
}
