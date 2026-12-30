using DesktopCompanion.Core.Entities;

namespace DesktopCompanion.Core.Interfaces;

/// <summary>
/// Validates character package structure, manifest integrity, and path containment
/// prior to passing assets to the Live2D renderer.
/// </summary>
public interface ICharacterPackValidator
{
    CharacterValidationResult Validate(CharacterDefinition character);
}

public sealed record CharacterValidationResult(bool IsValid, IReadOnlyList<string> Errors)
{
    public static CharacterValidationResult Success { get; } = new(true, []);

    public static CharacterValidationResult Failure(params string[] errors) => new(false, errors);
}
