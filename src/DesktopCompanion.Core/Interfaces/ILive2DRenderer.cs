using DesktopCompanion.Contracts.Rendering;
using DesktopCompanion.Core.Entities;

namespace DesktopCompanion.Core.Interfaces;

/// <summary>
/// Isolation boundary between Desktop Companion and the Live2D Cubism SDK.
/// All native SDK handles, model loading, shaders, physics, and frame loops stay behind this contract.
/// </summary>
public interface ILive2DRenderer : IAsyncDisposable
{
    RendererStatus Status { get; }

    string StatusMessage { get; }

    string? ActiveCharacterId { get; }

    /// <summary>
    /// Initializes the underlying rendering backend against a host native surface.
    /// </summary>
    Task InitializeAsync(RenderSurfaceConfig surfaceConfig, CancellationToken cancellationToken = default);

    /// <summary>
    /// Loads and activates a single validated character. Implementations must unload any prior character.
    /// </summary>
    Task LoadCharacterAsync(CharacterDefinition character, CancellationToken cancellationToken = default);

    /// <summary>
    /// Releases all GPU and SDK resources for the currently active character.
    /// </summary>
    Task UnloadCharacterAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates the swapchain / viewport dimensions and DPI scaling after window resize or monitor change.
    /// </summary>
    void ResizeSurface(int width, int height, double dpiScale);

    /// <summary>
    /// Forwards a high-level desktop interaction (hover, tap, drag) to the active Live2D character.
    /// </summary>
    Task HandleInteractionAsync(
        CompanionInteractionType interactionType,
        double normalizedX,
        double normalizedY,
        CancellationToken cancellationToken = default);
}
