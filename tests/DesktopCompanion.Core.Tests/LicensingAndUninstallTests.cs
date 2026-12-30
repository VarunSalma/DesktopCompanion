using DesktopCompanion.Contracts.Characters;
using DesktopCompanion.Core.Entities;
using DesktopCompanion.Core.Enums;
using DesktopCompanion.Core.Interfaces;
using DesktopCompanion.Core.Services;
using DesktopCompanion.Infrastructure.Characters;
using DesktopCompanion.Infrastructure.Licensing;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DesktopCompanion.Core.Tests;

public sealed class LicensingAndUninstallTests : IDisposable
{
    private readonly string _root;
    private readonly TestPathProvider _paths;

    public LicensingAndUninstallTests()
    {
        _root = Path.Combine(Path.GetTempPath(), $"dc-lic-{Guid.NewGuid():N}");
        _paths = new TestPathProvider(_root);
        _paths.EnsureDirectoriesExist();
    }

    [Fact]
    public async Task EntitlementService_AllowsFree_AndReportsUnavailableForPremiumWithoutVerifier()
    {
        var service = new LicenseAwareCharacterEntitlementService(
            new InMemoryLicenseStore([]),
            new UnconfiguredLicenseTokenVerifier());

        var freeResult = await service.CheckEntitlementAsync(CreateCharacter("free.one", CharacterTier.Free, isBuiltIn: true));
        var premiumResult = await service.CheckEntitlementAsync(CreateCharacter("premium.one", CharacterTier.Premium, isBuiltIn: false));

        Assert.True(freeResult.IsEntitled);
        Assert.Equal(CharacterLicenseStatus.Entitled, freeResult.Status);
        Assert.False(premiumResult.IsEntitled);
        Assert.Equal(CharacterLicenseStatus.VerificationUnavailable, premiumResult.Status);
    }

    [Fact]
    public async Task EntitlementService_ValidatesMissingExpiredAndValidPremiumRecords()
    {
        var entitlementId = "ent.pack.aurora";
        var premium = CreateCharacter("premium.aurora", CharacterTier.Premium, isBuiltIn: false) with
        {
            RequiredEntitlementId = entitlementId
        };

        var missingService = new LicenseAwareCharacterEntitlementService(
            new InMemoryLicenseStore([]),
            new StubVerifier(isConfigured: true, valid: true, expired: false));
        var missingResult = await missingService.CheckEntitlementAsync(premium);
        Assert.False(missingResult.IsEntitled);
        Assert.Equal(CharacterLicenseStatus.RequiresPurchase, missingResult.Status);

        var record = new EntitlementRecordDto
        {
            EntitlementId = entitlementId,
            SignedToken = "signed-payload",
            IssuedAtUtc = DateTimeOffset.UtcNow.AddDays(-10)
        };

        var expiredService = new LicenseAwareCharacterEntitlementService(
            new InMemoryLicenseStore([record]),
            new StubVerifier(isConfigured: true, valid: false, expired: true));
        var expiredResult = await expiredService.CheckEntitlementAsync(premium);
        Assert.False(expiredResult.IsEntitled);
        Assert.Equal(CharacterLicenseStatus.Expired, expiredResult.Status);

        var validService = new LicenseAwareCharacterEntitlementService(
            new InMemoryLicenseStore([record]),
            new StubVerifier(isConfigured: true, valid: true, expired: false));
        var validResult = await validService.CheckEntitlementAsync(premium);
        Assert.True(validResult.IsEntitled);
        Assert.Equal(CharacterLicenseStatus.Entitled, validResult.Status);
    }

    [Fact]
    public async Task LicenseStore_RoundTripsRecords_AndFallsBackOnCorruptJson()
    {
        using var store = new FileSystemLicenseStore(_paths, NullLogger<FileSystemLicenseStore>.Instance);
        var records = new[]
        {
            new EntitlementRecordDto
            {
                EntitlementId = "ent.pack.one",
                PackId = "pack.one",
                SignedToken = "tok-123",
                IssuedAtUtc = DateTimeOffset.UtcNow
            }
        };

        await store.SaveAsync(records);
        var loaded = await store.LoadAsync();
        Assert.Single(loaded);
        Assert.Equal("ent.pack.one", loaded[0].EntitlementId);

        await File.WriteAllTextAsync(Path.Combine(_paths.AppDataRootDirectory, FileSystemLicenseStore.FileName), "{ bad json");
        var fallback = await store.LoadAsync();
        Assert.Empty(fallback);
    }

    [Fact]
    public async Task PackUninstaller_ProtectsBuiltInAndExternalPaths_AndRemovesInstalledPack()
    {
        var uninstaller = new FileSystemCharacterPackUninstaller(
            _paths,
            NullLogger<FileSystemCharacterPackUninstaller>.Instance);

        var builtInDir = Path.Combine(_paths.BuiltInCharactersDirectory, "starter");
        Directory.CreateDirectory(builtInDir);
        var builtInResult = await uninstaller.UninstallAsync(
            CreateCharacter("builtin.starter", CharacterTier.Free, isBuiltIn: true) with { RootDirectory = builtInDir });
        Assert.False(builtInResult.Succeeded);
        Assert.True(Directory.Exists(builtInDir));

        var outsideDir = Path.Combine(_root, "outside");
        Directory.CreateDirectory(outsideDir);
        var outsideResult = await uninstaller.UninstallAsync(
            CreateCharacter("evil.outside", CharacterTier.Free, isBuiltIn: false) with { RootDirectory = outsideDir });
        Assert.False(outsideResult.Succeeded);
        Assert.True(Directory.Exists(outsideDir));

        var installedDir = Path.Combine(_paths.InstalledCharacterPacksDirectory, "user-pack");
        Directory.CreateDirectory(installedDir);
        File.WriteAllText(Path.Combine(installedDir, "character.manifest.json"), "{}");
        var installedResult = await uninstaller.UninstallAsync(
            CreateCharacter("user.pack", CharacterTier.Free, isBuiltIn: false) with { RootDirectory = installedDir });
        Assert.True(installedResult.Succeeded);
        Assert.False(Directory.Exists(installedDir));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static CharacterDefinition CreateCharacter(string id, CharacterTier tier, bool isBuiltIn) =>
        new()
        {
            Id = id,
            DisplayName = id,
            Tier = tier,
            IsBuiltIn = isBuiltIn,
            RootDirectory = Path.GetTempPath(),
            ModelEntryFile = "model.model3.json"
        };

    private sealed class InMemoryLicenseStore(IReadOnlyList<EntitlementRecordDto> records) : ILicenseStore
    {
        public Task<IReadOnlyList<EntitlementRecordDto>> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(records);

        public Task SaveAsync(IReadOnlyList<EntitlementRecordDto> updated, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class StubVerifier(bool isConfigured, bool valid, bool expired) : ILicenseTokenVerifier
    {
        public bool IsConfigured => isConfigured;

        public LicenseVerificationResult Verify(EntitlementRecordDto record, DateTimeOffset utcNow) =>
            new(valid, expired);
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
