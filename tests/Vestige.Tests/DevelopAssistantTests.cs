using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
public sealed class DevelopAssistantTests
{
    [TestMethod]
    public void OnlyExplicitUniquePairsSelectRawWithoutOpeningIt()
    {
        using var ws = new TestWorkspace();
        var jpeg = FramingTests.Sample(ws);
        Assert.Throws<FileNotFoundException>(() => PhotoSelection.RawForDevelop(jpeg));
        string first = ws.CreateFile("春日.NEF");
        using var locked = File.Open(first, FileMode.Open, FileAccess.Read, FileShare.None);
        var raw = PhotoSelection.RawForDevelop(jpeg);
        Assert.AreEqual(first, raw.FullPath);
        Assert.AreSame(raw, PhotoSelection.RawForDevelop(raw));
        ws.CreateFile("春日.CR3");
        Assert.Throws<InvalidDataException>(() => PhotoSelection.RawForDevelop(jpeg));
        Assert.AreSame(raw, PhotoSelection.RawForDevelop(raw));
    }

    private static DevelopHistogram Measure(int low, int high, int blue = 0, bool brightPatch = false)
    {
        var bytes = new byte[256 * 3];
        for (int i = 0; i < 256; i++)
        {
            int n = brightPatch && i >= 240 ? 250 : low + i * (high - low) / 255;
            bytes[i*3] = (byte)Math.Clamp(n + blue, 0, 255);
            bytes[i*3+1] = bytes[i*3+2] = (byte)n;
        }
        return DevelopHistogram.Measure(BitmapSource.Create(256, 1, 96, 96, PixelFormats.Bgr24, null, bytes, 768));
    }

    [TestMethod]
    public void AutoChangeExplanationListsOnlyBasicParameters()
    {
        var before = new DevelopSettings(Exposure: 10) { Temperature = 12, Crop = new(1) };
        var after = before with { Exposure = 25, Highlights = -18, Shadows = 22, Temperature = 20 };

        CollectionAssert.AreEqual(new[] { "曝光 +0.25 EV", "高光 -18", "阴影 +22" },
            DevelopHistogram.ChangedParameters(before, after));
        CollectionAssert.AreEqual(new[] { "没有需要调整的基础参数" },
            DevelopHistogram.ChangedParameters(before, before));
    }

    [TestMethod]
    public void AutoProtectsHighlightsAndKeepsBalanceCropAndLayersInOneUndoStep()
    {
        var source = Measure(12, 95, 14);
        var before = new DevelopSettings(Temperature: 15, Tint: -9) { Crop = new(1), Finish = new(Grain: 7),
            Layers = new([new(new DevelopRadialMask(new(.5, .5), .2, .2), new(10))]) };
        var after = source.AutoAdjust(before);
        Assert.IsTrue(after.Exposure > 0 && after.Contrast > 0 && after.Vibrance > 0);
        Assert.AreEqual(before.Temperature, after.Temperature);
        Assert.AreEqual(before.Tint, after.Tint);
        Assert.AreEqual(before.Crop, after.Crop);
        Assert.AreSame(before.Layers, after.Layers);
        Assert.AreEqual(before.Finish, after.Finish);
        var session = new DevelopSession();
        session.Set(before);
        session.Set(after);
        session.Set(source.AutoAdjust(after));
        Assert.AreEqual(after, session.Current);
        session.Undo();
        Assert.AreEqual(before, session.Current);
        var backlit = Measure(8, 90, brightPatch: true).AutoAdjust(new());
        Assert.IsTrue(backlit.Exposure < after.Exposure && backlit.Highlights < 0 && backlit.Shadows > 0);
        Assert.IsLessThan(0, Measure(145, 254).AutoAdjust(new()).Exposure);
        Assert.AreEqual(0, Measure(40, 210).AutoAdjust(new()).Vibrance);
        Assert.AreEqual(0, Measure(40, 210, 32).AutoAdjust(new() { Monochrome = true }).Vibrance);
        Assert.AreEqual(before, Measure(0, 0).AutoAdjust(before));
        Assert.AreEqual(before, Measure(255, 255).AutoAdjust(before));
    }
}
