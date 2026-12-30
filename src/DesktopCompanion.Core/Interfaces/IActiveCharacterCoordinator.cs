using DesktopCompanion.Core.Entities;
using DesktopCompanion.Core.Enums;

namespace DesktopCompanion.Core.Interfaces;

/// <summary>
/// Coordinates the single active character lifecycle, enforcing entitlement checks,
/// asset validation, atomic unload/load switching, and settings persistence.
/// </summary>
public interface IActiveCharacterCoordinator : IAsyncDisposable
{
    CharacterDefinition? ActiveCharacter { get; }

    CompanionState State { get; }

    event EventHandler<ActiveCharacterChangedEventArgs>? ActiveCharacterChanged;

    Task<CharacterActivationResult> ActivateCharacterAsync(
        string characterId,
        CancellationToken cancellationToken = default);

    Task DeactivateCharacterAsync(CancellationToken cancellationToken = default);
}

public sealed class ActiveCharacterChangedEventArgs : EventArgs
{
    public ActiveCharacterChangedEventArgs(CharacterDefinition? character, CompanionState state, string? message = null)
    {
        Character = character;
        State = state;
        Message = message;
    }

    public CharacterDefinition? Character { get; }

    public CompanionState State { get; }

    public string? Message { get; }
}

public sealed record CharacterActivationResult(
    bool Succeeded,
    CompanionState State,
    string? Message = null,
    CharacterDefinition? Character = null);
