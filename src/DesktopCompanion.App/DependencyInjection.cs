using DesktopCompanion.App.Platform;
using DesktopCompanion.App.Rendering;
using DesktopCompanion.App.Services;
using DesktopCompanion.App.ViewModels;
using DesktopCompanion.App.Views;
using DesktopCompanion.Core.Interfaces;
using DesktopCompanion.Live2D.Direct3D11;
using Microsoft.Extensions.DependencyInjection;

namespace DesktopCompanion.App;

public static class DependencyInjection
{
    public static IServiceCollection AddCompanionPresentation(this IServiceCollection services)
    {
        services.AddSingleton<ITextureImageDecoder, WpfTextureImageDecoder>();
        services.AddSingleton<IStartupRegistrationService, WindowsStartupRegistrationService>();
        services.AddSingleton<ITrayIconService, WindowsTrayIconService>();
        services.AddSingleton<IReminderAnimationPlayer, Live2DReminderAnimationPlayer>();
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<CompanionViewModel>();
        services.AddSingleton<ReminderSettingsViewModel>();
        services.AddSingleton<ReminderBubbleViewModel>();
        services.AddSingleton<MainWindow>();
        services.AddSingleton<CompanionWindow>();
        services.AddSingleton<ReminderBubbleWindow>();
        return services;
    }
}
