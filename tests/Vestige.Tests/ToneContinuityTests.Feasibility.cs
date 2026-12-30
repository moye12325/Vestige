using Vestige.Imaging;
using Vestige.Proof;
using Rgb = (float R, float G, float B);

namespace Vestige.Tests;

public sealed partial class ToneContinuityTests
{
    // A10 is a feasibility check, not a proposed tone curve. Keep the shared 224 endpoint.
    private sealed class NeutralRange
    {
        private readonly int[] original;
        private readonly int middle, top, min224;

        public NeutralRange(DevelopSettings edit)
        {
            var map = Prepare(edit);
            original = Enumerable.Range(0, 256).Select(i => (int)map(new((byte)i, (byte)i, (byte)i)).R).ToArray();
            middle = original[160..225].Distinct().Count();
            top = original[224..].Distinct().Count();
            min224 = original[160] - 5 + middle - 1;
        }

        // Gaining a highlight level requires at least `top` increases. Only 15 inputs follow 240.
        public int Min240 => min224 + Math.Max(0, top - 15);
        // g(240) <= g(241) <= g(251)-5 and g(251) must not reach 254.
        public int Max240 => Math.Min(original[240], 253 - 5);

        // At other peaks only use necessary bounds. A surviving intersection is not
        // evidence of a monotone mapping across different peaks.
        public bool Allows(int n, int gray)
        {
            int low = n switch
            {
                < 160 => 0,
                < 224 => min224 - Math.Min(middle - 1, 224 - n),
                255 => 255,
                _ => min224 + Math.Max(0, top - (255 - n))
            };
            int high = n switch
            {
                <= 224 => Math.Min(248, 255 - top),
                <= 241 => 248,
                <= 245 => 249,
                <= 253 => 253,
                _ => n
            };
            return gray >= low && gray <= Math.Min(high, original[n]);
        }

        public void CheckWitness(int at240, int row)
        {
            // Spend increases early, reserving enough room for both highlight gaps.
            var g = new int[256];
            g[160] = original[160] - 5;
            for (int n = 161; n <= 254; n++)
            {
                int bound = n switch
                {
                    <= 224 => min224,
                    <= 240 => at240,
                    241 => 248,
                    <= 245 => 249,
                    <= 253 => 253,
                    _ => 254
                };
                g[n] = n == 240 ? at240 : Math.Min(bound, Math.Min(original[n], g[n - 1] + 1));
            }
            g[255] = 255;
            string id = $"row={row} g240={at240}";
            Assert.IsTrue(Enumerable.Range(160, 96).All(n => g[n] >= g[n - 1] && Allows(n, g[n])), id);
            Assert.IsTrue(g[254] < 255 && g[251] - g[241] >= 5 && g[253] - g[245] >= 4, id);
            Assert.IsGreaterThanOrEqualTo(middle, g[160..225].Distinct().Count(), id);
            Assert.IsGreaterThan(top, g[224..].Distinct().Count(), $"{id} needs >{top} top levels");
        }
    }

    [TestMethod]
    public void NeutralCodesAtTheLampPeakHaveDiscreteWitnesses()
    {
        int row = 0;
        foreach (var edit in DiagnosticCases())
        {
            row++;
            var gray = new NeutralRange(edit);
            Console.WriteLine($"A10 row={row} gray240={gray.Min240}..{gray.Max240}");
            Assert.IsLessThanOrEqualTo(gray.Max240, gray.Min240);
            if (row == 5) Assert.AreEqual((233, 248), (gray.Min240, gray.Max240));
            if (row == 8) Assert.AreEqual((247, 248), (gray.Min240, gray.Max240));
            for (int code = gray.Min240; code <= gray.Max240; code++) gray.CheckWitness(code, row);
        }
        Assert.AreEqual(15, row);
    }

    private readonly record struct Band(double First, double Last)
    {
        public bool Contains(double cap) => cap >= First && cap <= Last;
    }

    // Each displayed channel is monotone in the nonnegative linear cap. A negative
    // channel stays clamped at zero. Locate the next change, not just the next whole code.
    private static IEnumerable<(Band Band, Pixel Output)> Plateaus(Rgb raw)
    {
        Pixel At(double cap) => Budget.Display(Budget.Attenuate(raw, cap, 1));
        var final = Budget.Display(raw);
        double start = 0;
        while (true)
        {
            var pixel = At(start);
            if (pixel == final)
            {
                yield return (new(start, double.MaxValue), pixel);
                yield break;
            }
            // Positive doubles sort in bit order; the inclusive endpoints are adjacent doubles.
            long lo = BitConverter.DoubleToInt64Bits(start);
            long hi = BitConverter.DoubleToInt64Bits(Math.Max(raw.R, Math.Max(raw.G, raw.B)));
            while (hi - lo > 1)
            {
                long mid = lo + (hi - lo) / 2;
                if (At(BitConverter.Int64BitsToDouble(mid)) == pixel) lo = mid;
                else hi = mid;
            }
            yield return (new(start, BitConverter.Int64BitsToDouble(lo)), pixel);
            start = BitConverter.Int64BitsToDouble(hi);
        }
    }

