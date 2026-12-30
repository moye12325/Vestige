using Vestige.Imaging;
using Vestige.Proof;
using Rgb = (float R, float G, float B);

namespace Vestige.Tests;

public sealed partial class ToneContinuityTests
{
    // A8 works on the full linear result, before Channel clamps it. It is not a product render option.
    private sealed class Budget
    {
        private readonly Func<Rgb, Rgb> finish;
        private readonly float gain;
        private readonly double a, b, c, strength;

        public Budget(DevelopSettings edit)
        {
            finish = DevelopRenderer.PreparePostExposureProof(edit with { Exposure = 0 });
            gain = MathF.Pow(2, edit.Exposure / 100f);
            strength = Math.Clamp(edit.Exposure / 8d, 0, 1);
            const ushort gray = 160 * 257;
            double mid = 255 * DevelopRenderer.Encode(Math.Clamp(Original(gray, gray, gray).R, 0, 1));
            a = Math.Max(0, mid - 4.5);
            b = Math.Clamp(a + 64, 225, 247.25);
            c = Math.Clamp(b + 1, 241, 247.6);
        }

        private Rgb Original(ushort r, ushort g, ushort b)
        {
            var input = DevelopRenderer.DecodeProof48(r, g, b);
            return finish((input.R * gain, input.G * gain, input.B * gain));
        }

        private double Ceiling(double x)
        {
            double Line(double start, double from, double end, double to) =>
                from + (to - from) * ((x - start) / (end - start));
            double d = Math.Max(245, c + 1.6);
            return x switch
            {
                <= 160 => a,
                <= 224 => Line(160, a, 224, b),
                <= 241 => Line(224, b, 241, c),
                <= 245 => Line(241, c, 245, d),
                <= 251 => Line(245, d, 251, 252.8),
                <= 253 => Line(251, 252.8, 253, 253.1),
                _ => Line(253, 253.1, 255, 255)
            };
        }

        public double Limit(double inputPeak)
        {
            double code = Ceiling(inputPeak) / 255;
            return code <= .04045 ? code / 12.92 : Math.Pow((code + .055) / 1.055, 2.4);
        }

        public static Rgb Attenuate(Rgb p, double limit, double strength)
        {
            float peak = Math.Max(p.R, Math.Max(p.G, p.B));
            if (peak <= limit) return p;
            float scale = (float)(1 + strength * (limit / peak - 1));
            return (p.R * scale, p.G * scale, p.B * scale);
        }

        public Rgb MapLinear(ushort r, ushort g, ushort b, bool protect)
        {
            var p = Original(r, g, b);
            return protect && strength > 0
                ? Attenuate(p, Limit(Math.Max(r, Math.Max(g, b)) / 257d), strength) : p;
        }

        public static Pixel Display(Rgb p) =>
            new(DevelopRenderer.Channel(p.R), DevelopRenderer.Channel(p.G), DevelopRenderer.Channel(p.B));

        public Pixel Map(ushort r, ushort g, ushort b, bool protect = true) => Display(MapLinear(r, g, b, protect));

        public Pixel Map8(Pixel p, bool protect = true) =>
            Map((ushort)(257 * p.R), (ushort)(257 * p.G), (ushort)(257 * p.B), protect);
    }

    private static void Compare(ColorCounts counts, Pixel reset, Pixel before, Pixel after) =>
        counts.Add([reset.B, reset.G, reset.R], [before.B, before.G, before.R], [after.B, after.G, after.R], 0);

    private static bool NoMoreColorErrors(ColorCounts colors) =>
        colors.ShoulderHueOff <= colors.BaselineHueOff && colors.ShoulderSaturationOff <= colors.BaselineSaturationOff;

    private static string Relative(ColorCounts c) =>
        $"H={c.BaselineHueOff}->{c.ShoulderHueOff}/{c.HueCompared} low={c.LowChroma} " +
        $"S={c.BaselineSaturationOff}->{c.ShoulderSaturationOff}/{c.Changed}";

    [TestMethod]
    [DataRow(0)]
    [DataRow(-30)]
    public void NonPositiveBudgetIsIdentityRelativeToOriginal(int ev)
    {
        var map = new Budget(Cases().First() with { Exposure = ev });
        for (int i = 0; i <= 65535; i++)
        {
            ushort r = (ushort)i, g = (ushort)(65535 - i), b = (ushort)(i / 2);
            Assert.AreEqual(map.Map(r, g, b, false), map.Map(r, g, b));
        }
    }

