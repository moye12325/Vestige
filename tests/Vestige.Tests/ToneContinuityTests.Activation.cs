using Vestige.Imaging;

namespace Vestige.Tests;

public sealed partial class ToneContinuityTests
{
    private const int Switch48 = 116 * 257;
    private const int BlueStepLimit = 4;

    // A14 diagnoses the frozen A13 switch. Independently derive its local cap from production Auto.
    private static double CapAtSwitch(DevelopSettings edit)
    {
        Assert.IsGreaterThanOrEqualTo(8, edit.Exposure); // Only full-strength edits in this proof.
        var gray = DevelopRenderer.PrepareGlobalProof(edit)(160, 160, 160);
        double mid = 255 * DevelopRenderer.Encode(Math.Clamp(gray.R, 0, 1));
        return Math.Clamp(mid - 5, 160, 247) - 22;
    }

    // Both blue ratios are 1 when B is a peak before and after Auto. Thus the local right
    // branch is min(P, C); monotone Channel lets us take the min after its actual lookup.
    private static byte PredictedPeak(byte original, double capAtSwitch, ushort input)
    {
        Assert.IsTrue(input > Switch48 && input <= 160 * 257);
        double cap = capAtSwitch + (input - Switch48) / (2 * 257d);
        float linear = (float)Math.Pow((cap / 255 + .055) / 1.055, 2.4);
        return Math.Min(original, DevelopRenderer.Channel(linear));
    }

