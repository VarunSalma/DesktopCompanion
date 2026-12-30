using DesktopCompanion.Contracts.Rendering;
using DesktopCompanion.Core.Entities;
using DesktopCompanion.Core.Enums;
using DesktopCompanion.Core.Interfaces;
using Microsoft.Extensions.Logging;

namespace DesktopCompanion.Core.Services;

/// <summary>
/// Guarantees that at most one character is active at any time.
/// Uses a SemaphoreSlim gate to serialize unload/validate/entitle/load transitions.
/// </summary>
public sealed class ActiveCharacterCoordinator : IActiveCharacterCoordinator
{
    private readonly ICharacterCatalogService _catalogService;
    private readonly ICharacterPackValidator _validator;
    private readonly ICharacterEntitlementService _entitlementService;
    private readonly ILive2DRenderer _renderer;
    private readonly ISettingsService _settingsService;
    private readonly ILogger<ActiveCharacterCoordinator> _logger;
    private readonly SemaphoreSlim _transitionLock = new(1, 1);

    private bool _disposed;

    public ActiveCharacterCoordinator(
        ICharacterCatalogService catalogService,
        ICharacterPackValidator validator,
        ICharacterEntitlementService entitlementService,
        ILive2DRenderer renderer,
        ISettingsService settingsService,
        ILogger<ActiveCharacterCoordinator> logger)
    {
        _catalogService = catalogService;
        _validator = validator;
        _entitlementService = entitlementService;
        _renderer = renderer;
        _settingsService = settingsService;
        _logger = logger;
    }

    public CharacterDefinition? ActiveCharacter { get; private set; }

    public CompanionState State { get; private set; } = CompanionState.Idle;

    public event EventHandler<ActiveCharacterChangedEventArgs>? ActiveCharacterChanged;

    public async Task<CharacterActivationResult> ActivateCharacterAsync(
        string characterId,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (string.IsNullOrWhiteSpace(characterId))
        {
            return new CharacterActivationResult(false, State, "Character identifier cannot be empty.");
        }

        await _transitionLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            SetState(CompanionState.Switching, ActiveCharacter, $"Switching to '{characterId}'.");

            var character = await _catalogService
                .GetCharacterByIdAsync(characterId, cancellationToken)
                .ConfigureAwait(false);

            if (character is null)
            {
                _logger.LogWarning("Requested character '{CharacterId}' was not found in the catalog.", characterId);
                SetState(CompanionState.Idle, null, $"Character '{characterId}' was not found.");
                return new CharacterActivationResult(false, CompanionState.Idle, $"Character '{characterId}' was not found.");
            }

            var entitlement = await _entitlementService
                .CheckEntitlementAsync(character, cancellationToken)
                .ConfigureAwait(false);

            if (!entitlement.IsEntitled)
            {
                var reason = entitlement.Reason ?? $"Entitlement status: {entitlement.Status}.";
                _logger.LogInformation("Activation blocked for character '{CharacterId}': {Reason}", character.Id, reason);
                SetState(CompanionState.Idle, ActiveCharacter, reason);
                return new CharacterActivationResult(false, State, reason, character);
            }

            var validation = _validator.Validate(character);
            if (!validation.IsValid)
            {
                var errorText = string.Join("; ", validation.Errors);
                _logger.LogWarning("Character '{CharacterId}' failed validation: {Errors}", character.Id, errorText);
                SetState(CompanionState.Error, null, errorText);
                return new CharacterActivationResult(false, CompanionState.Error, errorText, character);
            }

            // Enforce single active character invariant by unloading any previous character first.
            if (ActiveCharacter is not null)
            {
                await _renderer.UnloadCharacterAsync(cancellationToken).ConfigureAwait(false);
                ActiveCharacter = null;
            }

            // Persist the user's selected character even if the Live2D SDK is not yet installed.
            await _settingsService
                .UpdateAsync(settings => settings with { ActiveCharacterId = character.Id }, cancellationToken)
                .ConfigureAwait(false);

            if (_renderer.Status == RendererStatus.SdkNotInstalled)
            {
                ActiveCharacter = character;
                var message = _renderer.StatusMessage;
                _logger.LogWarning(
                    "Character '{CharacterId}' selected, but Live2D rendering cannot start: {Message}",
                    character.Id,
                    message);
                SetState(CompanionState.RendererUnavailable, character, message);
                return new CharacterActivationResult(false, CompanionState.RendererUnavailable, message, character);
            }

            await _renderer.LoadCharacterAsync(character, cancellationToken).ConfigureAwait(false);
            ActiveCharacter = character;

            _logger.LogInformation("Activated character '{CharacterId}' ({DisplayName}).", character.Id, character.DisplayName);
            SetState(CompanionState.Active, character, $"Active character: {character.DisplayName}");
            return new CharacterActivationResult(true, CompanionState.Active, null, character);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Failed to activate character '{CharacterId}'.", characterId);
            SetState(CompanionState.Error, null, ex.Message);
            return new CharacterActivationResult(false, CompanionState.Error, ex.Message);
        }
        finally
        {
            _transitionLock.Release();
        }
    }

    public async Task DeactivateCharacterAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _transitionLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (ActiveCharacter is not null)
            {
                await _renderer.UnloadCharacterAsync(cancellationToken).ConfigureAwait(false);
                _logger.LogInformation("Deactivated character '{CharacterId}'.", ActiveCharacter.Id);
            }

            ActiveCharacter = null;
            SetState(CompanionState.Idle, null, "No active character.");
        }
        finally
        {
            _transitionLock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await _transitionLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (ActiveCharacter is not null)
            {
                await _renderer.UnloadCharacterAsync().ConfigureAwait(false);
                ActiveCharacter = null;
            }
        }
        finally
        {
            _transitionLock.Release();
            _transitionLock.Dispose();
        }
    }

    private void SetState(CompanionState state, CharacterDefinition? character, string? message)
    {
        State = state;
        ActiveCharacterChanged?.Invoke(this, new ActiveCharacterChangedEventArgs(character, state, message));
    }
}
