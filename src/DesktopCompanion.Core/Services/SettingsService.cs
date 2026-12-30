using DesktopCompanion.Core.Entities;
using DesktopCompanion.Core.Interfaces;

namespace DesktopCompanion.Core.Services;

/// <summary>
/// Thread-safe settings coordinator that persists updates via ISettingsStore
/// and notifies subscribers whenever settings change.
/// </summary>
public sealed class SettingsService : ISettingsService, IDisposable
{
    private readonly ISettingsStore _settingsStore;
    private readonly SemaphoreSlim _lock = new(1, 1);

    private AppSettings _current = AppSettings.Default;
    private bool _disposed;

    public SettingsService(ISettingsStore settingsStore)
    {
        _settingsStore = settingsStore;
    }

    public AppSettings Current => _current;

    public event EventHandler<AppSettings>? SettingsChanged;

    public async Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _current = await _settingsStore.LoadAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _lock.Release();
        }

        SettingsChanged?.Invoke(this, _current);
        return _current;
    }

    public async Task UpdateAsync(
        Func<AppSettings, AppSettings> mutate,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        AppSettings updated;
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var next = mutate(_current) with { LastUpdatedUtc = DateTimeOffset.UtcNow };
            await _settingsStore.SaveAsync(next, cancellationToken).ConfigureAwait(false);
            _current = next;
            updated = next;
        }
        finally
        {
            _lock.Release();
        }

        SettingsChanged?.Invoke(this, updated);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _lock.Dispose();
    }
}
