using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DesktopCompanion.Contracts.Characters;
using DesktopCompanion.Core.Entities;
using DesktopCompanion.Core.Interfaces;
using DesktopCompanion.Core.Services;
using DesktopCompanion.Infrastructure.Diagnostics;
using DesktopCompanion.Infrastructure.Licensing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace DesktopCompanion.Core.Tests;

public sealed class SignedLicensingAndDiagnosticsTests : IDisposable
{
    private readonly string _root;
    private readonly TestPathProvider _paths;

    public SignedLicensingAndDiagnosticsTests()
    {
        _root = Path.Combine(Path.GetTempPath(), $"dc-p4-{Guid.NewGuid():N}");
        _paths = new TestPathProvider(_root);
        _paths.EnsureDirectoriesExist();
    }

    [Fact]
    public void RsaVerifier_FailsClosed_WhenNoPublicKeyConfigured()
    {
        var verifier = new RsaLicenseTokenVerifier(Options.Create(new LicenseVerifierOptions()));

        Assert.False(verifier.IsConfigured);

        var result = verifier.Verify(
            new EntitlementRecordDto
            {
                EntitlementId = "ent.test",
                SignedToken = "a.b"
            },
            DateTimeOffset.UtcNow);

        Assert.False(result.IsValid);
    }

    [Fact]
    public void RsaVerifier_AcceptsValidToken_AndRejectsTamperedWrongKeyMismatchAndExpired()
    {
        using var issuerKey = RSA.Create(2048);
        using var otherKey = RSA.Create(2048);

        var publicPem = issuerKey.ExportSubjectPublicKeyInfoPem();
        var otherPublicPem = otherKey.ExportSubjectPublicKeyInfoPem();

        var verifier = new RsaLicenseTokenVerifier(Options.Create(new LicenseVerifierOptions
        {
            PublicKeyPem = publicPem
        }));
        var wrongKeyVerifier = new RsaLicenseTokenVerifier(Options.Create(new LicenseVerifierOptions
        {
            PublicKeyPem = otherPublicPem
        }));

        var now = DateTimeOffset.UtcNow;
        var validToken = SignToken(issuerKey, new RsaLicenseTokenVerifier.SignedEntitlementPayload
        {
            EntitlementId = "ent.pack.sky",
            PackId = "pack.sky",
            IssuedAtUtc = now.AddMinutes(-5),
            ExpiresAtUtc = now.AddDays(30)
        });

        var record = new EntitlementRecordDto
        {
            EntitlementId = "ent.pack.sky",
            PackId = "pack.sky",
            SignedToken = validToken,
            IssuedAtUtc = now.AddMinutes(-5)
        };

        Assert.True(verifier.IsConfigured);
        Assert.True(verifier.Verify(record, now).IsValid);

        // Wrong public key
        Assert.False(wrongKeyVerifier.Verify(record, now).IsValid);

        // Mismatched entitlement ID
        Assert.False(verifier.Verify(record with { EntitlementId = "ent.pack.other" }, now).IsValid);

        // Tampered payload
        var parts = validToken.Split('.');
        var tamperedPayload = RsaLicenseTokenVerifier.EncodeBase64Url(
            Encoding.UTF8.GetBytes("{\"entitlementId\":\"ent.pack.sky\"}"));
        Assert.False(verifier.Verify(record with { SignedToken = $"{tamperedPayload}.{parts[1]}" }, now).IsValid);

        // Expired token
        var expiredToken = SignToken(issuerKey, new RsaLicenseTokenVerifier.SignedEntitlementPayload
        {
            EntitlementId = "ent.pack.sky",
            IssuedAtUtc = now.AddDays(-10),
            ExpiresAtUtc = now.AddDays(-1)
        });
        var expiredResult = verifier.Verify(record with { SignedToken = expiredToken }, now);
        Assert.False(expiredResult.IsValid);
        Assert.True(expiredResult.IsExpired);
    }

    [Fact]
    public async Task DiagnosticsExporter_CreatesZipWithLogsAndSystemInfo_AndExcludesEntitlements()
    {
        File.WriteAllText(Path.Combine(_paths.AppDataRootDirectory, FileSystemLicenseStore.FileName), "secret-token");
        File.WriteAllText(Path.Combine(_paths.LogsDirectory, "companion-2026-12-24.log"), "sample log line");

        var settingsService = new SettingsService(new InMemorySettingsStore());
        var exporter = new ZipDiagnosticsBundleExporter(
            _paths,
            settingsService,
            new AssemblyAppVersionProvider(),
            NullLogger<ZipDiagnosticsBundleExporter>.Instance);

        var outputZip = Path.Combine(_root, "support.zip");
        var result = await exporter.ExportAsync(outputZip, "SdkNotInstalled");

        Assert.True(result.Succeeded);
        Assert.True(File.Exists(outputZip));

        using var archive = ZipFile.OpenRead(outputZip);
        var entryNames = archive.Entries.Select(e => e.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.Contains("system-info.json", entryNames);
        Assert.Contains("logs/companion-2026-12-24.log", entryNames);
        Assert.DoesNotContain(FileSystemLicenseStore.FileName, entryNames);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static string SignToken(RSA rsa, RsaLicenseTokenVerifier.SignedEntitlementPayload payload)
    {
        var payloadJson = JsonSerializer.Serialize(payload, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });
        var payloadBytes = Encoding.UTF8.GetBytes(payloadJson);
        var signatureBytes = rsa.SignData(payloadBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        return $"{RsaLicenseTokenVerifier.EncodeBase64Url(payloadBytes)}.{RsaLicenseTokenVerifier.EncodeBase64Url(signatureBytes)}";
    }

    private sealed class InMemorySettingsStore : ISettingsStore
    {
        private AppSettings _settings = AppSettings.Default;

        public Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(_settings);

        public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
        {
            _settings = settings;
            return Task.CompletedTask;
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
