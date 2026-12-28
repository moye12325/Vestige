using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class ExposureCeilingTests
{
    // Anonymous reset-based Auto settings, not pixels. All twelve have positive exposure,
    // neutral white balance and Highlights=0. The first four rows cover the A4 identity segment.
    internal static readonly (int Ev, int Contrast, int Shadows, int Blacks, int Whites, int Vibrance, int Sat)[] Cases =
    [
        (20, 7, 18, -10, 9, 6, 0), (20, 6, 14, -14, 12, 15, 2), (41, 4, 48, 1, 2, 14, 2), (72, 12, 23, -6, 4, 12, 1),
        (9, 5, 19, -9, 7, 2, -1), (82, 5, 31, -4, 4, 7, 0), (25, 8, 21, -7, 12, 4, 0), (130, 17, 26, -6, 4, 9, 1),
        (79, 13, 21, -7, 4, 10, 1), (60, 12, 22, -6, 4, 11, 1), (128, 10, 25, -5, 4, 7, 0), (65, 12, 22, -6, 4, 11, 1)
    ];

    [TestMethod]
    public void MeasureFinalClippingAfterExposureStopsLiftingBrightInputs()
    {
        const int width = 10, height = 5;
        var rgb = new List<ushort>();
        for (int row = 0; row < height; row++)
        for (int n = 244; n <= 253; n++)
        {
            double peak = Math.Pow((n / 255d + .055) / 1.055, 2.4);
            Assert.IsGreaterThanOrEqualTo(.90, peak);
            // Match the luminance of the blue lamp to the nearest gray code.
            int gray = (int)Math.Round(255 * DevelopRenderer.Encode(.0722 * peak));
            int[] pixel = row switch
            {
                0 => [n, n, n],
                1 => [0, 0, n],
                2 => [n, 98, 16],
                3 => [n, n - 5, n - 12],
                _ => [gray, gray, gray]
            };
            rgb.AddRange(pixel.Select(c => (ushort)(c * 257)));
        }
        var input = BitmapSource.Create(width, height, 96, 96, PixelFormats.Rgb48, null, rgb.ToArray(), width * 6);
        input.Freeze();
        byte[] Render(DevelopSettings edit)
        {
            var output = DevelopRenderer.Render(input, edit);
            Assert.AreEqual(PixelFormats.Bgr24, output.Format);
            byte[] bytes = new byte[width * height * 3];
            output.CopyPixels(bytes, width * 3, 0);
            return bytes;
        }
        var reset = Render(new());
        Assert.IsTrue(reset.All(v => v < 254));
        int[] Count(byte[] bytes) => Enumerable.Range(0, height).Select(row => Enumerable.Range(row * width, width)
            .Count(i => bytes[3 * i] >= 254 || bytes[3 * i + 1] >= 254 || bytes[3 * i + 2] >= 254)).ToArray();
        foreach (var (ev, contrast, shadows, blacks, whites, vibrance, sat) in Cases)
        {
            var auto = new DevelopSettings(ev, contrast, Shadows: shadows, Blacks: blacks, Whites: whites,
                Saturation: sat) { Vibrance = vibrance };
            // The fifth row is a separate, zero-EV shadow control, not an A4 prediction.
            var tail = auto with { Exposure = 0 };
            var tone = tail with { Saturation = 0, Vibrance = 0 };
            var edits = new[] { auto, tail, tail with { Whites = 0 }, tone, tone with { Whites = 0 },
                new DevelopSettings(Saturation: sat) { Vibrance = vibrance }, tail with { Shadows = 0 },
                new DevelopSettings(Shadows: shadows), tone with { Shadows = 0, Whites = 0 } };
            var frames = edits.Select(Render).ToArray();
            var candidate = new Vestige.Proof.ExposureProof(auto);
            for (int k = 0; k < 4 * width * 3; k += 3)
            {
                var actual = candidate.Measure(rgb[k], rgb[k + 1], rgb[k + 2], protect: true);
                Assert.AreEqual((frames[1][k], frames[1][k + 1], frames[1][k + 2]),
                    (actual.B, actual.G, actual.R), $"EVx100={ev}, pixel={k / 3}");
            }
            CheckHeadroom(auto, rgb, frames[0], width);
            for (int j = 0; j < edits.Length; j++)
            {
                var transform = DevelopRenderer.PrepareGlobalProof(edits[j]);
                for (int k = 0; k < rgb.Count; k += 3)
                {
                    var (r, g, b) = transform((byte)(rgb[k] / 257), (byte)(rgb[k + 1] / 257), (byte)(rgb[k + 2] / 257));
                    Assert.AreEqual((DevelopRenderer.Channel(b), DevelopRenderer.Channel(g), DevelopRenderer.Channel(r)),
                        (frames[j][k], frames[j][k + 1], frames[j][k + 2]));
                }
            }
            int grayOffset = 3 * width * (height - 1);
            var lift = frames[1].Skip(grayOffset).Zip(frames[6].Skip(grayOffset), (a, b) => a - b).ToArray();
            Assert.IsGreaterThan(0, lift.Min(), "Removing shadows should also reduce the matched gray control.");
            Console.WriteLine($"EVx100={ev} C/zeroEV/noW/tone/toneNoW/color/noSh/onlySh/toneNoShW: " +
                string.Join(" ", frames.Select(f => string.Join("/", Count(f)))) + $" lift={lift.Min()}..{lift.Max()}");
        }
    }

    private static void CheckHeadroom(DevelopSettings auto, List<ushort> rgb, byte[] baseline, int width)
    {
        var candidate = new Vestige.Proof.ExposureProof(auto);
        var transform = DevelopRenderer.PrepareGlobalProof(auto);
        int clipped = 0, grayError = 0;
        for (int k = 0; k < rgb.Count; k += 3)
        {
            var actual = candidate.MeasureHeadroom(rgb[k], rgb[k + 1], rgb[k + 2]);
            if (k >= 4 * width * 3)
            {
                grayError = Math.Max(grayError, Math.Abs(actual.R - baseline[k + 2]));
                Assert.AreEqual((actual.R, actual.R), (actual.B, actual.G));
                continue;
            }
            // Independent double-precision ceiling, using the product global transform.
            var (r, g, b) = transform((byte)(rgb[k] / 257), (byte)(rgb[k + 1] / 257), (byte)(rgb[k + 2] / 257));
            int distance = 255 - (244 + k / 3 % width);
            double ceiling = 255 - distance / 20d - 17.1 + 17.1 * Math.Exp(-distance / 18d);
            double limit = Math.Pow((ceiling / 255 + .055) / 1.055, 2.4);
            double scale = Math.Min(1, limit / Math.Max(r, Math.Max(g, b)));
            Assert.AreEqual(r * scale, actual.Output.R, 1e-6);
            Assert.AreEqual(g * scale, actual.Output.G, 1e-6);
            Assert.AreEqual(b * scale, actual.Output.B, 1e-6);
            if (Math.Max(actual.R, Math.Max(actual.G, actual.B)) >= 254) clipped++;
        }
        int reversals = 0, jumps = 0, maxDelta = 0, at = 0;
        var middle = new HashSet<byte>();
        var original = new HashSet<byte>();
        byte previous = 0;
        for (int n = 0; n <= ushort.MaxValue; n++)
        {
            ushort v = (ushort)n;
            var gray = candidate.MeasureHeadroom(v, v, v);
            if (gray.R < previous) reversals++;
            if (gray.R > previous + 1) jumps++;
            previous = gray.R;
            if (n % 257 != 0) continue;
            byte code = (byte)(n / 257);
            byte before = DevelopRenderer.Channel(transform(code, code, code).R);
            if (code is >= 160 and <= 224)
            {
                middle.Add(gray.R);
                original.Add(before);
            }
            int delta = before - gray.R;
            if (delta > maxDelta) (maxDelta, at) = (delta, code);
        }
        int Loss(byte code) => DevelopRenderer.Channel(transform(code, code, code).R) -
            candidate.MeasureHeadroom((ushort)(code * 257), (ushort)(code * 257), (ushort)(code * 257)).R;
        Console.WriteLine($"A5 EV={auto.Exposure} clip={clipped} dark={grayError} middle={Loss(116)}/{Loss(160)} " +
            $"reverse/jump={reversals}/{jumps} maxLoss={maxDelta}@{at} levels={original.Count}->{middle.Count}");
        Assert.AreEqual((0, 0, 0, 0, 0), (clipped, grayError, reversals, jumps, Loss(116)));
        if (auto.Exposure is 130 or 128)
        {
            // One endpoint is shared between 160..224 and 224..255. Count the
            // codes left for highlights if the first interval keeps all its levels.
            int floor = original.Min() - 5;
            int available = 256 - floor - original.Count + 1;
            Assert.AreEqual(auto.Exposure == 130 ? (242, 11, 7, 9) : (240, 12, 7, 10),
                ((int)original.Min(), original.Count, middle.Count, available));
        }
        // A passing snapshot preserves the reason A5 was rejected, not a relaxed acceptance gate.
        Assert.AreEqual(auto.Exposure switch { 130 => 9, 128 => 7, _ => 0 }, Loss(160));
    }
}
