using DesktopCompanion.Core.Interfaces;

namespace DesktopCompanion.Core.Services;

/// <summary>
/// Thread-safe FIFO reminder queue that deduplicates by reminder ID so overlapping
/// speech bubbles and duplicate triggers never occur.
/// </summary>
public sealed class ReminderQueueService : IReminderQueueService
{
    private readonly object _sync = new();
    private readonly Queue<ActiveReminderOccurrence> _queue = new();
    private ActiveReminderOccurrence? _current;

    public ActiveReminderOccurrence? Current
    {
        get
        {
            lock (_sync)
            {
                return _current;
            }
        }
    }

    public int PendingCount
    {
        get
        {
            lock (_sync)
            {
                return _queue.Count;
            }
        }
    }

    public event EventHandler? QueueChanged;

    public bool Enqueue(ActiveReminderOccurrence occurrence)
    {
        var changed = false;
        lock (_sync)
        {
            if (_current is not null &&
                string.Equals(_current.Reminder.Id, occurrence.Reminder.Id, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (_queue.Any(item => string.Equals(item.Reminder.Id, occurrence.Reminder.Id, StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }

            if (_current is null)
            {
                _current = occurrence;
            }
            else
            {
                _queue.Enqueue(occurrence);
            }

            changed = true;
        }

        if (changed)
        {
            QueueChanged?.Invoke(this, EventArgs.Empty);
        }

        return changed;
    }

    public ActiveReminderOccurrence? CompleteCurrentAndAdvance()
    {
        ActiveReminderOccurrence? next;
        lock (_sync)
        {
            _current = _queue.Count > 0 ? _queue.Dequeue() : null;
            next = _current;
        }

        QueueChanged?.Invoke(this, EventArgs.Empty);
        return next;
    }

    public void Clear()
    {
        var hadItems = false;
        lock (_sync)
        {
            if (_current is not null || _queue.Count > 0)
            {
                _current = null;
                _queue.Clear();
                hadItems = true;
            }
        }

        if (hadItems)
        {
            QueueChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
