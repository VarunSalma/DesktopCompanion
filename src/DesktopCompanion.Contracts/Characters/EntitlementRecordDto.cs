namespace DesktopCompanion.Contracts.Characters;

/// <summary>
/// Persisted signed entitlement record for a future paid character pack.
/// Signature verification must be performed by ILicenseTokenVerifier before trusting IsEntitled.
/// </summary>
public sealed record EntitlementRecordDto
{
    public int SchemaVersion { get; init; } = 1;

    public required string EntitlementId { get; init; }

    public string? PackId { get; init; }

    public required string SignedToken { get; init; }

    public DateTimeOffset IssuedAtUtc { get; init; }

    public DateTimeOffset? ExpiresAtUtc { get; init; }
}
