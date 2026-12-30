using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using static Vortice.Direct3D11.D3D11;
using static Vortice.DXGI.DXGI;

namespace DesktopCompanion.Live2D.Direct3D11;

/// <summary>
/// Owns the Direct3D 11 device, immediate context, optional DXGI swap chain (for non-layered HWNDs),
/// offscreen transparent render target + staging readback texture (for WPF Pbgra32 layered overlay),
/// and the dedicated clipping mask render target.
/// </summary>
internal sealed class D3D11DeviceContextHost : IDisposable
{
    public const int MaskTextureSize = 512;

    private IDXGIFactory2? _dxgiFactory;
    private IDXGISwapChain1? _swapChain;
    private ID3D11Texture2D? _renderTargetTexture;
    private ID3D11Texture2D? _stagingTexture;
    private ID3D11Texture2D? _maskTexture;
    private bool _disposed;

    public D3D11DeviceContextHost(int width, int height, nint swapChainHwnd = 0)
    {
        Width = Math.Max(1, width);
        Height = Math.Max(1, height);

        FeatureLevel[] featureLevels =
        [
            FeatureLevel.Level_11_1,
            FeatureLevel.Level_11_0,
            FeatureLevel.Level_10_1,
            FeatureLevel.Level_10_0
        ];

        var flags = DeviceCreationFlags.BgraSupport;

        var result = D3D11CreateDevice(
            null,
            DriverType.Hardware,
            flags,
            featureLevels,
            out var device,
            out var chosenLevel,
            out var context);

        if (result.Failure || device is null || context is null)
        {
            result = D3D11CreateDevice(
                null,
                DriverType.Warp,
                flags,
                featureLevels,
                out device,
                out chosenLevel,
                out context);
            result.CheckError();
            IsSoftwareFallback = true;
        }

        Device = device ?? throw new InvalidOperationException("Failed to create ID3D11Device.");
        Context = context ?? throw new InvalidOperationException("Failed to create ID3D11DeviceContext.");
        FeatureLevel = chosenLevel;

        _dxgiFactory = CreateDXGIFactory1<IDXGIFactory2>();

        CreateMaskTarget();

        if (swapChainHwnd != 0)
        {
            TryCreateSwapChain(swapChainHwnd);
        }

        CreateOffscreenTargets(Width, Height);
    }

    public ID3D11Device Device { get; }

    public ID3D11DeviceContext Context { get; }

    public FeatureLevel FeatureLevel { get; }

    public bool IsSoftwareFallback { get; }

    public bool HasSwapChain => _swapChain is not null;

    public int Width { get; private set; }

    public int Height { get; private set; }

    public ID3D11RenderTargetView? RenderTargetView { get; private set; }

    public ID3D11RenderTargetView? MaskRenderTargetView { get; private set; }

    public ID3D11ShaderResourceView? MaskShaderResourceView { get; private set; }

    public ID3D11Texture2D? RenderTargetTexture => _renderTargetTexture;

    public ID3D11Texture2D? StagingTexture => _stagingTexture;

    public void Resize(int width, int height)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var safeWidth = Math.Max(1, width);
        var safeHeight = Math.Max(1, height);
        if (safeWidth == Width && safeHeight == Height)
        {
            return;
        }

        Width = safeWidth;
        Height = safeHeight;

        DisposeOffscreenTargets();

        if (_swapChain is not null)
        {
            _swapChain.ResizeBuffers(
                2,
                (uint)Width,
                (uint)Height,
                Format.B8G8R8A8_UNorm,
                SwapChainFlags.None).CheckError();
        }

