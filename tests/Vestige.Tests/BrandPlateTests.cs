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
    private static BitmapSource Wordmark(Color ink, Color? accent = null)
    {
        var pixels = new byte[100 * 30 * 4];
        for (int y = 5; y < 25; y++)
            for (int x = 5; x < 95; x++)
            {
                if (x is > 45 and < 55) continue;
                Color color = accent != null && x is >= 60 and < 65 ? accent.Value : ink;
                int i = (y * 100 + x) * 4;
                pixels[i] = color.B;
                pixels[i + 1] = color.G;
                pixels[i + 2] = color.R;
                pixels[i + 3] = y == 5 ? (byte)96 : (byte)255;
            }
        var image = BitmapSource.Create(100, 30, 96, 96, PixelFormats.Bgra32, null, pixels, 400);
        image.Freeze();
        return image;
    }

    private static Color Pixel(BitmapSource image, int x, int y)
    {
        byte[] pixel = new byte[4];
        new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0)
            .CopyPixels(new System.Windows.Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return Color.FromArgb(pixel[3], pixel[2], pixel[1], pixel[0]);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void TransparentSingleInkAdaptsWithoutBoxAndPreservesAntialiasing(bool dark)
    {
        var source = Wordmark(dark ? Colors.Black : Colors.White);
        var result = BrandPlate.WithContrast(source, dark);
        Assert.IsTrue(result.IsFrozen);
        Assert.AreEqual(source.PixelWidth, result.PixelWidth);
        Assert.AreEqual(source.PixelHeight, result.PixelHeight);
        Assert.AreEqual(0, Pixel(result, 50, 15).A);
        Assert.AreEqual(96, Pixel(result, 20, 5).A);
        Assert.AreEqual(dark, Pixel(result, 20, 15).R > 180);
        Assert.AreSame(source, BrandPlate.WithContrast(source, !dark));
        Assert.AreEqual(dark ? Colors.Black : Colors.White, Pixel(source, 20, 15));
    }

    [TestMethod]
    public void DarkRedWordmarkUsesExistingClearSpaceOnGlassAndCharcoalOnly()
    {
        var red = Color.FromRgb(204, 0, 0);
        var logo = Wordmark(red);
        foreach (var style in new[] { Auto with { Template = FrameTemplate.Frost, FrostInfo = true },
            Auto with { Paper = FramePaper.Charcoal } })
        {
            var plate = BrandPlate.Apply(Photo("Canon", "EOS R5"), style, _ => logo).Mark!;
            Assert.AreEqual(logo.PixelWidth, plate.PixelWidth);
            Assert.AreEqual(logo.PixelHeight, plate.PixelHeight);
            Assert.AreEqual(red, Pixel(plate, 20, 15));
            var gap = Pixel(plate, 50, 15);
            Assert.IsTrue(gap.A == 255 && Math.Min(gap.R, Math.Min(gap.G, gap.B)) > 230);
        }
        Assert.AreSame(logo, BrandPlate.WithContrast(logo, false));
        Assert.AreEqual(0, Pixel(logo, 50, 15).A);
    }

    [TestMethod]
    public void MixedInkKeepsItsAccentAndSelfContrastingBadgesNeedNoMount()
    {
        var mixed = Wordmark(Colors.Black, Colors.Red);
        var plate = BrandPlate.WithContrast(mixed, true);
        int pad = (plate.PixelWidth - mixed.PixelWidth) / 2;
        Assert.AreEqual(Colors.Red, Pixel(plate, pad + 62, pad + 15));
        Assert.AreEqual(Colors.Black, Pixel(plate, pad + 20, pad + 15));
        Assert.IsGreaterThan((byte)230, Pixel(plate, pad + 50, pad + 15).R);
        var badge = Wordmark(Color.FromRgb(204, 0, 0), Colors.White);
        Assert.AreSame(badge, BrandPlate.WithContrast(badge, true));
        var bright = Wordmark(Color.FromRgb(255, 110, 75));
        Assert.AreSame(bright, BrandPlate.WithContrast(bright, true));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void OpaqueArtworkWithItsOwnContrastingLettersNeedsNoSecondFrame(bool dark)
    {
        var data = new byte[100 * 30 * 4];
        for (int i = 0; i < data.Length; i += 4)
        {
            bool letter = (i / 4 % 100) is > 35 and < 55 && (i / 400) is > 5 and < 25;
            data[i] = data[i + 1] = data[i + 2] = letter == dark ? (byte)255 : (byte)0;
            data[i + 3] = 255;
        }
        var image = BitmapSource.Create(100, 30, 96, 96, PixelFormats.Bgra32, null, data, 400);
        image.Freeze();
        Assert.AreSame(image, BrandPlate.WithContrast(image, dark));
    }

    [TestMethod]
    public void EmptyTransparentImportFallsBackToTheCameraName()
    {
        var empty = BitmapSource.Create(100, 30, 96, 96, PixelFormats.Bgra32, null, new byte[12000], 400);
        empty.Freeze();
        Assert.AreEqual(Auto with { Badge = FrameBadge.None },
            BrandPlate.Apply(Photo("Sony", "ILCE-1"), Auto, _ => empty));
    }

    private static readonly FrameStyle Auto = new(FrameTemplate.Camera, Badge: FrameBadge.Brand);
    private static FramePhoto Photo(string make, string model) => new(Solid(64), 160, 40, model, "", "", "", "", "", make);

    [TestMethod]
    public void PreviewReportsActualLogoOrFallbackFromOneRead()
    {
        int reads = 0;
        var photo = Photo("SONY", "ILCE-1");
        var result = BrandPlate.Apply(photo, Auto, _ => { reads++; return Solid(0); }, out var applied);
        Assert.IsNotNull(result.Mark);
        Assert.Contains("Sony", applied!);
        Assert.Contains("已显示", applied!);
        Assert.AreEqual(1, reads);
        BrandPlate.Apply(photo, Auto, _ => null, out var missing);
        Assert.Contains("文字", missing!);
        BrandPlate.Apply(photo, Auto with { ShowMake = false }, _ => throw new AssertFailedException(), out var hidden);
        Assert.IsNull(hidden);
    }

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
