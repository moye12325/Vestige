using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;
using Vestige.Proof;

namespace Vestige.Tests;

[TestClass]
public sealed partial class ToneContinuityTests
{
    private const int Steps = 256;
    private const int Width = Steps + 1;
    private const int Peaks = 10;

    private static double Linear(byte code)
    {
        double x = code / 255d;
        return x <= .04045 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4);
    }

    private readonly record struct Pixel(byte R, byte G, byte B)
    {
        public int Peak => Math.Max(R, Math.Max(G, B));
        public double Y => .2126 * Linear(R) + .7152 * Linear(G) + .0722 * Linear(B);
        public double Light => 255 * DevelopRenderer.Encode(Y);
        public int Distance(Pixel other) => Math.Max(Math.Abs(R - other.R),
            Math.Max(Math.Abs(G - other.G), Math.Abs(B - other.B)));
        public override string ToString() => $"{R}/{G}/{B}";
    }

    // Each line starts at exact linear gray and ends at a lamp of the same linear luminance.
    // Keep a fine grid and an 8-bit input on the same image. Only input rounding differs.
    private static (Pixel[] Grid, BitmapSource Image) Ramps(bool blue)
    {
        var grid = new Pixel[Width * Peaks];
        var rgb = new ushort[grid.Length * 6];
        for (byte n = 244; n <= 253; n++)
        {
            var lamp = blue ? new Pixel(0, 0, n) : new Pixel(n, 98, 16);
            double y = lamp.Y;
            for (int step = 0; step <= Steps; step++)
            {
                int i = (n - 244) * Width + step;
                byte Sample(byte code, int channel)
                {
                    double exact = DevelopRenderer.Encode(y + (Linear(code) - y) * step / Steps);
                    byte rounded = (byte)Math.Round(255 * exact);
                    rgb[3 * i + channel] = (ushort)(257 * rounded);
                    rgb[3 * (grid.Length + i) + channel] = (ushort)Math.Round(65535 * exact);
                    return rounded;
                }
                grid[i] = new(Sample(lamp.R, 0), Sample(lamp.G, 1), Sample(lamp.B, 2));
                Assert.IsLessThan(.51, Math.Abs(grid[i].Light - lamp.Light));
                if (step == 0) Assert.AreEqual((grid[i].R, grid[i].R), (grid[i].G, grid[i].B));
                if (step == Steps) Assert.AreEqual(lamp, grid[i]);
            }
        }
        var image = BitmapSource.Create(Width, Peaks * 2, 96, 96, PixelFormats.Rgb48, null, rgb, Width * 6);
        image.Freeze();
        return (grid, image);
    }

    private static Func<Pixel, Pixel> Prepare(DevelopSettings edit)
    {
        var apply = DevelopRenderer.PrepareGlobalProof(edit);
        return input =>
        {
            var (r, g, b) = apply(input.R, input.G, input.B);
            return new(DevelopRenderer.Channel(r), DevelopRenderer.Channel(g), DevelopRenderer.Channel(b));
        };
    }

    private static Pixel[] Render(BitmapSource input, DevelopSettings edit)
    {
        var output = DevelopRenderer.Render(input, edit);
        Assert.AreEqual(PixelFormats.Bgr24, output.Format);
        var bgr = new byte[Width * Peaks * 6];
        output.CopyPixels(bgr, Width * 3, 0);
        return Enumerable.Range(0, bgr.Length / 3).Select(i => new Pixel(bgr[3 * i + 2], bgr[3 * i + 1], bgr[3 * i])).ToArray();
    }

    private sealed class Jumps(string name)
    {
        public int Channel { get; private set; }
        public double Light { get; private set; }
        public int Toggles { get; private set; }
        private string worst = "";
        private string worstLight = "";
        private readonly ColorCounts colors = new();
        private string hue = "", saturation = "";

        public void Add(Pixel a, Pixel b, int row, int ev, int i)
        {
            string Point() => $"row={row} ev={ev} n={244 + i / Width} step={i % Width} {a}->{b}";
            if (a.Distance(b) > Channel) { Channel = a.Distance(b); worst = Point(); }
            double delta = Math.Abs(a.Light - b.Light);
            if (delta > Light) { Light = delta; worstLight = Point(); }
            if ((a.Peak >= 254) != (b.Peak >= 254)) Toggles++;
            double before = colors.MaxHue, saturationBefore = colors.MaxSaturationDelta;
            byte[] original = [a.B, a.G, a.R];
            colors.Add(original, original, [b.B, b.G, b.R], 0);
            if (colors.MaxHue > before) hue = Point();
            if (colors.MaxSaturationDelta > saturationBefore) saturation = Point();
        }

        public int Pairs => colors.Changed;
        public int HuePairs => colors.HueCompared;
        public int HueOff => colors.HueOver5;
        public int SatOff => colors.SaturationUpOver5 + colors.SaturationDownOver5;

        public void Report() => Console.WriteLine($"{name} maxRGB={Channel} ({worst}) maxLight={Light:F4} ({worstLight}) " +
            $"toggles={Toggles} hue={colors.MaxHue:F4} ({hue}) hueOff={colors.HueOver5}/{colors.HueCompared} " +
            $"sat={colors.MaxSaturationDelta:F4} ({saturation}) satOff={SatOff}/{colors.Changed}");
    }

    private static IEnumerable<DevelopSettings> Cases()
    {
        foreach (var (ev, contrast, shadows, blacks, whites, vibrance, sat) in ExposureCeilingTests.Cases)
            yield return new(ev, contrast, Shadows: shadows, Blacks: blacks, Whites: whites, Saturation: sat) { Vibrance = vibrance };
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void SeparateInputRoundingFromChromaAndExposureJumps(bool blue)
    {
        var (inputs, image) = Ramps(blue);
        var reset = Prepare(new());
        CollectionAssert.AreEqual(inputs, inputs.Select(reset).ToArray());
        var resetFrame = Render(image, new());
        Assert.IsTrue(resetFrame.All(p => p.Peak < 254));
        CollectionAssert.AreEqual(inputs, resetFrame[..inputs.Length]);
        var input = new Jumps("input");
        for (int i = 1; i < inputs.Length; i++)
            if (i % Width != 0) input.Add(inputs[i - 1], inputs[i], 0, 0, i);
        var coarse = new Jumps("8bit");
        var fine = new Jumps("16bit");
        var quantization = new Jumps("8vs16");
        var exposure = new Jumps("adjacent-EV");
        var relative = new Jumps("reset-vs-auto");
        int clipped = 0, fineClipped = 0, row = 0;
        foreach (var edit in Cases())
        {
            row++;
            int ev = edit.Exposure;
            var lower = Prepare(edit with { Exposure = ev - 1 });
            var auto = Prepare(edit);
            var upper = Prepare(edit with { Exposure = ev + 1 });
            var frame = Render(image, edit);
            int start = inputs.Length;
            // Compare the sole >5 hue/saturation step with the same coordinates before input rounding.
            if (row == (blue ? 7 : 3))
            {
                int index = 2 * Width + (blue ? 4 : 31); // peak 246
                var roundedStep = new Jumps("outlier");
                var fineStep = new Jumps("matched");
                roundedStep.Add(frame[index - 1], frame[index], row, ev, index);
                fineStep.Add(frame[start + index - 1], frame[start + index], row, ev, index);
                roundedStep.Report();
                fineStep.Report();
                Assert.AreEqual(blue ? (0, 1) : (1, 0), (roundedStep.HueOff, roundedStep.SatOff));
                Assert.AreEqual((0, 0), (fineStep.HueOff, fineStep.SatOff));
            }
            for (int i = 0; i < start; i++)
            {
                var source = inputs[i];
                var a = auto(source);
                var b = frame[start + i];
                Assert.AreEqual(frame[i], a);
                if (i % Width != 0)
                {
                    coarse.Add(frame[i - 1], a, row, ev, i);
                    fine.Add(frame[start + i - 1], b, row, ev, i);
                }
                if (i % Width == 0)
                {
                    Assert.AreEqual((a.R, a.R), (a.G, a.B));
                    Assert.AreEqual((b.R, b.R), (b.G, b.B));
                }
                if (a.Peak >= 254) clipped++;
                if (b.Peak >= 254) fineClipped++;
                quantization.Add(a, b, row, ev, i);
                relative.Add(source, a, row, ev, i);
                exposure.Add(lower(source), a, row, ev, i);
                exposure.Add(a, upper(source), row, ev + 1, i);
            }
        }
        foreach (var group in new[] { input, coarse, fine, quantization, relative, exposure }) group.Report();
        Console.WriteLine($"blue={blue} clipped={clipped} fineClipped={fineClipped} points={row * inputs.Length}");
        // These are observations on the current renderer, not acceptable values for a new candidate.
        Assert.AreEqual(12, row);
        Assert.AreEqual(blue ? (13834, 13832) : (14972, 14968), (clipped, fineClipped));
        Assert.AreEqual((30840, clipped), (relative.Pairs, relative.Toggles));
        Assert.AreEqual(blue ? (0, 3446) : (4398, 4914), (relative.HueOff, relative.SatOff));
        Assert.AreEqual((30720, 120), (coarse.Pairs, coarse.Toggles));
        Assert.AreEqual((30720, 120), (fine.Pairs, fine.Toggles));
        Assert.AreEqual(blue ? (4, 0, 1) : (7, 1, 0), (coarse.Channel, coarse.HueOff, coarse.SatOff));
        Assert.AreEqual(blue ? 29008 : 27070, coarse.HuePairs);
        Assert.AreEqual((blue ? 4 : 6, 0, 0), (fine.Channel, fine.HueOff, fine.SatOff));
        Assert.IsLessThan(1.8, coarse.Light);
        Assert.IsLessThan(.85, fine.Light);
        Assert.AreEqual((30840, blue ? 2 : 1, blue ? 30 : 88),
            (quantization.Pairs, quantization.Channel, quantization.Toggles));
        Assert.AreEqual((61680, 1, blue ? 308 : 349), (exposure.Pairs, exposure.Channel, exposure.Toggles));
        Assert.AreEqual((0, 0), (exposure.HueOff, exposure.SatOff));
    }

    [TestMethod]
    public void GrayStepsAndAdjacentExposureChangesAreSeparateFromNeutralClipping()
    {
        int row = 0, newClips = 0, toggles = 0, maxStep = 0, maxEv = 0, skips = 0;
        var levels = new List<int>();
        foreach (var edit in Cases())
        {
            var lower = Prepare(edit with { Exposure = edit.Exposure - 1 });
            var auto = Prepare(edit);
            var upper = Prepare(edit with { Exposure = edit.Exposure + 1 });
            int previous = 0, maxHighlightStep = 0;
            var highlights = new HashSet<byte>();
            for (int n = 0; n <= 255; n++)
            {
                var gray = new Pixel((byte)n, (byte)n, (byte)n);
                var a = auto(gray);
                Assert.AreEqual((a.R, a.R), (a.G, a.B));
                Assert.IsGreaterThanOrEqualTo(previous, (int)a.R);
                maxStep = Math.Max(maxStep, a.R - previous);
                if (n >= 224) highlights.Add(a.R);
                if (n > 224) maxHighlightStep = Math.Max(maxHighlightStep, a.R - previous);
                if (n > 224 && a.R - previous > 1)
                {
                    Console.WriteLine($"skip row={row + 1} gray={n - 1}..{n}: {previous}->{a.R}");
                    skips++;
                }
                if (n < 254 && a.R >= 254) newClips++;
                previous = a.R;
                foreach (var neighbor in new[] { lower(gray), upper(gray) })
                {
                    maxEv = Math.Max(maxEv, a.Distance(neighbor));
                    if ((neighbor.Peak >= 254) != (a.R >= 254)) toggles++;
                }
            }
            levels.Add(highlights.Count);
            Console.WriteLine($"row={++row} ev={edit.Exposure} levels={highlights.Count} maxHighlightStep={maxHighlightStep}");
        }
        Console.WriteLine($"gray maxStep={maxStep} maxEV={maxEv} toggles={toggles} newClips={newClips}");
        CollectionAssert.AreEqual(new[] { 15, 14, 2, 1, 23, 1, 10, 1, 1, 1, 1, 1 }, levels);
        Assert.AreEqual((3, 1, 13, 520, 3), (maxStep, maxEv, toggles, newClips, skips));
    }

    [TestMethod]
    public void DetectAHardSwitchWithoutCountingUnstableHueNearGray()
    {
        var jumps = new Jumps("control");
        var near = new Pixel(100, 99, 100);
        jumps.Add(near, near, 0, 0, 0);
        Assert.AreEqual((0, 0d, 0), (jumps.Channel, jumps.Light, jumps.Toggles));
        jumps.Add(near, new(99, 100, 99), 0, 0, 1);
        Assert.AreEqual((1, 0), (jumps.Channel, jumps.HuePairs));
        jumps.Add(new(253, 100, 100), new(100, 255, 100), 0, 0, 2);
        Assert.AreEqual((155, 1, 1, 1), (jumps.Channel, jumps.HuePairs, jumps.HueOff, jumps.Toggles));
        Assert.IsGreaterThan(50d, jumps.Light);
    }
}
