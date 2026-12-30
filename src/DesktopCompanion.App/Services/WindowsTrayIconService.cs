using System.ComponentModel;
using System.Windows;
using DesktopCompanion.Core.Entities;
using DesktopCompanion.Core.Interfaces;
using DesktopCompanion.Live2D.Direct3D11;
using Microsoft.Extensions.Logging;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace DesktopCompanion.App.Services;

/// <summary>
/// System tray integration backed by WinForms NotifyIcon with dynamic Quick Picker submenus.
/// Keeps WPF namespaces clean via explicit Forms/Drawing aliases.
/// </summary>
public sealed class WindowsTrayIconService : ITrayIconService
{
    private readonly ISettingsService _settingsService;
    private readonly ICharacterCatalogService _catalogService;
    private readonly IActiveCharacterCoordinator _coordinator;
    private readonly ILive2DRenderer _renderer;
    private readonly ILogger<WindowsTrayIconService> _logger;

    private Forms.NotifyIcon? _notifyIcon;
    private Forms.ToolStripMenuItem? _switchCharacterItem;
    private Forms.ToolStripMenuItem? _expressionsItem;
    private Forms.ToolStripMenuItem? _motionsItem;
    private Forms.ToolStripMenuItem? _toggleCompanionItem;
    private Forms.ToolStripMenuItem? _gravitySnapItem;
    private Forms.ToolStripMenuItem? _alwaysOnTopItem;
    private Forms.ToolStripMenuItem? _lockPositionItem;
    private bool _disposed;

    public WindowsTrayIconService(
        ISettingsService settingsService,
        ICharacterCatalogService catalogService,
        IActiveCharacterCoordinator coordinator,
        ILive2DRenderer renderer,
        ILogger<WindowsTrayIconService> logger)
    {
        _settingsService = settingsService;
        _catalogService = catalogService;
        _coordinator = coordinator;
        _renderer = renderer;
        _logger = logger;
    }

    public event EventHandler? ShowControlPanelRequested;

    public event EventHandler? ExitRequested;

