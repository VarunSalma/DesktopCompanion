using DesktopCompanion.Core.Interfaces;
using DesktopCompanion.Infrastructure.Characters;
using DesktopCompanion.Infrastructure.Diagnostics;
using DesktopCompanion.Infrastructure.Licensing;
using DesktopCompanion.Infrastructure.Reminders;
using DesktopCompanion.Infrastructure.Settings;
using DesktopCompanion.Infrastructure.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace DesktopCompanion.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// Registers filesystem storage, settings, RSA-PSS license verification, diagnostics export,
    /// and external character pack management services.
    /// </summary>
    public static IServiceCollection AddCompanionInfrastructure(
        this IServiceCollection services,
        Action<LicenseVerifierOptions>? configureLicensing = null)
    {
        services.AddOptions<LicenseVerifierOptions>();
        if (configureLicensing is not null)
        {
            services.Configure<LicenseVerifierOptions>(configureLicensing);
        }

        services.AddSingleton<IStoragePathProvider, WindowsStoragePathProvider>();
        services.AddSingleton<IAppVersionProvider, AssemblyAppVersionProvider>();
        services.AddSingleton<ISettingsStore, JsonSettingsStore>();
        services.AddSingleton<IReminderRepository, JsonReminderRepository>();
        services.AddSingleton<ILicenseStore, FileSystemLicenseStore>();
        services.AddSingleton<ILicenseTokenVerifier, RsaLicenseTokenVerifier>();
        services.AddSingleton<ILicenseImportService, FileSystemLicenseImportService>();
        services.AddSingleton<ICharacterPackValidator, FileSystemCharacterPackValidator>();
        services.AddSingleton<ICharacterCatalogService, FileSystemCharacterCatalogService>();
        services.AddSingleton<ICharacterPackInstaller, FileSystemCharacterPackInstaller>();
        services.AddSingleton<ICharacterPackUninstaller, FileSystemCharacterPackUninstaller>();
        services.AddSingleton<IDiagnosticsBundleExporter, ZipDiagnosticsBundleExporter>();
        return services;
    }
}
