using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class DevelopLayerTests
{
    private static BitmapSource Solid(int width = 11, int height = 7)
    {
        byte[] pixels = Enumerable.Repeat((byte)100, width * height * 3).ToArray();
        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr24, null, pixels, width * 3);
        image.Freeze();
        return image;
    }

    private static byte[] Pixels(BitmapSource image)
    {
        var pixels = new byte[image.PixelWidth * image.PixelHeight * 3];
        image.CopyPixels(pixels, image.PixelWidth * 3, 0);
        return pixels;
    }

    private static readonly DevelopLinearMask Ramp = new(new(.2, 0), new(.8, 0));
    private static readonly DevelopLocalLayer Light = new(Ramp, new(100));
    private static DevelopSettings Local(params DevelopLocalLayer[] layers) => new() { Layers = new(layers) };

    [TestMethod]
    public void ExposureIsBlendedInLinearLightOnlyWithinMask()
    {
        var image = Solid();
        var pixels = Pixels(DevelopRenderer.Render(image, Local(Light)));
        Assert.AreEqual(100, (int)pixels[0]);
        Assert.AreEqual(121, (int)pixels[15], 1);
        Assert.AreEqual(138, (int)pixels[30], 1);
        var opposite = Pixels(DevelopRenderer.Render(image, Local(Light with { Inverted = true, Opacity = .5 })));
        Assert.AreEqual(pixels[15], opposite[0]);
        Assert.AreEqual(pixels[0], opposite[30]);
    }

    [TestMethod]
    public void InvisibleNeutralAndZeroOpacityDoNotReencode()
    {
        var image = Solid();
        var edit = Local(Light with { Visible = false }, Light with { Settings = new() }, Light with { Opacity = 0 });
        Assert.AreSame(image, DevelopRenderer.Render(image, edit));
    }

    [TestMethod]
    public void StackedAdjustmentsDoNotClipOrQuantizeBetweenExposureSteps()
    {
        var image = Solid();
        var edit = Local(Light with { Settings = new(-300) }) with { Exposure = 300 };
        var pixels = Pixels(DevelopRenderer.Render(image, edit));
        Assert.AreEqual(255, (int)pixels[0]);
        Assert.AreEqual(100, (int)pixels[30]);
    }

    [TestMethod]
    public void FullCoverageHasSameColorMathAsGlobalAdjustment()
    {
        var image = Solid();
        var edit = new DevelopSettings(-42, -48, -21, 28, 30, -38, 66);
        var all = new DevelopRadialMask(new(.5, .5), 1, 1, 0);
        CollectionAssert.AreEqual(Pixels(DevelopRenderer.Render(image, edit)),
            Pixels(DevelopRenderer.Render(image, Local(new DevelopLocalLayer(all, edit)))));
    }

    [TestMethod]
    public void MasksStayOnTheSameOriginalPixelsThroughAllRotationsAndRoundedCrops()
    {
        foreach (var image in new[] { Solid(), Solid(24, 42), Solid(1, 15), Solid(33, 1) })
        {
            var edit = Local(Light, new(new DevelopRadialMask(new(.38, .74), .4, .26, .5, 27), new(-120, Tint: 76)),
                new(new DevelopBrushMask([new(.3, .3), new(.7, .9)], .22, .8), new(Saturation: -83, Temperature: 65)))
                with { Exposure = -60, Contrast = 29 };
            var adjusted = DevelopRenderer.Render(image, edit);
            for (int turns = 0; turns < 4; turns++)
            {
                var crop = new DevelopCrop(turns, .07, .14, .77, .91);
                var result = DevelopRenderer.Render(image, edit with { Crop = crop });
                Assert.IsTrue(result.IsFrozen);
                CollectionAssert.AreEqual(Pixels(crop.Apply(adjusted)), Pixels(result), $"Turn {turns}");
            }
        }
    }

    [TestMethod]
    public void LayersHaveValueEqualityAndSnapshotHistory()
    {
        var session = new DevelopSession();
        var list = new[] { Light };
        var edit = Local(list);
        list[0] = Light with { Opacity = 0 };
        Assert.AreEqual(Local(Light), edit);
        Assert.AreEqual(Local(Light).GetHashCode(), edit.GetHashCode());
        session.Set(edit);
        session.Set(Local(Light));
        session.Set(edit with { Layers = edit.Layers.Replace(0, list[0]) });
        session.Undo();
        Assert.AreEqual(edit, session.Current);
        session.Undo();
        Assert.AreEqual(new DevelopSettings(), session.Current);
        session.Redo();
        Assert.AreEqual(Light, session.Current.Layers[0]);
    }

    [TestMethod]
    public void LayersRejectNestedGeometryAndLimitTheSizeOfTheWholeRecipe()
    {
        Assert.Throws<ArgumentException>(() => Light with { Settings = new() { Crop = new(1) } });
        Assert.Throws<ArgumentException>(() => Light with { Settings = Local(Light) });
        Assert.Throws<ArgumentException>(() => Local([.. Enumerable.Repeat(Light, DevelopLayers.MaxCount + 1)]));
        var brush = Light with { Mask = new DevelopBrushMask(Enumerable.Repeat(new Point(), DevelopLayers.MaxPoints), .05) };
        Assert.AreEqual(1, Local(brush).Layers.Count);
        Assert.Throws<ArgumentException>(() => Local(brush, brush));
    }
}
