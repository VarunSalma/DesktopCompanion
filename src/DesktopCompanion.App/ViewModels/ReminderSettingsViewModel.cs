using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using DesktopCompanion.App.Mvvm;
using DesktopCompanion.Core.Entities;
using DesktopCompanion.Core.Enums;
using DesktopCompanion.Core.Interfaces;
using Microsoft.Extensions.Logging;

namespace DesktopCompanion.App.ViewModels;

/// <summary>
/// Row wrapper for displaying a reminder inside the Daily Routine settings list.
/// </summary>
public sealed class ReminderListItemViewModel : ObservableObject
{
    private readonly Action<string, bool> _onToggleEnabled;
    private bool _isEnabled;
    private bool _suppressToggle;

    public ReminderListItemViewModel(Reminder reminder, Action<string, bool> onToggleEnabled)
    {
        _onToggleEnabled = onToggleEnabled;
        Reminder = reminder;
        _isEnabled = reminder.IsEnabled;
    }

    public Reminder Reminder { get; private set; }

    public string Id => Reminder.Id;

    public string Icon => ReminderTypeDefinition.Get(Reminder.Type).Icon;

    public string Title => Reminder.Title;

    public bool IsCustom => Reminder.IsCustom;

    public string ScheduleSummary => Reminder.Recurrence switch
    {
        RecurrenceType.Interval => $"Every {Reminder.IntervalMinutes} min",
        RecurrenceType.Once => $"Once at {Reminder.ScheduledTime:HH:mm}",
        RecurrenceType.Weekly => $"Weekly · {Reminder.ScheduledTime:HH:mm}",
        _ => $"Daily · {Reminder.ScheduledTime:HH:mm}"
    };

    public string NextTriggerSummary
    {
        get
        {
            if (!Reminder.IsEnabled)
            {
                return "Disabled";
            }

            var effective = Reminder.EffectiveTriggerTimeUtc;
            if (!effective.HasValue)
            {
                return "Unscheduled";
            }

            var local = effective.Value.ToLocalTime();
            var suffix = Reminder.SnoozedUntilUtc.HasValue ? " (snoozed)" : string.Empty;
            return $"Next: {local:ddd HH:mm}{suffix}";
        }
    }

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (SetProperty(ref _isEnabled, value) && !_suppressToggle)
            {
                _onToggleEnabled(Id, value);
            }
        }
    }

    public void UpdateFrom(Reminder reminder)
    {
        Reminder = reminder;
        _suppressToggle = true;
        try
        {
            IsEnabled = reminder.IsEnabled;
        }
        finally
        {
            _suppressToggle = false;
        }

        OnPropertyChanged(nameof(Icon));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(IsCustom));
        OnPropertyChanged(nameof(ScheduleSummary));
        OnPropertyChanged(nameof(NextTriggerSummary));
    }
}

/// <summary>
/// View model for the Daily Routine settings tab: lists built-in & custom reminders,
/// edits schedules/messages, creates/deletes custom reminders, and fires test previews.
/// </summary>
public sealed class ReminderSettingsViewModel : ObservableObject, IDisposable
{
    private readonly IReminderService _reminderService;
    private readonly ILogger<ReminderSettingsViewModel> _logger;

    private ReminderListItemViewModel? _selectedReminder;
    private bool _isCreatingNew;
    private string _editTitle = string.Empty;
    private string _editMessage = string.Empty;
    private ReminderType _editType = ReminderType.CoffeeTime;
    private string _editTimeText = "10:30";
    private RecurrenceType _editRecurrence = RecurrenceType.Daily;
    private string _editIntervalMinutesText = "60";
    private string _editCustomAnimationKey = string.Empty;
    private bool _dayMon = true;
    private bool _dayTue = true;
    private bool _dayWed = true;
    private bool _dayThu = true;
    private bool _dayFri = true;
    private bool _daySat;
    private bool _daySun;
    private string _statusMessage = "Select a reminder to edit or preview.";
    private bool _disposed;

