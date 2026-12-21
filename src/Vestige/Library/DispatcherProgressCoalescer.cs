using System.Windows.Threading;

namespace Vestige.Library;

// Coalesces worker-thread reports so a busy dispatcher has at most one queued
// callback; when it catches up, only the newest value is delivered.
internal sealed class DispatcherProgressCoalescer<T>(Dispatcher dispatcher, Action<T> apply) : IDisposable
{
    private readonly object gate = new();
    private T? latest;
    private bool hasLatest;
    private bool scheduled;
    private bool disposed;

    internal void Report(T value)
    {
        lock (gate)
        {
            if (disposed) return;
            latest = value;
            hasLatest = true;
            if (scheduled) return;
            scheduled = true;
            dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Drain));
        }
    }

    private void Drain()
    {
        T? value;
        lock (gate)
        {
            if (disposed)
            {
                scheduled = false;
                hasLatest = false;
                return;
            }
            if (!hasLatest)
            {
                scheduled = false;
                return;
            }
            value = latest;
            hasLatest = false;
            scheduled = false;
        }
        apply(value!);
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            hasLatest = false;
        }
    }
}
