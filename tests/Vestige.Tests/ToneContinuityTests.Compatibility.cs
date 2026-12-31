using Vestige.Imaging;
using Vestige.Proof;

namespace Vestige.Tests;

public sealed partial class ToneContinuityTests
{
    private const int End48 = 160 * 257;

    // A15 is a joint feasibility check, not a new renderer. Only the open interval can
    // differ from frozen A13. Its color ratios and final display lookup are unchanged.
    private sealed class TransitionProof
    {
        public SourceRatio Frozen { get; }
        private readonly bool bypass;

        public TransitionProof(DevelopSettings edit)
        {
            Assert.IsTrue(edit.Exposure is <= 0 or >= 8, "No partial-strength edits in this proof");
            bypass = edit.Exposure <= 0;
            Frozen = new SourceRatio(edit);
        }

        public static bool InTransition(int peak) => peak is > Switch48 and < End48;

        private static double Weight(double x)
        {
            double t = (x - 116) / 44;
            return t * t * (3 - 2 * t);
        }

        public double Target(double full, double x) =>
            full - Weight(x) * Math.Max(0, full - Frozen.Ceiling(x));

        public Pixel Map(ushort r, ushort g, ushort b)
        {
            int peak = Math.Max(r, Math.Max(g, b));
            var frozen = Frozen.Map(r, g, b);
            if (bypass || !InTransition(peak)) return frozen;

            var raw = Frozen.Original.MapLinear(r, g, b, false);
            double full = 255 * DevelopRenderer.Encode(Math.Max(raw.R, Math.Max(raw.G, raw.B)));
            Assert.IsGreaterThan(0d, full);
            double x = peak / 257d, w = Weight(x);
            Pixel At(double target)
            {
                byte Channel(float value, ushort input)
                {
                    double adjusted = 255 * DevelopRenderer.Encode(value) / full;
                    double code = target / 255 * ((1 - w) * adjusted + w * input / peak);
                    double linear = code <= .04045 ? code / 12.92 : Math.Pow((code + .055) / 1.055, 2.4);
                    return DevelopRenderer.Channel((float)linear);
                }
                return new(Channel(raw.R, r), Channel(raw.G, g), Channel(raw.B, b));
            }

            // Every modified sample has a paired control. Reject any drift in the test harness.
            if (At(Math.Min(full, Frozen.Ceiling(x))) != frozen)
                Assert.Fail($"Hard control differs from A13 at RGB48 {r}/{g}/{b}");
            return At(Target(full, x));
        }
    }

    // Equal-Y blue lamp trajectory. Round R=G only after solving for the exact input B.
    private static ushort BlueSide(byte lampPeak, ushort b)
    {
        double linear = Math.Pow((b / 65535d + .055) / 1.055, 2.4);
        double side = (new Pixel(0, 0, lampPeak).Y - .0722 * linear) / (.2126 + .7152);
        return (ushort)Math.Round(65535 * DevelopRenderer.Encode(side));
    }

    [TestMethod]
    [DataRow(116)]
    [DataRow(160)]
    public void CompatibilityJoinsWithNoExtraPeakGap(int endpoint)
    {
        ushort b = (ushort)(endpoint * 257);
        int row = 0, count = 0, gaps = 0, over = 0, worst = 0;
        double maxGap = 0;
        foreach (var edit in Cases())
        {
            row++;
            var proof = new TransitionProof(edit);
            for (byte n = 244; n <= 253; n++)
            {
                ushort side = BlueSide(n, b);
                if (endpoint == 116) Assert.AreEqual(MatchedSide(n), side);
                var raw = proof.Frozen.Original.MapLinear(side, side, b, false);
                Assert.IsTrue(b > side && raw.B >= Math.Max(raw.R, raw.G));
                double full = 255 * DevelopRenderer.Encode(raw.B);
                double expected = endpoint == 116 ? full : Math.Min(full, proof.Frozen.Ceiling(endpoint));
                double gap = Math.Abs(proof.Target(full, endpoint) - expected);
                maxGap = Math.Max(maxGap, gap);
                if (gap > 1e-10) gaps++;
                // Keep both side channels fixed for the one-unit perturbation at each join.
                var left = proof.Map(side, side, (ushort)(b - 1));
                var center = proof.Map(side, side, b);
                var right = proof.Map(side, side, (ushort)(b + 1));
                if (endpoint == 116 && row == 3 && n == 244)
                {
                    var hard = proof.Frozen.Map(side, side, (ushort)(b + 1));
                    Console.WriteLine($"A15 A14 control center={center} right hard={hard} shared={right}");
                    Assert.AreEqual(new Pixel(95, 95, 164), center);
                    Assert.AreEqual(new Pixel(91, 91, 157), hard);
                    Assert.AreEqual(center, right);
                }
                int jump = Math.Max(left.Distance(center), center.Distance(right));
                worst = Math.Max(worst, jump);
                if (jump > BlueStepLimit) over++;
                count++;
            }
        }
        Console.WriteLine($"A15 endpoint={endpoint} probes={count} gaps={gaps} maxGap={maxGap:F9} over={over} worst={worst}");
        Assert.AreEqual(120, count);
        Assert.AreEqual((0, 0), (gaps, over));
    }

