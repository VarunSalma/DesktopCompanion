using System.Windows;
using DesktopCompanion.App.Platform;
using DesktopCompanion.App.Services;
using DesktopCompanion.App.ViewModels;
using DesktopCompanion.App.Views;
using DesktopCompanion.Core;
using DesktopCompanion.Core.Interfaces;
using DesktopCompanion.Infrastructure;
using DesktopCompanion.Infrastructure.Logging;
using DesktopCompanion.Live2D;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DesktopCompanion.App;

/// <summary>
/// WPF composition root managing single-instance startup, DI, logging,
/// system tray lifetime, overlay window, and clean shutdown.
/// </summary>
public partial class App : Application
{
    private SingleInstanceGuard? _singleInstanceGuard;
    private IHost? _host;
    private ITrayIconService? _trayIconService;
    private MainWindow? _mainWindow;
    private CompanionWindow? _companionWindow;
    private ReminderBubbleWindow? _reminderBubbleWindow;
    private IReminderQueueService? _reminderQueueService;
    private IReminderService? _reminderService;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        _singleInstanceGuard = new SingleInstanceGuard();
        if (!_singleInstanceGuard.IsPrimaryInstance)
        {
            _singleInstanceGuard.SignalPrimaryInstance();
            Shutdown(0);
            return;
        }

        try
        {
            var builder = Host.CreateApplicationBuilder(e.Args);

            builder.Services
                .AddCompanionCore()
                .AddCompanionInfrastructure()
                .AddCompanionLive2D()
                .AddCompanionPresentation();

            builder.Logging.ClearProviders();
            builder.Logging.AddDebug();
            builder.Logging.SetMinimumLevel(LogLevel.Information);

            builder.Services.AddSingleton<ILoggerProvider>(sp =>
                new DailyFileLoggerProvider(
                    sp.GetRequiredService<IStoragePathProvider>(),
                    LogLevel.Information));

            _host = builder.Build();
            await _host.StartAsync();

            var settingsService = _host.Services.GetRequiredService<ISettingsService>();
            var settings = await settingsService.LoadAsync();

            _trayIconService = _host.Services.GetRequiredService<ITrayIconService>();
            _trayIconService.ShowControlPanelRequested += OnShowControlPanelRequested;
            _trayIconService.ExitRequested += OnExitRequested;
            _trayIconService.Initialize();

            _mainWindow = _host.Services.GetRequiredService<MainWindow>();
            MainWindow = _mainWindow;

            _companionWindow = _host.Services.GetRequiredService<CompanionWindow>();
            _companionWindow.OpenControlPanelRequested += OnShowControlPanelRequested;
            _companionWindow.ExitRequested += OnExitRequested;

            if (settings.ShowCompanionWindow)
            {
                _companionWindow.Show();
            }

            _singleInstanceGuard.StartListening(() => OnShowControlPanelRequested(this, EventArgs.Empty));

            var launchMinimized = e.Args.Any(arg => string.Equals(
                arg,
                WindowsStartupRegistrationService.MinimizedArgument,
                StringComparison.OrdinalIgnoreCase));

            if (!launchMinimized)
            {
                _mainWindow.Show();
                _mainWindow.Activate();
            }

            var mainViewModel = _host.Services.GetRequiredService<MainViewModel>();
            _companionWindow.ThumbnailCaptured += (_, characterId) =>
                mainViewModel.RefreshCharacterThumbnail(characterId);
            await mainViewModel.InitializeAsync();

            _reminderQueueService = _host.Services.GetRequiredService<IReminderQueueService>();
            _reminderBubbleWindow = _host.Services.GetRequiredService<ReminderBubbleWindow>();
            _reminderBubbleWindow.AttachToCompanionWindow(_companionWindow);
            _reminderQueueService.QueueChanged += OnReminderQueueChanged;

            _reminderService = _host.Services.GetRequiredService<IReminderService>();
            await _reminderService.StartAsync();
            _reminderBubbleWindow.SyncVisibility();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Desktop Companion failed to initialize:\n\n{ex.Message}",
                "Desktop Companion",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            RequestExit();
        }
    }

    private void OnShowControlPanelRequested(object? sender, EventArgs e)
    {
        Dispatcher.Invoke(() =>
        {
            if (_mainWindow is null)
            {
                return;
            }

            _mainWindow.Show();
            if (_mainWindow.WindowState == WindowState.Minimized)
            {
                _mainWindow.WindowState = WindowState.Normal;
            }

            _mainWindow.Activate();
        });
    }

    private void OnExitRequested(object? sender, EventArgs e)
    {
        Dispatcher.Invoke(RequestExit);
    }

    private void OnReminderQueueChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(() => _reminderBubbleWindow?.SyncVisibility());
    }

    private void RequestExit()
    {
        if (_reminderQueueService is not null)
        {
            _reminderQueueService.QueueChanged -= OnReminderQueueChanged;
            _reminderQueueService = null;
        }

        if (_reminderBubbleWindow is not null)
        {
            _reminderBubbleWindow.Close();
            _reminderBubbleWindow = null;
        }

        if (_mainWindow is not null)
        {
            _mainWindow.AllowShutdownClose = true;
            _mainWindow.Close();
        }

        _companionWindow?.Close();
        Shutdown(0);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_reminderQueueService is not null)
        {
            _reminderQueueService.QueueChanged -= OnReminderQueueChanged;
            _reminderQueueService = null;
        }

        if (_reminderService is not null)
        {
            try
            {
                Task.Run(async () => await _reminderService.StopAsync())
                    .GetAwaiter()
                    .GetResult();
            }
            catch
            {
                // Ignore reminder shutdown exceptions during process exit.
            }

            _reminderService = null;
        }

        if (_trayIconService is not null)
        {
            _trayIconService.ShowControlPanelRequested -= OnShowControlPanelRequested;
            _trayIconService.ExitRequested -= OnExitRequested;
            _trayIconService.Dispose();
            _trayIconService = null;
        }

        if (_host is not null)
        {
            try
            {
                Task.Run(async () => await _host.StopAsync(TimeSpan.FromSeconds(5)))
                    .GetAwaiter()
                    .GetResult();
            }
            catch
            {
                // Ignore teardown exceptions during process shutdown.
            }
            finally
            {
                _host.Dispose();
                _host = null;
            }
        }

        _singleInstanceGuard?.Dispose();
        _singleInstanceGuard = null;

        base.OnExit(e);
    }
}
