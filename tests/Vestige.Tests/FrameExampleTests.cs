using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;
using static Vestige.Imaging.FrameSlotContent;

namespace Vestige.Tests;

[TestClass]
public sealed class FrameExampleTests
{
    [STATestMethod]
    public void MetadataFollowsPhotoUnlessExplicitlyOverriddenAndNeverReplacesAuthorship()
    {
        using var workspace = new TestWorkspace();
        var original = FramePhoto.Load(FramingTests.Sample(workspace));
        var missing = FramePhoto.Load(FramingTests.Sample(workspace, "plain.jpg", tagged: false));
        var gallery = FrameExamples.For(FrameTemplate.Gallery);
        var real = FrameMetadata.Resolve(original, gallery);
        Assert.AreEqual("2023.06.17", real.Date);
        Assert.AreEqual("35 mm  f/2.8  1/250 s  ISO 200", real.Parameters);
        Assert.IsEmpty(real.VisibleExamples(gallery));
        var fallback = FrameMetadata.Resolve(missing, gallery);
        Assert.AreEqual("50 mm  f/1.8  1/500 s  ISO 100", fallback.Parameters);
        CollectionAssert.AreEqual(new[] { "拍摄参数" }, fallback.VisibleExamples(gallery));
        var manual = gallery with { Overrides = new(Parameters: "28 mm  f/2", Date: "2022.11.16") };
        foreach (var photo in new[] { missing, original })
        {
            var fields = FrameMetadata.Resolve(photo, manual);
            Assert.AreEqual("28 mm  f/2", fields.Parameters);
            Assert.AreEqual("Winter   ·   2022", fields.TitleWithYear(manual));
            Assert.IsEmpty(fields.VisibleExamples(manual));
            var off = manual with { ShowMetadata = false, TopLeft = CameraAndLens, TopCenter = CaptureDate, TopRight = BadgeAndParameters };
            var slots = new FrameSlots(photo, off, Brushes.Black, false);
            Assert.IsTrue(slots.Top.Items.All(x => x == null));
            Assert.AreEqual("Winter", slots.Bottom.Items[0]?.Text?.Text);
            Assert.IsNull(slots.Bottom.Items[1]);
            Assert.AreEqual("Kane", slots.Bottom.Items[2]?.Text?.Text);
            Assert.AreEqual("Winter", fields.TitleWithYear(off));
        }
    }

    [STATestMethod]
    public void NameplateBadgeRespectsCustomPngSettingsWithoutBorrowingASignature()
    {
        using var workspace = new TestWorkspace();
        var photo = FramePhoto.Load(FramingTests.Sample(workspace, tagged: false));
        var style = FrameExamples.For(FrameTemplate.Camera) with
        {
            Mark = photo.Image, MarkScale = 50, BottomLeft = None, TopLeft = Badge
        };
        var small = new FrameSlots(photo, style, Brushes.Black, false);
        var large = new FrameSlots(photo, style with { MarkScale = 150 }, Brushes.Black, false);
        Assert.IsGreaterThan(small.Top.Items[0]!.Width, large.Top.Items[0]!.Width);
        Assert.IsGreaterThan(small.Bottom.Items[2]!.BadgeWidth, large.Bottom.Items[2]!.BadgeWidth);
        CollectionAssert.AreEqual(new[] { "拍摄参数" }, FrameMetadata.Resolve(photo, style).VisibleExamples(style));
        var signed = new FrameSlots(photo, style with { BottomLeft = Signature }, Brushes.Black, false);
        Assert.IsNull(signed.Top.Items[0]!.Image);
        Assert.IsNull(signed.Bottom.Items[2]!.Image);
        Assert.AreEqual("Kane", signed.Bottom.Items[0]!.Text?.Text);
        Assert.AreEqual("VESTIGE", signed.Bottom.Items[2]!.Label?.Text);
        var original = FrameRenderer.Render(photo, style);
        var tinted = FrameRenderer.Render(photo, style with { MarkInk = FrameInk.Vermilion });
        var first = new byte[original.PixelWidth * original.PixelHeight * 4];
        var second = new byte[first.Length];
        original.CopyPixels(first, original.PixelWidth * 4, 0);
        tinted.CopyPixels(second, original.PixelWidth * 4, 0);
        Assert.IsFalse(first.SequenceEqual(second));
    }

