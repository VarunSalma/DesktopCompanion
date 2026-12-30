using System.Text.Json;
using DesktopCompanion.Contracts.Settings;
using DesktopCompanion.Core.Entities;
using DesktopCompanion.Core.Interfaces;
using Microsoft.Extensions.Logging;

namespace DesktopCompanion.Infrastructure.Settings;

/// <summary>
/// JSON-backed settings store using atomic file replacement to prevent corruption on unexpected shutdown.
/// </summary>
public sealed class JsonSettingsStore : ISettingsStore, IDisposable
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly IStoragePathProvider _pathProvider;
    private readonly ILogger<JsonSettingsStore> _logger;
    private readonly SemaphoreSlim _ioLock = new(1, 1);

    private bool _disposed;

    public JsonSettingsStore(
        IStoragePathProvider pathProvider,
        ILogger<JsonSettingsStore> logger)
    {
        _pathProvider = pathProvider;
        _logger = logger;
    }

    public async Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _ioLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _pathProvider.EnsureDirectoriesExist();

            if (!File.Exists(_pathProvider.SettingsFilePath))
            {
                return AppSettings.Default;
            }

            await using var stream = File.OpenRead(_pathProvider.SettingsFilePath);
            var dto = await JsonSerializer
                .DeserializeAsync<AppSettingsDto>(stream, SerializerOptions, cancellationToken)
                .ConfigureAwait(false);

            if (dto is null)
            {
                _logger.LogWarning("Settings file '{Path}' deserialized to null; using defaults.", _pathProvider.SettingsFilePath);
                return AppSettings.Default;
            }

            return new AppSettings
            {
                ActiveCharacterId = dto.ActiveCharacterId,
                AlwaysOnTop = dto.AlwaysOnTop,
                StartWithWindows = dto.StartWithWindows,
                Scale = Math.Clamp(dto.Scale, 0.25, 4.0),
                Opacity = Math.Clamp(dto.Opacity, 0.2, 1.0),
                LockPosition = dto.LockPosition,
                EnableGravityAndSnap = dto.EnableGravityAndSnap,
                ClickThroughEnabled = dto.ClickThroughEnabled,
                ShowCompanionWindow = dto.ShowCompanionWindow,
                StartMinimizedToTray = dto.StartMinimizedToTray,
                WindowLeft = dto.WindowLeft,
                WindowTop = dto.WindowTop,
                WindowWidth = Math.Clamp(dto.WindowWidth, 160, 1600),
                WindowHeight = Math.Clamp(dto.WindowHeight, 160, 1600),
                LastUpdatedUtc = dto.LastUpdatedUtc
            };
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Settings file '{Path}' is invalid JSON; falling back to defaults.", _pathProvider.SettingsFilePath);
            return AppSettings.Default;
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _ioLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _pathProvider.EnsureDirectoriesExist();

            var dto = new AppSettingsDto
            {
                SchemaVersion = 1,
                ActiveCharacterId = settings.ActiveCharacterId,
                AlwaysOnTop = settings.AlwaysOnTop,
                StartWithWindows = settings.StartWithWindows,
                Scale = Math.Clamp(settings.Scale, 0.25, 4.0),
                Opacity = Math.Clamp(settings.Opacity, 0.2, 1.0),
                LockPosition = settings.LockPosition,
                EnableGravityAndSnap = settings.EnableGravityAndSnap,
                ClickThroughEnabled = settings.ClickThroughEnabled,
                ShowCompanionWindow = settings.ShowCompanionWindow,
                StartMinimizedToTray = settings.StartMinimizedToTray,
                WindowLeft = settings.WindowLeft,
                WindowTop = settings.WindowTop,
                WindowWidth = Math.Clamp(settings.WindowWidth, 160, 1600),
                WindowHeight = Math.Clamp(settings.WindowHeight, 160, 1600),
                LastUpdatedUtc = settings.LastUpdatedUtc
            };

            var serializedBytes = JsonSerializer.SerializeToUtf8Bytes(dto, SerializerOptions);
            var targetPath = _pathProvider.SettingsFilePath;
            var tempPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";

            try
            {
                await using (var stream = new FileStream(
                    tempPath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    bufferSize: 4096,
                    useAsync: true))
                {
                    await stream.WriteAsync(serializedBytes, cancellationToken).ConfigureAwait(false);
                    await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                }

                await ReplaceFileWithRetryAsync(tempPath, targetPath, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                TryDeleteTempFile(tempPath);
                throw;
            }
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private static async Task ReplaceFileWithRetryAsync(
        string tempPath,
        string targetPath,
        CancellationToken cancellationToken)
    {
        const int maxAttempts = 6;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (File.Exists(targetPath))
                {
                    var attributes = File.GetAttributes(targetPath);
                    if ((attributes & FileAttributes.ReadOnly) != 0)
                    {
                        File.SetAttributes(targetPath, attributes & ~FileAttributes.ReadOnly);
                    }
                }

                File.Move(tempPath, targetPath, overwrite: true);
                return;
            }
            catch (Exception ex) when (attempt < maxAttempts && ex is UnauthorizedAccessException or IOException)
            {
                await Task.Delay(attempt * 25, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static void TryDeleteTempFile(string tempPath)
    {
        try
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
        catch
        {
            // Best-effort cleanup of abandoned temp file.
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
