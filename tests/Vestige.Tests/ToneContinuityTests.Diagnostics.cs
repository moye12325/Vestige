using Vestige.Imaging;
using Vestige.Proof;

namespace Vestige.Tests;

public sealed partial class ToneContinuityTests
{
    private static IEnumerable<DevelopSettings> DiagnosticCases() => Cases().Append(new(30)).Append(new(100))
        .Append(new(122, 22, Shadows: 15, Blacks: -14, Whites: 4, Saturation: 2) { Vibrance = 14 });

    private sealed record SpanAudit(int First, int Last, int Levels, int[] Missing)
    {
        public int Capacity => Last - First + 1;
        public override string ToString() => $"{First}..{Last} {Levels}/{Capacity} missing=[{string.Join(',', Missing)}]";
    }

    private static SpanAudit Inspect(int[] codes)
    {
        Assert.IsTrue(codes.SequenceEqual(codes.Order()));
        var missing = Enumerable.Range(codes[0], codes[^1] - codes[0] + 1).Except(codes).ToArray();
        return new(codes[0], codes[^1], codes.Distinct().Count(), missing);
    }

    [TestMethod]
    public void QuantizedEndpointsBoundAvailableLevels()
    {
        var deficits = new List<int>();
        int row = 0;
        foreach (var edit in DiagnosticCases())
        {
            row++;
            var original = Prepare(edit);
            var budget = new Budget(edit);
            var grays = Enumerable.Range(160, 96).Select(i => new Pixel((byte)i, (byte)i, (byte)i)).ToArray();
            var before = grays.Select(p => (int)original(p).R).ToArray();
            var after = grays.Select(p => (int)budget.Map8(p).R).ToArray();
            var baseline = Inspect(before[..65]);
            var middle = Inspect(after[..65]);
            var highlights = Inspect(after[64..]);
            Console.WriteLine($"A9 row={row} mid={baseline} -> {middle}; top={Inspect(before[64..])} -> {highlights}");
            if (middle.Capacity < baseline.Levels) deficits.Add(row);
            Assert.IsEmpty(middle.Missing);
            if (row == 8)
            {
                Assert.AreEqual((242, 255, 11), (baseline.First, baseline.Last, baseline.Levels));
                Assert.AreEqual((238, 247, 10), (middle.First, middle.Last, middle.Levels));
                CollectionAssert.AreEqual(new[] { 244, 248, 253 }, baseline.Missing);
                Assert.AreEqual(9, highlights.Levels);
            }
        }
        Assert.AreEqual(15, row);
        CollectionAssert.AreEqual(new[] { 8 }, deficits);
    }

    private readonly record struct GrayCode(float Linear, double Direct, int Index, double Lookup, byte Final)
    {
        public int Rounded => (int)Math.Round(Direct);
        public override string ToString() => $"{Linear:R} {Direct:F6} [{Index}] {Lookup:F6} {Final}";
    }

    [TestMethod]
    public void TraceNeutralLevelsThroughLinearLimitAndSrgbLookup()
    {
        static GrayCode Trace(float linear)
        {
            float bounded = Math.Clamp(linear, 0f, 1f);
            int index = (int)(bounded * 32768 + .5f);
            double direct = 255 * DevelopRenderer.Encode(bounded);
            double lookup = 255 * DevelopRenderer.Encode(index / 32768d);
            byte actual = DevelopRenderer.Channel(linear);
            Assert.AreEqual((byte)Math.Round(lookup), actual, $"linear={linear:R} index={index}");
            return new(linear, direct, index, lookup, actual);
        }

        int row = 0;
        foreach (var edit in DiagnosticCases())
        {
            row++;
            var original = Prepare(edit);
            var budget = new Budget(edit);
            var before = new GrayCode[96];
            var after = new GrayCode[96];
            for (int i = 0; i < before.Length; i++)
            {
                byte gray = (byte)(160 + i);
                ushort x = (ushort)(gray * 257);
                var input = new Pixel(gray, gray, gray);
                var raw = budget.MapLinear(x, x, x, false);
                var limited = budget.MapLinear(x, x, x, true);
                Assert.AreEqual(original(input), Budget.Display(raw), $"row={row} gray={gray}");
                before[i] = Trace(raw.R);
                after[i] = Trace(limited.R);
                if (row == 8 || before[i].Rounded != before[i].Final || after[i].Rounded != after[i].Final)
                    Console.WriteLine($"A12 row={row} gray={gray}: {before[i]} -> {after[i]}");
            }
            foreach (var (start, end) in new[] { (0, 65), (64, 96) })
            {
                foreach (var series in new[] { before, after })
                {
                    var span = series[start..end];
                    var direct = Inspect(span.Select(p => p.Rounded).ToArray());
                    var codes = span.Select(p => (int)p.Final).ToArray();
                    var actual = Inspect(codes);
                    var changes = Enumerable.Range(1, codes.Length - 1).Where(i => codes[i] != codes[i - 1])
                        .Select(i => 160 + start + i).ToArray();
                    Assert.HasCount(actual.Levels - 1, changes);
                    Console.WriteLine($"A12 row={row} protect={series == after} from={160 + start} " +
                        $"direct={direct} actual={actual} steps=[{string.Join(',', changes)}]");
                    if (row != 8) continue;
                    int expected = series == before ? (start == 0 ? 11 : 1) : (start == 0 ? 10 : 9);
                    Assert.AreEqual(expected, direct.Levels, "Direct encoding retains the same loss.");
                    Assert.AreEqual(expected, actual.Levels);
                    if (series == after && start == 0)
                    {
                        Assert.AreEqual(10, actual.Capacity);
                        CollectionAssert.AreEqual(new[] { 167, 173, 180, 187, 193, 200, 206, 213, 220 }, changes);
                    }
                }
            }
        }
        Assert.AreEqual(15, row);
    }