    public ReminderSettingsViewModel(
        IReminderService reminderService,
        ILogger<ReminderSettingsViewModel> logger)
    {
        _reminderService = reminderService;
        _logger = logger;

        Reminders = [];
        RecurrenceOptions = Enum.GetValues<RecurrenceType>();
        ReminderTypeOptions = Enum.GetValues<ReminderType>();

        NewCustomCommand = new RelayCommand(BeginCreateCustom);
        SaveCommand = new AsyncRelayCommand(SaveAsync, () => _isCreatingNew || SelectedReminder is not null, HandleError);
        DeleteCustomCommand = new AsyncRelayCommand(
            DeleteSelectedCustomAsync,
            () => !_isCreatingNew && SelectedReminder is { IsCustom: true },
            HandleError);
        TestReminderCommand = new AsyncRelayCommand(
            TestSelectedAsync,
            () => !_isCreatingNew && SelectedReminder is not null,
            HandleError);

        _reminderService.RemindersChanged += OnRemindersChanged;
        ApplyReminderList(_reminderService.Reminders);
    }

    public ObservableCollection<ReminderListItemViewModel> Reminders { get; }

    public IReadOnlyList<RecurrenceType> RecurrenceOptions { get; }

    public IReadOnlyList<ReminderType> ReminderTypeOptions { get; }

    public ICommand NewCustomCommand { get; }

    public ICommand SaveCommand { get; }

    public ICommand DeleteCustomCommand { get; }

    public ICommand TestReminderCommand { get; }

