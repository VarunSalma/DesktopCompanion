using System.IO.Compression;
using System.Text.Json;
using DesktopCompanion.Contracts.Characters;
using DesktopCompanion.Core.Entities;
using DesktopCompanion.Core.Interfaces;
using DesktopCompanion.Infrastructure.Characters;
using DesktopCompanion.Infrastructure.Settings;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DesktopCompanion.Core.Tests;

public sealed class InfrastructureSecurityAndPersistenceTests : IDisposable
{
    private readonly string _root;
    private readonly TestPathProvider _paths;

    public InfrastructureSecurityAndPersistenceTests()
    {
        _root = Path.Combine(Path.GetTempPath(), $"dc-infra-{Guid.NewGuid():N}");
        _paths = new TestPathProvider(_root);
        _paths.EnsureDirectoriesExist();
    }

    [Fact]
    public void Validator_RejectsPathTraversalInModelEntryFile()
    {
        var charDir = Path.Combine(_paths.InstalledCharacterPacksDirectory, "evil");
        Directory.CreateDirectory(charDir);

        var validator = new FileSystemCharacterPackValidator();
        var result = validator.Validate(new CharacterDefinition
        {
            Id = "evil.traversal",
            DisplayName = "Traversal Test",
            RootDirectory = charDir,
            ModelEntryFile = @"..\outside.model3.json"
        });

        Assert.False(result.IsValid);
    }

    [Fact]
    public async Task SettingsStore_RoundTripsOverlaySettings_AndFallsBackOnCorruptJson()
    {
        using var store = new JsonSettingsStore(_paths, NullLogger<JsonSettingsStore>.Instance);

        var expected = new AppSettings
        {
            ActiveCharacterId = "builtin.demo",
            AlwaysOnTop = false,
            LockPosition = true,
            ClickThroughEnabled = true,
            ShowCompanionWindow = false,
            Opacity = 0.75,
            WindowLeft = 120,
            WindowTop = 240
        };

        await store.SaveAsync(expected);
        var loaded = await store.LoadAsync();

        Assert.Equal(expected.ActiveCharacterId, loaded.ActiveCharacterId);
        Assert.Equal(expected.AlwaysOnTop, loaded.AlwaysOnTop);
        Assert.Equal(expected.LockPosition, loaded.LockPosition);
        Assert.Equal(expected.ClickThroughEnabled, loaded.ClickThroughEnabled);
        Assert.Equal(expected.ShowCompanionWindow, loaded.ShowCompanionWindow);
        Assert.Equal(expected.Opacity, loaded.Opacity);
        Assert.Equal(expected.WindowLeft, loaded.WindowLeft);
        Assert.Equal(expected.WindowTop, loaded.WindowTop);

        await File.WriteAllTextAsync(_paths.SettingsFilePath, "{ not valid json");
        var fallback = await store.LoadAsync();
        Assert.True(fallback.AlwaysOnTop);
        Assert.Null(fallback.ActiveCharacterId);
    }

    [Fact]
    public async Task PackInstaller_BlocksZipSlipEntries()
    {
        var zipPath = Path.Combine(_root, "malicious.zip");
        using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("../escape.txt");
            using var writer = new StreamWriter(entry.Open());
            writer.Write("blocked");
        }

        var installer = new FileSystemCharacterPackInstaller(
            _paths,
            new FileSystemCharacterPackValidator(),
            NullLogger<FileSystemCharacterPackInstaller>.Instance);

        var result = await installer.InstallFromArchiveAsync(zipPath);

        Assert.False(result.Succeeded);
        Assert.False(File.Exists(Path.Combine(_paths.InstalledCharacterPacksDirectory, "escape.txt")));
    }

    [Fact]
    public async Task PackInstaller_InstallsValidManifestArchive()
    {
        var zipPath = Path.Combine(_root, "valid-pack.zip");
        var manifest = new CharacterManifestDto
        {
            Id = "sample.test-pack",
            DisplayName = "Sample Test",
            Tier = "free",
            ModelEntryFile = "model/sample.model3.json"
        };

        using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            var manifestEntry = archive.CreateEntry("character.manifest.json");
            using (var writer = new StreamWriter(manifestEntry.Open()))
            {
                writer.Write(JsonSerializer.Serialize(manifest));
            }

            var modelEntry = archive.CreateEntry("model/sample.model3.json");
            using (var writer = new StreamWriter(modelEntry.Open()))
            {
                writer.Write("{}");
            }
        }

        var installer = new FileSystemCharacterPackInstaller(
            _paths,
            new FileSystemCharacterPackValidator(),
            NullLogger<FileSystemCharacterPackInstaller>.Instance);

        var result = await installer.InstallFromArchiveAsync(zipPath);

        Assert.True(result.Succeeded);
        Assert.NotNull(result.InstalledCharacter);
        Assert.Equal("sample.test-pack", result.InstalledCharacter.Id);
        Assert.True(File.Exists(Path.Combine(result.InstalledDirectory!, "model", "sample.model3.json")));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private sealed class TestPathProvider(string root) : IStoragePathProvider
    {
        public string AppDataRootDirectory => root;

        public string SettingsFilePath => Path.Combine(root, "settings.json");

        public string BuiltInCharactersDirectory => Path.Combine(root, "builtin");

        public string InstalledCharacterPacksDirectory => Path.Combine(root, "installed");

        public string LogsDirectory => Path.Combine(root, "logs");

        public void EnsureDirectoriesExist()
        {
            Directory.CreateDirectory(AppDataRootDirectory);
            Directory.CreateDirectory(BuiltInCharactersDirectory);
            Directory.CreateDirectory(InstalledCharacterPacksDirectory);
            Directory.CreateDirectory(LogsDirectory);
        }
    }
}
