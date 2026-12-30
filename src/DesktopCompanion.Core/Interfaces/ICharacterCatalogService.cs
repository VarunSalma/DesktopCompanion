using DesktopCompanion.Core.Entities;

namespace DesktopCompanion.Core.Interfaces;

/// <summary>
/// Discovers independent built-in and installed character packs from external storage.
/// </summary>
public interface ICharacterCatalogService
{
    Task<IReadOnlyList<CharacterDefinition>> GetCharactersAsync(CancellationToken cancellationToken = default);

    Task<CharacterDefinition?> GetCharacterByIdAsync(string characterId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CharacterPack>> GetPacksAsync(CancellationToken cancellationToken = default);
}