    [TestMethod]
    public void CompatibilityChecksEveryBlueStepBetweenJoins()
    {
        int pairs = 0, over = 0, worst = 0, row = 0, activeMidpoints = 0;
        foreach (var edit in Cases())
        {
            row++;
            var proof = new TransitionProof(edit);
            for (byte n = 244; n <= 253; n++)
            {
                Pixel previous = default;
                for (ushort b = Switch48; b <= End48; b++)
                {
                    ushort side = BlueSide(n, b);
                    var current = proof.Map(side, side, b);
                    // Halfway, B must reach the display lookup with exactly half the excess removed.
                    if (b == (Switch48 + End48) / 2)
                    {
                        var raw = proof.Frozen.Original.MapLinear(side, side, b, false);
                        Assert.IsTrue(b > side && raw.B >= Math.Max(raw.R, raw.G));
                        double full = 255 * DevelopRenderer.Encode(raw.B), cap = proof.Frozen.Ceiling(138);
                        double expected = Math.Min(full, (full + cap) / 2);
                        Assert.AreEqual(expected, proof.Target(full, 138), 1e-10);
                        float linear = (float)Math.Pow((expected / 255 + .055) / 1.055, 2.4);
                        Assert.AreEqual(DevelopRenderer.Channel(linear), current.B);
                        if (full > cap) activeMidpoints++;
                    }
                    if (b > Switch48)
                    {
                        pairs++;
                        int jump = previous.Distance(current);
                        worst = Math.Max(worst, jump);
                        if (jump > BlueStepLimit && ++over == 1)
                            Console.WriteLine($"A15 first blue step row={row} n={n} b={b - 1}->{b} {previous}->{current}");
                    }
                    previous = current;
                }
            }
        }
        Console.WriteLine($"A15 blue sweep pairs={pairs} over={over} worst={worst} activeMidpoints={activeMidpoints}");
        Assert.IsGreaterThan(0, activeMidpoints);
        Assert.AreEqual(120 * (End48 - Switch48), pairs);
        Assert.AreEqual(0, over);
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(-30)]
    public void CompatibilityBypassesNonPositiveExposure(int ev)
    {
        var proof = new TransitionProof(Cases().First() with { Exposure = ev });
        for (int i = 0; i <= ushort.MaxValue; i++)
        {
            ushort r = (ushort)i, g = (ushort)(ushort.MaxValue - i), b = (ushort)(i / 2);
            Assert.AreEqual(proof.Frozen.Original.Map(r, g, b, false), proof.Map(r, g, b));
        }
    }

    [TestMethod]
    public void CompatibilityKeepsNeutralOrderAndFrozenGrayAnchors()
    {
        int row = 0, reversals = 0, skips = 0, clips = 0;
        foreach (var edit in DiagnosticCases())
        {
            row++;
            var proof = new TransitionProof(edit);
            int previous = 0;
            for (int i = 0; i <= ushort.MaxValue; i++)
            {
                ushort v = (ushort)i;
                var output = proof.Map(v, v, v);
                if (output.R != output.G || output.R != output.B) Assert.Fail($"Non-neutral row={row} gray={i}");
                if (i % 257 == 0 && (i <= Switch48 || i >= End48))
                    Assert.AreEqual(proof.Frozen.Map(v, v, v), output);
                if (i % 257 == 0 && i < 254 * 257 && output.Peak >= 254) clips++;
                if (output.R < previous && ++reversals == 1)
                    Console.WriteLine($"A15 first reversal row={row} gray={i} {previous}->{output.R}");
                if (output.R > previous + 1 && ++skips == 1)
                    Console.WriteLine($"A15 first skip row={row} gray={i} {previous}->{output.R}");
                previous = output.R;
            }
        }
        Console.WriteLine($"A15 gray rows={row} reversals={reversals} skips={skips} clips={clips}");
        Assert.AreEqual(15, row);
        Assert.AreEqual((0, 0, 0), (reversals, skips, clips));
    }

