using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Vestige.Library;

// Serializes Vestige data mutations and full-data snapshots across windows and processes.
internal sealed class VestigeDataLock : IDisposable
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates = new(StringComparer.Ordinal);
    [ThreadStatic] private static Dictionary<string, int>? held;

    private readonly string key;
    private readonly SemaphoreSlim gate;
    private readonly Mutex? mutex;
    private bool nested;
    private bool owns;

    private VestigeDataLock(string dataDirectory, TimeSpan timeout)
    {
        key = Normalize(dataDirectory);
        gate = Gates.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
        held ??= new(StringComparer.Ordinal);
        if (held.TryGetValue(key, out int count))
        {
            held[key] = count + 1;
            nested = true;
            owns = true;
            return;
        }

        if (!gate.Wait(timeout))
            throw new IOException(Ui.Text("Vestige 数据正在被另一个窗口或进程使用，请稍后重试。"));
        try
        {
            string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..32];
            mutex = new Mutex(false, $"Local\\VestigeData-{hash}");
            try
            {
                if (!mutex.WaitOne(timeout))
                    throw new IOException(Ui.Text("Vestige 数据正在被另一个窗口或进程使用，请稍后重试。"));
            }
            catch (AbandonedMutexException)
            {
                // The previous process exited while holding the lock. The mutex is now ours.
            }
            held[key] = 1;
            owns = true;
        }
        catch
        {
            gate.Release();
            throw;
        }
    }

    internal static VestigeDataLock Acquire(string dataDirectory, TimeSpan? timeout = null) =>
        new(dataDirectory, timeout ?? TimeSpan.FromSeconds(30));

    private static string Normalize(string path) =>
        Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToUpperInvariant();

    public void Dispose()
    {
        if (!owns) return;
        owns = false;
        if (nested)
        {
            int count = held![key];
            if (count == 1) held.Remove(key);
            else held[key] = count - 1;
            return;
        }

        held!.Remove(key);
        mutex!.ReleaseMutex();
        mutex.Dispose();
        gate.Release();
    }
}




