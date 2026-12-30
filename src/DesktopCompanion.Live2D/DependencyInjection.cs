using DesktopCompanion.Core.Interfaces;
using DesktopCompanion.Live2D.Direct3D11;
using Microsoft.Extensions.DependencyInjection;

namespace DesktopCompanion.Live2D;

public static class DependencyInjection
{
    /// <summary>
    /// Registers the Cubism Core 6.0.1 P/Invoke runtime and Direct3D 11 renderer pipeline.
    /// Automatically stays in RendererStatus.SdkNotInstalled when Live2DCubismCore.dll is absent.
    /// </summary>
    public static IServiceCollection AddCompanionLive2D(
        this IServiceCollection services,
        Action<Live2DRendererOptions>? configure = null)
    {
        services.AddOptions<Live2DRendererOptions>();
        if (configure is not null)
        {
            services.Configure<Live2DRendererOptions>(configure);
        }

        services.AddSingleton<Live2DSdkProbe>();
        services.AddSingleton<Live2DFrameSinkHub>();
        services.AddSingleton<ILive2DFrameSink>(sp => sp.GetRequiredService<Live2DFrameSinkHub>());
        services.AddSingleton<ILive2DRenderer, D3D11CubismRenderer>();
        return services;
    }
}
