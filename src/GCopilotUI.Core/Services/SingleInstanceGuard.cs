using System.Security.Cryptography;
using System.Text;

namespace GCopilotUI.Core.Services;

// Menjaga agar hanya satu instance GCopilotUI yang berjalan per lokasi folder portable (mencegah konflik tulis ke data/)
public sealed class SingleInstanceGuard : IDisposable
{
    private Mutex? _mutex;
    private bool _ownsMutex;
    private EventWaitHandle? _activationEvent;
    private ManualResetEventSlim? _stopListenerEvent;
    private Thread? _listenerThread;
    private bool _disposed;

    private SingleInstanceGuard(string mutexName, string activationEventName, Mutex mutex, bool ownsMutex)
    {
        MutexName = mutexName;
        ActivationEventName = activationEventName;
        _mutex = mutex;
        _ownsMutex = ownsMutex;

        // Buat event aktivasi lebih awal agar sinyal instance kedua tidak hilang sebelum listener dimulai
        if (ownsMutex)
        {
            try
            {
                _activationEvent = new EventWaitHandle(false, EventResetMode.AutoReset, activationEventName);
            }
            catch
            {
                _activationEvent = null;
            }
        }
    }

    public string MutexName { get; }
    public string ActivationEventName { get; }
    public bool IsPrimaryInstance => _ownsMutex;

    // Membuat pasangan nama named mutex & event unik berbasis lokasi folder portable yang dinormalisasi
    public static (string MutexName, string ActivationEventName) BuildNames(string baseDirectory)
    {
        var normalized = NormalizeBaseDirectory(baseDirectory);
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        var shortHash = Convert.ToHexStringLower(hashBytes)[..16];
        return ($"Local\\GCopilotUI_Mutex_{shortHash}", $"Local\\GCopilotUI_Activate_{shortHash}");
    }

    // Mencoba mengambil kepemilikan named mutex untuk folder portable aktif; mendukung batas tunggu opsional saat restart pasca-update
    public static SingleInstanceGuard TryAcquire(string? baseDirectory = null, TimeSpan? waitTimeout = null)
    {
        var resolvedBase = string.IsNullOrWhiteSpace(baseDirectory) ? AppContext.BaseDirectory : baseDirectory;
        var (mutexName, activationEventName) = BuildNames(resolvedBase);

        var mutex = new Mutex(initiallyOwned: true, name: mutexName, createdNew: out var createdNew);
        var owns = createdNew;

        if (!owns && waitTimeout is { TotalMilliseconds: > 0 } timeout)
        {
            try
            {
                owns = mutex.WaitOne(timeout);
            }
            catch (AbandonedMutexException)
            {
                // Mutex ditinggalkan proses sebelumnya yang crash -> ambil alih dengan aman
                owns = true;
            }
        }
        else if (!owns)
        {
            try
            {
                owns = mutex.WaitOne(0);
            }
            catch (AbandonedMutexException)
            {
                owns = true;
            }
        }

        return new SingleInstanceGuard(mutexName, activationEventName, mutex, owns);
    }
    // Memberi sinyal kepada instance utama yang sedang berjalan agar jendelanya difokuskan ke depan
    public bool SignalExistingInstance()
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(ActivationEventName, out var existingEvent))
            {
                using (existingEvent)
                {
                    return existingEvent.Set();
                }
            }
        }
        catch
        {
            // Abaikan error OS jika handle belum/tidak tersedia
        }

        return false;
    }

    // Memulai listener latar belakang pada instance utama untuk menerima sinyal aktivasi dari instance kedua
    public void StartActivationListener(Action onSecondInstanceRequested)
    {
        ArgumentNullException.ThrowIfNull(onSecondInstanceRequested);
        if (_disposed || !_ownsMutex || _listenerThread is not null)
        {
            return;
        }

        _activationEvent ??= new EventWaitHandle(false, EventResetMode.AutoReset, ActivationEventName);
        _stopListenerEvent = new ManualResetEventSlim(false);

        _listenerThread = new Thread(() =>
        {
            var handles = new WaitHandle[] { _activationEvent, _stopListenerEvent.WaitHandle };
            while (!_disposed)
            {
                try
                {
                    var signaledIndex = WaitHandle.WaitAny(handles);
                    if (signaledIndex == 1 || _disposed)
                    {
                        break;
                    }

                    if (signaledIndex == 0)
                    {
                        onSecondInstanceRequested();
                    }
                }
                catch
                {
                    break;
                }
            }
        })
        {
            IsBackground = true,
            Name = "GCopilotUI.SingleInstanceListener"
        };

        _listenerThread.Start();
    }

    // Melepaskan mutex lebih awal sebelum self-update & restart agar proses baru tidak pernah terblokir
    public void ReleaseForRestart()
    {
        Dispose();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        try
        {
            _stopListenerEvent?.Set();
            _listenerThread?.Join(TimeSpan.FromMilliseconds(300));
        }
        catch
        {
            // Abaikan error shutdown thread listener
        }

        _listenerThread = null;

        try
        {
            _activationEvent?.Dispose();
        }
        catch
        {
        }
        _activationEvent = null;

        try
        {
            _stopListenerEvent?.Dispose();
        }
        catch
        {
        }
        _stopListenerEvent = null;

        if (_mutex is not null)
        {
            if (_ownsMutex)
            {
                try
                {
                    _mutex.ReleaseMutex();
                }
                catch
                {
                    // Abaikan jika thread pelepas berbeda saat proses keluar
                }
                _ownsMutex = false;
            }

            try
            {
                _mutex.Dispose();
            }
            catch
            {
            }
            _mutex = null;
        }
    }

    private static string NormalizeBaseDirectory(string baseDirectory)
    {
        var full = Path.GetFullPath(baseDirectory);
        var trimmed = Path.TrimEndingDirectorySeparator(full);
        return trimmed.ToUpperInvariant();
    }
}