    // Solve the existing blue lamp's equal-Y ramp at B=116 for R=G, then hold R and G fixed.
    private static ushort MatchedSide(byte lampPeak)
    {
        double y = new Pixel(0, 0, lampPeak).Y;
        double side = (y - .0722 * Linear(116)) / (.2126 + .7152);
        return (ushort)Math.Round(65535 * DevelopRenderer.Encode(side));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ActivationMeasuresBranchGapAndSmallestStep(bool blue)
    {
        int row = 0, count = 0, gaps = 0, drops = 0, over = 0;
        int maxBefore = 0, maxLeft = 0, maxRight = 0;
        double maxGap = 0;
        foreach (var edit in blue ? Cases() : DiagnosticCases())
        {
            row++;
            var map = new SourceRatio(edit);
            double cap = CapAtSwitch(edit);
            for (int lamp = 0; lamp < (blue ? Peaks : 1); lamp++)
            {
                ushort? side = blue ? MatchedSide((byte)(244 + lamp)) : null;
                (Pixel Before, Pixel After, double Peak) Probe(ushort b)
                {
                    ushort rg = side ?? b; // The neutral control moves all three channels.
                    var raw = map.Original.MapLinear(rg, rg, b, false);
                    Assert.IsTrue(b >= rg && raw.B >= Math.Max(raw.R, raw.G));
                    return (Budget.Display(raw), map.Map(rg, rg, b), 255 * DevelopRenderer.Encode(raw.B));
                }

                var left = Probe(Switch48 - 1);
                var center = Probe(Switch48);
                var right = Probe(Switch48 + 1);
                count++;
                Assert.AreEqual(left.Before, left.After);
                Assert.AreEqual(center.Before, center.After);
                string point = $"blue={blue} row={row} ev={edit.Exposure} lampIndex={lamp}";
                Assert.AreEqual(PredictedPeak(right.Before.B, cap, Switch48 + 1), right.After.B, point);
                maxBefore = Math.Max(maxBefore, left.Before.Distance(center.Before));
                maxBefore = Math.Max(maxBefore, center.Before.Distance(right.Before));
                maxLeft = Math.Max(maxLeft, left.After.Distance(center.After));
                int jump = center.After.Distance(right.After);
                maxRight = Math.Max(maxRight, jump);

                // Compare both formula branches at exactly the same input, not two rounded bytes.
                double gap = Math.Max(0, center.Peak - cap);
                maxGap = Math.Max(maxGap, gap);
                if (gap > 0) gaps++;
                if (center.After.B > right.After.B) drops++;
                if (jump > BlueStepLimit) over++;
                // Freeze rejection of the ten blue lamps in row 3, not a wider acceptance limit.
                bool rejected = blue && row == 3;
                Assert.AreEqual(rejected, gap > 0, point);
                Assert.AreEqual(rejected, center.After.B > right.After.B, point);
                Assert.AreEqual(rejected, jump > BlueStepLimit, point);
                if (rejected && lamp == 0)
                {
                    Console.WriteLine($"A14 {point} n=244 peak={center.Peak:F6} cap={cap:F6} gap={gap:F6} " +
                        $"original={center.Before}->{right.Before} A13={center.After}->{right.After}");
                    Assert.AreEqual(7.827905, gap, .0001);
                    Assert.AreEqual(new Pixel(95, 95, 164), center.Before);
                    Assert.AreEqual(center.Before, right.Before);
                    Assert.AreEqual(new Pixel(91, 91, 157), right.After);
                }
            }
        }
        Console.WriteLine($"A14 blue={blue} count={count} gaps={gaps} maxGap={maxGap:F6} drops={drops} over={over} " +
            $"maxBefore={maxBefore} left={maxLeft} right={maxRight}");
        Assert.AreEqual(blue ? 120 : 15, count);
        Assert.AreEqual(blue ? 10 : 0, over);
        Assert.IsLessThanOrEqualTo(1, maxBefore);
        Assert.IsLessThanOrEqualTo(1, maxLeft);
        Assert.AreEqual(blue ? 7 : 0, maxRight);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ActivationPredictsBlueFailuresAcrossEntireRamp(bool fine)
    {
        var (grid, image) = Ramps(true);
        var rgb = new ushort[grid.Length * 6];
        image.CopyPixels(rgb, Width * 6, 0);
        var predicted = new List<(int Row, int Index)>();
        var actual = new List<(int Row, int Index)>();
        int row = 0, pairs = 0, crossings = 0, worst = 0;
        foreach (var edit in Cases())
        {
            row++;
            var original = Render(image, edit);
            double cap = CapAtSwitch(edit);
            var map = new SourceRatio(edit);
            Pixel previous = default;
            int previousPeak = 0;
            for (int i = 0; i < grid.Length; i++)
            {
                int j = (fine ? grid.Length : 0) + i;
                ushort r = rgb[3 * j], g = rgb[3 * j + 1], b = rgb[3 * j + 2];
                int peak = Math.Max(r, Math.Max(g, b));
                var current = map.Map(r, g, b);
                if (i % Width != 0)
                {
                    pairs++;
                    int jump = previous.Distance(current);
                    worst = Math.Max(worst, jump);
                    if (jump > BlueStepLimit) actual.Add((row, i));
                    if (previousPeak <= Switch48 && peak > Switch48)
                    {
                        crossings++;
                        var raw = map.Original.MapLinear(r, g, b, false);
                        Assert.IsTrue(b == peak && raw.B >= Math.Max(raw.R, raw.G));
                        Assert.AreEqual(original[j - 1], previous);
                        Assert.IsLessThanOrEqualTo(BlueStepLimit, original[j - 1].Distance(original[j]));
                        byte right = PredictedPeak(original[j].B, cap, b);
                        if (Math.Abs(original[j - 1].B - right) > BlueStepLimit) predicted.Add((row, i));
                        Assert.AreEqual(right, current.B, $"fine={fine} row={row} n={244 + i / Width} step={i % Width}");
                    }
                }
                previous = current;
                previousPeak = peak;
            }
        }
        Console.WriteLine($"A14 fine={fine} pairs={pairs} crossings={crossings} predicted={predicted.Count} " +
            $"actual={actual.Count} worst={worst}");
        Assert.AreEqual(30720, pairs);
        Assert.AreEqual(120, crossings);
        Assert.AreEqual(7, worst);
        Assert.HasCount(10, actual);
        CollectionAssert.AreEqual(Enumerable.Range(0, Peaks).ToArray(), actual.Select(p => p.Index / Width).ToArray());
        Assert.IsTrue(actual.All(p => p.Row == 3));
        CollectionAssert.AreEqual(predicted, actual);
    }

    [TestMethod]
    public void ActivationWarmRampsStartAboveTheSwitch()
    {
        var (grid, image) = Ramps(false);
        var rgb = new ushort[grid.Length * 6];
        image.CopyPixels(rgb, Width * 6, 0);
        int minPeak = Enumerable.Range(0, grid.Length * 2)
            .Min(i => Math.Max(rgb[3 * i], Math.Max(rgb[3 * i + 1], rgb[3 * i + 2])));
        Console.WriteLine($"A14 warm points={grid.Length * 2} minPeak={minPeak / 257d:F6}");
        Assert.IsGreaterThan(Switch48, minPeak);
    }
}
