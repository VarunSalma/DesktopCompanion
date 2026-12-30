namespace DesktopCompanion.Live2D.Direct3D11;

/// <summary>
/// Thread-safe relay connecting D3D11CubismRenderer (singleton) to the WPF overlay window
/// without creating circular DI dependencies between Live2D and App windows.
/// </summary>
public sealed class Live2DFrameSinkHub : ILive2DFrameSink
{
    private volatile ILive2DFrameSink? _sink;

    public void Attach(ILive2DFrameSink sink) => _sink = sink;

    public void Detach(ILive2DFrameSink sink)
    {
        if (ReferenceEquals(_sink, sink))
        {
            _sink = null;
        }
    }

    public void OnFrameReady(int width, int height, ReadOnlySpan<byte> pbgraPixels, int stride)
    {
        _sink?.OnFrameReady(width, height, pbgraPixels, stride);
    }
}
