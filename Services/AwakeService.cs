using System.Runtime.InteropServices;

namespace RustCommandCenter.Services;

public enum AwakeMode
{
    Off = 0,
    Minutes30 = 1,
    Hours2 = 2,
    Indefinite = 3
}

public sealed class AwakeService : IDisposable
{
    private const uint ES_CONTINUOUS = 0x80000000;
    private const uint ES_SYSTEM_REQUIRED = 0x00000001;
    private const uint ES_DISPLAY_REQUIRED = 0x00000002;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint SetThreadExecutionState(uint esFlags);

    private readonly object _sync = new();
    private readonly AutoResetEvent _signal = new(false);
    private Thread? _workerThread;
    private AwakeMode _mode = AwakeMode.Off;
    private DateTime? _expiresAt;
    private bool _disposed;

    public event EventHandler? StateChanged;

    public AwakeMode CurrentMode
    {
        get
        {
            lock (_sync)
            {
                CheckExpirationLocked();
                return _mode;
            }
        }
    }

    public DateTime? ExpiresAt
    {
        get
        {
            lock (_sync)
            {
                CheckExpirationLocked();
                return _expiresAt;
            }
        }
    }

    public bool IsActive
    {
        get
        {
            lock (_sync)
            {
                CheckExpirationLocked();
                return _mode != AwakeMode.Off;
            }
        }
    }

    public void SetMode(AwakeMode mode)
    {
        bool notify = false;

        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            _mode = mode;
            _expiresAt = mode switch
            {
                AwakeMode.Minutes30 => DateTime.Now.AddMinutes(30),
                AwakeMode.Hours2 => DateTime.Now.AddHours(2),
                _ => null
            };

            if (mode != AwakeMode.Off && _workerThread is null)
            {
                _workerThread = new Thread(WorkerLoop)
                {
                    IsBackground = true,
                    Name = "RustCommandCenter.AwakeWorker"
                };
                _workerThread.Start();
            }

            _signal.Set();
            notify = true;
        }

        if (notify)
            StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public string GetStatusText()
    {
        AwakeMode mode;
        DateTime? expiresAt;

        lock (_sync)
        {
            CheckExpirationLocked();
            mode = _mode;
            expiresAt = _expiresAt;
        }

        if (mode == AwakeMode.Off)
            return "Uyanık Tutma: Kapalı";

        if (mode == AwakeMode.Indefinite || expiresAt is null)
            return "Uyanık Tutma: Süresiz Aktif";

        var remaining = expiresAt.Value - DateTime.Now;
        if (remaining <= TimeSpan.Zero)
            return "Uyanık Tutma: Kapalı";

        if (remaining.TotalHours >= 1)
        {
            return $"Uyanık Tutma: Aktif (Kalan: {(int)remaining.TotalHours} sa {remaining.Minutes:D2} dk)";
        }

        return $"Uyanık Tutma: Aktif (Kalan: {remaining.Minutes} dk {remaining.Seconds:D2} sn)";
    }

    public void Dispose()
    {
        Thread? threadToJoin;

        lock (_sync)
        {
            if (_disposed)
                return;

            _disposed = true;
            _mode = AwakeMode.Off;
            _expiresAt = null;
            threadToJoin = _workerThread;
            _workerThread = null;
            _signal.Set();
        }

        if (threadToJoin is not null && threadToJoin.IsAlive)
        {
            try
            {
                threadToJoin.Join(1000);
            }
            catch
            {
                // Best-effort join on shutdown
            }
        }

        _signal.Dispose();
    }

    private void CheckExpirationLocked()
    {
        if (_mode != AwakeMode.Off && _expiresAt.HasValue && DateTime.Now >= _expiresAt.Value)
        {
            _mode = AwakeMode.Off;
            _expiresAt = null;
            if (!_disposed)
                _signal.Set();
        }
    }

    private void WorkerLoop()
    {
        try
        {
            while (true)
            {
                AwakeMode mode;
                DateTime? expiresAt;
                bool disposed;

                lock (_sync)
                {
                    disposed = _disposed;
                    if (!disposed)
                        CheckExpirationLocked();

                    mode = _mode;
                    expiresAt = _expiresAt;
                }

                if (disposed)
                    break;

                if (mode == AwakeMode.Off)
                {
                    _ = SetThreadExecutionState(ES_CONTINUOUS);
                    _signal.WaitOne();
                    continue;
                }

                _ = SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED);

                if (expiresAt is null)
                {
                    _signal.WaitOne();
                    continue;
                }

                var remaining = expiresAt.Value - DateTime.Now;
                if (remaining <= TimeSpan.Zero)
                {
                    bool expiredNow = false;
                    lock (_sync)
                    {
                        if (_mode != AwakeMode.Off && _expiresAt.HasValue && DateTime.Now >= _expiresAt.Value)
                        {
                            _mode = AwakeMode.Off;
                            _expiresAt = null;
                            expiredNow = true;
                        }
                    }

                    _ = SetThreadExecutionState(ES_CONTINUOUS);

                    if (expiredNow)
                        StateChanged?.Invoke(this, EventArgs.Empty);

                    continue;
                }

                var waitMs = (int)Math.Min(remaining.TotalMilliseconds + 50, int.MaxValue);
                var signaled = _signal.WaitOne(Math.Max(waitMs, 100));

                if (!signaled)
                {
                    bool expiredNow = false;
                    lock (_sync)
                    {
                        if (_mode != AwakeMode.Off && _expiresAt.HasValue && DateTime.Now >= _expiresAt.Value)
                        {
                            _mode = AwakeMode.Off;
                            _expiresAt = null;
                            expiredNow = true;
                        }
                    }

                    if (expiredNow)
                    {
                        _ = SetThreadExecutionState(ES_CONTINUOUS);
                        StateChanged?.Invoke(this, EventArgs.Empty);
                    }
                }
            }
        }
        finally
        {
            _ = SetThreadExecutionState(ES_CONTINUOUS);
        }
    }
}