    public void Initialize()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_notifyIcon is not null)
        {
            return;
        }

        _switchCharacterItem = new Forms.ToolStripMenuItem("Switch Character");
        _expressionsItem = new Forms.ToolStripMenuItem("Expressions");
        _motionsItem = new Forms.ToolStripMenuItem("Motions");

        _toggleCompanionItem = new Forms.ToolStripMenuItem("Show Companion", null, (_, _) =>
            ToggleSetting(s => s with { ShowCompanionWindow = !s.ShowCompanionWindow }));

        _gravitySnapItem = new Forms.ToolStripMenuItem("Taskbar Snap && Gravity", null, (_, _) =>
            ToggleSetting(s => s with { EnableGravityAndSnap = !s.EnableGravityAndSnap }));

        _alwaysOnTopItem = new Forms.ToolStripMenuItem("Always on Top", null, (_, _) =>
            ToggleSetting(s => s with { AlwaysOnTop = !s.AlwaysOnTop }));

        _lockPositionItem = new Forms.ToolStripMenuItem("Lock Position", null, (_, _) =>
            ToggleSetting(s => s with { LockPosition = !s.LockPosition }));

        var menu = new Forms.ContextMenuStrip();
        menu.Opening += OnMenuOpening;
        menu.Items.Add(new Forms.ToolStripMenuItem("Open Control Panel", null, (_, _) =>
            ShowControlPanelRequested?.Invoke(this, EventArgs.Empty)));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(_switchCharacterItem);
        menu.Items.Add(_expressionsItem);
        menu.Items.Add(_motionsItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(_toggleCompanionItem);
        menu.Items.Add(_gravitySnapItem);
        menu.Items.Add(_alwaysOnTopItem);
        menu.Items.Add(_lockPositionItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(new Forms.ToolStripMenuItem("Exit", null, (_, _) =>
            ExitRequested?.Invoke(this, EventArgs.Empty)));

        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = Drawing.SystemIcons.Application,
            Text = "Desktop Companion",
            ContextMenuStrip = menu,
            Visible = true
        };

        _notifyIcon.DoubleClick += (_, _) =>
            ShowControlPanelRequested?.Invoke(this, EventArgs.Empty);

        _settingsService.SettingsChanged += OnSettingsChanged;
        ApplyMenuChecks(_settingsService.Current);
    }

    private void OnMenuOpening(object? sender, CancelEventArgs e)
    {
        PopulateExpressionsMenu();
        PopulateMotionsMenu();
        PopulateCharactersMenu();
    }

    private void PopulateCharactersMenu()
    {
        if (_switchCharacterItem is null)
        {
            return;
        }

        _switchCharacterItem.DropDownItems.Clear();
        try
        {
            var characters = _catalogService.GetCharactersAsync().GetAwaiter().GetResult();
            var activeId = _coordinator.ActiveCharacter?.Id;

            if (characters.Count == 0)
            {
                _switchCharacterItem.DropDownItems.Add(new Forms.ToolStripMenuItem("(No characters found)") { Enabled = false });
                return;
            }

            foreach (var character in characters)
            {
                var label = character.IsBuiltIn ? $"{character.DisplayName} [Built-in]" : character.DisplayName;
                var id = character.Id;
                var item = new Forms.ToolStripMenuItem(EscapeMnemonic(label), null, (_, _) =>
                {
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await _coordinator.ActivateCharacterAsync(id).ConfigureAwait(false);
                        }
                        catch (Exception ex)
                        {
                            _logger.LogWarning(ex, "Failed to switch character '{CharacterId}' from tray menu.", id);
                        }
                    });
                })
                {
                    Checked = string.Equals(character.Id, activeId, StringComparison.OrdinalIgnoreCase)
                };

                _switchCharacterItem.DropDownItems.Add(item);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to populate characters tray submenu.");
            _switchCharacterItem.DropDownItems.Add(new Forms.ToolStripMenuItem("(Unable to load catalog)") { Enabled = false });
        }
    }

    private void PopulateExpressionsMenu()
    {
        if (_expressionsItem is null)
        {
            return;
        }

        _expressionsItem.DropDownItems.Clear();
        if (_renderer is not D3D11CubismRenderer d3dRenderer)
        {
            _expressionsItem.DropDownItems.Add(new Forms.ToolStripMenuItem("(No active model)") { Enabled = false });
            return;
        }

        var expressions = d3dRenderer.GetExpressionNames();
        if (expressions.Count == 0)
        {
            _expressionsItem.DropDownItems.Add(new Forms.ToolStripMenuItem("(No expressions)") { Enabled = false });
            return;
        }

        var activeName = d3dRenderer.GetActiveExpressionName();
        _expressionsItem.DropDownItems.Add(new Forms.ToolStripMenuItem("Default (Neutral)", null, (_, _) =>
            d3dRenderer.SetExpression(null))
        {
            Checked = string.IsNullOrEmpty(activeName)
        });
        _expressionsItem.DropDownItems.Add(new Forms.ToolStripSeparator());

        foreach (var expName in expressions)
        {
            var captured = expName;
            _expressionsItem.DropDownItems.Add(new Forms.ToolStripMenuItem(EscapeMnemonic(expName), null, (_, _) =>
                d3dRenderer.SetExpression(captured))
            {
                Checked = string.Equals(expName, activeName, StringComparison.OrdinalIgnoreCase)
            });
        }
    }

    private void PopulateMotionsMenu()
    {
        if (_motionsItem is null)
        {
            return;
        }

        _motionsItem.DropDownItems.Clear();
        if (_renderer is not D3D11CubismRenderer d3dRenderer)
        {
            _motionsItem.DropDownItems.Add(new Forms.ToolStripMenuItem("(No active model)") { Enabled = false });
            return;
        }

        var motions = d3dRenderer.GetMotionItems();
        if (motions.Count == 0)
        {
            _motionsItem.DropDownItems.Add(new Forms.ToolStripMenuItem("(No motions)") { Enabled = false });
            return;
        }

        foreach (var group in motions.GroupBy(m => m.Group, StringComparer.OrdinalIgnoreCase))
        {
            var groupItem = new Forms.ToolStripMenuItem(EscapeMnemonic(group.Key));
            foreach (var entry in group)
            {
                var capturedGroup = entry.Group;
                var capturedName = entry.Name;
                groupItem.DropDownItems.Add(new Forms.ToolStripMenuItem(EscapeMnemonic(entry.Name), null, (_, _) =>
                    d3dRenderer.PlayMotion(capturedGroup, capturedName)));
            }

            _motionsItem.DropDownItems.Add(groupItem);
        }
    }

    private static string EscapeMnemonic(string text) => text.Replace("&", "&&");

    private void ToggleSetting(Func<AppSettings, AppSettings> mutate)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await _settingsService.UpdateAsync(mutate).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to update setting from tray menu.");
            }
        });
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            dispatcher.Invoke(() => ApplyMenuChecks(settings));
        }
        else
        {
            ApplyMenuChecks(settings);
        }
    }

    private void ApplyMenuChecks(AppSettings settings)
    {
        if (_toggleCompanionItem is not null)
        {
            _toggleCompanionItem.Checked = settings.ShowCompanionWindow;
        }

        if (_gravitySnapItem is not null)
        {
            _gravitySnapItem.Checked = settings.EnableGravityAndSnap;
        }

        if (_alwaysOnTopItem is not null)
        {
            _alwaysOnTopItem.Checked = settings.AlwaysOnTop;
        }

        if (_lockPositionItem is not null)
        {
            _lockPositionItem.Checked = settings.LockPosition;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _settingsService.SettingsChanged -= OnSettingsChanged;

        if (_notifyIcon is not null)
        {
            _notifyIcon.Visible = false;
            if (_notifyIcon.ContextMenuStrip is not null)
            {
                _notifyIcon.ContextMenuStrip.Opening -= OnMenuOpening;
                _notifyIcon.ContextMenuStrip.Dispose();
            }

            _notifyIcon.Dispose();
            _notifyIcon = null;
        }
    }
}
