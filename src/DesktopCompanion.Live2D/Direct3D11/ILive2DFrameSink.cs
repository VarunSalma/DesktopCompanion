namespace DesktopCompanion.Live2D.Direct3D11;

/// <summary>
/// Receives GPU-rendered premultiplied BGRA8 frames from D3D11CubismRenderer
/// for presentation inside a transparent WPF layered desktop overlay window.
/// </summary>
public interface ILive2DFrameSink
{
    void OnFrameReady(int width, int height, ReadOnlySpan<byte> pbgraPixels, int stride);
}
