using DesktopCompanion.Core.Entities;
using DesktopCompanion.Core.Interfaces;
using DesktopCompanion.Live2D.Direct3D11;
using Microsoft.Extensions.Logging;

namespace DesktopCompanion.App.Services;

/// <summary>
/// Rendering adapter that maps logical Daily Routine animation keys onto motions exposed
/// by the existing <see cref="D3D11CubismRenderer"/> without modifying the Live2D layer.
/// </summary>
public sealed class Live2DReminderAnimationPlayer : IReminderAnimationPlayer
{
    private readonly ILive2DRenderer _renderer;
    private readonly ILogger<Live2DReminderAnimationPlayer> _logger;

    public Live2DReminderAnimationPlayer(
        ILive2DRenderer renderer,
        ILogger<Live2DReminderAnimationPlayer> logger)
    {
        _renderer = renderer;
        _logger = logger;
    }

    public Task<ReminderAnimationResult> TryPlayAsync(
        CharacterDefinition character,
        string? animationKey,
        string genericFallbackKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (_renderer is not D3D11CubismRenderer d3d)
        {
            return Task.FromResult(new ReminderAnimationResult(
                ReminderAnimationOutcome.IdleFallback,
                animationKey,
                null));
        }

        try
        {
            var motions = d3d.GetMotionItems();
            if (motions.Count == 0)
            {
                return Task.FromResult(new ReminderAnimationResult(
                    ReminderAnimationOutcome.IdleFallback,
                    animationKey,
                    null));
            }

            if (!string.IsNullOrWhiteSpace(animationKey))
            {
                var directMatch = FindMotionMatch(motions, animationKey);
                if (directMatch is not null)
                {
                    d3d.PlayMotion(directMatch.Value.Group, directMatch.Value.Name);
                    _logger.LogInformation(
                        "Played reminder motion '{Group}/{Name}' for character '{CharacterId}'.",
                        directMatch.Value.Group,
                        directMatch.Value.Name,
                        character.Id);
                    return Task.FromResult(new ReminderAnimationResult(
                        ReminderAnimationOutcome.PlayedMapped,
                        animationKey,
                        FormatKey(directMatch.Value)));
                }
            }

            if (!string.IsNullOrWhiteSpace(genericFallbackKey))
            {
                var fallbackMatch = FindMotionMatch(motions, genericFallbackKey);
                if (fallbackMatch is not null)
                {
                    d3d.PlayMotion(fallbackMatch.Value.Group, fallbackMatch.Value.Name);
                    _logger.LogInformation(
                        "Played fallback reminder motion '{Group}/{Name}' for character '{CharacterId}' (requested '{RequestedKey}').",
                        fallbackMatch.Value.Group,
                        fallbackMatch.Value.Name,
                        character.Id,
                        animationKey);
                    return Task.FromResult(new ReminderAnimationResult(
                        ReminderAnimationOutcome.PlayedGenericFallback,
                        animationKey,
                        FormatKey(fallbackMatch.Value)));
                }
            }

            return Task.FromResult(new ReminderAnimationResult(
                ReminderAnimationOutcome.IdleFallback,
                animationKey,
                null));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Unable to play reminder animation '{AnimationKey}' for '{CharacterId}'; staying idle.",
                animationKey,
                character.Id);
            return Task.FromResult(new ReminderAnimationResult(
                ReminderAnimationOutcome.IdleFallback,
                animationKey,
                null));
        }
    }

    private static (string Group, string Name)? FindMotionMatch(
        IReadOnlyList<(string Group, string Name)> motions,
        string requestedKey)
    {
        var key = requestedKey.Trim();

        // 1. Exact group/name match (e.g., "Tap/Wave")
        foreach (var item in motions)
        {
            if (string.Equals($"{item.Group}/{item.Name}", key, StringComparison.OrdinalIgnoreCase))
            {
                return item;
            }
        }

        // 2. Exact clip name match (e.g., "DrinkCoffee")
        foreach (var item in motions)
        {
            if (string.Equals(item.Name, key, StringComparison.OrdinalIgnoreCase))
            {
                return item;
            }
        }

        // 3. Exact group name match (e.g., "Wave" group)
        foreach (var item in motions)
        {
            if (string.Equals(item.Group, key, StringComparison.OrdinalIgnoreCase))
            {
                return item;
            }
        }

        return null;
    }

    private static string FormatKey((string Group, string Name) motion) =>
        string.IsNullOrWhiteSpace(motion.Group) ? motion.Name : $"{motion.Group}/{motion.Name}";
}
