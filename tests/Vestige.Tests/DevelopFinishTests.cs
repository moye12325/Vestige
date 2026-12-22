using System.Text.Json.Nodes;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class DevelopFinishTests
{
    private static byte[] Render(DevelopFinish finish, byte center = 128, bool highDepth = false)
    {
        byte[] pixels = Enumerable.Repeat((byte)128, 9 * 9 * 3).ToArray();
        Array.Fill(pixels, center, 120, 3);
        var input = highDepth
            ? BitmapSource.Create(9, 9, 96, 96, PixelFormats.Rgb48, null, pixels.Select(v => (ushort)(v * 257)).ToArray(), 54)
            : BitmapSource.Create(9, 9, 96, 96, PixelFormats.Bgr24, null, pixels, 27);
        var image = DevelopRenderer.Render(input, new() { Finish = finish });
        image.CopyPixels(pixels, 27, 0);
        return pixels;
    }

    [TestMethod]
    public void DetailAffectsEdgesAndPreservesFlatFields()
    {
        Assert.IsGreaterThan((byte)149, Render(new(Sharpen: 90), 149)[120]);
        Assert.IsLessThan((byte)149, Render(new(Denoise: 90), 149)[120]);
        Assert.IsTrue(Render(new(Sharpen: 85, Denoise: 31)).All(b => b == 128));
        CollectionAssert.AreEqual(Render(new(Sharpen: 60), 149), Render(new(Sharpen: 60), 149, true));
    }

    [TestMethod]
    public void EdgeFalloffIsCenteredAndGrainIsReproducible()
    {
        var pixels = Render(new(Vignette: -90));
        Assert.AreEqual((byte)128, pixels[120]);
        Assert.IsLessThan((byte)110, pixels[0]);
        Assert.AreEqual(pixels[0], pixels[^1]);
        var grain = Render(new(Grain: 70));
        Assert.IsGreaterThan(5, grain.Distinct().Count());
        CollectionAssert.AreEqual(grain, Render(new(Grain: 70)));
    }

    [TestMethod]
    public void RecipeKeepsGlobalFinishAndLocalColorAndRejectsMissingData()
    {
        using var ws = new TestWorkspace();
        string path = Path.Combine(ws.Root, "finish.vestige-edit");
        var mask = new DevelopLinearMask(new(0, 0), new(1, 1), 1);
        var settings = new DevelopSettings { Finish = new(90, 12, -40, 20), Vibrance = 3,
            Layers = new([new(mask, new() { Monochrome = true })]) };
        DevelopRecipe.SaveNew(path, settings);
        Assert.AreEqual(settings, DevelopRecipe.Read(path));
        var node = JsonNode.Parse(File.ReadAllBytes(path))!;
        node["Finish"]!.AsObject().Remove("Grain");
        File.WriteAllText(path, node.ToJsonString());
        Assert.Throws<InvalidDataException>(() => DevelopRecipe.Read(path));
        Assert.Throws<ArgumentException>(() => new DevelopLocalLayer(mask, new() { Finish = new(Grain: 10) }));
        Assert.Throws<ArgumentOutOfRangeException>(() => Render(new(Denoise: -1)));
    }

    [TestMethod]
    public void GradingSeparatesShadowsMidtonesAndHighlightsAndPreservesEndpoints()
    {
        var finish = new DevelopFinish { Grade = new(new(240, 90, 0), new(120, 80, 0), new(0, 90, 0), 0) };
        var dark = Render(finish, 45);
        var mid = Render(finish);
        var light = Render(finish, 210);
        Assert.IsTrue(dark[120] > dark[121] && dark[120] > dark[122]);
        Assert.IsTrue(mid[121] > mid[120] && mid[121] > mid[122]);
        Assert.IsTrue(light[122] > light[120] && light[122] > light[121]);
        CollectionAssert.AreEqual(mid, Render(finish, highDepth: true));
        foreach (byte value in new byte[] { 0, 255 })
            Assert.IsTrue(Render(finish, value)[120..123].All(c => c == value));
        Assert.AreNotEqual(mid[121], Render(finish with { Grade = finish.Grade with { Balance = 85 } })[121]);
    }

    [TestMethod]
    public void GradingRoundTripsAndCannotBeSmuggledIntoOldRecipe()
    {
        using var ws = new TestWorkspace();
        string path = Path.Combine(ws.Root, "grade.vestige-edit");
        var settings = new DevelopSettings { Finish = new(Grain: 7) { Grade = new(new(220, 30, 12), default, new(40, 22, -5), -20) } };
        DevelopRecipe.SaveNew(path, settings);
        Assert.AreEqual(settings, DevelopRecipe.Read(path));
        var node = JsonNode.Parse(File.ReadAllBytes(path))!;
        Assert.AreEqual(7, node["Schema"]!.GetValue<int>());
        node["Schema"] = 6;
        File.WriteAllText(path, node.ToJsonString());
        Assert.Throws<InvalidDataException>(() => DevelopRecipe.Read(path));
        node["Schema"] = 7;
        node["Finish"]!["Grade"]!["Shadows"]!["Hue"] = 360;
        File.WriteAllText(path, node.ToJsonString());
        Assert.Throws<InvalidDataException>(() => DevelopRecipe.Read(path));
    }

    [TestMethod]
    public void PresenceSeparatesFineDetailFromLocalContrastAndHaze()
    {
        var texture = new DevelopFinish { Presence = new(85, 0, 0) };
        var clarity = new DevelopFinish { Presence = new(0, 85, 0) };
        var haze = new DevelopFinish { Presence = new(0, 0, 65) };
        Assert.IsGreaterThan((byte)154, Render(texture, 154)[120]);
        Assert.IsGreaterThan((byte)154, Render(clarity, 154)[120]);
        Assert.IsLessThan(Render(texture, 154)[120], Render(clarity, 154)[120]);
        Assert.IsTrue(Render(clarity).All(v => v == 128));
        Assert.IsTrue(Render(texture).All(v => v == 128));
        Assert.IsLessThan((byte)128, Render(haze)[120]);
        Assert.IsGreaterThan((byte)128, Render(new() { Presence = new(0, 0, -65) })[120]);
        CollectionAssert.AreEqual(Render(texture, 154), Render(texture, 154, true));
        Assert.Throws<ArgumentOutOfRangeException>(() => Render(new() { Presence = new(0, 101, 0) }));
    }

    [TestMethod]
    public void PresenceRecipeSupportsOptionalGradingAndRejectsEarlierSchema()
    {
        using var ws = new TestWorkspace();
        foreach (bool graded in new[] { false, true })
        {
            string path = Path.Combine(ws.Root, $"presence-{graded}.vestige-edit");
            var finish = new DevelopFinish { Presence = new(-20, 35, 14), Grade = graded ? new(default, new(20, 22, 12), default, 0) : null };
            var edit = new DevelopSettings { Finish = finish };
            DevelopRecipe.SaveNew(path, edit);
            Assert.AreEqual(edit, DevelopRecipe.Read(path));
            var node = JsonNode.Parse(File.ReadAllBytes(path))!;
            Assert.AreEqual(8, node["Schema"]!.GetValue<int>());
            node["Schema"] = graded ? 7 : 6;
            File.WriteAllText(path, node.ToJsonString());
            Assert.Throws<InvalidDataException>(() => DevelopRecipe.Read(path));
        }
    }

    [TestMethod]
    public void PointCurvesApplyMasterThenEachChannelAndRetainKnots()
    {
        var curves = new DevelopPointCurves
        {
            Master = new([new(0, 0), new(128, 110), new(255, 255)]),
            Red = new([new(0, 0), new(110, 140), new(255, 255)]),
            Blue = new([new(0, 0), new(110, 90), new(255, 255)])
        };
        var finish = new DevelopFinish { Points = curves };
        var output = Render(finish);
        CollectionAssert.AreEqual(new byte[] { 90, 110, 140 }, output[120..123]);
        CollectionAssert.AreEqual(output, Render(finish, highDepth: true));
        using var ws = new TestWorkspace();
        string path = Path.Combine(ws.Root, "points.vestige-edit");
        var settings = new DevelopSettings { Finish = finish with { Presence = new(4, 8, 12) } };
        DevelopRecipe.SaveNew(path, settings);
        Assert.AreEqual(settings, DevelopRecipe.Read(path));
        var node = JsonNode.Parse(File.ReadAllBytes(path))!;
        Assert.AreEqual(9, node["Schema"]!.GetValue<int>());
        node["Schema"] = 8;
        File.WriteAllText(path, node.ToJsonString());
        Assert.Throws<InvalidDataException>(() => DevelopRecipe.Read(path));
        node["Schema"] = 9;
        node["Finish"]!["Points"]!["Red"]!["Knots"]![1]!["X"] = 255;
        File.WriteAllText(path, node.ToJsonString());
        Assert.Throws<InvalidDataException>(() => DevelopRecipe.Read(path));
    }

    [TestMethod]
    public void FritschCarlsonLimitsSteepSlopesAndPreservesLocalExtrema()
    {
        var curve = new DevelopPointCurve([new(0, 0), new(100, 50), new(200, 150), new(255, 205)]);
        // Secants 0.5 and 1 give tangent 0.75 at input 100, with no limiting required.
        Assert.AreEqual(21.875, curve.Map(50), 1e-9);
        CurveKnot[] knots = [new(0, 0), new(1, 160), new(55, 161), new(56, 248), new(130, 248),
            new(131, 49), new(195, 47), new(198, 1), new(255, 251)];
        curve = new(knots);
        for (int i = 1; i < knots.Length; i++)
        {
            var a = knots[i - 1]; var b = knots[i];
            double previous = a.Y;
            for (int n = 1; n <= 500; n++)
            {
                double y = curve.Map(a.X + (b.X - a.X) * n / 500d);
                Assert.IsTrue(b.Y >= a.Y ? y >= previous - 1e-9 : y <= previous + 1e-9);
                previous = y;
            }
            Assert.AreEqual(b.Y, previous, 1e-9);
        }
    }

    [TestMethod]
    public void PointCurvePreservesLinearSegmentsAndAvoidsOvershoot()
    {
        var curve = new DevelopPointCurve([new(0, 12), new(34, 86), new(127, 86), new(205, 42), new(255, 54)]);
        for (int i = 0; i < 256; i++)
        {
            Assert.AreEqual(i, DevelopPointCurve.Linear.Map(i), .0001);
            Assert.IsTrue(curve.Map(i) is >= 12 and <= 86);
            if (i >= 34 && i <= 127) Assert.AreEqual(86, curve.Map(i), .0001);
        }
    }

    [TestMethod]
    public void LensSamplesFullPhotoBeforeCropAndCompositesAtAdjustedCoordinates()
    {
        const int w = 231, h = 157;
        var pixels = new byte[w*h*3];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = (byte)(i / 3 % w);
        var src = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr24, null, pixels, 3*w);
        var raw = BitmapSource.Create(w, h, 96, 96, PixelFormats.Rgb48, null, pixels.Select(x => (ushort)(257*x)).ToArray(), 6*w);
        var layer = new DevelopLocalLayer(new DevelopLinearMask(new(.2, 0), new(.7, 0), .8), new(Exposure: -30));
        var finish = new DevelopFinish { Lens = new(-60, 100, -100) };
        var edit = new DevelopSettings { Finish = finish, Layers = new([layer]) };
        var output = DevelopRenderer.Render(src, edit);
        output.CopyPixels(pixels, 3*w, 0);
        Assert.IsGreaterThan((byte)3, pixels[0]);
        Assert.AreNotEqual(pixels[0], pixels[2]);
        var crop = new DevelopCrop(1, .3, .1, .87, .83);
        var expected = crop.Apply(output);
        var actual = DevelopRenderer.Render(raw, edit with { Crop = crop });
        byte[] Read(BitmapSource bmp)
        {
            var result = new byte[bmp.PixelWidth*bmp.PixelHeight*3];
            bmp.CopyPixels(result, bmp.PixelWidth*3, 0);
            return result;
        }
        CollectionAssert.AreEqual(Read(expected), Read(actual));
        using var ws = new TestWorkspace();
        string path = Path.Combine(ws.Root, "lens.vestige-edit");
        DevelopRecipe.SaveNew(path, edit);
        Assert.AreEqual(edit, DevelopRecipe.Read(path));
        Assert.Throws<ArgumentOutOfRangeException>(() => Render(new() { Lens = new(101, 0, 0) }));
    }
}
