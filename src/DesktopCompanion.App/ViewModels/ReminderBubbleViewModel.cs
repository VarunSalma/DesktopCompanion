using System.Windows;
using System.Windows.Input;
using DesktopCompanion.App.Mvvm;
using DesktopCompanion.Core.Interfaces;
using Microsoft.Extensions.Logging;

namespace DesktopCompanion.App.ViewModels;

/// <summary>
/// View model driving the floating WPF reminder speech bubble window.
/// </summary>
public sealed class ReminderBubbleViewModel : ObservableObject, IDisposable
{
    private readonly IReminderService _reminderService;
    private readonly IReminderQueueService _queueService;
    private readonly ILogger<ReminderBubbleViewModel> _logger;

    private bool _hasActiveReminder;
    private string _icon = "🔔";
    private string _title = string.Empty;
    private string _message = string.Empty;
    private string _fallbackNote = string.Empty;
    private string _queueBadgeText = string.Empty;
    private bool _isTestPreview;
    private bool _disposed;

    public ReminderBubbleViewModel(
        IReminderService reminderService,
        IReminderQueueService queueService,
        ILogger<ReminderBubbleViewModel> logger)
    {
        _reminderService = reminderService;
        _queueService = queueService;
        _logger = logger;

        DoneCommand = new AsyncRelayCommand(() => _reminderService.CompleteCurrentAsync(), () => HasActiveReminder, HandleError);
        Snooze5Command = new AsyncRelayCommand(() => _reminderService.SnoozeCurrentAsync(5), () => HasActiveReminder, HandleError);
        Snooze10Command = new AsyncRelayCommand(() => _reminderService.SnoozeCurrentAsync(10), () => HasActiveReminder, HandleError);
        Snooze15Command = new AsyncRelayCommand(() => _reminderService.SnoozeCurrentAsync(15), () => HasActiveReminder, HandleError);
        DismissCommand = new AsyncRelayCommand(() => _reminderService.DismissCurrentAsync(), () => HasActiveReminder, HandleError);

        _queueService.QueueChanged += OnQueueChanged;
        ApplyCurrentOccurrence();
    }

    public ICommand DoneCommand { get; }

    public ICommand Snooze5Command { get; }

    public ICommand Snooze10Command { get; }

    public ICommand Snooze15Command { get; }

    public ICommand DismissCommand { get; }

    public bool HasActiveReminder
    {
        get => _hasActiveReminder;
        private set
        {
            if (SetProperty(ref _hasActiveReminder, value))
            {
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    public string Icon
    {
        get => _icon;
        private set => SetProperty(ref _icon, value);
    }

    public string Title
    {
        get => _title;
        private set => SetProperty(ref _title, value);
    }

    public string Message
    {
        get => _message;
        private set => SetProperty(ref _message, value);
    }

    public string FallbackNote
    {
        get => _fallbackNote;
        private set
        {
            if (SetProperty(ref _fallbackNote, value))
            {
                OnPropertyChanged(nameof(HasFallbackNote));
            }
        }
    }

    public bool HasFallbackNote => !string.IsNullOrWhiteSpace(_fallbackNote);

    public string QueueBadgeText
    {
        get => _queueBadgeText;
        private set
        {
            if (SetProperty(ref _queueBadgeText, value))
            {
                OnPropertyChanged(nameof(HasQueuedMore));
            }
        }
    }

    public bool HasQueuedMore => !string.IsNullOrWhiteSpace(_queueBadgeText);

    public bool IsTestPreview
    {
        get => _isTestPreview;
        private set => SetProperty(ref _isTestPreview, value);
    }

    private void OnQueueChanged(object? sender, EventArgs e)
    {
        RunOnUiThread(ApplyCurrentOccurrence);
    }

    private void ApplyCurrentOccurrence()
    {
        var current = _queueService.Current;
        if (current is null)
        {
            HasActiveReminder = false;
            Icon = "🔔";
            Title = string.Empty;
            Message = string.Empty;
            FallbackNote = string.Empty;
            QueueBadgeText = string.Empty;
            IsTestPreview = false;
            return;
        }

        Icon = current.DisplayIcon;
        Title = current.DisplayTitle;
        Message = current.DisplayMessage;
        FallbackNote = current.AnimationFallbackNote;
        IsTestPreview = current.IsTestPreview;

        var pending = _queueService.PendingCount;
        QueueBadgeText = pending > 0 ? $"+{pending} queued" : string.Empty;
        HasActiveReminder = true;
    }

    private static void RunOnUiThread(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.Invoke(action);
        }
        else
        {
            action();
        }
    }

    private void HandleError(Exception ex)
    {
        _logger.LogError(ex, "Reminder bubble action failed.");
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _queueService.QueueChanged -= OnQueueChanged;
    }
}
