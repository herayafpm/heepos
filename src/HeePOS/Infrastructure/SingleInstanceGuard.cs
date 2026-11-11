using System.Threading;

namespace HeePOS.Infrastructure;

/// <summary>
/// Process-wide named mutex used to keep a single HeePOS instance per Windows
/// session. The mutex is released when the guard is disposed.
/// </summary>
public sealed class SingleInstanceGuard : IDisposable
{
    private readonly Mutex _mutex;
    private bool _owned;

    private SingleInstanceGuard(Mutex mutex)
    {
        _mutex = mutex;
        _owned = true;
    }

    public static SingleInstanceGuard? TryAcquire(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Nama mutex tunggal tidak boleh kosong.", nameof(name));

        var mutex = new Mutex(initiallyOwned: false, name, out _);
        try
        {
            if (mutex.WaitOne(0)) return new SingleInstanceGuard(mutex);
        }
        catch (AbandonedMutexException)
        {
            // The previous owner crashed without releasing the mutex; take it over.
            return new SingleInstanceGuard(mutex);
        }
        catch
        {
            mutex.Dispose();
            throw;
        }
        mutex.Dispose();
        return null;
    }

    public void Dispose()
    {
        if (_owned)
        {
            _owned = false;
            try { _mutex.ReleaseMutex(); } catch (ApplicationException) { /* not owned anymore */ }
        }
        _mutex.Dispose();
    }
}
