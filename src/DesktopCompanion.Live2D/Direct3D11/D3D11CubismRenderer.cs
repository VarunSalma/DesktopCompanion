using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using DesktopCompanion.Contracts.Rendering;
using DesktopCompanion.Core.Entities;
using DesktopCompanion.Core.Interfaces;
using DesktopCompanion.Live2D.Interop;
using DesktopCompanion.Live2D.Runtime;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace DesktopCompanion.Live2D.Direct3D11;

/// <summary>
/// Real Direct3D 11 Live2D Cubism renderer layered directly over our working Cubism Core 6.0.1 P/Invoke runtime.
/// Implements:
/// - D3D11 hardware device (+ WARP fallback) and optional DXGI swap chain
/// - Offscreen premultiplied BGRA8 render target + staging readback for transparent WPF layered overlay
/// - Texture atlas loading & GPU resource management
/// - HLSL vertex, pixel, and clipping-mask shaders
/// - Render-order sorting per frame
/// - Normal, Additive, and Multiplicative premultiplied-alpha blending
/// - Cubism clipping masks (including inverted masks)
/// - Continuous frame loop with cursor/interaction parameter smoothing
/// - Deterministic GPU and native resource disposal
/// </summary>
public sealed class D3D11CubismRenderer : ILive2DRenderer
{
    private static readonly object LogLock = new();
    private static readonly Color4 TransparentClear = new(0f, 0f, 0f, 0f);
    private static CsmLogFunction? _rootedLogCallback;
    private static ILogger? _nativeLogTarget;

    private readonly Live2DRendererOptions _options;
    private readonly Live2DSdkProbe _sdkProbe;
    private readonly ITextureImageDecoder _imageDecoder;
    private readonly ILive2DFrameSink _frameSink;
    private readonly ILogger<D3D11CubismRenderer> _logger;
    private readonly SemaphoreSlim _stateLock = new(1, 1);

    private D3D11DeviceContextHost? _d3dHost;
    private D3D11PipelineStates? _pipeline;
    private D3D11TextureCache? _textureCache;
    private ID3D11Buffer? _vertexBuffer;
    private ID3D11Buffer? _indexBuffer;
    private int _vertexBufferCapacity;
    private int _indexBufferCapacity;
    private CubismVertex[] _scratchVertices = [];
    private int[] _sortedDrawableIndices = [];
    private int[] _sortedRenderOrders = [];

    private CubismCoreModel? _activeModel;
    private MotionPlayer? _motionPlayer;
    private ExpressionPlayer? _expressionPlayer;
    private Physics3Rig? _physicsRig;
    private EyeBlinkController? _eyeBlinkController;
    private IReadOnlyList<Model3HitAreaReference> _hitAreas = [];
    private string? _coreVersionText;
    private CsmMocVersion _latestMocVersion;
    private int _surfaceWidth = 320;
    private int _surfaceHeight = 420;

    private float _targetLookX;
    private float _targetLookY;
    private float _currentLookX;
    private float _currentLookY;
    private float _dragTiltX;
    private float _dragTiltY;
    private float _dizzyRemaining;
    private float _dizzyPhase;

    // Distinct hit-area reaction state (works even when a model has zero motions/expressions).
    private string? _activeReactionZone;
    private float _reactionRemaining;
    private float _reactionDuration = 0.8f;
    private float _reactionPhase;

    // Cached orthographic viewport and vertex bounds for accurate hit-testing.
    private readonly object _boundsLock = new();
    private float _lastOrthoLeft = -1f;
    private float _lastOrthoRight = 1f;
    private float _lastOrthoBottom = -1f;
    private float _lastOrthoTop = 1f;
    private float _lastModelMinX = -1f;
    private float _lastModelMaxX = 1f;
    private float _lastModelMinY = -1f;
    private float _lastModelMaxY = 1f;

    private CancellationTokenSource? _loopCts;
    private Task? _loopTask;
    private bool _logFirstFrame;
    private bool _disposed;

    public D3D11CubismRenderer(
        IOptions<Live2DRendererOptions> options,
        Live2DSdkProbe sdkProbe,
        ITextureImageDecoder imageDecoder,
        ILive2DFrameSink frameSink,
        ILogger<D3D11CubismRenderer> logger)
    {
        _options = options.Value;
        _sdkProbe = sdkProbe;
        _imageDecoder = imageDecoder;
        _frameSink = frameSink;
        _logger = logger;

        TryInitializeCoreOnly();
    }

    public RendererStatus Status { get; private set; } = RendererStatus.Uninitialized;

    public string StatusMessage { get; private set; } = Live2DSdkAvailability.SdkNotInstalledMessage;

    public string? ActiveCharacterId { get; private set; }

    public Task InitializeAsync(RenderSurfaceConfig surfaceConfig, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        if (!TryInitializeCoreOnly())
        {
            return Task.FromException(new FileNotFoundException(StatusMessage));
        }

        _surfaceWidth = Math.Max(1, surfaceConfig.Width);
        _surfaceHeight = Math.Max(1, surfaceConfig.Height);

        var swapChainHwnd = surfaceConfig.TransparentBackground ? 0 : surfaceConfig.NativeWindowHandle;
        EnsureD3DInitialized(swapChainHwnd);
        if (_stateLock.Wait(0))
        {
            try
            {
                _d3dHost?.Resize(_surfaceWidth, _surfaceHeight);
            }
            finally
            {
                _stateLock.Release();
            }
        }
        Status = _activeModel is not null ? RendererStatus.CharacterLoaded : RendererStatus.Ready;
        StatusMessage = BuildReadyMessage();
        _logger.LogInformation("{Message}", StatusMessage);
        return Task.CompletedTask;
    }

