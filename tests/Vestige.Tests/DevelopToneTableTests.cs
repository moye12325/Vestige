using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass, DoNotParallelize]
public sealed class DevelopToneTableTests
{
    [TestMethod]
    public void ToneGainMatchesOriginalCalculationAtEveryBin()
    {
        foreach (var edit in new DevelopSettings[]
        {
            new(), new() { Curve = new(Darks: 53) },
            new(Contrast: 45, Highlights: -61, Shadows: 32),
            new(Blacks: 100) { Curve = new(-100, 100, -100, 100) },
            new(Whites: -100) { Curve = new(100, -100, 100, -100) },
            new(Contrast: 100, Highlights: -100, Shadows: 100, Blacks: -100, Whites: 100),
            new(Contrast: -100, Highlights: 100, Shadows: -100, Blacks: 100, Whites: -100)
                { Curve = new(67, -38, 41, -94) }
        })
        {
            // Reference: the uncached transform, including both powers even for neutral endpoints.
            const int resolution = 32768;
            var expected = new float[resolution + 1];
            for (int i = 1; i <= resolution; i++)
            {
                double linear = i / (double)resolution;
                double x = linear <= .0031308 ? 12.92 * linear : 1.055 * Math.Pow(linear, 1 / 2.4) - .055;
                if (x < .72) x += edit.Shadows * .009 * x * (1 - x / .72);
                if (x > .28) x += edit.Highlights * .009 * (x - .28) * (1 - x) / .72;
                x += edit.Contrast * .009 * x * (1 - x) * (2 * x - 1);
                x += edit.Blacks * .001 * Math.Pow(1 - x, 5);
                x += edit.Whites * .001 * Math.Pow(x, 5);
                x = edit.Curve.Map(x);
                double decoded = x <= .04045 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4);
                expected[i] = (float)(decoded / linear);
            }
            expected[0] = expected[1];
            var actual = DevelopRenderer.ToneGain(edit);
            CollectionAssert.AreEqual(expected.Select(BitConverter.SingleToInt32Bits).ToArray(),
                actual.Select(BitConverter.SingleToInt32Bits).ToArray(), edit.ToString());
        }
        if (Environment.GetEnvironmentVariable("VESTIGE_TONE_BENCH") == "1") MeasurePreviewCost();
    }

    // Opt in for serial local comparisons. Do not impose workstation-dependent timing assertions on CI.
    private static void MeasurePreviewCost()
    {
        const int width = 512, height = 320;
        var pixels = new byte[width * height * 3];
        new Random(42).NextBytes(pixels);
        var input = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr24, null, pixels, width * 3);
        input.Freeze();
        foreach (bool endpoints in new[] { false, true })
        {
            var basis = endpoints ? new DevelopSettings(Contrast: 25, Shadows: 45, Highlights: -35, Blacks: -12, Whites: 15) : new();
            var table = new List<double>();
            var render = new List<double>();
            var histogram = new List<double>();
            for (int i = -12; i < 51; i++)
            {
                var edit = basis with { Curve = new(Darks: i + 13) };
                long start = Stopwatch.GetTimestamp();
                _ = DevelopRenderer.ToneGain(edit);
                long built = Stopwatch.GetTimestamp();
                var image = DevelopRenderer.Render(input, edit);
                long rendered = Stopwatch.GetTimestamp();
                _ = DevelopHistogram.Measure(image);
                long measured = Stopwatch.GetTimestamp();
                if (i < 0) continue;
                table.Add(Stopwatch.GetElapsedTime(start, built).TotalMilliseconds);
                render.Add(Stopwatch.GetElapsedTime(built, rendered).TotalMilliseconds);
                histogram.Add(Stopwatch.GetElapsedTime(rendered, measured).TotalMilliseconds);
            }
            static double Median(List<double> ms) => ms.Order().ElementAt(ms.Count / 2);
            Console.WriteLine($"endpoints={endpoints} medianMs: table={Median(table):F3}, " +
                $"renderIncludingTable={Median(render):F3}, histogram={Median(histogram):F3}");
        }
    }
}
