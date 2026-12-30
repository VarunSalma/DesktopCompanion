using DesktopCompanion.Contracts.Rendering;
using DesktopCompanion.Core.Entities;
using DesktopCompanion.Core.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DesktopCompanion.Live2D;

/// <summary>
/// Fail-explicit ILive2DRenderer implementation used during foundation development
/// before the official Live2D Cubism SDK for Native is licensed, installed, and bound.
/// Performs NO rendering and does NOT simulate or fake Live2D behavior.
/// </summary>
public sealed class UnavailableLive2DRenderer : ILive2DRenderer
{
    private readonly Live2DRendererOptions _options;
    private readonly ILogger<UnavailableLive2DRenderer> _logger;

    public UnavailableLive2DRenderer(
        IOptions<Live2DRendererOptions> options,
        ILogger<UnavailableLive2DRenderer> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    public RendererStatus Status => RendererStatus.SdkNotInstalled;

    public string StatusMessage => Live2DSdkAvailability.SdkNotInstalledMessage;

    public string? ActiveCharacterId => null;

    public Task InitializeAsync(RenderSurfaceConfig surfaceConfig, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        _logger.LogWarning(
            "Live2D renderer initialization skipped for HWND 0x{Handle:X} ({Width}x{Height}, target {Fps} FPS): {Message}",
            surfaceConfig.NativeWindowHandle,
            surfaceConfig.Width,
            surfaceConfig.Height,
            _options.TargetFrameRate,
            StatusMessage);

        return Task.FromException(new NotSupportedException(StatusMessage));
    }

    public Task LoadCharacterAsync(CharacterDefinition character, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        _logger.LogWarning(
            "Cannot load Live2D model for character '{CharacterId}' from '{ModelPath}': {Message}",
            character.Id,
            character.ModelEntryFile,
            StatusMessage);

        return Task.FromException(new NotSupportedException(StatusMessage));
    }

    public Task UnloadCharacterAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Nothing is loaded while the Live2D Cubism SDK adapter is not integrated.
        return Task.CompletedTask;
    }

    public void ResizeSurface(int width, int height, double dpiScale)
    {
        _logger.LogDebug(
            "Ignoring surface resize ({Width}x{Height} @ {DpiScale:F2}x) because the Live2D Cubism SDK is not installed.",
            width,
            height,
            dpiScale);
    }

    public Task HandleInteractionAsync(
        CompanionInteractionType interactionType,
        double normalizedX,
        double normalizedY,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromException(new NotSupportedException(StatusMessage));
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
