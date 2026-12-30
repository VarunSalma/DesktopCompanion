using DesktopCompanion.Contracts.Rendering;

namespace DesktopCompanion.Core.Interfaces;

/// <summary>
/// Implemented by the WPF presentation host to provide a native window handle and size
/// without introducing WPF dependencies into Core or Live2D contracts.
/// </summary>
public interface ILive2DRenderSurfaceHost
{
    RenderSurfaceConfig GetSurfaceConfig();
}
