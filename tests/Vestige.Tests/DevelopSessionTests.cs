using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class DevelopSessionTests
{
    [TestMethod]
    public void ADragIsOneUndoStepAndReturningToTheStartKeepsRedo()
    {
        var session = new DevelopSession();
        session.Set(new(Exposure: 20));
        session.BeginGesture();
        session.Set(new(Exposure: 45));
        session.Set(new(Exposure: 65));
        session.EndGesture();
        Assert.IsTrue(session.CanUndo);
        session.Undo();
        Assert.AreEqual(20, session.Current.Exposure);
        session.BeginGesture();
        session.Set(new(Exposure: 30));
        session.Set(new(Exposure: 20));
        session.EndGesture();
        Assert.IsTrue(session.CanRedo);
        session.Redo();
        Assert.AreEqual(65, session.Current.Exposure);
        session.Undo();
        session.Set(new(Shadows: 50));
        Assert.IsFalse(session.CanRedo);
        session.Undo();
        session.Undo();
        Assert.AreEqual(new DevelopSettings(), session.Current);
        Assert.IsFalse(session.CanUndo);
    }

    [TestMethod]
    public void InvalidSettingsDoNotAffectSessionAndHistoryIsBounded()
    {
        var session = new DevelopSession();
        for (int i = 1; i <= 200; i++) session.Set(new(Exposure: i));
        Assert.Throws<ArgumentOutOfRangeException>(() => session.Set(new(Temperature: 101)));
        Assert.AreEqual(200, session.Current.Exposure);
        for (int i = 0; i < 100; i++) session.Undo();
        Assert.AreEqual(100, session.Current.Exposure);
        Assert.IsFalse(session.CanUndo);
        session.Undo();
        Assert.AreEqual(100, session.Current.Exposure);
    }

    [TestMethod]
    public void ClippingTracksOnlyNeutralEndpointsAcrossScanBlocks()
    {
        var rgb = Enumerable.Repeat((byte)127, 33 * 4 * 3).ToArray();
        new byte[] { 0, 0, 0, 255, 0, 255, 255, 255, 254, 0, 0, 1 }.CopyTo(rgb, 0);
        Array.Fill(rgb, (byte)255, rgb.Length - 3, 3);
        var source = BitmapSource.Create(4, 33, 72, 72, PixelFormats.Rgb24, null, rgb, 12);
        var hist = DevelopHistogram.Measure(source);
        Assert.AreEqual(1, hist.BlackCount);
        Assert.AreEqual(1, hist.WhiteCount);
        Assert.IsTrue(hist.Clipping.IsFrozen);
        var map = new byte[33 * 4];
        hist.Clipping.CopyPixels(map, 4, 0);
        Assert.AreEqual(1, map[0]);
        Assert.AreEqual(2, map[^1]);
        Assert.AreEqual(3, map.Sum(v => v));
        Assert.AreEqual(0, hist.Clipping.Palette.Colors[0].A);
    }

    [TestMethod]
    public void HistogramUsesRgbOrderAndCountsEveryPixelOnce()
    {
        var source = BitmapSource.Create(2, 1, 96, 96, PixelFormats.Bgr24, null, new byte[] { 0, 75, 255, 1, 75, 128 }, 6);
        var hist = DevelopHistogram.Measure(source);
        Assert.AreEqual(1, hist.Red[255]);
        Assert.AreEqual(1, hist.Red[128]);
        Assert.AreEqual(2, hist.Green[75]);
        Assert.AreEqual(1, hist.Blue[0]);
        Assert.AreEqual(1, hist.Blue[1]);
        Assert.AreEqual(2, hist.Blue.Sum());
        Assert.AreEqual(2, hist.Green.Sum());
        Assert.AreEqual(2, hist.Red.Sum());
        Assert.Throws<OperationCanceledException>(() => DevelopHistogram.Measure(source, new(true)));
    }
}
