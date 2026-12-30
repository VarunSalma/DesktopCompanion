using DesktopCompanion.Core.Entities;
using DesktopCompanion.Core.Interfaces;
using Microsoft.Extensions.Logging;

namespace DesktopCompanion.Core.Services;

/// <summary>
/// Resolves logical reminder animation keys from character package manifests and safely
/// invokes an optional rendering-engine adapter, falling back cleanly to generic or idle motion.
/// </summary>
public sealed class ReminderAnimationService : IReminderAnimationService
{
    private readonly IReminderAnimationPlayer? _player;
    private readonly ILogger<ReminderAnimationService> _logger;

    public ReminderAnimationService(
        ILogger<ReminderAnimationService> logger,
        IReminderAnimationPlayer? player = null)
    {
        _logger = logger;
        _player = player;
    }

    public string? ResolveAnimationKey(Reminder reminder, CharacterDefinition? activeCharacter)
    {
        // 1. Character-specific manifest override (case-insensitive key match).
        if (activeCharacter?.ReminderAnimations is { Count: > 0 } mapping)
        {
            var typeKey = reminder.Type.ToString();
            foreach (var (key, value) in mapping)
            {
                if (string.Equals(key, typeKey, StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(value))
                {
                    return value.Trim();
                }
            }
        }

        // 2. Explicit custom animation key on the reminder itself.
        if (!string.IsNullOrWhiteSpace(reminder.CustomAnimationKey))
        {
            return reminder.CustomAnimationKey.Trim();
        }

        // 3. Built-in logical identifier for the reminder type.
        return ReminderTypeDefinition.Get(reminder.Type).DefaultAnimationKey;
    }

    public async Task<ReminderAnimationResult> PlayForReminderAsync(
        Reminder reminder,
        CharacterDefinition? activeCharacter,
        CancellationToken cancellationToken = default)
    {
        var requestedKey = ResolveAnimationKey(reminder, activeCharacter);

        if (activeCharacter is null)
        {
            return new ReminderAnimationResult(ReminderAnimationOutcome.NoActiveCharacter, requestedKey, null);
        }

        if (_player is null)
        {
            return new ReminderAnimationResult(ReminderAnimationOutcome.IdleFallback, requestedKey, null);
        }

        try
        {
            return await _player
                .TryPlayAsync(
                    activeCharacter,
                    requestedKey,
                    ReminderTypeDefinition.GenericNotificationAnimationKey,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Reminder animation '{AnimationKey}' failed for character '{CharacterId}'; continuing in idle.",
                requestedKey,
                activeCharacter.Id);
            return new ReminderAnimationResult(ReminderAnimationOutcome.IdleFallback, requestedKey, null);
        }
    }
}