    [TestMethod]
    public void CapIntervalsIncludeBothSidesOfLookupTransitions()
    {
        Rgb raw = (1.3f, .15f, .72f);
        double first = 0;
        foreach (var (band, output) in Plateaus(raw))
        {
            Assert.AreEqual(first, band.First);
            Assert.AreEqual(output, Budget.Display(Budget.Attenuate(raw, band.First, 1)));
            Assert.AreEqual(output, Budget.Display(Budget.Attenuate(raw, band.Last, 1)));
            first = Math.BitIncrement(band.Last);
            if (double.IsFinite(first)) Assert.AreNotEqual(output, Budget.Display(Budget.Attenuate(raw, first, 1)));
        }
        Assert.AreEqual(double.PositiveInfinity, first);
    }

    private static bool RetainsColor(Pixel input, Pixel before, Pixel output)
    {
        static bool Reject(int a, int b, int x, int y) => (a < 254 && x >= 254) || (a - b) * (x - y) < 0;
        if (Reject(input.R, input.G, output.R, output.G) || Reject(input.G, input.B, output.G, output.B)
            || Reject(input.B, input.R, output.B, output.R)) return false;
        var counts = new ColorCounts();
        Compare(counts, input, before, output);
        static int Chroma(Pixel p) => p.Peak - Math.Min(p.R, Math.Min(p.G, p.B));
        // Never turn a previously comparable hue into an excluded low-chroma sample.
        return NoMoreColorErrors(counts) && (Chroma(input) < 32 || Chroma(before) < 32 || counts.HueCompared == 1);
    }

    private static List<Band> Permitted(Rgb raw, Func<Pixel, bool> accepts)
    {
        var result = new List<Band>();
        foreach (var (band, output) in Plateaus(raw))
        {
            if (!accepts(output)) continue;
            if (result.Count > 0 && Math.BitIncrement(result[^1].Last) == band.First)
                result[^1] = new(result[^1].First, band.Last);
            else result.Add(band);
        }
        return result;
    }

    private static IEnumerable<Pixel> LampInputs(bool crossings)
    {
        foreach (var rgb in HeadroomProofTests.Lamps.Chunk(3)) yield return new(rgb[0], rgb[1], rgb[2]);
        if (!crossings) yield break;
        for (int d = -8; d <= 8; d++)
        {
            byte a = (byte)(240 + d), b = (byte)(240 - d);
            yield return new(a, b, 64);
            yield return new(64, a, b);
            yield return new(b, 64, a);
        }
    }

    private static Rgb BeforeLimit(Budget map, Pixel p) =>
        map.MapLinear((ushort)(257 * p.R), (ushort)(257 * p.G), (ushort)(257 * p.B), false);

    // Independent rejection certificate: ignore hue, ordering and the shared cap. Even if
    // any float multiplier is allowed, the largest one for a given displayed peak also
    // maximizes the minimum channel, hence minimizes saturation at that peak.
    private static double LowestSaturation(Rgb raw)
    {
        float max = Math.Max(raw.R, Math.Max(raw.G, raw.B)), min = Math.Min(raw.R, Math.Min(raw.G, raw.B));
        Assert.IsGreaterThanOrEqualTo((byte)254, DevelopRenderer.Channel(max));
        double best = 100;
        for (int peak = 1; peak < 254; peak++)
        {
            int lo = 0, hi = BitConverter.SingleToInt32Bits(1);
            while (hi - lo > 1)
            {
                int mid = lo + (hi - lo) / 2;
                if (DevelopRenderer.Channel(max * BitConverter.Int32BitsToSingle(mid)) <= peak) lo = mid;
                else hi = mid;
            }
            float scale = BitConverter.Int32BitsToSingle(lo);
            if (DevelopRenderer.Channel(max * scale) != peak) continue;
            best = Math.Min(best, 100d * (peak - DevelopRenderer.Channel(min * scale)) / peak);
        }
        return best;
    }

    private static double Saturation(Pixel p) =>
        p.Peak == 0 ? 0 : 100d * (p.Peak - Math.Min(p.R, Math.Min(p.G, p.B))) / p.Peak;

