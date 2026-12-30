namespace DesktopCompanion.Infrastructure.Licensing;

/// <summary>
/// Configuration for RSA-PSS/SHA-256 verification of signed commercial pack entitlement tokens.
/// Store ONLY the public key PEM in client configuration; never ship private signing keys in the app.
/// </summary>
public sealed class LicenseVerifierOptions
{
    public string? PublicKeyPem { get; set; }
}
