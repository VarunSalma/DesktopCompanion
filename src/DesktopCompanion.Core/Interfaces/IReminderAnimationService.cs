using DesktopCompanion.Core.Entities;

namespace DesktopCompanion.Core.Interfaces;

public enum ReminderAnimationOutcome
{
    NoActiveCharacter,
    PlayedMapped,
    PlayedGenericFallback,
    IdleFallback
}

public sealed record ReminderAnimationResult(
    ReminderAnimationOutcome Outcome,
    string? RequestedKey,
    string? PlayedKey);

/// <summary>
/// Optional rendering-engine adapter invoked by <see cref="IReminderAnimationService"/>.
/// Keeps Daily Routine reminders decoupled from any specific Live2D rendering backend.
/// </summary>
public interface IReminderAnimationPlayer
{
    Task<ReminderAnimationResult> TryPlayAsync(
        CharacterDefinition character,
        string? animationKey,
        string genericFallbackKey,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Resolves reminder animation identifiers from character manifests and safely falls back
/// to generic notification or idle behaviour when a motion asset is unavailable.
/// </summary>
public interface IReminderAnimationService
{
    string? ResolveAnimationKey(Reminder reminder, CharacterDefinition? activeCharacter);

    Task<ReminderAnimationResult> PlayForReminderAsync(
        Reminder reminder,
        CharacterDefinition? activeCharacter,
        CancellationToken cancellationToken = default);
}
