namespace DesktopCompanion.App.Platform;

/// <summary>
/// Prevents multiple concurrent Desktop Companion processes for the current Windows user session
/// and signals the running instance to reveal the Control Panel when launched again.
/// </summary>
public sealed class SingleInstanceGuard : IDisposable
{
    private const string MutexName = @"Local\DesktopCompanion.SingleInstance";
    private const string ShowSignalName = @"Local\DesktopCompanion.ShowControlPanel";

    private readonly Mutex _mutex;
    private readonly EventWaitHandle _showSignal;
    private CancellationTokenSource? _listenCts;
    private Task? _listenTask;
    private bool _disposed;

    public SingleInstanceGuard()
    {
        _mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        _showSignal = new EventWaitHandle(initialState: false, EventResetMode.AutoReset, ShowSignalName);
        IsPrimaryInstance = createdNew;
    }

    public bool IsPrimaryInstance { get; }

    public void StartListening(Action onShowRequested)
    {
        if (!IsPrimaryInstance || _listenTask is not null)
        {
            return;
        }

        var cts = new CancellationTokenSource();
        _listenCts = cts;
        _listenTask = Task.Run(() =>
        {
            WaitHandle[] handles = [_showSignal, cts.Token.WaitHandle];
            while (!cts.IsCancellationRequested)
            {
                var signaled = WaitHandle.WaitAny(handles);
                if (signaled == 0 && !cts.IsCancellationRequested)
                {
                    onShowRequested();
                }
                else
                {
                    break;
                }
            }
        }, cts.Token);
    }

    public void SignalPrimaryInstance()
    {
        try
        {
            _showSignal.Set();
        }
        catch
        {
            // Ignore if primary instance exited concurrently.
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_listenCts is not null)
        {
            _listenCts.Cancel();
            try
            {
                _listenTask?.Wait(TimeSpan.FromMilliseconds(250));
            }
            catch
            {
                // Ignore shutdown wait issues.
            }

            _listenCts.Dispose();
            _listenCts = null;
        }

        _showSignal.Dispose();

        if (IsPrimaryInstance)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Ignore if released from a different thread during abnormal shutdown.
            }
        }

        _mutex.Dispose();
    }
}
