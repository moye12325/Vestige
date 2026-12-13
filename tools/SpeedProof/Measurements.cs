using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Windows.Media.Imaging;
using Vestige.Imaging;
using Vestige.Library;

namespace SpeedProof;

internal static partial class Program
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    static T Field<T>(object target, string name) => (T)target.GetType().GetField(name, Private)!.GetValue(target)!;
    static T Property<T>(object target, string name) => (T)target.GetType().GetProperty(name)!.GetValue(target)!;
    static long Budget => (long)typeof(ImageThumbnails).GetField("CacheBudget", BindingFlags.NonPublic | BindingFlags.Static)!.GetRawConstantValue()!;

    sealed class Timing(string name)
    {
        readonly List<long> ticks = [];
        public void Stop(long start) => Stop(start, Stopwatch.GetTimestamp());
        public void Stop(long start, long end) => ticks.Add(end - start);
        public void Report(int expected)
        {
            Require(ticks.Count == expected && ticks.All(v => v >= 0));
            ticks.Sort();
            double Us(int percentile) => ticks[(ticks.Count * percentile + 99) / 100 - 1] * 1_000_000d / Stopwatch.Frequency;
            Console.WriteLine($"TIME {name} n={ticks.Count} p50_us={Us(50):F2} p95_us={Us(95):F2} max_us={Us(100):F2}");
        }
    }

    static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    static void Memory(string phase)
    {
        stage = "memory";
        using var process = Process.GetCurrentProcess();
        const long mib = 1024 * 1024;
        Console.WriteLine($"MEM {phase} ws_mib={process.WorkingSet64 / mib} private_mib={process.PrivateMemorySize64 / mib} managed_mib={GC.GetTotalMemory(false) / mib} peak_ws_mib={process.PeakWorkingSet64 / mib}");
    }

    static async Task Benchmark(PhotoFile[] files, string library, string work)
    {
        stage = "pages";
        LoadTheme();
        Collect();
        Memory("baseline");
        await Thumbnails(files);
        await Pages(files, library, work);
        Memory("pages");
        var decoder = new ImageThumbnails();
        await Previews(decoder, files, false);
        await Previews(decoder, Sample(files, 8), true);
        await Pressure(files);
        await Zoom(Sample(files, 8));
    }

    static async Task Thumbnails(PhotoFile[] files)
    {
        stage = "thumb";
        var decoder = new ImageThumbnails();
        var first = new Timing("thumb");
        var repeated = new Timing("reuse");
        var images = new BitmapSource[files.Length];
        for (int pass = 0; pass <= 10; pass++)
        {
            if (pass > 0) stage = "cache";
            var timing = pass == 0 ? first : repeated;
            for (int i = 0; i < files.Length; i++)
            {
                long start = Stopwatch.GetTimestamp();
                var image = await decoder.LoadAsync(files[i], 512, 384, default);
                timing.Stop(start);
                Require(image is { IsFrozen: true, PixelWidth: > 0 and <= 514, PixelHeight: > 0 and <= 386 });
                if (pass == 0) images[i] = image!;
                else Require(ReferenceEquals(images[i], image));
            }
        }
        first.Report(Count);
        repeated.Report(Count * 10);
        Console.WriteLine($"PASS cache hits={Count * 10} checks={Count * 10}");
        Memory("thumb");
        GC.KeepAlive(decoder);
    }

    static async Task Previews(ImageThumbnails decoder, PhotoFile[] files, bool actual)
    {
        stage = actual ? "actual" : "fit";
        var first = new Timing(stage);
        var repeat = new Timing(stage + "Repeat");
        foreach (var timing in new[] { first, repeat })
        {
            foreach (var file in files)
            {
                long start = Stopwatch.GetTimestamp();
                var result = await decoder.LoadPreviewAsync(file, 1920, 1080, actual, default);
                timing.Stop(start);
                Require(result?.Image is { IsFrozen: true, PixelWidth: > 0, PixelHeight: > 0 });
                var image = result!.Image!;
                if (actual) Require(image.PixelWidth == result.SourceWidth && image.PixelHeight == result.SourceHeight);
                else
                {
                    double scale = Math.Min(1, Math.Min(1920d / result.SourceWidth, 1080d / result.SourceHeight));
                    Require(Math.Abs(image.PixelWidth - result.SourceWidth * scale) <= 3 &&
                        Math.Abs(image.PixelHeight - result.SourceHeight * scale) <= 3);
                }
            }
            timing.Report(files.Length);
        }
        Memory(actual ? "actual" : "fit");
    }

    static async Task Zoom(PhotoFile[] files)
    {
        stage = "zoom";
        var fit = new Timing("zoomOut");
        var actual = new Timing("zoomIn");
        var decoder = new ImageThumbnails();
        int retained = 0;
        foreach (var file in files)
        {
            var session = new PreviewSession(decoder, file, false);
            var small = await session.LoadAsync(1920, 1080, false, default);
            var large = await session.LoadAsync(1920, 1080, true, default);
            Require(small?.Image is { IsFrozen: true } && large?.Image is { IsFrozen: true });
            long start = Stopwatch.GetTimestamp();
            var againSmall = await session.LoadAsync(1920, 1080, false, default);
            fit.Stop(start);
            Require(ReferenceEquals(small, againSmall));
            start = Stopwatch.GetTimestamp();
            var againLarge = await session.LoadAsync(1920, 1080, true, default);
            actual.Stop(start);
            Require(againLarge?.Image is { IsFrozen: true });
            if (ReferenceEquals(large, againLarge)) retained++;
        }
        fit.Report(files.Length);
        actual.Report(files.Length);
        Console.WriteLine($"PASS zoom fit={files.Length} actual={retained}");
        Memory("zoom");
    }

    // Snapshot the LRU without warming it or changing its order.
    static Dictionary<PhotoFile, BitmapSource> Cached(ImageThumbnails decoder)
    {
        lock (Field<Lock>(decoder, "cacheLock"))
        {
            var entries = Field<IEnumerable>(decoder, "recent").Cast<object>();
            return entries.ToDictionary(e => Property<PhotoFile>(Property<object>(e, "Key"), "File"),
                e => Property<BitmapSource>(e, "Image"));
        }
    }

    static async Task Pressure(PhotoFile[] files)
    {
        stage = "pressure";
        var decoder = new ImageThumbnails();
        long budget = Budget;
        BitmapSource? first = null;
        foreach (var file in files)
        {
            var image = await decoder.LoadAsync(file, 1536, 1536, default);
            Require(image is { IsFrozen: true });
            first ??= image;
            Require(Field<long>(decoder, "cachedBytes") <= budget);
        }
        var cache = Cached(decoder);
        long bytes = Field<long>(decoder, "cachedBytes");
        Require(bytes > 0 && cache.ContainsKey(files[^1]) && !cache.ContainsKey(files[0]));
        var again = await decoder.LoadAsync(files[0], 1536, 1536, default);
        Require(again != null && !ReferenceEquals(first, again) && Field<long>(decoder, "cachedBytes") <= budget);
        Console.WriteLine($"PASS pressure budget_kib={budget / 1024} used_kib={bytes / 1024} entries={cache.Count} evicted=1");
        Memory("pressure");
        GC.KeepAlive(decoder);
    }
}
