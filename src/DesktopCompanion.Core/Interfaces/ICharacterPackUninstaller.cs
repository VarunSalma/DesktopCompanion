using DesktopCompanion.Core.Entities;

namespace DesktopCompanion.Core.Interfaces;

/// <summary>
/// Removes externally installed character packs while protecting built-in free characters.
/// </summary>
public interface ICharacterPackUninstaller
{
    Task<CharacterPackUninstallResult> UninstallAsync(
        CharacterDefinition character,
        CancellationToken cancellationToken = default);
}

public sealed record CharacterPackUninstallResult(bool Succeeded, string? ErrorMessage = null);