    public async Task LoadCharacterAsync(CharacterDefinition character, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await StopRenderLoopAsync().ConfigureAwait(false);

        await _stateLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Status == RendererStatus.SdkNotInstalled && !TryInitializeCoreOnly())
            {
                throw new FileNotFoundException(StatusMessage);
            }

            EnsureD3DInitialized(swapChainHwnd: 0);
            UnloadModelCore();

            var model3Path = character.ResolveModelEntryPath();
            var manifest = Model3Manifest.LoadFromFile(model3Path);
            var mocBytes = await File.ReadAllBytesAsync(manifest.MocFilePath, cancellationToken).ConfigureAwait(false);

            var model = CubismCoreModel.LoadFromBytes(mocBytes);
            _textureCache!.LoadTextures(manifest.TextureFilePaths);

            var clipsByGroup = new Dictionary<string, List<Motion3Clip>>(StringComparer.OrdinalIgnoreCase);
            var idleCount = 0;
            var actionCount = 0;
            foreach (var group in manifest.Motions)
            {
                var isIdle = string.Equals(group.Key, "Idle", StringComparison.OrdinalIgnoreCase);
                var groupList = new List<Motion3Clip>();
                foreach (var motionRef in group.Value)
                {
                    try
                    {
                        var clip = Motion3Clip.LoadFromFile(
                            motionRef.FilePath,
                            motionRef.FadeInTime,
                            motionRef.FadeOutTime,
                            overrideLoop: isIdle ? true : null);

                        groupList.Add(clip);
                        if (isIdle)
                        {
                            idleCount++;
                        }
                        else
                        {
                            actionCount++;
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Skipping unreadable motion file '{Path}'.", motionRef.FilePath);
                    }
                }

                if (groupList.Count > 0)
                {
                    clipsByGroup[group.Key] = groupList;
                }
            }

            var expressionClips = new List<Expression3Clip>();
            foreach (var expRef in manifest.Expressions)
            {
                try
                {
                    expressionClips.Add(Expression3Clip.LoadFromFile(expRef.Name, expRef.FilePath));
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Skipping unreadable expression file '{Path}'.", expRef.FilePath);
                }
            }

            Physics3Rig? physicsRig = null;
            if (!string.IsNullOrWhiteSpace(manifest.PhysicsFilePath) && File.Exists(manifest.PhysicsFilePath))
            {
                try
                {
                    physicsRig = Physics3Rig.LoadFromFile(manifest.PhysicsFilePath);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Skipping unreadable physics file '{Path}'.", manifest.PhysicsFilePath);
                }
            }

            _activeModel = model;
            _motionPlayer = new MotionPlayer(clipsByGroup);
            _expressionPlayer = new ExpressionPlayer(expressionClips);
            _physicsRig = physicsRig;
            _eyeBlinkController = new EyeBlinkController(manifest.GetGroupParameterIds("EyeBlink"));
            _hitAreas = manifest.HitAreas;

            _sortedDrawableIndices = new int[model.DrawableCount];
            _sortedRenderOrders = new int[model.DrawableCount];
            for (var i = 0; i < model.DrawableCount; i++)
            {
                _sortedDrawableIndices[i] = i;
            }

            ActiveCharacterId = character.Id;
            Status = RendererStatus.CharacterLoaded;
            StatusMessage =
                $"Rendering '{character.DisplayName}' via Cubism Core {_coreVersionText} + Direct3D 11 " +
                $"({model.MocVersion}, {model.DrawableCount} drawables, {_textureCache.Count} texture(s), " +
                $"{idleCount} idle/{actionCount} action motion(s), {expressionClips.Count} expression(s), " +
                $"{_hitAreas.Count} hit area(s)" +
                $"{(physicsRig is not null ? $", {physicsRig.SettingCount} physics rig(s)" : string.Empty)}, " +
                $"D3D {_d3dHost!.FeatureLevel}{(_d3dHost.IsSoftwareFallback ? " WARP" : string.Empty)}).";

            _logger.LogInformation("{Message}", StatusMessage);
            _logFirstFrame = true;
            RenderSingleFrame(deltaSeconds: 0f);
            StartRenderLoop();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            UnloadModelCore();
            Status = RendererStatus.Faulted;
            StatusMessage = $"Failed to load/render '{character.Id}': {ex.Message}";
            _logger.LogError(ex, "Failed to load/render Live2D character '{CharacterId}'.", character.Id);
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

        await StopRenderLoopAsync().ConfigureAwait(false);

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
        if (_disposed)
        {
            return;
        }

        var safeW = Math.Max(1, width);
        var safeH = Math.Max(1, height);

        if (!_stateLock.Wait(0))
        {
            _surfaceWidth = safeW;
            _surfaceHeight = safeH;
            return;
        }

        try
        {
            _surfaceWidth = safeW;
            _surfaceHeight = safeH;
            _d3dHost?.Resize(_surfaceWidth, _surfaceHeight);
        }
        finally
        {
            _stateLock.Release();
        }
    }

    public Task HandleInteractionAsync(
        CompanionInteractionType interactionType,
        double normalizedX,
        double normalizedY,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Map [0..1] overlay coordinates to [-1..1] look target (Y inverted for screen->Cubism).
        var nx = Math.Clamp((normalizedX * 2.0) - 1.0, -1.0, 1.0);
        var ny = Math.Clamp(1.0 - (normalizedY * 2.0), -1.0, 1.0);

        _targetLookX = (float)nx;
        _targetLookY = (float)ny;

        if (interactionType == CompanionInteractionType.PointerTap)
        {
            var hitZone = ResolveHitAreaZone(normalizedX, normalizedY, out var usedFallback);
            TriggerZoneReaction(hitZone, usedFallback);
        }
        else if (interactionType == CompanionInteractionType.PointerDoubleTap)
        {
            _expressionPlayer?.CycleNext();
            _logger.LogInformation("Switched expression to '{Expression}'.", _expressionPlayer?.ActiveExpressionName ?? "(default)");
        }

        return Task.CompletedTask;
    }

