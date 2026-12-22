using System.Diagnostics;
using System.Windows;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class DevelopMaskTests
{
    private static readonly DevelopMask Ramp = new DevelopLinearMask(new(0, 0), new(1, 0));
    private static void Near(double expected, double actual) => Assert.AreEqual(expected, actual, 1e-6);

    [TestMethod]
    public void LinearProjectsAlongTheImageSpaceAxisWithClampedEnds()
    {
        var ramp = new DevelopLinearMask(new(.25, .5), new(.75, .5)).Prepare(200, 100);
        Near(0, ramp.Weight(0, 0));
        Near(.25, ramp.Weight(.375, 1));
        Near(.5, ramp.Weight(.5, .3));
        Near(1, ramp.Weight(1, 1));
        var diagonal = new DevelopLinearMask(new(0, 0), new(1, 1)).Prepare(200, 100);
        Near(.8, diagonal.Weight(1, 0));
        Near(.2, diagonal.Weight(0, 1));
    }

    [TestMethod]
    public void GradientFeatherShrinksTransitionAroundMidpointAndSupportsHardEdge()
    {
        var narrow = new DevelopLinearMask(new(1, 0), new(0, 0), feather: .5).Prepare(100, 100);
        Near(0, narrow.Weight(.75, .8));
        Near(.25, narrow.Weight(.625, .8));
        Near(1, narrow.Weight(.25, .8));
        var hard = new DevelopLinearMask(new(0, 0), new(1, 0), 0).Prepare(100, 100);
        Near(0, hard.Weight(.499, .8));
        Near(1, hard.Weight(.5, .8));
    }

    [TestMethod]
    public void RadialUsesEllipticalDistanceAndSmoothFalloff()
    {
        var ellipse = new DevelopRadialMask(new(.5, .5), .25, .125, feather: .5).Prepare(400, 300);
        Near(1, ellipse.Weight(.5, .5));
        Near(1, ellipse.Weight(.625, .5));
        Near(.5, ellipse.Weight(.6875, .5));
        Near(.5, ellipse.Weight(.5, .59375));
        Near(.15625, ellipse.Weight(.71875, .5));
        Near(0, ellipse.Weight(.75, .5));
        Near(0, ellipse.Weight(.7, .6));
    }

    [TestMethod]
    public void EllipseRotatesClockwiseInImagePixelsOnNonSquareImages()
    {
        var ellipse = new DevelopRadialMask(new(.5, .5), .25, .1, 0, angleDegrees: 45).Prepare(200, 100);
        Near(1, ellipse.Weight(.65, .8));
        Near(0, ellipse.Weight(.65, .2));
        Near(0, ellipse.Weight(.65, .5));
    }

    [TestMethod]
    public void BrushIsRoundOnEitherOrientationAndAcceptsSingleDabs()
    {
        var dot = new DevelopBrushMask([new(.5, .5)], radius: .2, feather: 1);
        var wide = dot.Prepare(200, 100);
        Near(1, wide.Weight(.5, .5));
        Near(.5, wide.Weight(.55, .5));
        Near(.5, wide.Weight(.5, .6));
        Near(0, wide.Weight(.6, .5));
        Near(.5, dot.Prepare(100, 200).Weight(.6, .5));
    }

    [TestMethod]
    public void BrushSweepsContinuousCapsulesAndDoesNotAccumulateOverlaps()
    {
        var a = new Point(.25, .5);
        var b = new Point(.75, .5);
        var brush = new DevelopBrushMask([a, a, b, a, a], .125, .5).Prepare(1024, 1024);
        Near(1, brush.Weight(.5, .5));
        Near(.5, brush.Weight(.5, .59375));
        Near(.5, brush.Weight(.15625, .5));
        Near(0, brush.Weight(.9, .5));
        Near(1, new DevelopBrushMask([a, a], .125, 0).Prepare(32, 32).Weight(.375, .5));
    }

    [TestMethod]
    public void PixelSamplingUsesUncroppedPixelCentersAndNormalizedCoordinates()
    {
        var sampler = Ramp.Prepare(4, 2);
        Near(.125, sampler.PixelWeight(0, 1));
        Near(.875, sampler.PixelWeight(3, 0));
        Near(.5, Ramp.Prepare(1, 1).PixelWeight(0, 0));
        Near(sampler.Weight(.375, .25), sampler.PixelWeight(1, 0));
        Near(.375, Ramp.Prepare(4000, 2000).Weight(.375, .25));
    }

    [TestMethod]
    public void LocalLayerValidatesAndPreservesAllSettingsAndAppliesOpacityAfterInversion()
    {
        var settings = new DevelopSettings(-300, -90, 80, -70, 60, -50, 40);
        var layer = new DevelopLocalLayer(Ramp, settings, opacity: .4);
        var inverted = layer with { Inverted = true };
        Assert.AreEqual(settings, inverted.Settings);
        Assert.IsTrue(layer.Visible);
        Near(.1, layer.Prepare(4, 2).Weight(.25, 0));
        Near(.3, inverted.Prepare(4, 2).Weight(.25, 0));
        Near(.35, inverted.Prepare(4, 2).PixelWeight(0, 0));
        Near(0, (inverted with { Visible = false }).Prepare(4, 2).Weight(0, .5));
        Near(0, (inverted with { Opacity = 0 }).Prepare(4, 2).Weight(0, .5));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DevelopLocalLayer(Ramp, new(301)));
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = layer with { Settings = new(Tint: -101) });
        Assert.Throws<ArgumentNullException>(() => _ = layer with { Mask = null! });
        Assert.Throws<ArgumentNullException>(() => _ = layer with { Settings = null! });
    }

    [TestMethod]
    public void InversionNeverPaintsOutsideTheImageOrOnNonFiniteInput()
    {
        var full = new DevelopLocalLayer(Ramp, new(), inverted: true).Prepare(4, 2);
        foreach (double value in new[] { -.1, 1.1, double.NaN, double.NegativeInfinity, double.PositiveInfinity })
        {
            Near(0, full.Weight(value, 0));
            Near(0, full.Weight(0, value));
        }
        Near(0, full.PixelWeight(-1, 0));
        Near(0, full.PixelWeight(4, 0));
        Near(0, full.PixelWeight(0, 2));
    }

    [TestMethod]
    public void RejectsInvalidGeometryLayerAndDimensions()
    {
        var layer = new DevelopLocalLayer(Ramp, new());
        foreach (double bad in new[] { -.1, 1.1, double.NaN, double.NegativeInfinity, double.PositiveInfinity })
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new DevelopLinearMask(new(bad, 0), new(1, 0)));
            Assert.Throws<ArgumentOutOfRangeException>(() => new DevelopLinearMask(new(0, 0), new(1, 0), bad));
            Assert.Throws<ArgumentOutOfRangeException>(() => new DevelopRadialMask(new(0, bad), .5, .5));
            Assert.Throws<ArgumentOutOfRangeException>(() => new DevelopRadialMask(new(), .5, .5, bad));
            Assert.Throws<ArgumentOutOfRangeException>(() => new DevelopBrushMask([new(), new(0, bad)], .5));
            Assert.Throws<ArgumentOutOfRangeException>(() => new DevelopBrushMask([new()], .5, bad));
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = layer with { Opacity = bad });
        }
        foreach (double bad in new[] { 0, -.1, double.NaN, double.PositiveInfinity })
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new DevelopBrushMask([new()], bad));
            Assert.Throws<ArgumentOutOfRangeException>(() => new DevelopRadialMask(new(), bad, .2));
            Assert.Throws<ArgumentOutOfRangeException>(() => new DevelopRadialMask(new(), .2, bad));
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => new DevelopRadialMask(new(), .2, .3, angleDegrees: double.NaN));
        Assert.Throws<ArgumentException>(() => new DevelopLinearMask(new(.5, .5), new(.5, .5)));
        Assert.Throws<ArgumentException>(() => new DevelopBrushMask([], .3));
        Assert.Throws<ArgumentNullException>(() => new DevelopBrushMask(null!, .3));
        Assert.Throws<ArgumentOutOfRangeException>(() => Ramp.Prepare(0, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => (layer with { Visible = false }).Prepare(1, -1));
    }

    [TestMethod]
    public void IndependentStrokesAreSnapshottedAndNeverJoinedAcrossPenUp()
    {
        Point[] first = [new(.25, .1), new(.25, .5)];
        Point[] second = [new(.75, .5)];
        var brush = DevelopBrushMask.FromStrokes([first, second], .1);
        var copy = DevelopBrushMask.FromStrokes([first.ToArray(), second.ToArray()], .1);
        Assert.AreEqual(brush, copy);
        Assert.AreEqual(brush.GetHashCode(), copy.GetHashCode());
        Assert.AreNotEqual(brush, new DevelopBrushMask([..first, ..second], .1));
        first[1] = second[0] = new(.5, .5);
        Assert.AreEqual(new Point(.25, .5), brush.Strokes[0][1]);
        var sampler = brush.Prepare(200, 200);
        Near(1, sampler.Weight(.25, .5));
        Near(1, sampler.Weight(.75, .5));
        Near(0, sampler.Weight(.5, .5));
        Assert.Throws<ArgumentException>(() => DevelopBrushMask.FromStrokes([], .1));
        Assert.Throws<ArgumentException>(() => DevelopBrushMask.FromStrokes([first, Array.Empty<Point>()], .1));
    }

    private static Point[] Wave(int count) => Enumerable.Range(0, count).Select(i =>
    {
        double x = (double)i / (count - 1);
        return new Point(x, .5 + .3 * Math.Sin(45 * x));
    }).ToArray();

    [TestMethod]
    public void IndexedBrushMatchesExhaustiveSegmentSearchOnNonSquareImage()
    {
        Point[] path = [..Wave(531), new(.1, .6), new(.1, .6), new(.98, .01)];
        var sampler = new DevelopBrushMask(path, .08, .75).Prepare(1200, 800);
        var random = new Random(12345);
        for (int sample = 0; sample < 900; sample++)
        {
            double x = random.NextDouble(), y = random.NextDouble();
            double best = double.PositiveInfinity;
            for (int i = 1; i < path.Length; i++)
            {
                Point a = path[i - 1], b = path[i];
                var offset = new Vector((x - a.X) * 1200, (y - a.Y) * 800);
                var segment = new Vector((b.X - a.X) * 1200, (b.Y - a.Y) * 800);
                double t = segment.LengthSquared == 0 ? 0 : Math.Clamp(offset * segment / segment.LengthSquared, 0, 1);
                best = Math.Min(best, (offset - t * segment).Length);
            }
            double amount = Math.Clamp((64 - best) / 48, 0, 1);
            Near(amount * amount * (3 - 2 * amount), sampler.Weight(x, y));
        }
    }

    [TestMethod, DoNotParallelize]
    public void LongStrokeSamplerIsSafeToShareAndDoesNotAllocatePerPixel()
    {
        var mask = new DevelopBrushMask(Wave(50_001), .025, .8);
        var sampler = new DevelopLocalLayer(mask, new(Exposure: 100), .8, inverted: true).Prepare(1024, 512);
        double SumRow(int y)
        {
            double sum = 0;
            for (int x = 0; x < 1024; x++) sum += sampler.PixelWeight(x, y);
            return sum;
        }
        var sums = new double[512];
        Parallel.For(0, sums.Length, y => sums[y] = SumRow(y));
        Assert.IsTrue(sums.Min() > 0 && sums.Min() < sums.Max());
        var timer = Stopwatch.StartNew();
        long before = GC.GetAllocatedBytesForCurrentThread();
        bool same = true;
        for (int y = 0; y < sums.Length; y++) same &= sums[y] == SumRow(y);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        timer.Stop();
        Console.WriteLine($"50,000 segments, 524,288 serial samples: {timer.Elapsed.TotalMilliseconds:F2} ms, {allocated} bytes");
        Assert.IsTrue(same);
        Assert.AreEqual(0L, allocated);
    }

    [TestMethod]
    public void HardEdgesIncludeBoundaryAndExcludeExteriorAtAnyScale()
    {
        var brush = new DevelopBrushMask([new(.5, .5)], .125, 0).Prepare(800, 400);
        Near(1, brush.Weight(.5625, .5));
        Near(0, brush.Weight(.5626, .5));
        Near(0, brush.Weight(0, 0));
        var radial = new DevelopRadialMask(new(.5, .5), .25, .125, 0).Prepare(400, 400);
        Near(1, radial.Weight(.75, .5));
        Near(0, radial.Weight(.7501, .5));
        var thin = new DevelopLinearMask(new(0, 0), new(double.Epsilon, 0)).Prepare(1, 1);
        Near(0, thin.Weight(0, .5));
        Near(1, thin.Weight(1, .5));
    }

    [TestMethod]
    public void HardDiagonalMidlineIncludesItsExactMidpoint()
    {
        var ramp = new DevelopLinearMask(new(0, 0), new(1, 1), feather: 0).Prepare(100, 100);
        Near(1, ramp.Weight(.5, .5));
    }

    [TestMethod]
    public void MultiStrokeHierarchyHandlesUnevenLeafCountsAndOverlappingStrokes()
    {
        var paths = Enumerable.Range(0, 131).Select(i => new Point[] { new(i / 256d, .125) }).ToArray();
        var brush = DevelopBrushMask.FromStrokes(paths, .125, 1).Prepare(256, 256);
        foreach (var path in paths) Near(.5, brush.Weight(path[0].X, .1875));
        Near(0, brush.Weight(.9, .125));
    }

    [TestMethod]
    public void OddResolutionPixelCenterMatchesExactNormalizedMidpoint()
    {
        var sampler = new DevelopLinearMask(new(), new(1, 0), feather: 0).Prepare(49, 49);
        Near(sampler.Weight(.5, .5), sampler.PixelWeight(24, 24));
    }
}
