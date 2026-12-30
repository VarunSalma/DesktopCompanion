using System.Runtime.InteropServices;
using DesktopCompanion.Contracts.Rendering;
using DesktopCompanion.Core.Entities;
using DesktopCompanion.Core.Interfaces;
using DesktopCompanion.Live2D.Interop;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DesktopCompanion.Live2D.Runtime;

/// <summary>
/// Live2D Cubism SDK for Native (5-r.6) renderer adapter using real P/Invoke bindings to Live2DCubismCore.dll.
/// Handles native library resolution, Core version querying, native log routing, aligned .moc3/.model3.json loading,
/// and model updates. Direct3D 11 GPU draw submission (textures/shaders/clipping masks) layers cleanly on top of
/// CubismCoreModel without simulating or faking output.
/// </summary>
public sealed class CubismCoreLive2DRenderer : ILive2DRenderer
{
    private static readonly object LogLock = new();
    private static CsmLogFunction? _rootedLogCallback;
    private static ILogger? _nativeLogTarget;

    private readonly Live2DRendererOptions _options;
    private readonly Live2DSdkProbe _sdkProbe;
    private readonly ILogger<CubismCoreLive2DRenderer> _logger;
    private readonly SemaphoreSlim _stateLock = new(1, 1);

    private CubismCoreModel? _activeModel;
    private string? _coreVersionText;
    private CsmMocVersion _latestMocVersion;
    private bool _disposed;

    public CubismCoreLive2DRenderer(
        IOptions<Live2DRendererOptions> options,
        Live2DSdkProbe sdkProbe,
        ILogger<CubismCoreLive2DRenderer> logger)
    {
        _options = options.Value;
        _sdkProbe = sdkProbe;
        _logger = logger;

        TryInitializeCore();
    }

    public RendererStatus Status { get; private set; } = RendererStatus.Uninitialized;

    public string StatusMessage { get; private set; } = Live2DSdkAvailability.SdkNotInstalledMessage;

    public string? ActiveCharacterId { get; private set; }

    public CubismCoreModel? ActiveModel => _activeModel;

    public string? CoreVersionText => _coreVersionText;

    public CsmMocVersion LatestMocVersion => _latestMocVersion;

    public Task InitializeAsync(RenderSurfaceConfig surfaceConfig, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        if (!TryInitializeCore())
        {
            return Task.FromException(new FileNotFoundException(StatusMessage));
        }

        _logger.LogInformation(
            "Cubism Core {Version} initialized for surface 0x{Handle:X} ({Width}x{Height} @ {Dpi:F2}x). D3D11 draw pipeline pending.",
            _coreVersionText,
            surfaceConfig.NativeWindowHandle,
            surfaceConfig.Width,
            surfaceConfig.Height,
            surfaceConfig.DpiScale);

        return Task.CompletedTask;
    }

    public async Task LoadCharacterAsync(CharacterDefinition character, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _stateLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Status == RendererStatus.SdkNotInstalled && !TryInitializeCore())
            {
                throw new FileNotFoundException(StatusMessage);
            }

            UnloadModelCore();

            var model3Path = character.ResolveModelEntryPath();
            var manifest = Model3Manifest.LoadFromFile(model3Path);
            var mocBytes = await File.ReadAllBytesAsync(manifest.MocFilePath, cancellationToken).ConfigureAwait(false);

            var loadedModel = CubismCoreModel.LoadFromBytes(mocBytes);
            _activeModel = loadedModel;
            ActiveCharacterId = character.Id;
            Status = RendererStatus.CharacterLoaded;
            StatusMessage =
                $"Loaded '{character.DisplayName}' via Cubism Core {_coreVersionText} " +
                $"({loadedModel.MocVersion}, {loadedModel.DrawableCount} drawables, {manifest.TextureFilePaths.Count} texture(s), " +
                $"canvas {loadedModel.CanvasInfo.WidthInPixels:0}x{loadedModel.CanvasInfo.HeightInPixels:0}). " +
                "Direct3D 11 GPU draw submission is not wired yet.";

