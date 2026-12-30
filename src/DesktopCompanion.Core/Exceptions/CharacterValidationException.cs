namespace DesktopCompanion.Core.Exceptions;

/// <summary>
/// Thrown when a character manifest or asset directory fails structural or security validation.
/// </summary>
public sealed class CharacterValidationException : CompanionException
{
    public CharacterValidationException(string characterId, string message)
        : base(message)
    {
        CharacterId = characterId;
    }

    public CharacterValidationException(string characterId, string message, Exception innerException)
        : base(message, innerException)
    {
        CharacterId = characterId;
    }

    public string CharacterId { get; }
}
