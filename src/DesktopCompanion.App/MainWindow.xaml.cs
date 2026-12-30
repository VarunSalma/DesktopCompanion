using System.ComponentModel;
using System.Windows;
using DesktopCompanion.App.ViewModels;

namespace DesktopCompanion.App;

/// <summary>
/// Control panel window. Minimizes/hides to the system tray when closed by the user
/// unless the application itself initiated shutdown.
/// </summary>
public partial class MainWindow : Window
{
    public MainWindow(MainViewModel viewModel, ReminderSettingsViewModel reminderSettingsViewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        ReminderSettingsTab.DataContext = reminderSettingsViewModel;
    }

    public bool AllowShutdownClose { get; set; }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowShutdownClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        base.OnClosing(e);
    }
}
