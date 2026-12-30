using DesktopCompanion.Core.Interfaces;
using DesktopCompanion.Core.Services;
using Microsoft.Extensions.DependencyInjection;

namespace DesktopCompanion.Core;

public static class DependencyInjection
{
    /// <summary>
    /// Registers domain orchestration services. Infrastructure and Live2D adapters must be registered separately.
    /// </summary>
    public static IServiceCollection AddCompanionCore(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<ISettingsService, SettingsService>();
        services.AddSingleton<ILicenseTokenVerifier, UnconfiguredLicenseTokenVerifier>();
        services.AddSingleton<ICharacterEntitlementService, LicenseAwareCharacterEntitlementService>();
        services.AddSingleton<IActiveCharacterCoordinator, ActiveCharacterCoordinator>();
        services.AddSingleton<IReminderQueueService, ReminderQueueService>();
        services.AddSingleton<IReminderAnimationService, ReminderAnimationService>();
        services.AddSingleton<IReminderService, ReminderService>();
        return services;
    }
}
