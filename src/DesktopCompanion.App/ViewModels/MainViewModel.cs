using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;
using DesktopCompanion.App.Mvvm;
using DesktopCompanion.Contracts.Characters;
using DesktopCompanion.Core.Entities;
using DesktopCompanion.Core.Interfaces;
using DesktopCompanion.Live2D;
using DesktopCompanion.Live2D.Runtime;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace DesktopCompanion.App.ViewModels;

/// <summary>
/// Control panel view model exposing character catalog discovery, pack install/uninstall,
/// Windows startup registration, overlay settings, folder shortcuts, and Live2D SDK readiness.
/// </summary>
public sealed class MainViewModel : ObservableObject, IDisposable
{
    private readonly ICharacterCatalogService _catalogService;
    private readonly ICharacterPackInstaller _packInstaller;
    private readonly ICharacterPackUninstaller _packUninstaller;
    private readonly IActiveCharacterCoordinator _coordinator;
    private readonly ISettingsService _settingsService;
    private readonly IStartupRegistrationService _startupRegistration;
    private readonly ILive2DRenderer _renderer;
    private readonly Live2DSdkProbe _sdkProbe;
    private readonly IStoragePathProvider _storagePathProvider;
    private readonly IDiagnosticsBundleExporter _diagnosticsExporter;
    private readonly ILicenseImportService _licenseImportService;
    private readonly IAppVersionProvider _versionProvider;
    private readonly ILogger<MainViewModel> _logger;

    private CharacterCatalogItem? _selectedCharacter;
    private string _activeCharacterLabel = "None";
    private string _companionStateLabel = "Idle";
    private string _statusMessage = "Ready.";
    private string _sdkProbeSummary = string.Empty;
    private bool _isBusy;
    private bool _showCompanionWindow = true;
    private bool _alwaysOnTop = true;
    private bool _lockPosition;
    private bool _enableGravityAndSnap = true;
    private bool _startWithWindows;
    private bool _startMinimizedToTray;
    private double _overlayOpacity = 1.0;
    private double _characterScale = 1.0;
    private bool _suppressSettingsWrite;
    private bool _disposed;

    public MainViewModel(
        ICharacterCatalogService catalogService,
        ICharacterPackInstaller packInstaller,
        ICharacterPackUninstaller packUninstaller,
        IActiveCharacterCoordinator coordinator,
        ISettingsService settingsService,
        IStartupRegistrationService startupRegistration,
        ILive2DRenderer renderer,
        Live2DSdkProbe sdkProbe,
        IStoragePathProvider storagePathProvider,
        IDiagnosticsBundleExporter diagnosticsExporter,
        ILicenseImportService licenseImportService,
        IAppVersionProvider versionProvider,
        ILogger<MainViewModel> logger)
    {
        _catalogService = catalogService;
        _packInstaller = packInstaller;
        _packUninstaller = packUninstaller;
        _coordinator = coordinator;
        _settingsService = settingsService;
        _startupRegistration = startupRegistration;
        _renderer = renderer;
        _sdkProbe = sdkProbe;
        _storagePathProvider = storagePathProvider;
        _diagnosticsExporter = diagnosticsExporter;
        _licenseImportService = licenseImportService;
        _versionProvider = versionProvider;
        _logger = logger;

        Characters = [];
        RefreshCommand = new AsyncRelayCommand(RefreshCatalogAsync, () => !IsBusy, HandleCommandError);
        ActivateSelectedCommand = new AsyncRelayCommand(
            ActivateSelectedCharacterAsync,
            () => !IsBusy && SelectedCharacter is not null,
            HandleCommandError);
        DeactivateCommand = new AsyncRelayCommand(
            DeactivateCharacterAsync,
            () => !IsBusy && _coordinator.ActiveCharacter is not null,
            HandleCommandError);
        InstallPackCommand = new AsyncRelayCommand(InstallCharacterPackAsync, () => !IsBusy, HandleCommandError);
        ImportModel3Command = new AsyncRelayCommand(ImportModel3Async, () => !IsBusy, HandleCommandError);
        UninstallSelectedCommand = new AsyncRelayCommand(
            UninstallSelectedCharacterAsync,
            () => !IsBusy && SelectedCharacter is not null && !SelectedCharacter.Character.IsBuiltIn,
            HandleCommandError);
        OpenPacksFolderCommand = new RelayCommand(() => OpenDirectory(_storagePathProvider.InstalledCharacterPacksDirectory));
        OpenLogsFolderCommand = new RelayCommand(() => OpenDirectory(_storagePathProvider.LogsDirectory));
        ExportDiagnosticsCommand = new AsyncRelayCommand(ExportDiagnosticsAsync, () => !IsBusy, HandleCommandError);
        ImportLicenseCommand = new AsyncRelayCommand(ImportLicenseAsync, () => !IsBusy, HandleCommandError);

        _coordinator.ActiveCharacterChanged += OnActiveCharacterChanged;
        _settingsService.SettingsChanged += OnSettingsChanged;

        ApplySettingsSnapshot(_settingsService.Current);
        RefreshSdkProbe();
    }