        CreateOffscreenTargets(Width, Height);
    }

    public void PresentSwapChainIfPresent()
    {
        _swapChain?.Present(1, PresentFlags.None);
    }

    public void CopyRenderTargetToFrameSink(ILive2DFrameSink frameSink) =>
        CopyRenderTargetToFrameSink(frameSink, out _, out _, collectStats: false);

    public unsafe void CopyRenderTargetToFrameSink(
        ILive2DFrameSink frameSink,
        out int nonTransparentPixels,
        out byte maxAlpha,
        bool collectStats = true)
    {
        nonTransparentPixels = 0;
        maxAlpha = 0;

        if (_renderTargetTexture is null || _stagingTexture is null)
        {
            return;
        }

        Context.CopyResource(_stagingTexture, _renderTargetTexture);

        var result = Context.Map(_stagingTexture, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None, out var mapped);
        if (result.Failure || mapped.DataPointer == 0)
        {
            return;
        }

        try
        {
            var rowPitch = (int)mapped.RowPitch;
            var totalBytes = rowPitch * Height;
            var span = new ReadOnlySpan<byte>((void*)mapped.DataPointer, totalBytes);

            if (collectStats)
            {
                for (var y = 0; y < Height; y++)
                {
                    var rowOffset = y * rowPitch;
                    for (var x = 0; x < Width; x++)
                    {
                        var alpha = span[rowOffset + (x * 4) + 3];
                        if (alpha > 0)
                        {
                            nonTransparentPixels++;
                            if (alpha > maxAlpha)
                            {
                                maxAlpha = alpha;
                            }
                        }
                    }
                }
            }

            frameSink.OnFrameReady(Width, Height, span, rowPitch);
        }
        finally
        {
            Context.Unmap(_stagingTexture, 0);
        }
    }

    private void TryCreateSwapChain(nint hwnd)
    {
        if (_dxgiFactory is null)
        {
            return;
        }

        try
        {
            var desc = new SwapChainDescription1
            {
                Width = (uint)Width,
                Height = (uint)Height,
                Format = Format.B8G8R8A8_UNorm,
                Stereo = false,
                SampleDescription = new SampleDescription(1, 0),
                BufferUsage = Usage.RenderTargetOutput,
                BufferCount = 2,
                Scaling = Scaling.Stretch,
                SwapEffect = SwapEffect.FlipSequential,
                AlphaMode = AlphaMode.Ignore,
                Flags = SwapChainFlags.None
            };

            _swapChain = _dxgiFactory.CreateSwapChainForHwnd(Device, hwnd, desc, null, null);
        }
        catch
        {
            // Layered WPF windows (AllowsTransparency=True) do not support direct flip swap chains.
            // Offscreen BGRA render target + staging readback remains active for per-pixel alpha presentation.
            _swapChain = null;
        }
    }

    private void CreateOffscreenTargets(int width, int height)
    {
        var rtDesc = new Texture2DDescription
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.RenderTarget | BindFlags.ShaderResource,
            CPUAccessFlags = CpuAccessFlags.None,
            MiscFlags = ResourceOptionFlags.None
        };

        _renderTargetTexture = Device.CreateTexture2D(rtDesc);
        RenderTargetView = Device.CreateRenderTargetView(_renderTargetTexture);

        var stagingDesc = new Texture2DDescription
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Staging,
            BindFlags = BindFlags.None,
            CPUAccessFlags = CpuAccessFlags.Read,
            MiscFlags = ResourceOptionFlags.None
        };

        _stagingTexture = Device.CreateTexture2D(stagingDesc);
    }

    private void CreateMaskTarget()
    {
        var maskDesc = new Texture2DDescription
        {
            Width = MaskTextureSize,
            Height = MaskTextureSize,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.RenderTarget | BindFlags.ShaderResource,
            CPUAccessFlags = CpuAccessFlags.None,
            MiscFlags = ResourceOptionFlags.None
        };

        _maskTexture = Device.CreateTexture2D(maskDesc);
        MaskRenderTargetView = Device.CreateRenderTargetView(_maskTexture);
        MaskShaderResourceView = Device.CreateShaderResourceView(_maskTexture);
    }

    private void DisposeOffscreenTargets()
    {
        RenderTargetView?.Dispose();
        RenderTargetView = null;

        _renderTargetTexture?.Dispose();
        _renderTargetTexture = null;

        _stagingTexture?.Dispose();
        _stagingTexture = null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        DisposeOffscreenTargets();

        MaskShaderResourceView?.Dispose();
        MaskShaderResourceView = null;

        MaskRenderTargetView?.Dispose();
        MaskRenderTargetView = null;

        _maskTexture?.Dispose();
        _maskTexture = null;

        _swapChain?.Dispose();
        _swapChain = null;

        _dxgiFactory?.Dispose();
        _dxgiFactory = null;

        Context.Dispose();
        Device.Dispose();
    }
}
