namespace DesktopCompanion.Live2D;

/// <summary>
/// Configuration for the future Live2D Cubism SDK renderer adapter.
/// </summary>
public sealed class Live2DRendererOptions
{
    /// <summary>
    /// Optional directory containing the licensed Live2D Cubism Core native library (for example, Live2DCubismCore.dll).
    /// </summary>
    public string? NativeLibraryDirectory { get; set; }

    /// <summary>
    /// Target frame rate cap for the desktop render loop once the SDK adapter is implemented.
    /// </summary>
    public int TargetFrameRate { get; set; } = 60;

    /// <summary>
    /// Enables verbose diagnostics from the native bridge once integrated.
    /// </summary>
    public bool EnableNativeDiagnostics { get; set; }
}
