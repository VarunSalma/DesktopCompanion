using System.Globalization;
using System.Text.Json;
using DesktopCompanion.Contracts.Reminders;
using DesktopCompanion.Core.Entities;
using DesktopCompanion.Core.Enums;
using DesktopCompanion.Core.Interfaces;
using Microsoft.Extensions.Logging;

namespace DesktopCompanion.Infrastructure.Reminders;

/// <summary>
/// Persists daily routine reminders to %LOCALAPPDATA%\DesktopCompanion\reminders.json
/// using atomic temp-file replacement to prevent corruption on unexpected shutdown.
/// </summary>
public sealed class JsonReminderRepository : IReminderRepository, IDisposable
{
    public const string RemindersFileName = "reminders.json";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly IStoragePathProvider _pathProvider;
    private readonly ILogger<JsonReminderRepository> _logger;
    private readonly SemaphoreSlim _ioLock = new(1, 1);

    private bool _disposed;

    public JsonReminderRepository(
        IStoragePathProvider pathProvider,
        ILogger<JsonReminderRepository> logger)
    {
        _pathProvider = pathProvider;
        _logger = logger;
    }

    public string RemindersFilePath => Path.Combine(_pathProvider.AppDataRootDirectory, RemindersFileName);

    public async Task<IReadOnlyList<Reminder>> LoadAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _ioLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _pathProvider.EnsureDirectoriesExist();

            var filePath = RemindersFilePath;
            if (!File.Exists(filePath))
            {
                return [];
            }

            await using var stream = File.OpenRead(filePath);
            var store = await JsonSerializer
                .DeserializeAsync<ReminderStoreDto>(stream, SerializerOptions, cancellationToken)
                .ConfigureAwait(false);

            if (store?.Reminders is null || store.Reminders.Count == 0)
            {
                return [];
            }

            var result = new List<Reminder>(store.Reminders.Count);
            foreach (var dto in store.Reminders)
            {
                if (string.IsNullOrWhiteSpace(dto.Id))
                {
                    continue;
                }

                result.Add(MapFromDto(dto));
            }

            return result;
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(
                ex,
                "Reminders file '{Path}' contains invalid JSON; falling back to default routine.",
                RemindersFilePath);
            return [];
        }
        catch (IOException ex)
        {
            _logger.LogWarning(
                ex,
                "Failed to read reminders file '{Path}'; falling back to default routine.",
                RemindersFilePath);
            return [];
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task SaveAsync(IReadOnlyList<Reminder> reminders, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _ioLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _pathProvider.EnsureDirectoriesExist();

            var store = new ReminderStoreDto
            {
                SchemaVersion = 1,
                LastUpdatedUtc = DateTimeOffset.UtcNow,
                Reminders = reminders.Select(MapToDto).ToList()
            };

            var serializedBytes = JsonSerializer.SerializeToUtf8Bytes(store, SerializerOptions);
            var targetPath = RemindersFilePath;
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

    private static Reminder MapFromDto(ReminderDto dto)
    {
        var type = Enum.TryParse<ReminderType>(dto.Type, ignoreCase: true, out var parsedType)
            ? parsedType
            : ReminderType.Custom;

        var recurrence = Enum.TryParse<RecurrenceType>(dto.Recurrence, ignoreCase: true, out var parsedRecurrence)
            ? parsedRecurrence
            : RecurrenceType.Daily;

        var scheduledTime = ParseTime(dto.ScheduledTime, ReminderTypeDefinition.Get(type).DefaultScheduledTime);

        var daysOfWeek = dto.DaysOfWeek is { Count: > 0 }
            ? dto.DaysOfWeek
                .Select(d => Enum.TryParse<DayOfWeek>(d, ignoreCase: true, out var day) ? (DayOfWeek?)day : null)
                .Where(d => d.HasValue)
                .Select(d => d!.Value)
                .Distinct()
                .ToArray()
            : Array.Empty<DayOfWeek>();

        return new Reminder
        {
            Id = dto.Id.Trim(),
            Type = type,
            Title = string.IsNullOrWhiteSpace(dto.Title)
                ? ReminderTypeDefinition.Get(type).DefaultTitle
                : dto.Title.Trim(),
            Message = dto.Message ?? string.Empty,
            ScheduledTime = scheduledTime,
            Recurrence = recurrence,
            DaysOfWeek = daysOfWeek,
            IntervalMinutes = Math.Clamp(dto.IntervalMinutes, 1, 1440),
            IsEnabled = dto.IsEnabled,
            IsCustom = dto.IsCustom,
            CustomAnimationKey = string.IsNullOrWhiteSpace(dto.CustomAnimationKey)
                ? null
                : dto.CustomAnimationKey.Trim(),
            NextTriggerTimeUtc = dto.NextTriggerTimeUtc,
            SnoozedUntilUtc = dto.SnoozedUntilUtc,
            LastTriggeredUtc = dto.LastTriggeredUtc
        };
    }

    private static ReminderDto MapToDto(Reminder reminder) =>
        new()
        {
            Id = reminder.Id,
            Type = reminder.Type.ToString(),
            Title = reminder.Title,
            Message = reminder.Message,
            ScheduledTime = reminder.ScheduledTime.ToString("HH:mm", CultureInfo.InvariantCulture),
            Recurrence = reminder.Recurrence.ToString(),
            DaysOfWeek = reminder.DaysOfWeek.Count > 0
                ? reminder.DaysOfWeek.Select(d => d.ToString()).ToList()
                : null,
            IntervalMinutes = Math.Clamp(reminder.IntervalMinutes, 1, 1440),
            IsEnabled = reminder.IsEnabled,
            IsCustom = reminder.IsCustom,
            CustomAnimationKey = reminder.CustomAnimationKey,
            NextTriggerTimeUtc = reminder.NextTriggerTimeUtc,
            SnoozedUntilUtc = reminder.SnoozedUntilUtc,
            LastTriggeredUtc = reminder.LastTriggeredUtc
        };

    private static TimeOnly ParseTime(string? value, TimeOnly fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        if (TimeOnly.TryParseExact(value.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var exact))
        {
            return exact;
        }

        if (TimeOnly.TryParse(value.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            return parsed;
        }

        return fallback;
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
