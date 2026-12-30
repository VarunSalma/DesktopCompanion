namespace DesktopCompanion.Contracts.Rendering;

/// <summary>
/// Lifecycle status reported by an ILive2DRenderer implementation.
/// </summary>
public enum RendererStatus
{
    Uninitialized,
    SdkNotInstalled,
    Ready,
    CharacterLoaded,
    Faulted
}