    [STATestMethod]
    public void ZeroMarginsSkipHiddenTextAndNeverWarnAboutUnprintedSamples()
    {
        using var workspace = new TestWorkspace();
        var photo = FramePhoto.Load(FramingTests.Sample(workspace, tagged: false, ramp: true));
        foreach (var template in Enum.GetValues<FrameTemplate>())
        {
            var hidden = FrameExamples.For(template) with { Border = 0, BottomBorder = 0, TopLeft = Title,
                Title = new string('W', 160), BottomRight = Parameters, Deboss = true };
            var result = FrameRenderer.Render(photo, hidden);
            Assert.AreEqual(photo.Width, result.PixelWidth, template.ToString());
            Assert.AreEqual(photo.Height, result.PixelHeight, template.ToString());
            Assert.IsEmpty(FrameMetadata.Resolve(photo, hidden).VisibleExamples(hidden));
            Assert.IsFalse(hidden.UsesMetadata);
        }
    }

    [STATestMethod]
    public void EmptySlotsStayEmptyAndChangingMarginsNeverReflowsThePhoto()
    {
        using var workspace = new TestWorkspace();
        var photo = FramePhoto.Load(FramingTests.Sample(workspace, ramp: true));
        var blank = new FrameStyle(Border: 25, BottomBorder: 35);
        var clean = FrameRenderer.Render(photo, blank);
        Assert.AreEqual(600, clean.PixelWidth);
        Assert.AreEqual(840, clean.PixelHeight);
        Assert.AreEqual(300d, clean.DpiX, .1);
        var hidden = FrameRenderer.Render(photo, blank with { Title = "Hidden", Signature = "123" });
        CollectionAssert.AreEqual(Pixels(clean), Pixels(hidden));
        var locked = FrameRenderer.Render(photo, blank with { LockBorders = true });
        Assert.AreEqual(800, locked.PixelHeight);
        var debossed = FrameRenderer.Render(photo, blank with { Deboss = true });
        var line = new byte[clean.PixelWidth * 4];
        debossed.CopyPixels(new Int32Rect(0, 300, clean.PixelWidth, 1), line, line.Length, 0);
        int firstInk = Enumerable.Range(0, 100).First(x => line[x * 4] < 255);
        Assert.AreEqual(100 - 2 * 300 / 25.4, firstInk, 1.5);

        static byte[] Pixels(BitmapSource bmp)
        {
            var pixels = new byte[bmp.PixelWidth * bmp.PixelHeight * 4];
            bmp.CopyPixels(pixels, bmp.PixelWidth * 4, 0);
            return pixels;
        }
    }

    [TestMethod]
    public void PresetsKeepIndependentMarginsAndOverridesWithoutRevivingHiddenLegacyText()
    {
        using var workspace = new TestWorkspace();
        var presets = new FramePresets(Path.Combine(workspace.Root, "sample.json"));
        var original = new FrameStyle(Border: 0, BottomBorder: 35, Deboss: true, Title: "Hidden",
            ShowMetadata: false, Overrides: new(Parameters: "Custom", Lens: "35mm"));
        presets.Save("custom", original);
        var reopened = FrameExamples.Upgrade(presets.Get("custom"));
        Assert.AreEqual(original, reopened);
        Assert.IsFalse(reopened.HasSlotLayout);
        var old = FrameExamples.Upgrade(new FrameStyle(Title: "Title", Signature: "Signature"));
        Assert.AreEqual(Title, old.BottomLeft);
        Assert.AreEqual(Signature, old.BottomCenter);
        Assert.IsNotNull(old.BottomBorder);
    }
}
