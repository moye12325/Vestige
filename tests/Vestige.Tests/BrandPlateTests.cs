using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class BrandPlateTests
{
    private static BitmapSource Solid(byte shade)
    {
        byte[] pixels = Enumerable.Repeat(new byte[] { shade, shade, shade, 255 }, 160 * 40).SelectMany(x => x).ToArray();
        var bitmap = BitmapSource.Create(160, 40, 96, 96, PixelFormats.Bgra32, null, pixels, 640);
        bitmap.Freeze();
        return bitmap;
    }
    private static readonly FrameStyle Auto = new(FrameTemplate.Camera, Badge: FrameBadge.Brand);
    private static FramePhoto Photo(string make, string model) => new(Solid(64), 160, 40, model, "", "", "", "", "", make);

    [TestMethod]
    public void EveryPhotoResolvesIndependentlyAndFallsBackToText()
    {
        var first = Solid(0);
        var second = Solid(120);
        BitmapSource? Read(string brand) => brand switch { "Sony" => first, "Canon" => second, _ => null };
        var sony = BrandPlate.Apply(Photo("SONY", "ILCE-1"), Auto, Read);
        var canon = BrandPlate.Apply(Photo("Canon", "EOS R"), Auto with { Template = FrameTemplate.Frost, FrostInfo = true }, Read);
        Assert.AreSame(first, sony.Mark);
        Assert.AreSame(second, canon.Mark);
        Assert.IsFalse(sony.ShowMake);
        Assert.AreEqual(FrameInk.Original, canon.MarkInk);
        Assert.AreEqual(Auto with { Badge = FrameBadge.None }, BrandPlate.Apply(Photo("Nikon", "Z 8"), Auto, Read));
        Assert.AreEqual(Auto with { Badge = FrameBadge.None }, BrandPlate.Apply(Photo("", ""), Auto, Read));
        Assert.IsNull(Auto.Mark);
    }

    [TestMethod]
    public void ExplicitPngHiddenBrandAndOtherLayoutsDoNotReadCache()
    {
        foreach (var style in new[] { Auto with { Mark = Solid(55) }, Auto with { ShowCamera = false },
            Auto with { ShowMake = false }, Auto with { Template = FrameTemplate.Gallery }, Auto with { Template = FrameTemplate.Frost } })
        {
            var effective = BrandPlate.Apply(Photo("Sony", "A"), style, _ => throw new AssertFailedException());
            Assert.AreSame(style.Mark, effective.Mark);
            if (style.Template == FrameTemplate.Camera) Assert.AreEqual(FrameBadge.None, effective.Badge);
        }
    }

    [TestMethod]
    [DataRow("Leica Camera AG", "LEICA Q3", "Q3")]
    [DataRow("NIKON CORPORATION", "NIKON Z 8", "Z 8")]
    [DataRow("", "Canon EOS R6", "EOS R6")]
    [DataRow("Sony", "ILCE-7M4", "ILCE-7M4")]
    public void CameraNameDoesNotRepeatTheLogo(string make, string model, string expected) =>
        Assert.AreEqual(expected, Photo(make, model).CameraLabel(false));

    [TestMethod]
    [DataRow(230, 10, 20, true)]
    [DataRow(255, 225, 0, false)]
    public void SaturatedBadgesKeepTheirNativeSilhouette(int red, int green, int blue, bool dark)
    {
        var image = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null,
            new byte[] { (byte)blue, (byte)green, (byte)red, 255 }, 4);
        image.Freeze();
        Assert.AreSame(image, BrandPlate.WithContrast(image, dark));
    }

    [TestMethod]
    public void MatchingInkAndPaperGetAContrastingGroundWithoutRecoloring()
    {
        foreach (bool dark in new[] { false, true })
        {
            var source = Solid(dark ? (byte)0 : (byte)255);
            var stamp = BrandPlate.WithContrast(source, dark);
            Assert.AreSame(source, BrandPlate.WithContrast(source, !dark));
            Assert.IsGreaterThan(source.PixelWidth, stamp.PixelWidth);
            var pixels = new byte[stamp.PixelWidth * stamp.PixelHeight * 4];
            stamp.CopyPixels(pixels, stamp.PixelWidth * 4, 0);
            Assert.AreEqual(dark, pixels[0] > 170);
            Assert.AreEqual(!dark, pixels[(stamp.PixelHeight / 2 * stamp.PixelWidth + stamp.PixelWidth / 2) * 4] > 170);
        }
    }
}
