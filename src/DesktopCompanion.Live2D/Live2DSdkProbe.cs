using Microsoft.Extensions.Options;

namespace DesktopCompanion.Live2D;

/// <summary>
/// Inspects disk presence of the user-supplied official Live2D Cubism Core binary
/// without loading it or invoking any native SDK APIs.
/// </summary>
public sealed class Live2DSdkProbe
{
    public const string ExpectedWindowsCoreLibraryName = "Live2DCubismCore.dll";

    private readonly Live2DRendererOptions _options;

    public Live2DSdkProbe(IOptions<Live2DRendererOptions> options)
    {
        _options = options.Value;
    }

    public Live2DSdkReadinessReport Inspect()
    {
        var searchDirectory = !string.IsNullOrWhiteSpace(_options.NativeLibraryDirectory)
            ? _options.NativeLibraryDirectory
            : Path.Combine(AppContext.BaseDirectory, "live2d");

        var expectedPath = Path.Combine(searchDirectory, ExpectedWindowsCoreLibraryName);
        var binaryExists = File.Exists(expectedPath);
        var adapterIntegrated = Live2DSdkAvailability.IsAdapterIntegrated;

        string summary;
        if (!binaryExists)
        {
            summary = $"Expected '{ExpectedWindowsCoreLibraryName}' not found at '{expectedPath}'.";
        }
        else if (!adapterIntegrated)
        {
            summary = $"Binary detected at '{expectedPath}', but no real ILive2DRenderer adapter is registered yet.";
        }
        else
        {
            summary = $"Cubism Core + Direct3D 11 renderer active for '{expectedPath}'.";
        }

        return new Live2DSdkReadinessReport(
            Is64BitProcess: Environment.Is64BitProcess,
            ExpectedBinaryPath: expectedPath,
            NativeBinaryPresent: binaryExists,
            AdapterIntegrated: adapterIntegrated,
            Summary: summary);
    }
}

public sealed record Live2DSdkReadinessReport(
    bool Is64BitProcess,
    string ExpectedBinaryPath,
    bool NativeBinaryPresent,
    bool AdapterIntegrated,
    string Summary);