    public ReminderListItemViewModel? SelectedReminder
    {
        get => _selectedReminder;
        set
        {
            if (SetProperty(ref _selectedReminder, value))
            {
                if (value is not null)
                {
                    _isCreatingNew = false;
                    OnPropertyChanged(nameof(IsCreatingNew));
                    LoadEditorFromReminder(value.Reminder);
                }

                OnPropertyChanged(nameof(EditorHeader));
                OnPropertyChanged(nameof(CanEditType));
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    public bool IsCreatingNew => _isCreatingNew;

    public string EditorHeader => _isCreatingNew
        ? "New Custom Reminder"
        : SelectedReminder is null
            ? "Reminder Details"
            : $"{SelectedReminder.Icon}  {SelectedReminder.Title}";

    public bool CanEditType => _isCreatingNew || (SelectedReminder?.IsCustom ?? false);

    public string EditTitle
    {
        get => _editTitle;
        set => SetProperty(ref _editTitle, value);
    }

    public string EditMessage
    {
        get => _editMessage;
        set => SetProperty(ref _editMessage, value);
    }

    public ReminderType EditType
    {
        get => _editType;
        set => SetProperty(ref _editType, value);
    }

    public string EditTimeText
    {
        get => _editTimeText;
        set => SetProperty(ref _editTimeText, value);
    }

    public RecurrenceType EditRecurrence
    {
        get => _editRecurrence;
        set
        {
            if (SetProperty(ref _editRecurrence, value))
            {
                OnPropertyChanged(nameof(ShowTimeField));
                OnPropertyChanged(nameof(ShowIntervalField));
                OnPropertyChanged(nameof(ShowWeekdayFields));
            }
        }
    }

    public bool ShowTimeField => _editRecurrence != RecurrenceType.Interval;

    public bool ShowIntervalField => _editRecurrence == RecurrenceType.Interval;

    public bool ShowWeekdayFields => _editRecurrence == RecurrenceType.Weekly;

    public string EditIntervalMinutesText
    {
        get => _editIntervalMinutesText;
        set => SetProperty(ref _editIntervalMinutesText, value);
    }

    public string EditCustomAnimationKey
    {
        get => _editCustomAnimationKey;
        set => SetProperty(ref _editCustomAnimationKey, value);
    }

    public bool DayMon { get => _dayMon; set => SetProperty(ref _dayMon, value); }
    public bool DayTue { get => _dayTue; set => SetProperty(ref _dayTue, value); }
    public bool DayWed { get => _dayWed; set => SetProperty(ref _dayWed, value); }
    public bool DayThu { get => _dayThu; set => SetProperty(ref _dayThu, value); }
    public bool DayFri { get => _dayFri; set => SetProperty(ref _dayFri, value); }
    public bool DaySat { get => _daySat; set => SetProperty(ref _daySat, value); }
    public bool DaySun { get => _daySun; set => SetProperty(ref _daySun, value); }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    private void BeginCreateCustom()
    {
        _isCreatingNew = true;
        OnPropertyChanged(nameof(IsCreatingNew));
        OnPropertyChanged(nameof(EditorHeader));
        OnPropertyChanged(nameof(CanEditType));

        EditType = ReminderType.Custom;
        EditTitle = string.Empty;
        EditMessage = string.Empty;
        EditTimeText = DateTime.Now.AddMinutes(15).ToString("HH:mm", CultureInfo.InvariantCulture);
        EditRecurrence = RecurrenceType.Daily;
        EditIntervalMinutesText = "60";
        EditCustomAnimationKey = string.Empty;
        DayMon = DayTue = DayWed = DayThu = DayFri = true;
        DaySat = DaySun = false;
        StatusMessage = "Fill in details and click Save to create a custom reminder.";
        CommandManager.InvalidateRequerySuggested();
    }

    private async Task SaveAsync()
    {
        var time = new TimeOnly(9, 0);
        if (EditRecurrence != RecurrenceType.Interval && !TryParseTime(EditTimeText, out time))
        {
            StatusMessage = "Enter time in 24-hour HH:mm format (for example, 10:30 or 15:45).";
            return;
        }

        var intervalMinutes = 60;
        if (EditRecurrence == RecurrenceType.Interval)
        {
            if (!int.TryParse(EditIntervalMinutesText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out intervalMinutes)
                || intervalMinutes < 1
                || intervalMinutes > 1440)
            {
                StatusMessage = "Interval must be a whole number between 1 and 1440 minutes.";
                return;
            }
        }

        var selectedDays = CollectSelectedDays();
        var isNew = _isCreatingNew || SelectedReminder is null;
        var existing = isNew ? null : SelectedReminder!.Reminder;

        var reminder = new Reminder
        {
            Id = existing?.Id ?? $"custom.{Guid.NewGuid():N}",
            Type = existing is { IsCustom: false } ? existing.Type : EditType,
            Title = EditTitle.Trim(),
            Message = EditMessage.Trim(),
            ScheduledTime = time,
            Recurrence = EditRecurrence,
            DaysOfWeek = EditRecurrence == RecurrenceType.Weekly ? selectedDays : [],
            IntervalMinutes = intervalMinutes,
            IsEnabled = existing?.IsEnabled ?? true,
            IsCustom = existing?.IsCustom ?? true,
            CustomAnimationKey = string.IsNullOrWhiteSpace(EditCustomAnimationKey)
                ? null
                : EditCustomAnimationKey.Trim()
        };

        var saved = await _reminderService.SaveReminderAsync(reminder);
        _isCreatingNew = false;
        OnPropertyChanged(nameof(IsCreatingNew));
        OnPropertyChanged(nameof(CanEditType));

        var item = Reminders.FirstOrDefault(r => string.Equals(r.Id, saved.Id, StringComparison.OrdinalIgnoreCase));
        if (item is not null)
        {
            SelectedReminder = item;
        }

        StatusMessage = $"Saved '{saved.Title}'.";
        CommandManager.InvalidateRequerySuggested();
    }

    private async Task DeleteSelectedCustomAsync()
    {
        if (SelectedReminder is not { IsCustom: true } target)
        {
            return;
        }

        var confirm = MessageBox.Show(
            $"Delete custom reminder '{target.Title}'?",
            "Delete Reminder",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        await _reminderService.DeleteCustomReminderAsync(target.Id);
        StatusMessage = $"Deleted '{target.Title}'.";
    }

    private async Task TestSelectedAsync()
    {
        if (SelectedReminder is null)
        {
            return;
        }

        await _reminderService.TestReminderAsync(SelectedReminder.Id);
        StatusMessage = $"Previewed '{SelectedReminder.Title}'.";
    }

    private void OnToggleReminderEnabled(string reminderId, bool isEnabled)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await _reminderService.SetEnabledAsync(reminderId, isEnabled).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to toggle reminder '{ReminderId}'.", reminderId);
                RunOnUiThread(() => StatusMessage = $"Failed to update reminder: {ex.Message}");
            }
        });
    }