    public IReadOnlyList<string> GetExpressionNames() =>
        _expressionPlayer?.GetExpressionNames() ?? [];

    public string? GetActiveExpressionName() =>
        _expressionPlayer?.ActiveExpressionName;

    public void SetExpression(string? name)
    {
        _expressionPlayer?.SetExpression(name);
        _logger.LogInformation("Quick-picked expression '{Expression}'.", name ?? "(default)");
    }

    public IReadOnlyList<(string Group, string Name)> GetMotionItems() =>
        _motionPlayer?.GetMotionItems() ?? [];

    public void PlayMotion(string group, string name)
    {
        if (_motionPlayer?.PlayMotion(group, name) == true)
        {
            _logger.LogInformation("Quick-picked motion '{Group}/{Name}'.", group, name);
        }
    }

    private string ResolveHitAreaZone(double normalizedX, double normalizedY, out bool usedFallback)
    {
        usedFallback = false;
        float orthoLeft, orthoRight, orthoBottom, orthoTop;
        float minX, maxX, minY, maxY;
        lock (_boundsLock)
        {
            orthoLeft = _lastOrthoLeft;
            orthoRight = _lastOrthoRight;
            orthoBottom = _lastOrthoBottom;
            orthoTop = _lastOrthoTop;
            minX = _lastModelMinX;
            maxX = _lastModelMaxX;
            minY = _lastModelMinY;
            maxY = _lastModelMaxY;
        }

        var modelX = (float)(orthoLeft + (normalizedX * (orthoRight - orthoLeft)));
        var modelY = (float)(orthoTop - (normalizedY * (orthoTop - orthoBottom)));

        // Perform exact drawable AABB hit-testing when the model is not currently mutating.
        if (_hitAreas.Count > 0 && _stateLock.Wait(0))
        {
            try
            {
                if (_activeModel is not null)
                {
                    foreach (var hitArea in _hitAreas)
                    {
                        if (_activeModel.HitTestDrawableId(hitArea.Id, modelX, modelY))
                        {
                            return hitArea.Name;
                        }
                    }
                }
            }
            finally
            {
                _stateLock.Release();
            }
        }

        // Proportional fallback relative to actual model bounds so models without HitAreas still react cleanly.
        usedFallback = true;
        var height = maxY - minY;
        if (height > 0.01f && modelX >= minX - 0.1f && modelX <= maxX + 0.1f)
        {
            var relFromTop = (maxY - modelY) / height;
            if (relFromTop < 0.30f)
            {
                return "Head";
            }

            if (relFromTop < 0.48f)
            {
                return "Face";
            }
        }

        return "Body";
    }

    private void TriggerZoneReaction(string hitZone, bool usedFallback)
    {
        var lower = hitZone.ToLowerInvariant();
        _activeReactionZone = lower;
        _reactionPhase = 0f;

        if (lower.Contains("head") || lower.Contains("hair") || lower.Contains("hat"))
        {
            _reactionDuration = 1.05f;
            _reactionRemaining = _reactionDuration;
            _motionPlayer?.TriggerGroupAction("Head");
            _expressionPlayer?.TrySetExpressionByKeyword("smile", "happy", "joy", "love", "fun");
            _physicsRig?.ApplyExternalImpulse(new Vector2(0.85f, -0.55f));
        }
        else if (lower.Contains("face") || lower.Contains("cheek") || lower.Contains("eye") || lower.Contains("mouth"))
        {
            _reactionDuration = 0.85f;
            _reactionRemaining = _reactionDuration;
            _motionPlayer?.TriggerGroupAction("Face");
            _expressionPlayer?.TrySetExpressionByKeyword("blush", "shy", "surprise", "shock", "wink");
            _physicsRig?.ApplyExternalImpulse(new Vector2(-0.6f, 0.35f));
        }
        else
        {
            _reactionDuration = 0.75f;
            _reactionRemaining = _reactionDuration;
            _motionPlayer?.TriggerGroupAction("Body");
            _physicsRig?.ApplyExternalImpulse(new Vector2(0.45f, 1.1f));
        }

        _logger.LogInformation(
            "Hit area '{Zone}' ({Source}) tapped -> motion '{Motion}'.",
            hitZone,
            usedFallback ? "bounds" : "model3",
            _motionPlayer?.CurrentMotionName ?? "(none)");
    }

    /// <summary>
    /// Feeds window drag velocity (normalized roughly to [-1..1]) into head/body tilt and physics.
    /// When <paramref name="shaken"/> is true, triggers a brief dizzy head-wobble and reaction motion.
    /// </summary>
    public void ApplyDragImpulse(float normalizedVelocityX, float normalizedVelocityY, bool shaken)
    {
        var vx = Math.Clamp(normalizedVelocityX, -1.5f, 1.5f);
        var vy = Math.Clamp(normalizedVelocityY, -1.5f, 1.5f);

        // Tilt opposite the drag direction so the character feels physically picked up and carried.
        _dragTiltX = Math.Clamp(_dragTiltX + (-vx * 0.45f), -1f, 1f);
        _dragTiltY = Math.Clamp(_dragTiltY + (vy * 0.35f), -1f, 1f);

        _physicsRig?.ApplyExternalImpulse(new Vector2(-vx * 2.2f, vy * 1.4f));

        if (shaken && _dizzyRemaining <= 0.1f)
        {
            _dizzyRemaining = 1.6f;
            _dizzyPhase = 0f;
            _motionPlayer?.TriggerRandomAction();
            _expressionPlayer?.CycleNext();
            _logger.LogInformation("Shake reaction triggered (dizzy wobble + action motion/expression).");
        }
    }