    public ObservableCollection<CharacterCatalogItem> Characters { get; }

    public ICommand RefreshCommand { get; }

    public ICommand ActivateSelectedCommand { get; }

    public ICommand DeactivateCommand { get; }

    public ICommand InstallPackCommand { get; }

    public ICommand ImportModel3Command { get; }

    public ICommand UninstallSelectedCommand { get; }

    public ICommand OpenPacksFolderCommand { get; }

    public ICommand OpenLogsFolderCommand { get; }

    public ICommand ExportDiagnosticsCommand { get; }

    public ICommand ImportLicenseCommand { get; }

    public string VersionLabel => $"v{_versionProvider.Version} ({_versionProvider.Architecture})";

    public string RendererStatusText => _renderer.Status.ToString();

    public string RendererMessage => _renderer.StatusMessage;

    public string SdkProbeSummary
    {
        get => _sdkProbeSummary;
        private set => SetProperty(ref _sdkProbeSummary, value);
    }

    public string BuiltInAssetsDirectory => _storagePathProvider.BuiltInCharactersDirectory;

    public string InstalledPacksDirectory => _storagePathProvider.InstalledCharacterPacksDirectory;

    public string LogsDirectory => _storagePathProvider.LogsDirectory;

    public CharacterCatalogItem? SelectedCharacter
    {
        get => _selectedCharacter;
        set
        {
            if (SetProperty(ref _selectedCharacter, value))
            {
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    public string ActiveCharacterLabel
    {
        get => _activeCharacterLabel;
        private set => SetProperty(ref _activeCharacterLabel, value);
    }

    public string CompanionStateLabel
    {
        get => _companionStateLabel;
        private set => SetProperty(ref _companionStateLabel, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    public bool ShowCompanionWindow
    {
        get => _showCompanionWindow;
        set
        {
            if (SetProperty(ref _showCompanionWindow, value) && !_suppressSettingsWrite)
            {
                PersistSetting(s => s with { ShowCompanionWindow = value });
            }
        }
    }

    public bool AlwaysOnTop
    {
        get => _alwaysOnTop;
        set
        {
            if (SetProperty(ref _alwaysOnTop, value) && !_suppressSettingsWrite)
            {
                PersistSetting(s => s with { AlwaysOnTop = value });
            }
        }
    }

    public bool LockPosition
    {
        get => _lockPosition;
        set
        {
            if (SetProperty(ref _lockPosition, value) && !_suppressSettingsWrite)
            {
                PersistSetting(s => s with { LockPosition = value });
            }
        }
    }

    public bool EnableGravityAndSnap
    {
        get => _enableGravityAndSnap;
        set
        {
            if (SetProperty(ref _enableGravityAndSnap, value) && !_suppressSettingsWrite)
            {
                PersistSetting(s => s with { EnableGravityAndSnap = value });
            }
        }
    }

    public bool StartWithWindows
    {
        get => _startWithWindows;
        set
        {
            if (SetProperty(ref _startWithWindows, value) && !_suppressSettingsWrite)
            {
                ApplyStartupRegistration(value, StartMinimizedToTray);
                PersistSetting(s => s with { StartWithWindows = value });
            }
        }
    }

    public bool StartMinimizedToTray
    {
        get => _startMinimizedToTray;
        set
        {
            if (SetProperty(ref _startMinimizedToTray, value) && !_suppressSettingsWrite)
            {
                if (StartWithWindows)
                {
                    ApplyStartupRegistration(enabled: true, startMinimized: value);
                }

                PersistSetting(s => s with { StartMinimizedToTray = value });
            }
        }
    }

    public double OverlayOpacity
    {
        get => _overlayOpacity;
        set
        {
            var clamped = Math.Clamp(value, 0.2, 1.0);
            if (SetProperty(ref _overlayOpacity, clamped) && !_suppressSettingsWrite)
            {
                PersistSetting(s => s with { Opacity = Math.Round(clamped, 2) });
            }
        }
    }

    public double CharacterScale
    {
        get => _characterScale;
        set
        {
            var clamped = Math.Clamp(value, 0.5, 2.0);
            if (SetProperty(ref _characterScale, clamped) && !_suppressSettingsWrite)
            {
                PersistSetting(s => s with { Scale = Math.Round(clamped, 2) });
            }
        }
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        _storagePathProvider.EnsureDirectoriesExist();
        RefreshSdkProbe();
        await RefreshCatalogAsync(cancellationToken);

        var lastCharacterId = _settingsService.Current.ActiveCharacterId;
        if (!string.IsNullOrWhiteSpace(lastCharacterId))
        {
            var match = Characters.FirstOrDefault(c =>
                string.Equals(c.Id, lastCharacterId, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                SelectedCharacter = match;
                await _coordinator.ActivateCharacterAsync(match.Id, cancellationToken);
            }
        }
    }

    private void RefreshSdkProbe()
    {
        var report = _sdkProbe.Inspect();
        var arch = report.Is64BitProcess ? "x64" : "x86";
        SdkProbeSummary = $"[{arch}] {report.Summary}";
    }

    private Task RefreshCatalogAsync() => RefreshCatalogAsync(CancellationToken.None);

    private async Task RefreshCatalogAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;
        try
        {
            var discovered = await _catalogService.GetCharactersAsync(cancellationToken);
            var previousId = SelectedCharacter?.Id;

            Characters.Clear();
            foreach (var character in discovered)
            {
                Characters.Add(new CharacterCatalogItem(character));
            }

            SelectedCharacter = previousId is not null
                ? Characters.FirstOrDefault(c => string.Equals(c.Id, previousId, StringComparison.OrdinalIgnoreCase))
                    ?? Characters.FirstOrDefault()
                : Characters.FirstOrDefault();

            StatusMessage = Characters.Count == 0
                ? "No external character manifests discovered yet."
                : $"Discovered {Characters.Count} character(s).";

            RefreshSdkProbe();
            OnPropertyChanged(nameof(RendererStatusText));
            OnPropertyChanged(nameof(RendererMessage));
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void RefreshCharacterThumbnail(string characterId)
    {
        RunOnUiThread(() =>
        {
            var match = Characters.FirstOrDefault(c =>
                string.Equals(c.Id, characterId, StringComparison.OrdinalIgnoreCase));
            match?.RefreshThumbnail();
        });
    }

    private async Task ActivateSelectedCharacterAsync()
    {
        if (SelectedCharacter is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _coordinator.ActivateCharacterAsync(SelectedCharacter.Id);
            StatusMessage = result.Message ?? $"Activated '{SelectedCharacter.DisplayName}'.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task DeactivateCharacterAsync()
    {
        IsBusy = true;
        try
        {
            await _coordinator.DeactivateCharacterAsync();
            StatusMessage = "Active character deactivated.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task InstallCharacterPackAsync()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Install Character Pack Archive",
            Filter = "Character Pack Archives (*.zip)|*.zip",
            CheckFileExists = true
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _packInstaller.InstallFromArchiveAsync(dialog.FileName);
            if (!result.Succeeded)
            {
                StatusMessage = $"Install failed: {result.ErrorMessage}";
                return;
            }

            await RefreshCatalogAsync(CancellationToken.None);
            if (result.InstalledCharacter is not null)
            {
                SelectedCharacter = Characters.FirstOrDefault(c =>
                    string.Equals(c.Id, result.InstalledCharacter.Id, StringComparison.OrdinalIgnoreCase));
                StatusMessage = $"Installed '{result.InstalledCharacter.DisplayName}'.";
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ImportModel3Async()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Import Live2D Model (.model3.json)",
            Filter = "Live2D Model Manifest (*.model3.json)|*.model3.json|JSON Files (*.json)|*.json",
            CheckFileExists = true
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var sourceModelPath = Path.GetFullPath(dialog.FileName);
            var sourceDirectory = Path.GetDirectoryName(sourceModelPath)
                ?? throw new InvalidDataException("Could not determine the model directory.");

            // Validate .model3.json references before copying files.
            var parsed = Model3Manifest.LoadFromFile(sourceModelPath);
            if (parsed.TextureFilePaths.Count == 0)
            {
                StatusMessage = "Import failed: .model3.json does not reference any texture files.";
                return;
            }

            var modelFileName = Path.GetFileName(sourceModelPath);
            var baseName = modelFileName.EndsWith(".model3.json", StringComparison.OrdinalIgnoreCase)
                ? modelFileName[..^".model3.json".Length]
                : Path.GetFileNameWithoutExtension(modelFileName);

            var slug = Regex.Replace(baseName.ToLowerInvariant(), @"[^a-z0-9]+", "-").Trim('-');
            if (string.IsNullOrEmpty(slug))
            {
                slug = "model";
            }

            var characterId = $"local.{slug}";
            _storagePathProvider.EnsureDirectoriesExist();

            var destinationDirectory = Path.Combine(_storagePathProvider.InstalledCharacterPacksDirectory, slug);
            var suffix = 1;
            while (Directory.Exists(destinationDirectory))
            {
                suffix++;
                destinationDirectory = Path.Combine(_storagePathProvider.InstalledCharacterPacksDirectory, $"{slug}-{suffix}");
                characterId = $"local.{slug}-{suffix}";
            }

            await Task.Run(() => CopyModelDirectoryBounded(sourceDirectory, destinationDirectory));

            var manifestDto = new CharacterManifestDto
            {
                SchemaVersion = 1,
                Id = characterId,
                DisplayName = baseName.Replace('_', ' ').Replace('-', ' '),
                Description = $"Imported from {modelFileName}",
                Author = "Local Import",
                Version = "1.0.0",
                Tier = "free",
                ModelEntryFile = modelFileName,
                DefaultScale = 1.0
            };

            var manifestPath = Path.Combine(destinationDirectory, "character.manifest.json");
            var manifestJson = JsonSerializer.Serialize(manifestDto, new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(manifestPath, manifestJson);

            await RefreshCatalogAsync(CancellationToken.None);
            SelectedCharacter = Characters.FirstOrDefault(c =>
                string.Equals(c.Id, characterId, StringComparison.OrdinalIgnoreCase));

            StatusMessage =
                $"Imported '{manifestDto.DisplayName}' ({parsed.TextureFilePaths.Count} texture(s), " +
                $"{parsed.Motions.Values.Sum(v => v.Count)} motion(s), {parsed.Expressions.Count} expression(s)). Click Activate to run.";
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            _logger.LogWarning(ex, "Failed to import .model3.json model.");
            StatusMessage = $"Model import failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static void CopyModelDirectoryBounded(string sourceDirectory, string destinationDirectory)
    {
        const int maxFiles = 2000;
        const long maxTotalBytes = 256L * 1024L * 1024L;

        var normalizedSource = Path.GetFullPath(sourceDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var normalizedDest = Path.GetFullPath(destinationDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

        var files = Directory.GetFiles(normalizedSource, "*", SearchOption.AllDirectories);
        if (files.Length > maxFiles)
        {
            throw new InvalidDataException($"Model folder exceeds maximum allowed file count ({maxFiles}).");
        }

        long totalBytes = 0;
        Directory.CreateDirectory(normalizedDest);
        try
        {
            foreach (var srcFile in files)
            {
                var info = new FileInfo(srcFile);
                if (info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    continue;
                }

                totalBytes += info.Length;
                if (totalBytes > maxTotalBytes)
                {
                    throw new InvalidDataException("Model folder exceeds maximum allowed size (256 MB).");
                }

                var relative = Path.GetRelativePath(normalizedSource, srcFile);
                var dstFile = Path.GetFullPath(Path.Combine(normalizedDest, relative));
                if (!dstFile.StartsWith(normalizedDest, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException($"Unsafe relative path detected: '{relative}'.");
                }

                var dstDir = Path.GetDirectoryName(dstFile);
                if (!string.IsNullOrEmpty(dstDir))
                {
                    Directory.CreateDirectory(dstDir);
                }

                File.Copy(srcFile, dstFile, overwrite: false);
            }
        }
        catch
        {
            if (Directory.Exists(normalizedDest))
            {
                Directory.Delete(normalizedDest, recursive: true);
            }

            throw;
        }
    }

    private async Task UninstallSelectedCharacterAsync()
    {
        var target = SelectedCharacter;
        if (target is null)
        {
            return;
        }

        var confirmation = MessageBox.Show(
            $"Remove '{target.DisplayName}' from installed character packs?",
            "Uninstall Character Pack",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirmation != MessageBoxResult.Yes)
        {
            return;
        }

        IsBusy = true;
        try
        {
            if (string.Equals(_coordinator.ActiveCharacter?.Id, target.Id, StringComparison.OrdinalIgnoreCase))
            {
                await _coordinator.DeactivateCharacterAsync();
            }

            var result = await _packUninstaller.UninstallAsync(target.Character);
            if (!result.Succeeded)
            {
                StatusMessage = $"Uninstall failed: {result.ErrorMessage}";
                return;
            }

            await RefreshCatalogAsync(CancellationToken.None);
            StatusMessage = $"Uninstalled '{target.DisplayName}'.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ApplyStartupRegistration(bool enabled, bool startMinimized)
    {
        try
        {
            _startupRegistration.SetEnabled(enabled, startMinimized);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to update Windows startup registration.");
            StatusMessage = $"Startup setting failed: {ex.Message}";
        }
    }

    private void OpenDirectory(string path)
    {
        try
        {
            _storagePathProvider.EnsureDirectoriesExist();
            if (!Directory.Exists(path))
            {
                StatusMessage = $"Directory does not exist: '{path}'.";
                return;
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = path,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to open directory '{Path}'.", path);
            StatusMessage = $"Unable to open folder: {ex.Message}";
        }
    }

    private async Task ExportDiagnosticsAsync()
    {
        var dialog = new SaveFileDialog
        {
            Title = "Export Diagnostics Bundle",
            Filter = "ZIP Archive (*.zip)|*.zip",
            FileName = $"desktop-companion-diagnostics-{DateTime.UtcNow:yyyyMMdd-HHmmss}.zip"
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _diagnosticsExporter.ExportAsync(dialog.FileName, SdkProbeSummary);
            StatusMessage = result.Succeeded
                ? $"Diagnostics exported to '{result.OutputPath}'."
                : $"Diagnostics export failed: {result.ErrorMessage}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ImportLicenseAsync()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Import Signed Pack License",
            Filter = "License Files (*.dclic;*.json)|*.dclic;*.json",
            CheckFileExists = true
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _licenseImportService.ImportFromFileAsync(dialog.FileName);
            StatusMessage = result.Succeeded && result.ImportedRecord is not null
                ? $"Imported verified license '{result.ImportedRecord.EntitlementId}'."
                : $"License import rejected: {result.ErrorMessage}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void PersistSetting(Func<AppSettings, AppSettings> mutate)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await _settingsService.UpdateAsync(mutate).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to persist setting change.");
                RunOnUiThread(() => StatusMessage = $"Settings save failed: {ex.Message}");
            }
        });
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        RunOnUiThread(() => ApplySettingsSnapshot(settings));
    }

    private void ApplySettingsSnapshot(AppSettings settings)
    {
        _suppressSettingsWrite = true;
        try
        {
            ShowCompanionWindow = settings.ShowCompanionWindow;
            AlwaysOnTop = settings.AlwaysOnTop;
            LockPosition = settings.LockPosition;
            EnableGravityAndSnap = settings.EnableGravityAndSnap;
            StartWithWindows = settings.StartWithWindows;
            StartMinimizedToTray = settings.StartMinimizedToTray;
            OverlayOpacity = settings.Opacity;
            CharacterScale = settings.Scale;
        }
        finally
        {
            _suppressSettingsWrite = false;
        }
    }

    private void OnActiveCharacterChanged(object? sender, ActiveCharacterChangedEventArgs e)
    {
        RunOnUiThread(() =>
        {
            ActiveCharacterLabel = e.Character is null
                ? "None"
                : $"{e.Character.DisplayName} ({e.Character.Tier})";
            CompanionStateLabel = e.State.ToString();
            if (!string.IsNullOrWhiteSpace(e.Message))
            {
                StatusMessage = e.Message;
            }

            OnPropertyChanged(nameof(RendererStatusText));
            OnPropertyChanged(nameof(RendererMessage));
            CommandManager.InvalidateRequerySuggested();
        });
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

    private void HandleCommandError(Exception ex)
    {
        _logger.LogError(ex, "Unhandled error executing view model command.");
        StatusMessage = ex.Message;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _coordinator.ActiveCharacterChanged -= OnActiveCharacterChanged;
        _settingsService.SettingsChanged -= OnSettingsChanged;
    }
}
