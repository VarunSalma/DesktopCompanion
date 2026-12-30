using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DesktopCompanion.Contracts.Characters;
using DesktopCompanion.Core.Interfaces;
using DesktopCompanion.Infrastructure.Licensing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace DesktopCompanion.Core.Tests;

public sealed class LicenseImportServiceTests : IDisposable
{
    private readonly string _root;

    public LicenseImportServiceTests()
    {
        _root = Path.Combine(Path.GetTempPath(), $"dc-import-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_root);
    }

    [Fact]
    public async Task ImportFromFileAsync_RejectsWhenVerifierUnconfigured()
    {
        var filePath = WriteLicenseFile("unconfigured.dclic", new EntitlementRecordDto
        {
            EntitlementId = "ent.pack.a",
            SignedToken = "a.b"
        });

        var store = new InMemoryLicenseStore();
        var service = new FileSystemLicenseImportService(
            store,
            new RsaLicenseTokenVerifier(Options.Create(new LicenseVerifierOptions())),
            TimeProvider.System,
            NullLogger<FileSystemLicenseImportService>.Instance);

        var result = await service.ImportFromFileAsync(filePath);

        Assert.False(result.Succeeded);
        Assert.Empty(store.Records);
    }

    [Fact]
    public async Task ImportFromFileAsync_RejectsTamperedToken_WithoutSaving()
    {
        using var rsa = RSA.Create(2048);
        var verifier = new RsaLicenseTokenVerifier(Options.Create(new LicenseVerifierOptions
        {
            PublicKeyPem = rsa.ExportSubjectPublicKeyInfoPem()
        }));

        var filePath = WriteLicenseFile("tampered.dclic", new EntitlementRecordDto
        {
            EntitlementId = "ent.pack.a",
            SignedToken = "eyJlbnRpdGxlbWVudElkIjoiZW50LnBhY2suYSJ9.aW52YWxpZA"
        });

        var store = new InMemoryLicenseStore();
        var service = new FileSystemLicenseImportService(
            store,
            verifier,
            TimeProvider.System,
            NullLogger<FileSystemLicenseImportService>.Instance);

        var result = await service.ImportFromFileAsync(filePath);

        Assert.False(result.Succeeded);
        Assert.Empty(store.Records);
    }

    [Fact]
    public async Task ImportFromFileAsync_PersistsAndUpdatesValidSignedToken()
    {
        using var rsa = RSA.Create(2048);
        var verifier = new RsaLicenseTokenVerifier(Options.Create(new LicenseVerifierOptions
        {
            PublicKeyPem = rsa.ExportSubjectPublicKeyInfoPem()
        }));

        var now = DateTimeOffset.UtcNow;
        var token1 = SignToken(rsa, new RsaLicenseTokenVerifier.SignedEntitlementPayload
        {
            EntitlementId = "ent.pack.aurora",
            PackId = "pack.aurora",
            IssuedAtUtc = now.AddMinutes(-5),
            ExpiresAtUtc = now.AddDays(30)
        });
        var token2 = SignToken(rsa, new RsaLicenseTokenVerifier.SignedEntitlementPayload
        {
            EntitlementId = "ent.pack.aurora",
            PackId = "pack.aurora",
            IssuedAtUtc = now,
            ExpiresAtUtc = now.AddDays(90)
        });

        var store = new InMemoryLicenseStore();
        var service = new FileSystemLicenseImportService(
            store,
            verifier,
            TimeProvider.System,
            NullLogger<FileSystemLicenseImportService>.Instance);

        var firstFile = WriteLicenseFile("first.dclic", new EntitlementRecordDto
        {
            EntitlementId = "ent.pack.aurora",
            PackId = "pack.aurora",
            SignedToken = token1,
            IssuedAtUtc = now.AddMinutes(-5)
        });
        var secondFile = WriteLicenseFile("second.dclic", new EntitlementRecordDto
        {
            EntitlementId = "ent.pack.aurora",
            PackId = "pack.aurora",
            SignedToken = token2,
            IssuedAtUtc = now
        });

        var firstResult = await service.ImportFromFileAsync(firstFile);
        var secondResult = await service.ImportFromFileAsync(secondFile);

        Assert.True(firstResult.Succeeded);
        Assert.True(secondResult.Succeeded);
        Assert.Single(store.Records);
        Assert.Equal(token2, store.Records[0].SignedToken);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string WriteLicenseFile(string fileName, EntitlementRecordDto record)
    {
        var path = Path.Combine(_root, fileName);
        var json = JsonSerializer.Serialize(record, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });
        File.WriteAllText(path, json);
        return path;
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

    private sealed class InMemoryLicenseStore : ILicenseStore
    {
        public List<EntitlementRecordDto> Records { get; private set; } = [];

        public Task<IReadOnlyList<EntitlementRecordDto>> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<EntitlementRecordDto>>(Records);

        public Task SaveAsync(IReadOnlyList<EntitlementRecordDto> records, CancellationToken cancellationToken = default)
        {
            Records = records.ToList();
            return Task.CompletedTask;
        }
    }
}