            _logger.LogInformation("{Message}", StatusMessage);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            UnloadModelCore();
            Status = RendererStatus.Faulted;
            StatusMessage = $"Failed to load Live2D model for '{character.Id}': {ex.Message}";
            _logger.LogError(ex, "Failed to load Live2D model for '{CharacterId}'.", character.Id);
            throw;
        }
        finally
        {
            _stateLock.Release();
        }
    }

    public async Task UnloadCharacterAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return;
        }

        await _stateLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            UnloadModelCore();
            if (Status == RendererStatus.CharacterLoaded)
            {
                Status = RendererStatus.Ready;
                StatusMessage = BuildReadyMessage();
            }
        }
        finally
        {
            _stateLock.Release();
        }
    }

    public void ResizeSurface(int width, int height, double dpiScale)
    {
        _logger.LogDebug(
            "Surface resized to {Width}x{Height} @ {DpiScale:F2}x (awaiting D3D11 swapchain integration).",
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

        if (_activeModel is null)
        {
            return Task.CompletedTask;
        }

        // Core model updates remain real even before the D3D11 render loop is bound.
        _activeModel.Update();
        _logger.LogDebug(
            "Interaction {Interaction} at ({X:F2}, {Y:F2}) applied to model '{CharacterId}'.",
            interactionType,
            normalizedX,
            normalizedY,
            ActiveCharacterId);

        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await _stateLock.WaitAsync().ConfigureAwait(false);
        try
        {
            UnloadModelCore();
        }
        finally
        {
            _stateLock.Release();
            _stateLock.Dispose();
        }
    }

    private bool TryInitializeCore()
    {
        var probe = _sdkProbe.Inspect();
        if (!probe.NativeBinaryPresent)
        {
            Status = RendererStatus.SdkNotInstalled;
            StatusMessage = Live2DSdkAvailability.SdkNotInstalledMessage;
            return false;
        }

        try
        {
            var nativeDir = Path.GetDirectoryName(probe.ExpectedBinaryPath)
                ?? _options.NativeLibraryDirectory
                ?? Path.Combine(AppContext.BaseDirectory, "live2d");

            CubismLibraryResolver.Configure(nativeDir);

            RegisterNativeLogHandler(_logger);

            var version = CubismCoreNative.csmGetVersion();
            _coreVersionText = CubismCoreNative.FormatVersion(version);
            _latestMocVersion = CubismCoreNative.csmGetLatestMocVersion();

            Status = RendererStatus.Ready;
            StatusMessage = BuildReadyMessage();
            _logger.LogInformation("{Message}", StatusMessage);
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            Status = RendererStatus.Faulted;
            StatusMessage = $"Failed to initialize Live2DCubismCore.dll: {ex.Message}";
            _logger.LogError(ex, "Failed to initialize Live2DCubismCore.dll.");
            return false;
        }
    }

    private string BuildReadyMessage() =>
        $"Cubism Core {_coreVersionText} loaded via P/Invoke (latest supported moc: {_latestMocVersion}). " +
        "Ready to validate/load .model3.json + .moc3 models; Direct3D 11 GPU draw submission is the next step.";

    private void UnloadModelCore()
    {
        if (_activeModel is not null)
        {
            _activeModel.Dispose();
            _activeModel = null;
        }

        ActiveCharacterId = null;
    }

    private static void RegisterNativeLogHandler(ILogger logger)
    {
        lock (LogLock)
        {
            _nativeLogTarget = logger;
            if (_rootedLogCallback is not null)
            {
                return;
            }

            _rootedLogCallback = OnNativeLogMessage;
            CubismCoreNative.csmSetLogFunction(_rootedLogCallback);
        }
    }

    private static void OnNativeLogMessage(nint messagePtr)
    {
        var message = Marshal.PtrToStringAnsi(messagePtr);
        if (!string.IsNullOrEmpty(message))
        {
            _nativeLogTarget?.LogInformation("[CubismCore] {Message}", message);
        }
    }
}