    private void OnRemindersChanged(object? sender, IReadOnlyList<Reminder> reminders)
    {
        RunOnUiThread(() => ApplyReminderList(reminders));
    }

    private void ApplyReminderList(IReadOnlyList<Reminder> reminders)
    {
        var previousId = _selectedReminder?.Id;
        var ordered = reminders
            .OrderBy(r => r.IsCustom)
            .ThenBy(r => r.ScheduledTime)
            .ThenBy(r => r.Title, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        Reminders.Clear();
        foreach (var reminder in ordered)
        {
            Reminders.Add(new ReminderListItemViewModel(reminder, OnToggleReminderEnabled));
        }

        if (!_isCreatingNew)
        {
            var match = previousId is not null
                ? Reminders.FirstOrDefault(r => string.Equals(r.Id, previousId, StringComparison.OrdinalIgnoreCase))
                : null;
            SelectedReminder = match ?? Reminders.FirstOrDefault();
        }
    }

    private void LoadEditorFromReminder(Reminder reminder)
    {
        EditType = reminder.Type;
        EditTitle = reminder.Title;
        EditMessage = reminder.Message;
        EditTimeText = reminder.ScheduledTime.ToString("HH:mm", CultureInfo.InvariantCulture);
        EditRecurrence = reminder.Recurrence;
        EditIntervalMinutesText = reminder.IntervalMinutes.ToString(CultureInfo.InvariantCulture);
        EditCustomAnimationKey = reminder.CustomAnimationKey ?? string.Empty;

        var days = reminder.DaysOfWeek.Count > 0
            ? reminder.DaysOfWeek
            : [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];

        DayMon = days.Contains(DayOfWeek.Monday);
        DayTue = days.Contains(DayOfWeek.Tuesday);
        DayWed = days.Contains(DayOfWeek.Wednesday);
        DayThu = days.Contains(DayOfWeek.Thursday);
        DayFri = days.Contains(DayOfWeek.Friday);
        DaySat = days.Contains(DayOfWeek.Saturday);
        DaySun = days.Contains(DayOfWeek.Sunday);
    }

    private IReadOnlyList<DayOfWeek> CollectSelectedDays()
    {
        var list = new List<DayOfWeek>(7);
        if (DayMon) list.Add(DayOfWeek.Monday);
        if (DayTue) list.Add(DayOfWeek.Tuesday);
        if (DayWed) list.Add(DayOfWeek.Wednesday);
        if (DayThu) list.Add(DayOfWeek.Thursday);
        if (DayFri) list.Add(DayOfWeek.Friday);
        if (DaySat) list.Add(DayOfWeek.Saturday);
        if (DaySun) list.Add(DayOfWeek.Sunday);
        return list.Count > 0
            ? list
            : [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];
    }

    private static bool TryParseTime(string input, out TimeOnly time)
    {
        var trimmed = input.Trim();
        return TimeOnly.TryParseExact(trimmed, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out time)
            || TimeOnly.TryParseExact(trimmed, "H:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out time);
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
        _logger.LogError(ex, "Reminder settings action failed.");
        StatusMessage = ex.Message;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _reminderService.RemindersChanged -= OnRemindersChanged;
    }
}