    [TestMethod]
    public void RejectedBudgetLosesOneMiddleLevelAndAddsOneSaturationError()
    {
        DevelopSettings full = new(122, 22, Shadows: 15, Blacks: -14, Whites: 4, Saturation: 2) { Vibrance = 14 };
        var failed = new List<int>();
        int row = 0;
        foreach (var edit in Cases().Append(new(30)).Append(new(100)).Append(full))
        {
            row++;
            var map = new Budget(edit);
            var original = Prepare(edit);
            var before = new byte[256];
            var after = new byte[256];
            int reversals = 0, skips = 0, clips = 0, order = 0, loss = 0;
            byte previous = 0;
            for (int i = 0; i <= 65535; i++)
            {
                var v = (ushort)i;
                var output = map.Map(v, v, v);
                if (output.R != output.G || output.R != output.B) Assert.Fail("Neutrality");
                if (output.R < previous) reversals++;
                if (output.R > previous + 1) skips++;
                previous = output.R;
                if (i % 257 != 0) continue;
                var n = (byte)(i / 257);
                var input = new Pixel(n, n, n);
                Assert.AreEqual(original(input), map.Map8(input, false));
                before[n] = original(input).R;
                after[n] = output.R;
                if (n < 254 && output.R >= 254) clips++;
                if (n is >= 30 and <= 90)
                {
                    var dark = new Pixel(n, n, (byte)(n + 14));
                    loss = Math.Max(loss, original(dark).Distance(map.Map8(dark)));
                }
            }
            var colors = new ColorCounts();
            foreach (var rgb in HeadroomProofTests.Lamps.Chunk(3))
            {
                var input = new Pixel(rgb[0], rgb[1], rgb[2]);
                var pixel = map.Map8(input);
                int oldOff = colors.BaselineSaturationOff, newOff = colors.ShoulderSaturationOff;
                Compare(colors, input, original(input), pixel);
                if (oldOff == colors.BaselineSaturationOff && newOff < colors.ShoulderSaturationOff)
                {
                    Console.WriteLine($"New saturation error row={row} input={input} original={original(input)} candidate={pixel}");
                    Assert.AreEqual(new Pixel(64, 240, 160), input);
                    if (row == 2) Assert.AreEqual(new Pixel(51, 241, 158), pixel);
                }
                byte[] dst = [pixel.R, pixel.G, pixel.B];
                for (int i = 0; i < 3; i++)
                {
                    if (rgb[i] < 254 && dst[i] >= 254) clips++;
                    int next = (i + 1) % 3;
                    if ((rgb[i] - rgb[next]) * (dst[i] - dst[next]) < 0) order++;
                }
            }
            for (byte n = 244; n <= 253; n++)
            {
                Pixel blue = new(0, 0, n), warm = new(n, 98, 16), near = new(n, (byte)(n - 5), (byte)(n - 12));
                foreach (var lamp in new[] { blue, warm, near })
                    if (map.Map8(lamp).Peak >= 254) clips++;
                var gray = (byte)Math.Round(blue.Light);
                loss = Math.Max(loss, Math.Abs(before[gray] - after[gray]));
            }
            int mid0 = before[160..225].Distinct().Count(), mid1 = after[160..225].Distinct().Count();
            int top0 = before[224..].Distinct().Count(), top1 = after[224..].Distinct().Count();
            int gap1 = after[251] - after[241], gap2 = after[253] - after[245];
            int midLoss = Math.Max(Math.Abs(before[116] - after[116]), Math.Abs(before[160] - after[160]));
            bool tonePass = reversals == 0 && skips == 0 && clips == 0 && order == 0 && after[255] == 255 &&
                after[254] < 255 && after[60] > 60 && loss <= 1 && midLoss <= 5 &&
                top1 > top0 && gap1 >= 5 && gap2 >= 4;
            bool pass = tonePass && mid1 >= mid0 && NoMoreColorErrors(colors);
            Console.WriteLine($"A8 EV={edit.Exposure} pass={pass} mid={mid0}->{mid1} top={top0}->{top1} gaps={gap1}/{gap2} " +
                $"loss={loss}/{midLoss} clips/order={clips}/{order} reverse/jump={reversals}/{skips} {Relative(colors)}");
            // Do not turn the two rejection cases into a looser acceptance gate.
            if (!pass) failed.Add(row);
            if (row == 2)
            {
                Assert.AreEqual((2, 3), (colors.BaselineSaturationOff, colors.ShoulderSaturationOff));
                Assert.IsGreaterThanOrEqualTo(mid0, mid1);
            }
            if (row == 8)
            {
                Console.WriteLine($"Middle 160-224: {before[160]}..{before[224]} -> {after[160]}..{after[224]}");
                Assert.AreEqual((11, 10), (mid0, mid1));
                Assert.AreEqual((238, 247), ((int)after[160], (int)after[224]));
                Assert.IsTrue(NoMoreColorErrors(colors));
            }
            Assert.IsTrue(tonePass);
        }
        CollectionAssert.AreEqual(new[] { 2, 8 }, failed);
    }

    [TestMethod]
    [DataRow(true, false)]
    [DataRow(false, false)]
    [DataRow(true, true)]
    [DataRow(false, true)]
    public void BudgetRampGate(bool blue, bool fine)
    {
        var (grid, image) = Ramps(blue);
        var rgb = new ushort[grid.Length * 6];
        image.CopyPixels(rgb, Width * 6, 0);
        int start = fine ? grid.Length : 0;
        var reset = Render(image, new());
        var steps = new Jumps("steps");
        var exposure = new Jumps("exposure");
        int row = 0, clips = 0;
        var counts = new ColorCounts();
        foreach (var edit in Cases())
        {
            row++;
            int ev = edit.Exposure;
            var map = new Budget(edit);
            var lower = new Budget(edit with { Exposure = ev - 1 });
            var upper = new Budget(edit with { Exposure = ev + 1 });
            var original = Render(image, edit);
            Pixel previous = default;
            for (int i = 0; i < grid.Length; i++)
            {
                int j = start + i;
                Pixel At(Budget candidate, bool protect = true) =>
                    candidate.Map(rgb[j * 3], rgb[j * 3 + 1], rgb[j * 3 + 2], protect);
                Assert.AreEqual(original[j], At(map, false));
                var output = At(map);
                var low = At(lower);
                var high = At(upper);
                Compare(counts, reset[j], original[j], output);
                if (Math.Max(output.Peak, Math.Max(low.Peak, high.Peak)) >= 254) clips++;
                if (i % Width != 0) steps.Add(previous, output, row, ev, i);
                exposure.Add(low, output, row, ev, i);
                exposure.Add(output, high, row, ev, i);
                previous = output;
            }
        }
        Console.WriteLine($"A8 blue={blue} fine={fine} clip={clips} {Relative(counts)}");
        steps.Report();
        exposure.Report();
        Assert.IsTrue(clips == 0 && exposure.Channel <= 1 && steps.Channel <= (blue ? 4 : fine ? 6 : 7)
            && NoMoreColorErrors(counts));
    }
}
