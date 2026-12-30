namespace DesktopCompanion.Core.Exceptions;

/// <summary>
/// Base exception for controlled domain and orchestration errors in Desktop Companion.
/// </summary>
public class CompanionException : Exception
{
    public CompanionException(string message)
        : base(message)
    {
    }

    public CompanionException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
