namespace DesktopCompanion.Contracts.Rendering;

/// <summary>
/// High-level pointer or desktop interactions forwarded from the host window to the renderer.
/// </summary>
public enum CompanionInteractionType
{
    PointerHover,
    PointerTap,
    PointerDoubleTap,
    DragStarted,
    DragEnded
}
