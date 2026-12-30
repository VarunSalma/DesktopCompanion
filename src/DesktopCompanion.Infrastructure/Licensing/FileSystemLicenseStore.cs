using System.Text.Json;
using DesktopCompanion.Contracts.Characters;
using DesktopCompanion.Core.Interfaces;
using Microsoft.Extensions.Logging;

namespace DesktopCompanion.Infrastructure.Licensing;

/// <summary>
/// Persists signed entitlement records in %LOCALAPPDATA%\DesktopCompanion\entitlements.json
/// using atomic file replacement. Records are never trusted without ILicenseTokenVerifier.
/// </summary>
public sealed class FileSystemLicenseStore : ILicenseStore, IDisposable
{
    public const string FileName = "entitlements.json";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly IStoragePathProvider _pathProvider;
    private readonly ILogger<FileSystemLicenseStore> _logger;
    private readonly SemaphoreSlim _ioLock = new(1, 1);
    private bool _disposed;

    public FileSystemLicenseStore(
        IStoragePathProvider pathProvider,
        ILogger<FileSystemLicenseStore> logger)
    {
        _pathProvider = pathProvider;
        _logger = logger;
    }

    private string LicenseFilePath => Path.Combine(_pathProvider.AppDataRootDirectory, FileName);

    public async Task<IReadOnlyList<EntitlementRecordDto>> LoadAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _ioLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _pathProvider.EnsureDirectoriesExist();

            if (!File.Exists(LicenseFilePath))
            {
                return [];
            }

            await using var stream = File.OpenRead(LicenseFilePath);
            var records = await JsonSerializer
                .DeserializeAsync<List<EntitlementRecordDto>>(stream, SerializerOptions, cancellationToken)
                .ConfigureAwait(false);

            return records ?? [];
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "License store '{Path}' is corrupted; returning empty entitlement list.", LicenseFilePath);
            return [];
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task SaveAsync(
        IReadOnlyList<EntitlementRecordDto> records,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _ioLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _pathProvider.EnsureDirectoriesExist();

            var tempPath = $"{LicenseFilePath}.tmp";
            await using (var stream = File.Create(tempPath))
            {
                await JsonSerializer
                    .SerializeAsync(stream, records, SerializerOptions, cancellationToken)
                    .ConfigureAwait(false);
            }

            File.Move(tempPath, LicenseFilePath, overwrite: true);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _ioLock.Dispose();
    }
}
