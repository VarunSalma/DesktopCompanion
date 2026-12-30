using System.Reflection;
using System.Runtime.InteropServices;

namespace DesktopCompanion.Live2D.Interop;

/// <summary>
/// Resolves Live2DCubismCore.dll from the configured external live2d/ folder
/// without modifying system PATH or copying binaries into System32.
/// </summary>
public static class CubismLibraryResolver
{
    private static readonly object SyncLock = new();
    private static bool _registered;
    private static string? _configuredDirectory;

    public static void Configure(string nativeLibraryDirectory)
    {
        lock (SyncLock)
        {
            _configuredDirectory = nativeLibraryDirectory;

            if (_registered)
            {
                return;
            }

            NativeLibrary.SetDllImportResolver(typeof(CubismCoreNative).Assembly, Resolve);
            _registered = true;
        }
    }

    private static nint Resolve(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!string.Equals(libraryName, CubismCoreNative.LibraryName, StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        var directory = _configuredDirectory;
        if (!string.IsNullOrWhiteSpace(directory))
        {
            var fullPath = Path.Combine(directory, Live2DSdkProbe.ExpectedWindowsCoreLibraryName);
            if (File.Exists(fullPath) && NativeLibrary.TryLoad(fullPath, out var handle))
            {
                return handle;
            }
        }

        return 0;
    }
}