    [TestMethod]
    public void CompatibilityExcludesOriginalLampAndCrossingGatesFromTransition()
    {
        // SourceRatio checks the actual color/order/level gates. Prove their inputs stay on
        // that path, including the near-white lamps and the three peak permutations.
        for (byte n = 30; n <= 90; n++)
            Assert.IsFalse(TransitionProof.InTransition((n + 14) * 257));
        for (byte n = 244; n <= 253; n++)
        {
            Assert.IsFalse(TransitionProof.InTransition(n * 257));
            int gray = (int)Math.Round(new Pixel(0, 0, n).Light);
            Assert.IsFalse(TransitionProof.InTransition(gray * 257));
        }
        int lamps = 0;
        foreach (var input in LampInputs(false))
        {
            Assert.IsFalse(TransitionProof.InTransition(input.Peak * 257));
            lamps++;
        }
        Assert.AreEqual(17, lamps);
        foreach (int stride in new[] { 257, 1 })
        {
            int offsets = 0;
            for (int d = -8 * 257; d <= 8 * 257; d += stride)
            {
                Assert.IsFalse(TransitionProof.InTransition(240 * 257 + Math.Abs(d)));
                offsets++;
            }
            Assert.AreEqual(stride == 1 ? 148068 : 612, offsets * 3 * 12);
        }
    }

    [TestMethod]
    [DataRow(true, false)]
    [DataRow(true, true)]
    [DataRow(false, false)]
    [DataRow(false, true)]
    public void CompatibilityKeepsRampColorHeadroomStepsAndExposure(bool blue, bool fine)
    {
        var (grid, image) = Ramps(blue);
        var rgb = new ushort[grid.Length * 6];
        image.CopyPixels(rgb, Width * 6, 0);
        var reset = Render(image, new());
        int limit = blue ? BlueStepLimit : fine ? 6 : 7;
        int row = 0, clips = 0, over = 0;
        var steps = new Jumps("steps");
        var exposure = new Jumps("exposure");
        var colors = new ColorCounts();
        var added = new NewColorErrors();
        foreach (var edit in Cases())
        {
            row++;
            int ev = edit.Exposure;
            var proof = new TransitionProof(edit);
            var lower = new TransitionProof(edit with { Exposure = ev - 1 });
            var upper = new TransitionProof(edit with { Exposure = ev + 1 });
            var original = Render(image, edit);
            Pixel previous = default;
            for (int i = 0; i < grid.Length; i++)
            {
                int j = (fine ? grid.Length : 0) + i;
                ushort r = rgb[3 * j], g = rgb[3 * j + 1], b = rgb[3 * j + 2];
                Assert.AreEqual(original[j], proof.Frozen.Original.Map(r, g, b, false));
                var output = proof.Map(r, g, b);
                var low = lower.Map(r, g, b);
                var high = upper.Map(r, g, b);
                Compare(colors, reset[j], original[j], output);
                int errors = added.Hue + added.Saturation;
                added.Measure(reset[j], original[j], output);
                if (errors == 0 && added.Hue + added.Saturation > 0)
                    Console.WriteLine($"A15 first new color error row={row} n={244 + i / Width} step={i % Width} " +
                        $"input={reset[j]} original={original[j]} output={output}");
                if (Math.Max(output.Peak, Math.Max(low.Peak, high.Peak)) >= 254) clips++;
                if (i % Width != 0)
                {
                    steps.Add(previous, output, row, ev, i);
                    if (previous.Distance(output) > limit) over++;
                }
                exposure.Add(low, output, row, ev, i);
                exposure.Add(output, high, row, ev, i);
                previous = output;
            }
        }
        Console.WriteLine($"A15 blue={blue} fine={fine} clips={clips} over={over} jump={steps.Channel}/{limit} " +
            $"ev={exposure.Channel} {Relative(colors)} addedH/S={added.Hue}/{added.Saturation}");
        steps.Report();
        exposure.Report();
        Assert.AreEqual(30840, colors.Changed);
        Assert.AreEqual(30720, steps.Pairs);
        Assert.AreEqual(61680, exposure.Pairs);
        Assert.AreEqual((0, 0, 0, 0), (clips, over, added.Hue, added.Saturation));
        Assert.IsLessThanOrEqualTo(1, exposure.Channel);
        Assert.IsTrue(NoMoreColorErrors(colors));
    }
}
