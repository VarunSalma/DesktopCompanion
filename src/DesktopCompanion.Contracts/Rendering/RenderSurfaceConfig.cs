namespace DesktopCompanion.Contracts.Rendering;

/// <summary>
/// Platform-neutral description of the native surface hosting Live2D output.
/// </summary>
public sealed record RenderSurfaceConfig
{
    public required nint NativeWindowHandle { get; init; }

    public required int Width { get; init; }

    public required int Height { get; init; }

    public double DpiScale { get; init; } = 1.0;

    public bool TransparentBackground { get; init; } = true;
}