    [TestMethod]
    public void IdentifyNewSaturationErrorsBeforeDisplayQuantization()
    {
        var added = new List<int>();
        int row = 0, samples = 0;
        foreach (var edit in DiagnosticCases())
        {
            row++;
            var budget = new Budget(edit);
            var original = Prepare(edit);
            foreach (var rgb in HeadroomProofTests.Lamps.Chunk(3))
            {
                samples++;
                var input = new Pixel(rgb[0], rgb[1], rgb[2]);
                var before = original(input);
                var after = budget.Map8(input);
                Assert.AreEqual(before, budget.Map8(input, false));
                var colors = new ColorCounts();
                Compare(colors, input, before, after);
                if (colors.BaselineSaturationOff != 0 || colors.ShoulderSaturationOff == 0) continue;

                added.Add(row);
                Assert.AreEqual(new Pixel(64, 240, 160), input);
                double Continuous(bool protect, bool clamp)
                {
                    var p = budget.MapLinear((ushort)(input.R * 257), (ushort)(input.G * 257),
                        (ushort)(input.B * 257), protect);
                    double Code(float x) => DevelopRenderer.Encode(clamp ? Math.Clamp(x, 0, 1) : x);
                    return Saturation(Code(p.R), Code(p.G), Code(p.B));
                }
                double reset = Saturation(input.R, input.G, input.B);
                double raw = Continuous(false, false), capped = Continuous(true, false);
                double display = Continuous(false, true), limited = Continuous(true, true);
                Console.WriteLine($"A9 lamp row={row} reset={reset:F4} unbounded={raw:F4}->{capped:F4} " +
                    $"clamped={display:F4}->{limited:F4} final={Saturation(before.R, before.G, before.B):F4}->" +
                    $"{Saturation(after.R, after.G, after.B):F4}");
                Assert.IsTrue(Math.Abs(display - reset) <= 5 && Math.Abs(limited - reset) > 5);
            }
        }
        Assert.AreEqual(255, samples);
        CollectionAssert.AreEqual(new[] { 2, 15 }, added);

        static double Saturation(double r, double g, double b)
        {
            double peak = Math.Max(r, Math.Max(g, b));
            return 100 * (1 - Math.Min(r, Math.Min(g, b)) / peak);
        }
    }

    [TestMethod]
    [DataRow(257)]
    [DataRow(1)]
    public void TracePeakCrossingsAtFixedChromaFloor(int stride)
    {
        foreach (string pair in new[] { "RG", "GB", "BR" })
        {
            int points = 0, ties = 0, reversed = 0, clips = 0, jump = 0, hueAdded = 0, saturationAdded = 0;
            var counts = new ColorCounts();
            foreach (var edit in Cases())
            {
                var map = new Budget(edit);
                Pixel previous = default;
                for (int offset = -8 * 257; offset <= 8 * 257; offset += stride)
                {
                    ushort a = (ushort)(240 * 257 + offset), b = (ushort)(240 * 257 - offset);
                    const ushort floor = 64 * 257;
                    var (r, g, blue) = pair switch
                    {
                        "RG" => (a, b, floor), "GB" => (floor, a, b), _ => (b, floor, a)
                    };
                    var linear = DevelopRenderer.DecodeProof48(r, g, blue);
                    var reset = new Pixel(DevelopRenderer.Channel(linear.R), DevelopRenderer.Channel(linear.G),
                        DevelopRenderer.Channel(linear.B));
                    var original = map.Map(r, g, blue, false);
                    var output = map.Map(r, g, blue);
                    int difference = pair switch
                    {
                        "RG" => output.R - output.G, "GB" => output.G - output.B, _ => output.B - output.R
                    };
                    if (offset == 0) Assert.AreEqual(0, difference);
                    else if (difference == 0) ties++;
                    else if (difference * offset < 0) reversed++;
                    if (output.Peak >= 254) clips++;
                    if (offset != -8 * 257) jump = Math.Max(jump, previous.Distance(output));
                    previous = output;
                    // The difference increases only for an error newly introduced at this point.
                    int h = counts.ShoulderHueOff - counts.BaselineHueOff;
                    int s = counts.ShoulderSaturationOff - counts.BaselineSaturationOff;
                    Compare(counts, reset, original, output);
                    if (counts.ShoulderHueOff - counts.BaselineHueOff > h) hueAdded++;
                    if (counts.ShoulderSaturationOff - counts.BaselineSaturationOff > s) saturationAdded++;
                    points++;
                }
            }
            Console.WriteLine($"A9 pair={pair} stride={stride} n={points} tiesOutsideCenter={ties} reverse={reversed} " +
                $"clip={clips} jump={jump} {Relative(counts)} addedH/S={hueAdded}/{saturationAdded}");
            Assert.AreEqual(12 * (16 * 257 / stride + 1), points);
            Assert.AreEqual(points, counts.HueCompared);
            Assert.AreEqual((0, 0, 0), (reversed, clips, hueAdded));
            Assert.AreEqual(stride == 1 ? 1 : 2, jump);
            // Pin the rejected candidate, not a tolerance for a future one.
            if (stride == 257)
                Assert.AreEqual(pair switch { "RG" => 17, "GB" => 27, _ => 0 }, saturationAdded);
            else
                Assert.AreEqual(pair != "BR", saturationAdded > 0);
        }
    }
}
