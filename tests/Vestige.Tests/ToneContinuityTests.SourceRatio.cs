using Vestige.Imaging;
using Vestige.Proof;

namespace Vestige.Tests;

public sealed partial class ToneContinuityTests
{
    // A13, reset inputs only. Use the unprotected Auto transform, never the A8 ceiling.
    private sealed class SourceRatio
    {
        public Budget Original { get; }
        private readonly double a, b, p, q, strength;

        public SourceRatio(DevelopSettings edit)
        {
            Original = new(edit);
            strength = Math.Clamp(edit.Exposure / 8d, 0, 1);
            const ushort gray = 160 * 257;
            double mid = 255 * DevelopRenderer.Encode(Math.Clamp(Original.MapLinear(gray, gray, gray, false).R, 0, 1));
            a = Math.Clamp(mid - 5, 160, 247);
            b = Math.Min(a + 64, 247);
            // 23 outer intervals and 6 shared by both required highlight spans, all in display codes.
            double room = 253 - b;
            p = Math.Min(room / 29, Math.Min((room - 5) / 19, (room - 4) / 21));
            q = (room - 23 * p) / 6;
        }

        public double Ceiling(double x) => x switch
        {
            <= 160 => a + (x - 160) / 2,
            <= 224 => a + (b - a) * (x - 160) / 64,
            <= 253 => b + p * (x - 224) + (q - p) * Math.Clamp(x - 245, 0, 6),
            _ => x
        };

        public Pixel Map(ushort r, ushort g, ushort blue)
        {
            var original = Original.MapLinear(r, g, blue, false);
            int peak = Math.Max(r, Math.Max(g, blue));
            double x = peak / 257d;
            if (strength == 0 || x <= 116) return Budget.Display(original);
            double full = 255 * DevelopRenderer.Encode(Math.Max(original.R, Math.Max(original.G, original.B)));
            if (full <= 0) return Budget.Display(original);
            double target = Math.Min(full, Ceiling(x)) / 255;
            double t = Math.Clamp((x - 116) / 44, 0, 1);
            double w = t * t * (3 - 2 * t);

            // Interpolate ratios in sRGB before clipping, fade in the adjustment in linear light.
            float Channel(ushort input, float value)
            {
                double adjusted = 255 * DevelopRenderer.Encode(value) / full;
                double code = target * ((1 - w) * adjusted + w * input / peak);
                double linear = code <= .04045 ? code / 12.92 : Math.Pow((code + .055) / 1.055, 2.4);
                return (float)(value + strength * (linear - value));
            }
            return Budget.Display((Channel(r, original.R), Channel(g, original.G), Channel(blue, original.B)));
        }

        public Pixel Map8(Pixel p) => Map((ushort)(257 * p.R), (ushort)(257 * p.G), (ushort)(257 * p.B));
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(-30)]
    public void SourceRatioLeavesNonPositiveExposureAlone(int ev)
    {
        var map = new SourceRatio(Cases().First() with { Exposure = ev });
        for (int i = 0; i <= 65535; i++)
        {
            ushort r = (ushort)i, g = (ushort)(65535 - i), b = (ushort)(i / 2);
            Assert.AreEqual(map.Original.Map(r, g, b, false), map.Map(r, g, b));
        }
    }

    [TestMethod]
    public void SourceRatioPreservesGrayLevelsAndLampHeadroom()
    {
        var failed = new List<int>();
        int row = 0;
        foreach (var edit in DiagnosticCases())
        {
            row++;
            var map = new SourceRatio(edit);
            var original = Prepare(edit);
            var before = new byte[256];
            var after = new byte[256];
            int reversals = 0, skips = 0, clips = 0, loss = 0;
            byte previous = 0;
            for (int i = 0; i <= 65535; i++)
            {
                var v = (ushort)i;
                var output = map.Map(v, v, v);
                if (output.R != output.G || output.R != output.B) Assert.Fail($"Non-neutral row={row} code={i}");
                if (output.R < previous) reversals++;
                if (output.R > previous + 1) skips++;
                previous = output.R;
                if (i % 257 != 0) continue;
                byte n = (byte)(i / 257);
                var gray = new Pixel(n, n, n);
                var baseline = original(gray);
                Assert.AreEqual(baseline, map.Original.Map8(gray, false));
                before[n] = baseline.R;
                after[n] = output.R;
                if (n < 254 && output.R >= 254) clips++;
                if (n is >= 30 and <= 90)
                {
                    var dark = new Pixel(n, n, (byte)(n + 14));
                    loss = Math.Max(loss, original(dark).Distance(map.Map8(dark)));
                }
            }
            for (byte n = 244; n <= 253; n++)
            {
                Pixel blue = new(0, 0, n), warm = new(n, 98, 16), near = new(n, (byte)(n - 5), (byte)(n - 12));
                foreach (var lamp in new[] { blue, warm, near })
                    if (map.Map8(lamp).Peak >= 254) clips++;
                byte gray = (byte)Math.Round(blue.Light);
                loss = Math.Max(loss, Math.Abs(before[gray] - after[gray]));
            }
            int mid0 = before[160..225].Distinct().Count(), mid1 = after[160..225].Distinct().Count();
            int top0 = before[224..].Distinct().Count(), top1 = after[224..].Distinct().Count();
            int gap1 = after[251] - after[241], gap2 = after[253] - after[245];
            int midLoss = Math.Max(Math.Abs(before[116] - after[116]), Math.Abs(before[160] - after[160]));
            bool pass = reversals == 0 && skips == 0 && clips == 0 && after[255] == 255 && after[254] < 255 &&
                after[60] > 60 && loss <= 1 && midLoss <= 5 && mid1 >= mid0 && top1 > top0 && gap1 >= 5 && gap2 >= 4;
            Console.WriteLine($"A13 row={row} pass={pass} mid={mid0}->{mid1} ({after[160]}..{after[224]}) " +
                $"top={top0}->{top1} gaps={gap1}/{gap2} loss={loss}/{midLoss} clips={clips} reverse/jump={reversals}/{skips}");
            if (!pass) failed.Add(row);
        }
        Assert.AreEqual(15, row);
        Assert.IsEmpty(failed, $"Gray or lamp gate: rows {string.Join(',', failed)}");
    }

