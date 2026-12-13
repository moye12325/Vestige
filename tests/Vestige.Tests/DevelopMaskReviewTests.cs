using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
[DoNotParallelize]
public sealed class DevelopMaskReviewTests
{
    private static BitmapSource Gray(int width, int height)
    {
        var pixels = new byte[width * height * 3];
        Array.Fill(pixels, (byte)100);
        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr24, null, pixels, width * 3);
        image.Freeze();
        return image;
    }

    private static DevelopSettings Edit(DevelopMask mask) => new() { Layers = new([new(mask, new(100))]) };

    [TestMethod]
    public void HardGradientIncludesCenterColumnInBothDirections()
    {
        foreach (double start in new[] { .2, .8 })
        {
            var mask = new DevelopLinearMask(new(start, 0), new(1 - start, 0), 0);
            var sample = mask.Prepare(101, 17);
            Assert.AreEqual(1d, sample.PixelWeight(50, 8));
            Assert.AreEqual(0d, sample.PixelWeight(start < .5 ? 49 : 51, 8));
            var image = DevelopRenderer.Render(Gray(101, 17), Edit(mask));
            var pixels = new byte[101 * 17 * 3];
            image.CopyPixels(pixels, 303, 0);
            for (int y = 0; y < 17; y++) Assert.AreEqual((byte)138, pixels[(101 * y + 50) * 3]);
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void HardCircularBoundaryIncludesBothSidesAtExactPixelDistance(bool ellipse)
    {
        Point center = new(.175, .505);
        DevelopMask mask = ellipse ? new DevelopRadialMask(center, .1, .1, 0) : new DevelopBrushMask([center], .1, 0);
        var sample = mask.Prepare(100, 100);
        Assert.AreEqual(1d, sample.PixelWeight(7, 50));
        Assert.AreEqual(1d, sample.PixelWeight(27, 50));
        Assert.AreEqual(0d, sample.PixelWeight(28, 50));
        Assert.AreEqual(0d, sample.Weight(.275000000001, .505));
    }

    [TestMethod]
    public void FeatheredBrushMatchesPixelSpaceReferenceForMixedStrokes()
    {
        var random = new Random(815);
        Point[][] paths = Enumerable.Range(0, 92).Select(i => Enumerable.Range(0, i % 5 + 1)
            .Select(_ => new Point(random.NextDouble(), random.NextDouble())).ToArray()).ToArray();
        paths[10] = [paths[5][0], paths[5][0]];
        paths[11] = paths[8].Reverse().ToArray();
        foreach (var (w, h) in new[] { (19, 137), (181, 13), (33, 33) })
        foreach (double feather in new[] { 0, .25, 1 })
        {
            const double radius = .21;
            var sample = DevelopBrushMask.FromStrokes(paths, radius, feather).Prepare(w, h);
            for (int y = 0; y < h; y += 2)
            for (int x = 0; x < w; x += 2)
            {
                double distance = double.PositiveInfinity;
                foreach (var path in paths)
                for (int i = 0; i < path.Length; i++)
                {
                    Point a = path[i], b = path[Math.Min(i + 1, path.Length - 1)];
                    var segment = new Vector((b.X - a.X) * w, (b.Y - a.Y) * h);
                    var delta = new Vector(x + .5 - a.X * w, y + .5 - a.Y * h);
                    double t = segment.LengthSquared == 0 ? 0 : Math.Clamp(delta * segment / segment.LengthSquared, 0, 1);
                    distance = Math.Min(distance, (delta - t * segment).Length);
                }
                double d = distance / (radius * Math.Min(w, h));
                double u = feather == 0 ? (d <= 1 ? 1 : 0) : Math.Clamp((1 - d) / feather, 0, 1);
                Assert.AreEqual(u * u * (3 - 2 * u), sample.PixelWeight(x, y), 1e-11);
            }
        }
    }

    [TestMethod]
    public void LargeScatteredDotsMatchExhaustiveDistances()
    {
        var random = new Random(522);
        var dots = Enumerable.Range(0, DevelopLayers.MaxPoints).Select(_ => new Point[] { new(random.NextDouble(), random.NextDouble()) }).ToArray();
        var sampler = DevelopBrushMask.FromStrokes(dots, .04, 1).Prepare(24, 96);
        for (int i = 0; i < 128; i++)
        {
            double x = random.NextDouble(), y = random.NextDouble();
            double d = dots.Min(p => new Vector(x - p[0].X, 4 * (y - p[0].Y)).Length);
            double u = Math.Clamp(1 - d / .04, 0, 1);
            Assert.AreEqual(u * u * (3 - 2 * u), sampler.Weight(x, y), 1e-12);
        }
    }

    [TestMethod]
    public void DecimalHardEdgesRemainSymmetricAtSmallRadiiAndLargeAspectRatios()
    {
        var center = new Point(.80005, .5005);
        var brush = new DevelopBrushMask([center], .001, 0).Prepare(10000, 1000);
        var radial = new DevelopRadialMask(center, .0001, .001, 0).Prepare(10000, 1000);
        foreach (var sample in new[] { brush, radial })
        {
            Assert.AreEqual(1d, sample.PixelWeight(7999, 500));
            Assert.AreEqual(1d, sample.PixelWeight(8001, 500));
            Assert.AreEqual(0d, sample.PixelWeight(8002, 500));
        }
    }

    private sealed record CallbackMask(Action OnCompile, Action OnSample) : DevelopMask(0)
    {
        internal override Func<double, double, double> Compile(int width, int height)
        {
            OnCompile();
            return (_, _) => { OnSample(); return 1; };
        }
    }

    [TestMethod]
    public void CancellationWhilePreparingFirstLayerSkipsRemainingLayers()
    {
        using var cancel = new CancellationTokenSource();
        int count = 0;
        var mask = new CallbackMask(() => { count++; cancel.Cancel(); }, () => Assert.Fail());
        var edit = new DevelopSettings { Layers = new(Enumerable.Repeat(new DevelopLocalLayer(mask, new(Contrast: 40)), 16)) };
        Assert.Throws<OperationCanceledException>(() => DevelopRenderer.Render(Gray(8, 8), edit, cancel.Token));
        Assert.AreEqual(1, count);
    }

    [TestMethod]
    public void CancellationDuringLayerSamplingBoundsWorkAndAllowsRetry()
    {
        using var cancel = new CancellationTokenSource();
        int calls = 0;
        var mask = new CallbackMask(() => { }, () => { if (++calls == 1) cancel.Cancel(); });
        var image = Gray(2048, 1);
        Assert.Throws<OperationCanceledException>(() => DevelopRenderer.Render(image, Edit(mask), cancel.Token));
        Assert.IsLessThanOrEqualTo(64, calls);
        Assert.IsTrue(DevelopRenderer.Render(image, Edit(mask)).IsFrozen);
    }

    [TestMethod]
    public void LargeOverlapHistoryAndInvalidChangesPreserveRedo()
    {
        var session = new DevelopSession();
        Point[] path = Retrace();
        var edit = Edit(new DevelopBrushMask(path, .25, 1));
        session.Set(edit);
        session.BeginGesture();
        session.Set(Edit(new DevelopBrushMask(path, .1, .75)));
        var last = Edit(new DevelopBrushMask(path, .2, .4));
        session.Set(last);
        session.EndGesture();
        session.Undo();
        Assert.AreEqual(edit, session.Current);
        session.Set(Edit(new DevelopBrushMask(path.ToArray(), .25, 1)));
        Assert.Throws<ArgumentException>(() => session.Set(Edit(new DevelopBrushMask(path.Append(new Point()), .1))));
        Assert.Throws<ArgumentOutOfRangeException>(() => session.Set(Edit(new DevelopBrushMask(path, double.PositiveInfinity))));
        Assert.Throws<ArgumentOutOfRangeException>(() => session.Set(Edit(new DevelopBrushMask(path, .25, double.NaN))));
        Assert.Throws<ArgumentOutOfRangeException>(() => session.Set(edit with { Exposure = 301 }));
        Assert.IsTrue(session.CanRedo);
        Assert.AreEqual(edit, session.Current);
        session.Redo();
        Assert.AreEqual(last, session.Current);
        session.Undo();
        session.Undo();
        Assert.IsFalse(session.CanUndo);
        Assert.AreEqual(new DevelopSettings(), session.Current);
    }

    [TestMethod]
    public void InvalidLayerFieldsCannotReplaceTheActiveSession()
    {
        using var ws = new TestWorkspace();
        string path = Path.Combine(ws.Root, "synthetic.vestige-edit");
        var session = new DevelopSession();
        var edit = Edit(new DevelopBrushMask([new(.4, .2)], .125));
        session.Set(edit);
        session.Set(new(50));
        session.Undo();
        DevelopRecipe.SaveNew(path, edit);
        string valid = File.ReadAllText(path);
        foreach (var (field, replacement) in new[] { ("Radius", "1e999"), ("Radius", "-1"), ("Feather", "1.01"),
            ("Opacity", "-1"), ("Strokes", "[[null]]") })
        {
            var root = System.Text.Json.Nodes.JsonNode.Parse(valid)!;
            var layer = root["Layers"]![0]!;
            var owner = field == "Opacity" ? layer : layer["Mask"]!;
            owner[field] = System.Text.Json.Nodes.JsonNode.Parse(replacement);
            File.WriteAllText(path, root.ToJsonString());
            Assert.Throws<InvalidDataException>(() => session.Set(DevelopRecipe.Read(path)), field + "=" + replacement);
            Assert.AreEqual(edit, session.Current);
            Assert.IsTrue(session.CanRedo);
        }
    }

    private static Point[] Retrace() => Enumerable.Range(0, DevelopLayers.MaxPoints)
        .Select(i => i % 2 == 0 ? new Point(.02, .02) : new Point(.98, .98)).ToArray();

    [TestMethod]
    public void FullBudgetReverseOverlapsMatchASingleStrokeAndKeepAllPoints()
    {
        var path = Retrace();
        var brush = new DevelopBrushMask(path, .25, 1);
        var many = brush.Prepare(1600, 900);
        var one = new DevelopBrushMask(path[..2], .25, 1).Prepare(1600, 900);
        for (int x = 0; x < 1600; x += 17)
            Assert.AreEqual(one.PixelWeight(x, 460), many.PixelWeight(x, 460), 1e-12);
        Assert.AreEqual(DevelopLayers.MaxPoints, Edit(brush).Layers.PointCount);
    }

    [TestMethod]
    public void NearOverlappingLongStrokesStaySeparateWithRoundEnds()
    {
        var strokes = Enumerable.Range(0, 300).Select(i => new Point[] { new(.1, .1 + i / 10000d), new(.9, .9 + i / 10000d) }).ToArray();
        strokes[1] = [new(.1, .85), new(.9, .12)];
        var combined = DevelopBrushMask.FromStrokes(strokes, .1, 1).Prepare(700, 850);
        var singles = strokes.Select(path => new DevelopBrushMask(path, .1, 1).Prepare(700, 850)).ToArray();
        for (int i = 0; i <= 50; i++)
        for (int j = -5; j <= 5; j++)
        {
            double x = i * .02, y = Math.Clamp(x + .025 * j, 0, 1);
            Assert.AreEqual(singles.Max(m => m.Weight(x, y)), combined.Weight(x, y), 1e-12);
        }
    }

    [TestMethod]
    public void SharedToneCurveDoesNotShareExposureOrSaturation()
    {
        var mask = new DevelopRadialMask(new(.5, .5), 1, 1, 0);
        var a = new DevelopSettings(35, 15, -5, 12, 30, -4, 66);
        var b = new DevelopSettings(-70, 15, -5, 12, -10, 3, -40);
        var edit = new DevelopSettings { Layers = new([new(mask, a), new(mask, b)]) };
        var source = Gray(1, 1);
        byte[] result = new byte[3];
        DevelopRenderer.Render(source, edit).CopyPixels(result, 3, 0);
        // BGR bytes from the original independently computed per-layer curves.
        CollectionAssert.AreEqual(new byte[] { 89, 93, 96 }, result);
    }

    // Opt-in only. Report medians and check image equality without wall-clock assertions.
    [TestMethod]
    [TestCategory("MaskBenchmark")]
    public void MeasureSyntheticRenders()
    {
        if (Environment.GetEnvironmentVariable("VESTIGE_MASK_BENCH") != "1") return;
        var random = new Random(551);
        const int n = DevelopLayers.MaxPoints;
        var wave = Enumerable.Range(0, n).Select(i => new Point(i / (n - 1d), .5 + .35 * Math.Sin(45 * i / (n - 1d)))).ToArray();
        var dots = Enumerable.Range(0, n).Select(_ => new Point[] { new(random.NextDouble(), random.NextDouble()) }).ToArray();
        var zigzag = Enumerable.Range(0, n).Select(i => new Point(i % 2, .25 + i * .5 / n)).ToArray();
        void Measure(string label, DevelopSettings edit, int w, int h)
        {
            var gray = Gray(w, h);
            var expected = DevelopRenderer.Render(gray, edit);
            byte[] reference = new byte[w * h * 3], actual = new byte[reference.Length];
            expected.CopyPixels(reference, 3 * w, 0);
            var timings = new double[5];
            var bytes = new long[5];
            for (int i = 0; i < timings.Length; i++)
            {
                long before = GC.GetTotalAllocatedBytes(true);
                long start = Stopwatch.GetTimestamp();
                var result = DevelopRenderer.Render(gray, edit);
                timings[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                bytes[i] = GC.GetTotalAllocatedBytes(true) - before;
                result.CopyPixels(actual, 3 * w, 0);
                Assert.IsTrue(reference.AsSpan().SequenceEqual(actual));
            }
            string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(actual))[..16];
            Console.WriteLine($"{label} {w}x{h} median={timings.Order().ElementAt(2):F3}ms allocated={bytes.Order().ElementAt(2)} hash={hash}");
        }
        Measure("wave", Edit(new DevelopBrushMask(wave, .04, .5)), 1024, 640);
        Measure("retraced", Edit(new DevelopBrushMask(Retrace(), .25, 1)), 128, 80);
        var near = Enumerable.Range(0, n / 2).Select(i => new Point[] { new(.02, .02 + .04 * i / n), new(.96, .96 + .04 * i / n) });
        Measure("parallel", Edit(DevelopBrushMask.FromStrokes(near, .25, 1)), 128, 80);
        var crossed = near.Skip(1).Append([new Point(.09, .93), new Point(.93, .09)]).ToArray();
        Measure("cross-last", Edit(DevelopBrushMask.FromStrokes(crossed, .25, 1)), 128, 80);
        Measure("cross-first", Edit(DevelopBrushMask.FromStrokes(crossed.Reverse(), .25, 1)), 128, 80);
        Measure("random-dabs", Edit(DevelopBrushMask.FromStrokes(dots, .25, 1)), 128, 80);
        Measure("zigzag", Edit(new DevelopBrushMask(zigzag, .25, 1)), 512, 320);
        var tone = new DevelopLocalLayer(new DevelopRadialMask(new(.5, .5), .3, .45, .8), new(Contrast: 21));
        Measure("16-tone", new() { Layers = new(Enumerable.Repeat(tone, 16)) }, 512, 320);
    }
}
