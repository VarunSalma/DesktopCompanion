namespace DesktopCompanion.Core.Entities;

/// <summary>
/// Domain representation of persisted user settings.
/// </summary>
public sealed record AppSettings
{
    public string? ActiveCharacterId { get; init; }

    public bool AlwaysOnTop { get; init; } = true;

    public bool StartWithWindows { get; init; }

    public double Scale { get; init; } = 1.0;

    public double Opacity { get; init; } = 1.0;

    public bool LockPosition { get; init; }

    public bool EnableGravityAndSnap { get; init; } = true;

    public bool ClickThroughEnabled { get; init; }

    public bool ShowCompanionWindow { get; init; } = true;

    public bool StartMinimizedToTray { get; init; }

    public double? WindowLeft { get; init; }

    public double? WindowTop { get; init; }

    public double WindowWidth { get; init; } = 360;

    public double WindowHeight { get; init; } = 480;

    public DateTimeOffset LastUpdatedUtc { get; init; } = DateTimeOffset.UtcNow;

    public static AppSettings Default { get; } = new();
}