    [TestMethod]
    public void SourceRatioRetainsIndividualLampColors()
    {
        int row = 0, failures = 0;
        var counts = new ColorCounts();
        foreach (var edit in DiagnosticCases())
        {
            row++;
            var map = new SourceRatio(edit);
            var original = Prepare(edit);
            foreach (var input in LampInputs(false))
            {
                var before = original(input);
                Assert.AreEqual(before, map.Original.Map8(input, false));
                var output = map.Map8(input);
                Compare(counts, input, before, output);
                if (!RetainsColor(input, before, output))
                {
                    if (++failures == 1)
                        Console.WriteLine($"A13 first lamp failure row={row} input={input} before={before} after={output}");
                }
                if ((row == 2 && input == new Pixel(64, 240, 160)) || (row == 8 && input == new Pixel(18, 34, 58)))
                    Console.WriteLine($"A13 control row={row} input={input} before={before} after={output}");
            }
        }
        Console.WriteLine($"A13 lamp failures={failures} {Relative(counts)}");
        Assert.AreEqual(255, counts.Changed);
        Assert.AreEqual(0, failures);
    }

    [TestMethod]
    [DataRow(257)]
    [DataRow(1)]
    public void SourceRatioRetainsPeakCrossings(int stride)
    {
        var failed = new List<string>();
        foreach (string pair in new[] { "RG", "GB", "BR" })
        {
            int failures = 0, jump = 0;
            var counts = new ColorCounts();
            foreach (var edit in Cases())
            {
                var map = new SourceRatio(edit);
                Pixel previous = default;
                for (int offset = -8 * 257; offset <= 8 * 257; offset += stride)
                {
                    ushort a = (ushort)(240 * 257 + offset), b = (ushort)(240 * 257 - offset);
                    const ushort floor = 64 * 257;
                    var (r, g, blue) = pair switch
                    {
                        "RG" => (a, b, floor), "GB" => (floor, a, b), _ => (b, floor, a)
                    };
                    var input = Budget.Display(DevelopRenderer.DecodeProof48(r, g, blue));
                    var before = map.Original.Map(r, g, blue, false);
                    var output = map.Map(r, g, blue);
                    int difference = pair switch
                    {
                        "RG" => output.R - output.G, "GB" => output.G - output.B, _ => output.B - output.R
                    };
                    Compare(counts, input, before, output);
                    if (!RetainsColor(input, before, output) || difference * offset < 0 || offset == 0 && difference != 0)
                    {
                        if (++failures == 1)
                            Console.WriteLine($"A13 first {pair} failure ev={edit.Exposure} offset={offset} input={input} before={before} after={output}");
                    }
                    if (offset != -8 * 257) jump = Math.Max(jump, previous.Distance(output));
                    previous = output;
                }
            }
            Console.WriteLine($"A13 {pair} stride={stride} failures={failures} jump={jump} {Relative(counts)}");
            Assert.AreEqual(12 * (16 * 257 / stride + 1), counts.Changed);
            if (failures != 0 || counts.HueCompared != counts.Changed || jump > (stride == 1 ? 1 : 2)) failed.Add(pair);
        }
        Assert.IsEmpty(failed, $"Crossing gate: {string.Join(',', failed)}");
    }