    private void StartRenderLoop()
    {
        var cts = new CancellationTokenSource();
        _loopCts = cts;
        var targetFps = Math.Clamp(_options.TargetFrameRate, 15, 144);
        var framePeriod = TimeSpan.FromSeconds(1.0 / targetFps);

        _loopTask = Task.Run(async () =>
        {
            var stopwatch = Stopwatch.StartNew();
            var lastElapsed = stopwatch.Elapsed;
            using var timer = new PeriodicTimer(framePeriod);

            try
            {
                while (await timer.WaitForNextTickAsync(cts.Token).ConfigureAwait(false))
                {
                    var now = stopwatch.Elapsed;
                    var delta = (float)Math.Clamp((now - lastElapsed).TotalSeconds, 0.001, 0.1);
                    lastElapsed = now;

                    await _stateLock.WaitAsync(cts.Token).ConfigureAwait(false);
                    try
                    {
                        if (_activeModel is null || _d3dHost is null || _pipeline is null)
                        {
                            continue;
                        }

                        if (_d3dHost.Width != _surfaceWidth || _d3dHost.Height != _surfaceHeight)
                        {
                            _d3dHost.Resize(_surfaceWidth, _surfaceHeight);
                        }

                        RenderSingleFrame(delta);
                    }
                    finally
                    {
                        _stateLock.Release();
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Expected on unload or application shutdown.
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Direct3D 11 render loop faulted.");
                Status = RendererStatus.Faulted;
                StatusMessage = $"Direct3D 11 render loop stopped: {ex.Message}";
            }
        }, cts.Token);
    }

    private async Task StopRenderLoopAsync()
    {
        var cts = _loopCts;
        var task = _loopTask;
        _loopCts = null;
        _loopTask = null;

        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
            if (task is not null)
            {
                await task.ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Ignore expected cancellation.
        }
        finally
        {
            cts.Dispose();
        }
    }

    private void RenderSingleFrame(float deltaSeconds)
    {
        var model = _activeModel;
        var host = _d3dHost;
        var pipeline = _pipeline;
        var textureCache = _textureCache;

        if (model is null || host is null || pipeline is null || textureCache is null || host.RenderTargetView is null)
        {
            return;
        }

        if (deltaSeconds > 0f)
        {
            // Evaluation order matches official Cubism Framework:
            // defaults -> motion -> look-at -> eye blink -> expression -> physics -> update.
            model.ResetParametersToDefaults();

            _motionPlayer?.UpdateAndApply(model, deltaSeconds);

            var smoothing = Math.Clamp(deltaSeconds * 10f, 0f, 1f);
            _currentLookX += (_targetLookX - _currentLookX) * smoothing;
            _currentLookY += (_targetLookY - _currentLookY) * smoothing;

            // Smoothly decay pick-up drag tilt back to neutral once released.
            var tiltDecay = Math.Clamp(deltaSeconds * 6f, 0f, 1f);
            _dragTiltX -= _dragTiltX * tiltDecay;
            _dragTiltY -= _dragTiltY * tiltDecay;

            var dizzyAngleZ = 0f;
            var dizzyAngleX = 0f;
            var dizzyEyeMult = 1f;
            if (_dizzyRemaining > 0f)
            {
                _dizzyRemaining = Math.Max(0f, _dizzyRemaining - deltaSeconds);
                _dizzyPhase += deltaSeconds * 14f;
                var fade = Math.Clamp(_dizzyRemaining / 1.6f, 0f, 1f);
                dizzyAngleZ = MathF.Sin(_dizzyPhase) * 14f * fade;
                dizzyAngleX = MathF.Cos(_dizzyPhase * 0.85f) * 10f * fade;
                dizzyEyeMult = 1f - (0.65f * fade);
            }

            var reactionAngleX = 0f;
            var reactionAngleY = 0f;
            var reactionAngleZ = 0f;
            var reactionBodyX = 0f;
            var reactionEyeMult = 1f;
            if (_reactionRemaining > 0f && _activeReactionZone is { } zone)
            {
                _reactionRemaining = Math.Max(0f, _reactionRemaining - deltaSeconds);
                _reactionPhase += deltaSeconds;
                var env = MathF.Sin(Math.Clamp(_reactionRemaining / Math.Max(0.1f, _reactionDuration), 0f, 1f) * MathF.PI);

                if (zone.Contains("head") || zone.Contains("hair") || zone.Contains("hat"))
                {
                    // Gentle affectionate headpat sway + happy squint.
                    reactionAngleZ = MathF.Sin(_reactionPhase * 9f) * 11f * env;
                    reactionAngleY = -7f * env;
                    reactionEyeMult = 1f - (0.55f * env);
                }
                else if (zone.Contains("face") || zone.Contains("cheek") || zone.Contains("eye") || zone.Contains("mouth"))
                {
                    // Cute startled tilt back + quick blink.
                    reactionAngleX = MathF.Sin(_reactionPhase * 12f) * 8f * env;
                    reactionAngleY = 9f * env;
                    reactionEyeMult = 1f - (0.85f * env);
                }
                else
                {
                    // Lively torso bounce/sway.
                    reactionBodyX = MathF.Sin(_reactionPhase * 10f) * 7f * env;
                    reactionAngleZ = -MathF.Sin(_reactionPhase * 8f) * 5f * env;
                }
            }

            model.TryAddParameterValue("ParamAngleX", (_currentLookX * 30f) + (_dragTiltX * 18f) + dizzyAngleX + reactionAngleX);
            model.TryAddParameterValue("ParamAngleY", (_currentLookY * 28f) + (_dragTiltY * 14f) + reactionAngleY);
            model.TryAddParameterValue("ParamAngleZ", (_dragTiltX * 16f) + dizzyAngleZ + reactionAngleZ);
            model.TryAddParameterValue("ParamBodyAngleX", (_currentLookX * 10f) + (_dragTiltX * 12f) + reactionBodyX);
            model.TryAddParameterValue("ParamEyeBallX", _currentLookX);
            model.TryAddParameterValue("ParamEyeBallY", _currentLookY);

            _eyeBlinkController?.UpdateAndApply(model, deltaSeconds);
            var combinedEyeMult = Math.Min(dizzyEyeMult, reactionEyeMult);
            if (combinedEyeMult < 0.99f)
            {
                model.TryMultiplyParameterValue("ParamEyeLOpen", combinedEyeMult);
                model.TryMultiplyParameterValue("ParamEyeROpen", combinedEyeMult);
            }

            _expressionPlayer?.UpdateAndApply(model, deltaSeconds);
            _physicsRig?.Evaluate(model, deltaSeconds);

            model.Update();
        }

        var context = host.Context;
        var collectDiagnostics = _logFirstFrame;

        var renderOrders = model.GetRenderOrders();
        var opacities = model.GetDrawableOpacities();
        var textureIndices = model.GetDrawableTextureIndices();
        var constantFlags = model.GetDrawableConstantFlags();
        var dynamicFlags = model.GetDrawableDynamicFlags();
        var blendModes = model.GetDrawableBlendModes();
        var multiplyColors = model.GetDrawableMultiplyColors();
        var screenColors = model.GetDrawableScreenColors();

        // Compute tight model bounds for safe projection fallback, hit-testing, and diagnostics.
        var projection = BuildModelProjection(
            model,
            host.Width,
            host.Height,
            out var vMinX,
            out var vMinY,
            out var vMaxX,
            out var vMaxY,
            out var orthoLeft,
            out var orthoRight,
            out var orthoBottom,
            out var orthoTop);

        lock (_boundsLock)
        {
            _lastOrthoLeft = orthoLeft;
            _lastOrthoRight = orthoRight;
            _lastOrthoBottom = orthoBottom;
            _lastOrthoTop = orthoTop;
            _lastModelMinX = vMinX;
            _lastModelMaxX = vMaxX;
            _lastModelMinY = vMinY;
            _lastModelMaxY = vMaxY;
        }

        context.IASetInputLayout(pipeline.InputLayout);
        context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        context.VSSetShader(pipeline.VertexShader);
        context.VSSetConstantBuffer(0, pipeline.ConstantBuffer);
        context.PSSetConstantBuffer(0, pipeline.ConstantBuffer);
        context.PSSetSampler(0, pipeline.SamplerState);

        // Sort drawable indices ascending by Cubism render order without capturing a ref local.
        for (var i = 0; i < _sortedDrawableIndices.Length; i++)
        {
            _sortedDrawableIndices[i] = i;
            _sortedRenderOrders[i] = renderOrders[i];
        }

        Array.Sort(_sortedRenderOrders, _sortedDrawableIndices);

        // Clear main transparent render target.
        context.OMSetRenderTargets(host.RenderTargetView);
        context.RSSetViewport(new Viewport(0f, 0f, host.Width, host.Height, 0f, 1f));
        context.ClearRenderTargetView(host.RenderTargetView, TransparentClear);

        var visibleCount = 0;
        var drawnCount = 0;
        var maskedCount = 0;
        var missingTextureCount = 0;

        for (var i = 0; i < _sortedDrawableIndices.Length; i++)
        {
            var drawableIndex = _sortedDrawableIndices[i];
            var dynFlags = (CsmDynamicDrawableFlags)dynamicFlags[drawableIndex];
            if ((dynFlags & CsmDynamicDrawableFlags.IsVisible) == 0)
            {
                continue;
            }

            visibleCount++;

            var opacity = opacities[drawableIndex];
            if (opacity <= 0.001f)
            {
                continue;
            }

            var vertices = model.GetDrawableVertices(drawableIndex);
            var uvs = model.GetDrawableUvs(drawableIndex);
            var indices = model.GetDrawableIndices(drawableIndex);
            var srv = textureCache.GetView(textureIndices[drawableIndex]);

            if (vertices.IsEmpty || uvs.IsEmpty || indices.IsEmpty)
            {
                continue;
            }

            if (srv is null)
            {
                missingTextureCount++;
                continue;
            }

            var maskIndices = model.GetDrawableMasks(drawableIndex);
            var useMask = false;
            var clipMatrix = Matrix4x4.Identity;

            if (!maskIndices.IsEmpty &&
                host.MaskRenderTargetView is not null &&
                host.MaskShaderResourceView is { } maskSrv)
            {
                useMask = true;
                clipMatrix = RenderClippingMask(model, maskIndices, host, pipeline, textureCache, opacities, textureIndices, dynamicFlags);

                // Restore main render target and viewport after mask pass.
                context.OMSetRenderTargets(host.RenderTargetView);
                context.RSSetViewport(new Viewport(0f, 0f, host.Width, host.Height, 0f, 1f));
                context.PSSetShaderResource(1, maskSrv);
            }
            else
            {
                context.PSSetShaderResource(1, null!);
            }

            var cFlags = (CsmConstantDrawableFlags)constantFlags[drawableIndex];
            var invertMask = (cFlags & CsmConstantDrawableFlags.IsInvertedMask) != 0;

            var mulColor = multiplyColors.IsEmpty
                ? Vector4.One
                : new Vector4(multiplyColors[drawableIndex].X, multiplyColors[drawableIndex].Y, multiplyColors[drawableIndex].Z, multiplyColors[drawableIndex].W);
            var scrColor = screenColors.IsEmpty
                ? Vector4.Zero
                : new Vector4(screenColors[drawableIndex].X, screenColors[drawableIndex].Y, screenColors[drawableIndex].Z, screenColors[drawableIndex].W);

            UpdateConstantBuffer(context, pipeline.ConstantBuffer, new DrawConstants
            {
                Projection = projection,
                ClipMatrix = clipMatrix,
                BaseColor = new Vector4(1f, 1f, 1f, opacity),
                MultiplyColor = mulColor,
                ScreenColor = scrColor,
                ClipFlags = new Vector4(useMask ? 1f : 0f, invertMask ? 1f : 0f, 0f, 0f)
            });

            var blendState = ResolveBlendState(pipeline, cFlags, blendModes.IsEmpty ? 0 : blendModes[drawableIndex]);

            context.PSSetShader(pipeline.PixelShader);
            context.PSSetShaderResource(0, srv);
            context.OMSetBlendState(blendState);
            // Flat 2D Live2D artmeshes can use CW or mixed winding; disable back-face culling so nothing vanishes.
            context.RSSetState(pipeline.CullNoneState);

            UploadAndDrawIndexed(context, vertices, uvs, indices);
            drawnCount++;
            if (useMask)
            {
                maskedCount++;
            }
        }

        // Unbind mask SRV cleanly after the frame.
        context.PSSetShaderResource(1, null!);
        model.ResetDrawableDynamicFlags();

        if (collectDiagnostics)
        {
            _logFirstFrame = false;
            host.CopyRenderTargetToFrameSink(_frameSink, out var opaquePixels, out var maxAlpha, collectStats: true);
            _logger.LogInformation(
                "First frame diagnostics: surface={Width}x{Height}, canvas={CanvasW:0}x{CanvasH:0} origin=({OriginX:0},{OriginY:0}) ppu={Ppu:0.##}, " +
                "vertexBounds=({MinX:F2}..{MaxX:F2}, {MinY:F2}..{MaxY:F2}), drawables={Total} visible={Visible} drawn={Drawn} masked={Masked} missingTex={MissingTex}, " +
                "opaquePixels={OpaquePixels} maxAlpha={MaxAlpha}.",
                host.Width,
                host.Height,
                model.CanvasInfo.WidthInPixels,
                model.CanvasInfo.HeightInPixels,
                model.CanvasInfo.OriginXInPixels,
                model.CanvasInfo.OriginYInPixels,
                model.CanvasInfo.PixelsPerUnit,
                vMinX,
                vMaxX,
                vMinY,
                vMaxY,
                model.DrawableCount,
                visibleCount,
                drawnCount,
                maskedCount,
                missingTextureCount,
                opaquePixels,
                maxAlpha);
        }
        else
        {
            host.CopyRenderTargetToFrameSink(_frameSink);
        }

        host.PresentSwapChainIfPresent();
    }

    private Matrix4x4 RenderClippingMask(
        CubismCoreModel model,
        ReadOnlySpan<int> maskIndices,
        D3D11DeviceContextHost host,
        D3D11PipelineStates pipeline,
        D3D11TextureCache textureCache,
        ReadOnlySpan<float> opacities,
        ReadOnlySpan<int> textureIndices,
        ReadOnlySpan<byte> dynamicFlags)
    {
        var minX = float.MaxValue;
        var minY = float.MaxValue;
        var maxX = float.MinValue;
        var maxY = float.MinValue;

        for (var i = 0; i < maskIndices.Length; i++)
        {
            var maskIndex = maskIndices[i];
            if (maskIndex < 0 || maskIndex >= model.DrawableCount)
            {
                continue;
            }

            var verts = model.GetDrawableVertices(maskIndex);
            for (var v = 0; v < verts.Length; v++)
            {
                if (verts[v].X < minX) minX = verts[v].X;
                if (verts[v].Y < minY) minY = verts[v].Y;
                if (verts[v].X > maxX) maxX = verts[v].X;
                if (verts[v].Y > maxY) maxY = verts[v].Y;
            }
        }

        if (minX >= maxX || minY >= maxY)
        {
            return Matrix4x4.Identity;
        }

        // Add slight padding so mask edges never clip tightly against texture borders.
        var padX = (maxX - minX) * 0.05f;
        var padY = (maxY - minY) * 0.05f;
        var clipMatrix = Matrix4x4.CreateOrthographicOffCenter(
            minX - padX,
            maxX + padX,
            minY - padY,
            maxY + padY,
            -1f,
            1f);

        var context = host.Context;
        context.OMSetRenderTargets(host.MaskRenderTargetView!);
        context.RSSetViewport(new Viewport(0f, 0f, D3D11DeviceContextHost.MaskTextureSize, D3D11DeviceContextHost.MaskTextureSize, 0f, 1f));
        context.ClearRenderTargetView(host.MaskRenderTargetView!, TransparentClear);
        context.PSSetShader(pipeline.MaskPixelShader);
        context.PSSetShaderResource(1, null!);
        context.OMSetBlendState(pipeline.MaskBlendState);
        context.RSSetState(pipeline.CullNoneState);

        for (var i = 0; i < maskIndices.Length; i++)
        {
            var maskIndex = maskIndices[i];
            if (maskIndex < 0 || maskIndex >= model.DrawableCount)
            {
                continue;
            }

            if (((CsmDynamicDrawableFlags)dynamicFlags[maskIndex] & CsmDynamicDrawableFlags.IsVisible) == 0)
            {
                continue;
            }

            var verts = model.GetDrawableVertices(maskIndex);
            var uvs = model.GetDrawableUvs(maskIndex);
            var indices = model.GetDrawableIndices(maskIndex);
            var srv = textureCache.GetView(textureIndices[maskIndex]);

            if (verts.IsEmpty || uvs.IsEmpty || indices.IsEmpty || srv is null)
            {
                continue;
            }

            UpdateConstantBuffer(context, pipeline.ConstantBuffer, new DrawConstants
            {
                Projection = clipMatrix,
                ClipMatrix = Matrix4x4.Identity,
                BaseColor = new Vector4(1f, 1f, 1f, opacities[maskIndex]),
                MultiplyColor = Vector4.One,
                ScreenColor = Vector4.Zero,
                ClipFlags = Vector4.Zero
            });

            context.PSSetShaderResource(0, srv);
            UploadAndDrawIndexed(context, verts, uvs, indices);
        }

        return clipMatrix;
    }

    private static ID3D11BlendState ResolveBlendState(
        D3D11PipelineStates pipeline,
        CsmConstantDrawableFlags constantFlags,
        int blendMode)
    {
        if ((constantFlags & CsmConstantDrawableFlags.BlendAdditive) != 0 ||
            blendMode is (int)CsmColorBlendType.Add or (int)CsmColorBlendType.AddCompatible or (int)CsmColorBlendType.AddGlow)
        {
            return pipeline.AdditiveBlendState;
        }

        if ((constantFlags & CsmConstantDrawableFlags.BlendMultiplicative) != 0 ||
            blendMode is (int)CsmColorBlendType.Multiply or (int)CsmColorBlendType.MultiplyCompatible)
        {
            return pipeline.MultiplicativeBlendState;
        }

        return pipeline.NormalBlendState;
    }

    private unsafe void UploadAndDrawIndexed(
        ID3D11DeviceContext context,
        ReadOnlySpan<CsmVector2> vertices,
        ReadOnlySpan<CsmVector2> uvs,
        ReadOnlySpan<ushort> indices)
    {
        EnsureGeometryBuffers(vertices.Length, indices.Length);

        var vertexCount = Math.Min(vertices.Length, uvs.Length);
        for (var i = 0; i < vertexCount; i++)
        {
            _scratchVertices[i] = new CubismVertex
            {
                X = vertices[i].X,
                Y = vertices[i].Y,
                U = uvs[i].X,
                V = uvs[i].Y
            };
        }

        if (context.Map(_vertexBuffer!, 0, MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None, out var vMapped).Success)
        {
            try
            {
                var byteCount = vertexCount * sizeof(CubismVertex);
                fixed (CubismVertex* src = _scratchVertices)
                {
                    Buffer.MemoryCopy(src, (void*)vMapped.DataPointer, byteCount, byteCount);
                }
            }
            finally
            {
                context.Unmap(_vertexBuffer!, 0);
            }
        }

        if (context.Map(_indexBuffer!, 0, MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None, out var iMapped).Success)
        {
            try
            {
                var byteCount = indices.Length * sizeof(ushort);
                fixed (ushort* src = indices)
                {
                    Buffer.MemoryCopy(src, (void*)iMapped.DataPointer, byteCount, byteCount);
                }
            }
            finally
            {
                context.Unmap(_indexBuffer!, 0);
            }
        }

        context.IASetVertexBuffer(0, _vertexBuffer!, (uint)sizeof(CubismVertex), 0);
        context.IASetIndexBuffer(_indexBuffer!, Format.R16_UInt, 0);
        context.DrawIndexed((uint)indices.Length, 0, 0);
    }

    private unsafe void EnsureGeometryBuffers(int requiredVertices, int requiredIndices)
    {
        if (requiredVertices > _vertexBufferCapacity)
        {
            _vertexBuffer?.Dispose();
            _vertexBufferCapacity = Math.Max(requiredVertices * 2, 1024);
            _scratchVertices = new CubismVertex[_vertexBufferCapacity];
            _vertexBuffer = _d3dHost!.Device.CreateBuffer(new BufferDescription
            {
                ByteWidth = (uint)(_vertexBufferCapacity * sizeof(CubismVertex)),
                Usage = ResourceUsage.Dynamic,
                BindFlags = BindFlags.VertexBuffer,
                CPUAccessFlags = CpuAccessFlags.Write
            });
        }

        if (requiredIndices > _indexBufferCapacity)
        {
            _indexBuffer?.Dispose();
            _indexBufferCapacity = Math.Max(requiredIndices * 2, 2048);
            _indexBuffer = _d3dHost!.Device.CreateBuffer(new BufferDescription
            {
                ByteWidth = (uint)(_indexBufferCapacity * sizeof(ushort)),
                Usage = ResourceUsage.Dynamic,
                BindFlags = BindFlags.IndexBuffer,
                CPUAccessFlags = CpuAccessFlags.Write
            });
        }
    }

    private static unsafe void UpdateConstantBuffer(
        ID3D11DeviceContext context,
        ID3D11Buffer buffer,
        DrawConstants constants)
    {
        if (context.Map(buffer, 0, MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None, out var mapped).Success)
        {
            try
            {
                *(DrawConstants*)mapped.DataPointer = constants;
            }
            finally
            {
                context.Unmap(buffer, 0);
            }
        }
    }

    private static Matrix4x4 BuildModelProjection(
        CubismCoreModel model,
        int viewportWidth,
        int viewportHeight,
        out float minX,
        out float minY,
        out float maxX,
        out float maxY,
        out float orthoLeft,
        out float orthoRight,
        out float orthoBottom,
        out float orthoTop)
    {
        minX = float.MaxValue;
        minY = float.MaxValue;
        maxX = float.MinValue;
        maxY = float.MinValue;

        var dynFlags = model.GetDrawableDynamicFlags();
        var opacities = model.GetDrawableOpacities();
        for (var i = 0; i < model.DrawableCount; i++)
        {
            if (((CsmDynamicDrawableFlags)dynFlags[i] & CsmDynamicDrawableFlags.IsVisible) == 0 || opacities[i] <= 0.001f)
            {
                continue;
            }

            var verts = model.GetDrawableVertices(i);
            for (var v = 0; v < verts.Length; v++)
            {
                if (verts[v].X < minX) minX = verts[v].X;
                if (verts[v].Y < minY) minY = verts[v].Y;
                if (verts[v].X > maxX) maxX = verts[v].X;
                if (verts[v].Y > maxY) maxY = verts[v].Y;
            }
        }

        var hasValidBounds = minX < maxX && minY < maxY && float.IsFinite(minX) && float.IsFinite(maxX);
        if (!hasValidBounds)
        {
            minX = -1f;
            maxX = 1f;
            minY = -1f;
            maxY = 1f;
        }

        var canvas = model.CanvasInfo;
        var ppu = canvas.PixelsPerUnit;
        float modelWidth;
        float modelHeight;
        float centerX;
        float centerY;

        if (ppu > 0.01f && canvas.WidthInPixels > 1f && canvas.HeightInPixels > 1f)
        {
            modelWidth = canvas.WidthInPixels / ppu;
            modelHeight = canvas.HeightInPixels / ppu;
            centerX = (canvas.WidthInPixels * 0.5f - canvas.OriginXInPixels) / ppu;
            centerY = (canvas.OriginYInPixels - canvas.HeightInPixels * 0.5f) / ppu;

            // If actual vertices sit outside the canvas region (e.g., unusual origin convention), fall back to vertex bounds.
            if (hasValidBounds)
            {
                var cLeft = centerX - (modelWidth * 0.5f);
                var cRight = centerX + (modelWidth * 0.5f);
                var cBottom = centerY - (modelHeight * 0.5f);
                var cTop = centerY + (modelHeight * 0.5f);
                if (maxX < cLeft || minX > cRight || maxY < cBottom || minY > cTop)
                {
                    modelWidth = (maxX - minX) * 1.1f;
                    modelHeight = (maxY - minY) * 1.1f;
                    centerX = (minX + maxX) * 0.5f;
                    centerY = (minY + maxY) * 0.5f;
                }
            }
        }
        else
        {
            modelWidth = Math.Max(0.1f, (maxX - minX) * 1.1f);
            modelHeight = Math.Max(0.1f, (maxY - minY) * 1.1f);
            centerX = (minX + maxX) * 0.5f;
            centerY = (minY + maxY) * 0.5f;
        }

        var viewportAspect = viewportWidth / (float)Math.Max(1, viewportHeight);
        var modelAspect = modelWidth / Math.Max(0.01f, modelHeight);

        float halfW;
        float halfH;
        if (viewportAspect > modelAspect)
        {
            halfH = modelHeight * 0.5f;
            halfW = halfH * viewportAspect;
        }
        else
        {
            halfW = modelWidth * 0.5f;
            halfH = halfW / Math.Max(0.01f, viewportAspect);
        }

        orthoLeft = centerX - halfW;
        orthoRight = centerX + halfW;
        orthoBottom = centerY - halfH;
        orthoTop = centerY + halfH;

        return Matrix4x4.CreateOrthographicOffCenter(
            orthoLeft,
            orthoRight,
            orthoBottom,
            orthoTop,
            -1f,
            1f);
    }

    private void EnsureD3DInitialized(nint swapChainHwnd)
    {
        if (_d3dHost is not null)
        {
            return;
        }

        _d3dHost = new D3D11DeviceContextHost(_surfaceWidth, _surfaceHeight, swapChainHwnd);
        _pipeline = new D3D11PipelineStates(_d3dHost.Device);
        _textureCache = new D3D11TextureCache(_d3dHost.Device, _imageDecoder);
    }

    private bool TryInitializeCoreOnly()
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

    private string BuildReadyMessage()
    {
        var d3dInfo = _d3dHost is null
            ? "Direct3D 11 initializes when the overlay surface attaches"
            : $"Direct3D 11 ({_d3dHost.FeatureLevel}{(_d3dHost.IsSoftwareFallback ? " WARP" : string.Empty)}) active";

        return $"Cubism Core {_coreVersionText} ({_latestMocVersion}) + {d3dInfo}.";
    }

    private void UnloadModelCore()
    {
        _textureCache?.Clear();

        if (_activeModel is not null)
        {
            _activeModel.Dispose();
            _activeModel = null;
        }

        _motionPlayer = null;
        _expressionPlayer = null;
        _physicsRig = null;
        _eyeBlinkController = null;
        _hitAreas = [];
        _activeReactionZone = null;
        _reactionRemaining = 0f;
        _dragTiltX = 0f;
        _dragTiltY = 0f;
        _dizzyRemaining = 0f;
        _sortedDrawableIndices = [];
        _sortedRenderOrders = [];
        ActiveCharacterId = null;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await StopRenderLoopAsync().ConfigureAwait(false);

        await _stateLock.WaitAsync().ConfigureAwait(false);
        try
        {
            UnloadModelCore();

            _vertexBuffer?.Dispose();
            _vertexBuffer = null;

            _indexBuffer?.Dispose();
            _indexBuffer = null;

            _textureCache?.Dispose();
            _textureCache = null;

            _pipeline?.Dispose();
            _pipeline = null;

            _d3dHost?.Dispose();
            _d3dHost = null;
        }
        finally
        {
            _stateLock.Release();
            _stateLock.Dispose();
        }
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