    private static List<Band> Intersect(List<Band> left, List<Band> right) =>
        (from a in left from b in right
         let first = Math.Max(a.First, b.First)
         let last = Math.Min(a.Last, b.Last)
         where first <= last select new Band(first, last)).ToList();

    private static IEnumerable<int> Conflicts(int row, Budget map, NeutralRange gray,
        List<(Pixel Input, List<Band> Allowed)> points)
    {
        foreach (var group in points.GroupBy(p => p.Input.Peak))
        {
            var n = (byte)group.Key;
            var raw = BeforeLimit(map, new(n, n, n));
            var neutral = Permitted(raw, p => gray.Allows(n, p.R));
            Assert.IsNotEmpty(neutral);
            var colors = group.Select(p => p.Allowed).Aggregate(Intersect);
            var common = Intersect(neutral, colors);
            if (n == 240 && row is 2 or 15)
            {
                var green = group.Single(p => p.Input == new Pixel(64, 240, 160)).Allowed;
                byte GrayAt(double cap) => Budget.Display(Budget.Attenuate(raw, cap, 1)).R;
                Assert.AreEqual(row == 15, Intersect(neutral, green).Count > 0);
                Assert.IsNotEmpty(colors);
                if (row == 2) Assert.AreEqual((byte)249, GrayAt(green[0].First));
                var codes = green.Select(b => $"{GrayAt(b.First)}..{GrayAt(b.Last)}");
                Console.WriteLine($"A10 green row={row} neutral={gray.Min240}..{gray.Max240} green={string.Join(',', codes)} joint={common.Count}");
            }
            if (common.Count != 0) continue;
            Console.WriteLine($"A10 conflict row={row} peak={n} individuallyEmpty={group.Count(p => p.Allowed.Count == 0)} colorBands={colors.Count}");
            yield return n;
        }
    }

    [TestMethod]
    public void PointwiseAndSharedPeakCapsHaveDistinctCounterexamples()
    {
        int row = 0, points = 0, rejected = 0, impossible = 0;
        var blocked = new List<(int Row, int Peak)>();
        foreach (var edit in DiagnosticCases())
        {
            row++;
            Assert.IsGreaterThanOrEqualTo(8, edit.Exposure); // full attenuation strength
            var map = new Budget(edit);
            var original = Prepare(edit);
            var samples = new List<(Pixel Input, List<Band> Allowed)>();
            int empty = 0, excluded = 0;
            foreach (var input in LampInputs(row <= 12))
            {
                var raw = BeforeLimit(map, input);
                var before = original(input);
                Assert.AreEqual(before, Budget.Display(raw));
                var allowed = Permitted(raw, output => RetainsColor(input, before, output));
                bool includesA8 = allowed.Any(b => b.Contains(map.Limit(input.Peak)));
                Assert.AreEqual(RetainsColor(input, before, map.Map8(input)), includesA8);
                if (!includesA8) excluded++;
                if (allowed.Count == 0)
                {
                    double reset = Saturation(input), best = LowestSaturation(raw);
                    Console.WriteLine($"A10 empty row={row} {input} before={before} S={reset:F6}/{Saturation(before):F6} best={best:F6}");
                    Assert.IsTrue(input.Peak < 254 && reset > 5 && Math.Abs(Saturation(before) - reset) <= 5 + 1e-9);
                    Assert.IsGreaterThan(reset + 5 + 1e-9, best);
                    empty++;
                }
                if (input == new Pixel(64, 240, 160) && !includesA8)
                    Console.WriteLine($"A10 green row={row} bands={allowed.Count} {string.Join(' ', allowed)}");
                samples.Add((input, allowed));
                points++;
            }
            Console.WriteLine($"A10 row={row} A8 rejected={excluded} empty={empty}");
            Assert.AreEqual(row switch { 2 => 11, 3 => 28, _ => 0 }, empty);
            foreach (int peak in Conflicts(row, map, new(edit), samples)) blocked.Add((row, peak));
            rejected += excluded;
            impossible += empty;
        }
        Assert.AreEqual(255 + 612, points);
        Assert.AreEqual(46, rejected);
        Assert.AreEqual(39, impossible);
        // Row 2 at peak 240 fails only after sharing with neutral gray. The other
        // failures already have an impossible individual color. This is not a pass gate.
        var expected = from r in new[] { 2, 3 } from peak in Enumerable.Range(240, 9) select (r, peak);
        CollectionAssert.AreEquivalent(expected.ToArray(), blocked.ToArray());
    }
}
