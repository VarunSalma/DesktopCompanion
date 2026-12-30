using System.IO.Compression;
using System.Text.Json;
using DesktopCompanion.Core.Interfaces;
using Microsoft.Extensions.Logging;

namespace DesktopCompanion.Infrastructure.Diagnostics;

/// <summary>
/// Creates a sanitized ZIP diagnostics bundle containing system metadata, non-sensitive settings,
/// and up to 5 most recent daily log files. Explicitly excludes entitlements.json / license tokens.
/// </summary>
public sealed class ZipDiagnosticsBundleExporter : IDiagnosticsBundleExporter
{
    private const int MaxLogFiles = 5;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly IStoragePathProvider _pathProvider;
    private readonly ISettingsService _settingsService;
    private readonly IAppVersionProvider _versionProvider;
    private readonly ILogger<ZipDiagnosticsBundleExporter> _logger;

    public ZipDiagnosticsBundleExporter(
        IStoragePathProvider pathProvider,
        ISettingsService settingsService,
        IAppVersionProvider versionProvider,
        ILogger<ZipDiagnosticsBundleExporter> logger)
    {
        _pathProvider = pathProvider;
        _settingsService = settingsService;
        _versionProvider = versionProvider;
        _logger = logger;
    }

    public Task<DiagnosticsExportResult> ExportAsync(
        string outputZipPath,
        string? rendererStatusSummary = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(outputZipPath))
        {
            return Task.FromResult(new DiagnosticsExportResult(false, ErrorMessage: "Output path cannot be empty."));
        }

        try
        {
            var outputDirectory = Path.GetDirectoryName(Path.GetFullPath(outputZipPath));
            if (!string.IsNullOrEmpty(outputDirectory))
            {
                Directory.CreateDirectory(outputDirectory);
            }

            if (File.Exists(outputZipPath))
            {
                File.Delete(outputZipPath);
            }

            using var archive = ZipFile.Open(outputZipPath, ZipArchiveMode.Create);

            var systemInfo = new
            {
                _versionProvider.ApplicationName,
                _versionProvider.Version,
                _versionProvider.RuntimeDescription,
                _versionProvider.Architecture,
                ExportedAtUtc = DateTimeOffset.UtcNow,
                RendererSummary = rendererStatusSummary ?? "Unavailable",
                Settings = _settingsService.Current
            };

            var infoEntry = archive.CreateEntry("system-info.json");
            using (var infoStream = infoEntry.Open())
            {
                JsonSerializer.Serialize(infoStream, systemInfo, SerializerOptions);
            }

            if (Directory.Exists(_pathProvider.LogsDirectory))
            {
                var recentLogs = Directory
                    .GetFiles(_pathProvider.LogsDirectory, "companion-*.log")
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .Take(MaxLogFiles);

                foreach (var logPath in recentLogs)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var entryName = $"logs/{Path.GetFileName(logPath)}";
                    CopyLogSafely(archive, logPath, entryName);
                }
            }

            _logger.LogInformation("Exported diagnostics bundle to '{OutputPath}'.", outputZipPath);
            return Task.FromResult(new DiagnosticsExportResult(true, OutputPath: outputZipPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Failed to export diagnostics bundle to '{OutputPath}'.", outputZipPath);
            return Task.FromResult(new DiagnosticsExportResult(false, ErrorMessage: ex.Message));
        }
    }

    private static void CopyLogSafely(ZipArchive archive, string logPath, string entryName)
    {
        // Open with ReadWrite share so active daily log files can be archived without locking errors.
        using var source = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var entry = archive.CreateEntry(entryName);
        using var destination = entry.Open();
        source.CopyTo(destination);
    }
}
