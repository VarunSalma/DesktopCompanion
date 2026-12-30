using System.Text;
using DesktopCompanion.Core.Interfaces;
using Microsoft.Extensions.Logging;

namespace DesktopCompanion.Infrastructure.Logging;

/// <summary>
/// Lightweight daily rolling file logger provider writing diagnostic entries
/// to %LOCALAPPDATA%\DesktopCompanion\Logs\companion-YYYY-MM-DD.log.
/// </summary>
public sealed class DailyFileLoggerProvider : ILoggerProvider
{
    private readonly IStoragePathProvider _pathProvider;
    private readonly LogLevel _minimumLevel;
    private readonly object _writeLock = new();

    private bool _disposed;

    public DailyFileLoggerProvider(IStoragePathProvider pathProvider, LogLevel minimumLevel = LogLevel.Information)
    {
        _pathProvider = pathProvider;
        _minimumLevel = minimumLevel;
    }

    public ILogger CreateLogger(string categoryName) =>
        new DailyFileLogger(this, categoryName, _minimumLevel);

    internal void WriteLine(string formattedLine)
    {
        if (_disposed)
        {
            return;
        }

        lock (_writeLock)
        {
            try
            {
                _pathProvider.EnsureDirectoriesExist();
                var fileName = $"companion-{DateTime.UtcNow:yyyy-MM-dd}.log";
                var filePath = Path.Combine(_pathProvider.LogsDirectory, fileName);
                File.AppendAllText(filePath, formattedLine + Environment.NewLine, Encoding.UTF8);
            }
            catch
            {
                // Logging failures must never crash the desktop application.
            }
        }
    }

    public void Dispose()
    {
        _disposed = true;
    }

    private sealed class DailyFileLogger : ILogger
    {
        private readonly DailyFileLoggerProvider _provider;
        private readonly string _categoryName;
        private readonly LogLevel _minimumLevel;

        public DailyFileLogger(DailyFileLoggerProvider provider, string categoryName, LogLevel minimumLevel)
        {
            _provider = provider;
            _categoryName = categoryName;
            _minimumLevel = minimumLevel;
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) =>
            logLevel >= _minimumLevel && logLevel != LogLevel.None;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            var message = formatter(state, exception);
            var builder = new StringBuilder()
                .Append(DateTimeOffset.UtcNow.ToString("O"))
                .Append(" [")
                .Append(logLevel.ToString().ToUpperInvariant())
                .Append("] ")
                .Append(_categoryName)
                .Append(": ")
                .Append(message);

            if (exception is not null)
            {
                builder.AppendLine().Append(exception);
            }

            _provider.WriteLine(builder.ToString());
        }
    }
}
