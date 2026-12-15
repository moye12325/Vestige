using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class DevelopBalanceTests
{
    private static BitmapSource Sample(byte r, byte g, byte b)
    {
        byte[] data = Enumerable.Range(0, 100).SelectMany(_ => new[] { b, g, r }).ToArray();
        var image = BitmapSource.Create(10, 10, 96, 96, PixelFormats.Bgr24, null, data, 30);
        image.Freeze();
        return image;
    }

    [TestMethod]
    [DataRow(128, 128, 128)]
    [DataRow(142, 123, 102)]
    [DataRow(87, 97, 106)]
    [DataRow(110, 121, 111)]
    public void SelectionNeutralizesKnownCastInRenderedPixels(int r, int g, int b)
    {
        var image = Sample((byte)r, (byte)g, (byte)b);
        var balance = DevelopRenderer.Balance(image, new Point(1, 0));
        Assert.IsNotNull(balance);
        Assert.AreEqual(balance, DevelopRenderer.Balance(image));
        var edit = new DevelopSettings(Temperature: balance.Value.Temperature, Tint: balance.Value.Tint);
        var output = DevelopRenderer.Render(image, edit);
        var pixel = new byte[3];
        output.CopyPixels(new(0, 0, 1, 1), pixel, 3, 0);
        Assert.IsLessThanOrEqualTo(1, pixel.Max() - pixel.Min());
    }

    [TestMethod]
    public void RejectsClippedAndDarkSamplesAndBoundsExtremeCasts()
    {
        Assert.IsNull(DevelopRenderer.Balance(Sample(255, 151, 146), new Point(.2, .6)));
        Assert.IsNull(DevelopRenderer.Balance(Sample(0, 0, 0)));
        Assert.IsNull(DevelopRenderer.Balance(Sample(204, 55, 20)));
        var balance = DevelopRenderer.Balance(Sample(204, 55, 20), new Point(.5, .5));
        Assert.AreEqual(-100, balance!.Value.Temperature);
    }
}
