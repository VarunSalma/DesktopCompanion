using System.Reflection;
using System.Runtime.InteropServices;
using DesktopCompanion.Core.Interfaces;

namespace DesktopCompanion.Infrastructure.Diagnostics;

/// <summary>
/// Reads version and runtime environment information from the executing entry assembly.
/// </summary>
public sealed class AssemblyAppVersionProvider : IAppVersionProvider
{
    public AssemblyAppVersionProvider()
    {
        var assembly = Assembly.GetEntryAssembly() ?? typeof(AssemblyAppVersionProvider).Assembly;
        ApplicationName = assembly.GetName().Name ?? "DesktopCompanion";
        Version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString()
            ?? "0.0.0";
        RuntimeDescription = RuntimeInformation.FrameworkDescription;
        Architecture = RuntimeInformation.ProcessArchitecture.ToString();
    }

    public string ApplicationName { get; }

    public string Version { get; }

    public string RuntimeDescription { get; }

    public string Architecture { get; }
}
