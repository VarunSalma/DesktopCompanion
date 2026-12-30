namespace DesktopCompanion.Live2D;

/// <summary>
/// Describes the integration state of the Live2D Cubism SDK (5-r.6).
/// </summary>
public static class Live2DSdkAvailability
{
    public const string SdkNotInstalledMessage =
        "Live2DCubismCore.dll was not found. Place the official Live2D Cubism SDK for Native (x64) " +
        "Live2DCubismCore.dll inside the app's 'live2d\\' folder to activate Cubism Core.";

    public static bool IsAdapterIntegrated => true;
}