    [TestMethod]
    [DataRow(true, false)]
    [DataRow(false, false)]
    [DataRow(true, true)]
    [DataRow(false, true)]
    public void SourceRatioRejectsBlueRampsButRetainsWarmControls(bool blue, bool fine)
    {
        var (grid, image) = Ramps(blue);
        var rgb = new ushort[grid.Length * 6];
        image.CopyPixels(rgb, Width * 6, 0);
        int start = fine ? grid.Length : 0;
        var reset = Render(image, new());
        var steps = new Jumps("steps");
        var exposure = new Jumps("exposure");
        int limit = blue ? 4 : fine ? 6 : 7;
        int row = 0, clips = 0, jumps = 0, boundaryJumps = 0;
        var counts = new ColorCounts();
        var added = new NewColorErrors();
        foreach (var edit in Cases())
        {
            row++;
            int ev = edit.Exposure;
            var map = new SourceRatio(edit);
            var lower = new SourceRatio(edit with { Exposure = ev - 1 });
            var upper = new SourceRatio(edit with { Exposure = ev + 1 });
            var original = Render(image, edit);
            Pixel previous = default;
            for (int i = 0; i < grid.Length; i++)
            {
                int j = start + i;
                ushort r = rgb[j * 3], g = rgb[j * 3 + 1], b = rgb[j * 3 + 2];
                Assert.AreEqual(original[j], map.Original.Map(r, g, b, false));
                var output = map.Map(r, g, b);
                var low = lower.Map(r, g, b);
                var high = upper.Map(r, g, b);
                Compare(counts, reset[j], original[j], output);
                int errors = added.Hue + added.Saturation;
                added.Measure(reset[j], original[j], output);
                if (errors == 0 && added.Hue + added.Saturation > 0)
                    Console.WriteLine($"A13 first new color error row={row} n={244 + i / Width} step={i % Width} " +
                        $"input={reset[j]} before={original[j]} after={output} H/S={added.Hue}/{added.Saturation}");
                if (Math.Max(output.Peak, Math.Max(low.Peak, high.Peak)) >= 254) clips++;
                if (i % Width != 0)
                {
                    steps.Add(previous, output, row, ev, i);
                    if (previous.Distance(output) > limit)
                    {
                        jumps++;
                        // Use exact RGB48 inputs, not the potentially rounded reset display.
                        int PeakAt(int k) => Math.Max(rgb[3 * k], Math.Max(rgb[3 * k + 1], rgb[3 * k + 2]));
                        if (PeakAt(j - 1) <= 116 * 257 && PeakAt(j) > 116 * 257) boundaryJumps++;
                    }
                }
                exposure.Add(low, output, row, ev, i);
                exposure.Add(output, high, row, ev, i);
                previous = output;
            }
        }
        Console.WriteLine($"A13 blue={blue} fine={fine} clips={clips} {Relative(counts)} addedH/S={added.Hue}/{added.Saturation}");
        steps.Report();
        exposure.Report();
        Assert.AreEqual(12 * Width * Peaks, counts.Changed);
        Console.WriteLine($"A13 blue={blue} fine={fine} jumpLimit={limit} over={jumps} cross116={boundaryJumps}");
        Assert.IsTrue(clips == 0 && exposure.Channel <= 1 && NoMoreColorErrors(counts));
        Assert.AreEqual((0, 0), (added.Hue, added.Saturation));
        // Keep the acceptance limit. The blue cases must reproduce rejection, not pass a wider gate.
        Assert.AreEqual(!blue, steps.Channel <= limit);
        Assert.AreEqual(blue ? 10 : 0, jumps);
        Assert.AreEqual(jumps, boundaryJumps);
        if (blue) Assert.AreEqual(7, steps.Channel);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void SourceRatioBlueJumpStartsAtProtectionBoundary(bool fine)
    {
        var (grid, image) = Ramps(true);
        var rgb = new ushort[grid.Length * 6];
        image.CopyPixels(rgb, Width * 6, 0);
        var edit = Cases().ElementAt(2);
        var original = Render(image, edit);
        var map = new SourceRatio(edit);
        for (int step = 33; step <= 34; step++)
        {
            int j = (fine ? grid.Length : 0) + step;
            ushort r = rgb[j * 3], g = rgb[j * 3 + 1], b = rgb[j * 3 + 2];
            var raw = map.Original.MapLinear(r, g, b, false);
            var output = map.Map(r, g, b);
            double x = b / 257d, full = 255 * DevelopRenderer.Encode(raw.B), ceiling = map.Ceiling(x);
            Console.WriteLine($"A13 boundary fine={fine} step={step} x={x:F6} peak={full:F6} cap={ceiling:F6} " +
                $"before={original[j]} after={output}");
            // Blue is the maximum on both paths, so its ratio is one at every blend weight.
            Assert.IsTrue(b > Math.Max(r, g) && raw.B > Math.Max(raw.R, raw.G));
            Assert.IsGreaterThan(ceiling, full);
            Assert.AreEqual(step == 33, x <= 116);
            if (step == 33)
            {
                Assert.AreEqual(new Pixel(95, 95, 164), output);
                Assert.AreEqual(original[j], output);
            }
            else
            {
                Assert.AreEqual(new Pixel(90, 90, 157), output);
                Assert.AreEqual((byte)Math.Round(ceiling), output.B);
                Assert.AreEqual(new Pixel(95, 95, fine ? (byte)165 : (byte)166), original[j]);
                Assert.IsLessThanOrEqualTo(4, original[j - 1].Distance(original[j]));
            }
        }
    }
}
