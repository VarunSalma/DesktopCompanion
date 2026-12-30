using DesktopCompanion.Core.Entities;
using DesktopCompanion.Core.Enums;
using DesktopCompanion.Core.Interfaces;
using Microsoft.Extensions.Logging;

namespace DesktopCompanion.Core.Services;

/// <summary>
/// Thread-safe daily routine reminder orchestrator managing persistence, a single non-overlapping
/// background timer, duplicate-free triggering, test previews, and Done / Snooze / Dismiss actions.
/// </summary>
public sealed class ReminderService : IReminderService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(15);

    private readonly IReminderRepository _repository;
    private readonly IReminderQueueService _queueService;
    private readonly IReminderAnimationService _animationService;
    private readonly IActiveCharacterCoordinator _characterCoordinator;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ReminderService> _logger;
    private readonly SemaphoreSlim _stateLock = new(1, 1);

    private List<Reminder> _reminders = [];
    private CancellationTokenSource? _timerCts;
    private Task? _timerTask;
    private bool _initialized;
    private bool _disposed;

    public ReminderService(
        IReminderRepository repository,
        IReminderQueueService queueService,
        IReminderAnimationService animationService,
        IActiveCharacterCoordinator characterCoordinator,
        TimeProvider timeProvider,
        ILogger<ReminderService> logger)
    {
        _repository = repository;
        _queueService = queueService;
        _animationService = animationService;
        _characterCoordinator = characterCoordinator;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public IReadOnlyList<Reminder> Reminders
    {
        get
        {
            _stateLock.Wait();
            try
            {
                return _reminders.ToArray();
            }
            finally
            {
                _stateLock.Release();
            }
        }
    }

    public event EventHandler<IReadOnlyList<Reminder>>? RemindersChanged;

    public event EventHandler<ActiveReminderOccurrence>? ReminderTriggered;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        IReadOnlyList<Reminder> snapshot;
        await _stateLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var nowUtc = _timeProvider.GetUtcNow();
            var loaded = await _repository.LoadAsync(cancellationToken).ConfigureAwait(false);

            if (loaded.Count == 0)
            {
                _reminders = ReminderTypeDefinition.CreateDefaultReminders(nowUtc).ToList();
            }
            else
            {
                _reminders = EnsureBuiltInRemindersPresent(loaded, nowUtc)
                    .Select(r => ReminderScheduler.ReconcileAfterRestart(r, nowUtc))
                    .ToList();
            }

            await _repository.SaveAsync(_reminders, cancellationToken).ConfigureAwait(false);
            _initialized = true;
            snapshot = _reminders.ToArray();
        }
        finally
        {
            _stateLock.Release();
        }

        RemindersChanged?.Invoke(this, snapshot);
    }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!_initialized)
        {
            await InitializeAsync(cancellationToken).ConfigureAwait(false);
        }

        await StopAsync(cancellationToken).ConfigureAwait(false);

        var cts = new CancellationTokenSource();
        _timerCts = cts;
        _timerTask = Task.Run(() => RunTimerLoopAsync(cts.Token), cts.Token);

        // Immediately evaluate overdue snoozes / within-grace missed reminders on startup.
        await EvaluateDueRemindersAsync(cts.Token).ConfigureAwait(false);
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        var cts = _timerCts;
        var task = _timerTask;
        _timerCts = null;
        _timerTask = null;

        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
            if (task is not null)
            {
                await task.ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on shutdown.
        }
        finally
        {
            cts.Dispose();
        }
    }

    public async Task<Reminder> SaveReminderAsync(Reminder reminder, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var nowUtc = _timeProvider.GetUtcNow();
        var sanitized = reminder with
        {
            Title = string.IsNullOrWhiteSpace(reminder.Title)
                ? ReminderTypeDefinition.Get(reminder.Type).DefaultTitle
                : reminder.Title.Trim(),
            Message = string.IsNullOrWhiteSpace(reminder.Message)
                ? ReminderTypeDefinition.Get(reminder.Type).DefaultMessage
                : reminder.Message.Trim(),
            IntervalMinutes = Math.Clamp(reminder.IntervalMinutes, 1, 1440),
            SnoozedUntilUtc = null,
            NextTriggerTimeUtc = reminder.IsEnabled
                ? ReminderScheduler.CalculateNextTriggerUtc(reminder, nowUtc)
                : null
        };

        IReadOnlyList<Reminder> snapshot;
        await _stateLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var index = _reminders.FindIndex(r => string.Equals(r.Id, sanitized.Id, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                _reminders[index] = sanitized;
            }
            else
            {
                _reminders.Add(sanitized);
            }

            await _repository.SaveAsync(_reminders, cancellationToken).ConfigureAwait(false);
            snapshot = _reminders.ToArray();
        }
        finally
        {
            _stateLock.Release();
        }

        RemindersChanged?.Invoke(this, snapshot);
        return sanitized;
    }

    public async Task DeleteCustomReminderAsync(string reminderId, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        IReadOnlyList<Reminder>? snapshot = null;
        await _stateLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var index = _reminders.FindIndex(r => string.Equals(r.Id, reminderId, StringComparison.OrdinalIgnoreCase));
            if (index < 0 || !_reminders[index].IsCustom)
            {
                return;
            }

            _reminders.RemoveAt(index);
            await _repository.SaveAsync(_reminders, cancellationToken).ConfigureAwait(false);
            snapshot = _reminders.ToArray();
        }
        finally
        {
            _stateLock.Release();
        }

        if (snapshot is not null)
        {
            RemindersChanged?.Invoke(this, snapshot);
        }
    }

    public async Task SetEnabledAsync(string reminderId, bool isEnabled, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        IReadOnlyList<Reminder>? snapshot = null;
        await _stateLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var index = _reminders.FindIndex(r => string.Equals(r.Id, reminderId, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                return;
            }

            var current = _reminders[index];
            var nowUtc = _timeProvider.GetUtcNow();
            var updated = current with
            {
                IsEnabled = isEnabled,
                SnoozedUntilUtc = isEnabled ? current.SnoozedUntilUtc : null,
                NextTriggerTimeUtc = isEnabled
                    ? ReminderScheduler.CalculateNextTriggerUtc(current with { IsEnabled = true }, nowUtc)
                    : null
            };

            _reminders[index] = updated;
            await _repository.SaveAsync(_reminders, cancellationToken).ConfigureAwait(false);
            snapshot = _reminders.ToArray();
        }
        finally
        {
            _stateLock.Release();
        }

        if (snapshot is not null)
        {
            RemindersChanged?.Invoke(this, snapshot);
        }
    }

    public async Task TestReminderAsync(string reminderId, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        Reminder? target;
        await _stateLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            target = _reminders.FirstOrDefault(r => string.Equals(r.Id, reminderId, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            _stateLock.Release();
        }

        if (target is null)
        {
            return;
        }

        await TriggerOccurrenceAsync(target, isTestPreview: true, cancellationToken).ConfigureAwait(false);
    }

    public async Task CompleteCurrentAsync(CancellationToken cancellationToken = default)
    {
        var current = _queueService.Current;
        if (current is null)
        {
            return;
        }

        if (!current.IsTestPreview)
        {
            IReadOnlyList<Reminder>? snapshot = null;
            await _stateLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var index = _reminders.FindIndex(r => string.Equals(r.Id, current.Reminder.Id, StringComparison.OrdinalIgnoreCase));
                if (index >= 0)
                {
                    var reminder = _reminders[index];
                    var nowUtc = _timeProvider.GetUtcNow();
                    var updated = reminder.Recurrence == RecurrenceType.Once
                        ? reminder with { IsEnabled = false, NextTriggerTimeUtc = null, SnoozedUntilUtc = null }
                        : reminder with
                        {
                            SnoozedUntilUtc = null,
                            NextTriggerTimeUtc = ReminderScheduler.CalculateNextTriggerUtc(reminder, nowUtc, isAfterCompletion: true)
                        };

                    _reminders[index] = updated;
                    await _repository.SaveAsync(_reminders, cancellationToken).ConfigureAwait(false);
                    snapshot = _reminders.ToArray();
                }
            }
            finally
            {
                _stateLock.Release();
            }

            if (snapshot is not null)
            {
                RemindersChanged?.Invoke(this, snapshot);
            }
        }

        _queueService.CompleteCurrentAndAdvance();
    }

    public async Task SnoozeCurrentAsync(int minutes, CancellationToken cancellationToken = default)
    {
        var current = _queueService.Current;
        if (current is null)
        {
            return;
        }

        var safeMinutes = Math.Clamp(minutes, 1, 180);
        IReadOnlyList<Reminder>? snapshot = null;

        await _stateLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var index = _reminders.FindIndex(r => string.Equals(r.Id, current.Reminder.Id, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                var nowUtc = _timeProvider.GetUtcNow();
                var reminder = _reminders[index];
                var updated = reminder with
                {
                    IsEnabled = true,
                    SnoozedUntilUtc = nowUtc.AddMinutes(safeMinutes)
                };

                _reminders[index] = updated;
                await _repository.SaveAsync(_reminders, cancellationToken).ConfigureAwait(false);
                snapshot = _reminders.ToArray();
                _logger.LogInformation("Snoozed reminder '{Title}' for {Minutes} minute(s).", updated.Title, safeMinutes);
            }
        }
        finally
        {
            _stateLock.Release();
        }

        if (snapshot is not null)
        {
            RemindersChanged?.Invoke(this, snapshot);
        }

        _queueService.CompleteCurrentAndAdvance();
    }

    public Task DismissCurrentAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _queueService.CompleteCurrentAndAdvance();
        return Task.CompletedTask;
    }

    private async Task RunTimerLoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(PollInterval, _timeProvider);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                await EvaluateDueRemindersAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on shutdown.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Reminder scheduler loop encountered an unexpected error.");
        }
    }

    private async Task EvaluateDueRemindersAsync(CancellationToken cancellationToken)
    {
        List<Reminder> dueReminders = [];
        IReadOnlyList<Reminder>? updatedSnapshot = null;

        await _stateLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var nowUtc = _timeProvider.GetUtcNow();
            var dirty = false;

            for (var i = 0; i < _reminders.Count; i++)
            {
                var reminder = _reminders[i];
                if (!ReminderScheduler.IsDue(reminder, nowUtc))
                {
                    continue;
                }

                // Immediately advance schedule and clear snooze to guarantee duplicate-free firing.
                var nextUtc = reminder.Recurrence == RecurrenceType.Once
                    ? null
                    : ReminderScheduler.CalculateNextTriggerUtc(reminder, nowUtc, isAfterCompletion: true);

                var updated = reminder with
                {
                    SnoozedUntilUtc = null,
                    LastTriggeredUtc = nowUtc,
                    NextTriggerTimeUtc = nextUtc
                };

                _reminders[i] = updated;
                dueReminders.Add(updated);
                dirty = true;
            }

            if (dirty)
            {
                await _repository.SaveAsync(_reminders, cancellationToken).ConfigureAwait(false);
                updatedSnapshot = _reminders.ToArray();
            }
        }
        finally
        {
            _stateLock.Release();
        }

        if (updatedSnapshot is not null)
        {
            RemindersChanged?.Invoke(this, updatedSnapshot);
        }

        foreach (var due in dueReminders)
        {
            await TriggerOccurrenceAsync(due, isTestPreview: false, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task TriggerOccurrenceAsync(
        Reminder reminder,
        bool isTestPreview,
        CancellationToken cancellationToken)
    {
        var activeCharacter = _characterCoordinator.ActiveCharacter;
        var animationResult = await _animationService
            .PlayForReminderAsync(reminder, activeCharacter, cancellationToken)
            .ConfigureAwait(false);

        var def = ReminderTypeDefinition.Get(reminder.Type);
        var fallbackNote = animationResult.Outcome switch
        {
            ReminderAnimationOutcome.PlayedMapped => string.Empty,
            ReminderAnimationOutcome.PlayedGenericFallback => $"Motion '{animationResult.RequestedKey}' unavailable — played '{animationResult.PlayedKey}'.",
            ReminderAnimationOutcome.NoActiveCharacter => "No active character loaded.",
            _ => string.IsNullOrWhiteSpace(animationResult.RequestedKey)
                ? string.Empty
                : $"Motion '{animationResult.RequestedKey}' unavailable — staying idle."
        };

        var occurrence = new ActiveReminderOccurrence(
            reminder,
            def.Icon,
            reminder.Title,
            reminder.Message,
            animationResult.RequestedKey,
            fallbackNote,
            isTestPreview,
            _timeProvider.GetUtcNow());

        if (_queueService.Enqueue(occurrence))
        {
            _logger.LogInformation(
                "Reminder triggered: '{Title}' (test={IsTest}, animation={Outcome}).",
                reminder.Title,
                isTestPreview,
                animationResult.Outcome);
            ReminderTriggered?.Invoke(this, occurrence);
        }
    }

    private static List<Reminder> EnsureBuiltInRemindersPresent(
        IReadOnlyList<Reminder> loaded,
        DateTimeOffset nowUtc)
    {
        var list = loaded.ToList();
        var defaults = ReminderTypeDefinition.CreateDefaultReminders(nowUtc);

        foreach (var defReminder in defaults)
        {
            if (!list.Any(r => !r.IsCustom && r.Type == defReminder.Type))
            {
                list.Add(defReminder);
            }
        }

        return list;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await StopAsync().ConfigureAwait(false);
        _stateLock.Dispose();
    }
}
