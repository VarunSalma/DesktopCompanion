namespace DesktopCompanion.Core.Interfaces;

/// <summary>
/// Packages sanitized support diagnostics (version metadata, SDK readiness summary, recent logs,
/// and non-sensitive settings) into a ZIP file for customer support troubleshooting.
/// Must exclude license tokens and personal secrets.
/// </summary>
public interface IDiagnosticsBundleExporter
{
    Task<DiagnosticsExportResult> ExportAsync(
        string outputZipPath,
        string? rendererStatusSummary = null,
        CancellationToken cancellationToken = default);
}

public sealed record DiagnosticsExportResult(bool Succeeded, string? OutputPath = null, string? ErrorMessage = null);
