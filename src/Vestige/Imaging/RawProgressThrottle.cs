using System.Diagnostics;

namespace Vestige.Imaging;

// LibRaw can report much more frequently than WPF needs to repaint. Keep the first
// report and stage changes immediate, but coalesce repetitive progress callbacks.
internal sealed class RawProgressThrottle(Action report, TimeSpan interval)
{
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private bool reported;

    internal void Report(bool force = false)
    {
        if (!force && reported && clock.Elapsed < interval) return;
        reported = true;
        clock.Restart();
        report();
    }
}
