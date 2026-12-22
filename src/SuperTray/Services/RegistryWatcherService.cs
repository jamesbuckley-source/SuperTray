using System.Runtime.InteropServices;

namespace SuperTray.Services;

/// <summary>
/// Watches <c>HKCU\Control Panel\NotifyIconSettings</c> on a dedicated background thread using <c>RegNotifyChangeKeyValue</c>
/// with burst debouncing and self-write suppression.
/// </summary>
public sealed class RegistryWatcherService : IDisposable
{
    private static readonly IntPtr HKeyCurrentUser = new(unchecked((int)0x80000001));
    private const int KeyNotify = 0x0010;
    private const uint RegNotifyChangeName = 0x00000001;
    private const uint RegNotifyChangeLastSet = 0x00000004;
    private const int DebounceMs = 350;

    private readonly object _lifecycleLock = new();
    private ManualResetEvent? _stopEvent;
    private Thread? _workerThread;
    private long _suppressUntilUtcTicks;
    private bool _disposed;

    /// <summary>
    /// Raised after a debounced change is detected in <c>HKCU\Control Panel\NotifyIconSettings</c> outside a suppression window.
    /// </summary>
    public event EventHandler? RegistryChanged;

    /// <summary>
    /// Starts watching the registry key on a background thread if not already running.
    /// </summary>
    public void Start()
    {
        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_workerThread is not null)
            {
                return;
            }

            _stopEvent = new ManualResetEvent(false);
            _workerThread = new Thread(() => WatchLoop(_stopEvent))
            {
                IsBackground = true,
                Name = "SuperTray.RegistryWatcher"
            };
            _workerThread.Start();
        }
    }

    /// <summary>
    /// Suppresses <see cref="RegistryChanged"/> notifications for the specified <paramref name="duration"/>
    /// so SuperTray's own registry writes do not trigger redundant reload loops.
    /// </summary>
    public void SuppressNotifications(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
        {
            return;
        }

        long targetTicks = (DateTime.UtcNow + duration).Ticks;
        while (true)
        {
            long currentTicks = Interlocked.Read(ref _suppressUntilUtcTicks);
            if (targetTicks <= currentTicks)
            {
                return;
            }

            if (Interlocked.CompareExchange(ref _suppressUntilUtcTicks, targetTicks, currentTicks) == currentTicks)
            {
                return;
            }
        }
    }

    private void WatchLoop(ManualResetEvent stopEvent)
    {
        IntPtr hKey = IntPtr.Zero;
        using var changeEvent = new AutoResetEvent(false);
        WaitHandle[] waitHandles = [stopEvent, changeEvent];

        try
        {
            while (!stopEvent.WaitOne(0))
            {
                if (hKey == IntPtr.Zero)
                {
                    int openResult = RegOpenKeyExW(
                        HKeyCurrentUser,
                        WindowsRegistryTrayStore.NotifyIconSettingsSubKey,
                        0,
                        KeyNotify,
                        out hKey);

                    if (openResult != 0 || hKey == IntPtr.Zero)
                    {
                        hKey = IntPtr.Zero;
                        if (stopEvent.WaitOne(2000))
                        {
                            break;
                        }
                        continue;
                    }
                }

                changeEvent.Reset();
                int notifyResult = RegNotifyChangeKeyValue(
                    hKey,
                    bWatchSubtree: true,
                    RegNotifyChangeName | RegNotifyChangeLastSet,
                    changeEvent.SafeWaitHandle.DangerousGetHandle(),
                    fAsynchronous: true);

                if (notifyResult != 0)
                {
                    RegCloseKey(hKey);
                    hKey = IntPtr.Zero;
                    if (stopEvent.WaitOne(1000))
                    {
                        break;
                    }
                    continue;
                }

                int signaled = WaitHandle.WaitAny(waitHandles);
                if (signaled == 0)
                {
                    break;
                }

                // Debounce rapid bursts of registry writes by waiting for a quiet period.
                bool stopRequested = false;
                while (true)
                {
                    changeEvent.Reset();
                    int debounceArmResult = RegNotifyChangeKeyValue(
                        hKey,
                        bWatchSubtree: true,
                        RegNotifyChangeName | RegNotifyChangeLastSet,
                        changeEvent.SafeWaitHandle.DangerousGetHandle(),
                        fAsynchronous: true);

                    if (debounceArmResult != 0)
                    {
                        RegCloseKey(hKey);
                        hKey = IntPtr.Zero;
                        stopRequested = stopEvent.WaitOne(DebounceMs);
                        break;
                    }

                    int debounceSignaled = WaitHandle.WaitAny(waitHandles, DebounceMs);
                    if (debounceSignaled == 0)
                    {
                        stopRequested = true;
                        break;
                    }

                    if (debounceSignaled == WaitHandle.WaitTimeout)
                    {
                        break;
                    }
                }

                if (stopRequested)
                {
                    break;
                }

                if (DateTime.UtcNow.Ticks < Interlocked.Read(ref _suppressUntilUtcTicks))
                {
                    continue;
                }

                try
                {
                    RegistryChanged?.Invoke(this, EventArgs.Empty);
                }
                catch
                {
                    // Never allow event subscriber exceptions to terminate the watcher thread.
                }
            }
        }
        finally
        {
            if (hKey != IntPtr.Zero)
            {
                RegCloseKey(hKey);
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        ManualResetEvent? stopEvent;
        Thread? workerThread;

        lock (_lifecycleLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            stopEvent = _stopEvent;
            workerThread = _workerThread;
            _stopEvent = null;
            _workerThread = null;
        }

        stopEvent?.Set();
        workerThread?.Join(TimeSpan.FromSeconds(2));
        stopEvent?.Dispose();
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int RegOpenKeyExW(
        IntPtr hKey,
        string lpSubKey,
        uint ulOptions,
        int samDesired,
        out IntPtr phkResult);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    private static extern int RegNotifyChangeKeyValue(
        IntPtr hKey,
        [MarshalAs(UnmanagedType.Bool)] bool bWatchSubtree,
        uint dwNotifyFilter,
        IntPtr hEvent,
        [MarshalAs(UnmanagedType.Bool)] bool fAsynchronous);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    private static extern int RegCloseKey(IntPtr hKey);
}
