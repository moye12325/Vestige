using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Imaging;
using Vestige.Proof;

namespace Vestige.Tests;

[TestClass]
[DoNotParallelize]
public sealed class ToneAblationTests
{
    private static BitmapSource Bgr(int width, params byte[] bytes)
    {
        var image = BitmapSource.Create(width, bytes.Length / (3 * width), 96, 96, PixelFormats.Bgr24, null, bytes, width * 3);
        image.Freeze();
        return image;
    }

    private static BitmapSource Gray(int width, params byte[] codes) =>
        Bgr(width, codes.SelectMany(v => new[] { v, v, v }).ToArray());

    [TestMethod]
    public void FixedBrightPairsTrackBothRecoveryAndReplacementLossEvenBelow200()
    {
        // Only 200–204, 200–210 and 207–215 qualify. Gaps of 2 and 5 at half are retained.
        var reset = Gray(3, 200, 204, 207, 210, 199, 215);
        var c = new DevelopSettings(Exposure: 27, Contrast: 8, Whites: -4, Saturation: -2) { Vibrance = 7 };
        var edits = new List<DevelopSettings>();
        var scale = ToneScale.Measure(reset, c, edit =>
        {
            edits.Add(edit);
            return edits.Count switch
            {
                1 => Gray(3, 180, 181, 190, 185, 181, 193),
                2 => Gray(3, 180, 182, 190, 184, 181, 193),
                _ => reset
            };
        });
        CollectionAssert.AreEqual(new[] { c, c with { Whites = 0 }, c with { Contrast = 0 } }, edits);
        Assert.AreEqual((204, 3), (scale.ResetMedianY, scale.HighlightPairs));
        Assert.AreEqual(new ToneMetrics(0, 0, 0, 181, 2, 0, 0), scale.C);
        Assert.AreEqual(new ToneMetrics(0, 0, 0, 182, 2, 1, 1), scale.WithoutWhites);
        Assert.AreEqual(new ToneMetrics(0, 0, 0, 204, 0, 2, 0), scale.WithoutContrast);
    }

    [TestMethod]
    public void EdgesSharingAnEndpointKeepIndependentLossFlagsAndOddGapThresholds()
    {
        // Bottom-right has reference gaps 10 (left) and 5 (above). C loses only the latter.
        var reset = Gray(2, 199, 205, 200, 210);
        var scale = ToneScale.Measure(reset, new(Whites: 3), edit => edit.Whites == 0
            ? Gray(2, 0, 200, 201, 203) : Gray(2, 0, 200, 197, 202));
        Assert.AreEqual(2, scale.HighlightPairs);
        Assert.AreEqual(new ToneMetrics(0, 0, 0, 197, 1, 0, 0), scale.C);
        Assert.AreEqual(new ToneMetrics(0, 0, 0, 200, 1, 1, 1), scale.WithoutWhites);
        Assert.AreEqual(scale.C, scale.WithoutContrast);
    }

    [TestMethod]
    public void CountsOnlyNewClipsPerChannelAndRoundsBeforeTakingLowerMedian()
    {
        var reset = Bgr(2, 253,254,253, 255,253,253);
        var clipped = Bgr(2, 254,255,254, 255,253,255);
        var tied = Bgr(2, 44,41,0, 255,255,255); // RGB(0,41,44) -> 32.5 -> 32
        var scale = ToneScale.Measure(reset, new(Whites: 3), edit => edit.Whites == 0 ? tied : clipped);
        Assert.AreEqual((2, 0, 1), (scale.C.NewRed, scale.C.NewGreen, scale.C.NewBlue));
        Assert.AreEqual(new ToneMetrics(1, 1, 0, 32, 0, 0, 0), scale.WithoutWhites);
        Assert.AreEqual(scale.C, scale.WithoutContrast);
    }

    [TestMethod]
    public void UnchangedFramesPreserveOddMedianAndAllPairs()
    {
        var image = Gray(1, 255, 200, 205);
        var scale = ToneScale.Measure(image, new(), _ => image);
        Assert.AreEqual((205, 2), (scale.ResetMedianY, scale.HighlightPairs));
        Assert.AreEqual(new ToneMetrics(0, 0, 0, 205, 0, 0, 0), scale.C);
        Assert.AreEqual(scale.C, scale.WithoutWhites);
        Assert.AreEqual(scale.C, scale.WithoutContrast);
    }

    [TestMethod]
    public void RejectsDifferentRenderCanvas()
    {
        Assert.Throws<InvalidDataException>(() => ToneScale.Measure(Gray(1, 210, 220), new(), _ => Gray(2, 210, 220)));
    }

    private static RawDevelopFrame Frame(params byte[] rgb)
    {
        var samples = Array.ConvertAll(rgb, v => (ushort)(v * 257));
        var image = BitmapSource.Create(rgb.Length / 3, 1, 96, 96, PixelFormats.Rgb48, null, samples, rgb.Length * 2);
        image.Freeze();
        return new(image, image.PixelWidth, 1, 1);
    }

    [TestMethod]
    public void FullUsesPreviewRecipeEvenWhenItsOwnHistogramWouldDarken()
    {
        var preview = Frame(40, 20, 10, 60, 40, 35, 70, 70, 50);
        var full = Frame(200, 200, 200, 220, 220, 220, 245, 245, 245);
        var c = DevelopHistogram.Measure(DevelopRenderer.Render(preview.Image, new())).AutoAdjust(new());
        var reset = DevelopRenderer.Render(full.Image, new());
        var independent = DevelopHistogram.Measure(reset).AutoAdjust(new());
        Assert.IsTrue(c.Exposure > 0 && independent.Exposure < 0 && c.Vibrance != 0 && c.Saturation != 0);
        var result = ToneAblation.Compare(preview, full);
        Assert.AreEqual(AutoParameters.From(c), result.Auto);
        ToneScale Measure(DevelopSettings recipe) => ToneScale.Measure(reset, recipe, e => DevelopRenderer.Render(full.Image, e));
        Assert.AreEqual(Measure(c), result.Full);
        Assert.AreNotEqual(Measure(independent), result.Full);
        Assert.AreEqual(2, result.Full.HighlightPairs);
        Assert.AreEqual(0, result.Preview.HighlightPairs);
    }

    [TestMethod]
    public void RejectsOrientationCanvasAndBitDepthMismatches()
    {
        var raw = Frame(100, 80, 60);
        void Reject(RawDevelopFrame preview) => Assert.Throws<InvalidDataException>(() => ToneAblation.Compare(preview, raw));
        Reject(raw with { Orientation = 6 });
        Reject(raw with { SourceHeight = 2 });
        Reject(raw with { Image = Frame(10, 20, 30, 40, 50, 60).Image });
        Reject(raw with { Image = Gray(1, 80) });
    }

    [TestMethod]
    public async Task SingleDngReportsOnlyNumericValuesAndLeavesInputAlone()
    {
        using var ws = new TestWorkspace();
        string path = Path.Combine(ws.Root, "private.dng");
        SyntheticDng.Write(path);
        byte[] before = File.ReadAllBytes(path);
        var result = await ToneAblation.InspectAsync(path);
        Assert.AreEqual((1, 128, 96), (result.Orientation, result.Full.Width, result.Full.Height));
        Assert.AreEqual(result.Preview, result.Full);
        CollectionAssert.AreEqual(before, File.ReadAllBytes(path));
        Assert.HasCount(1, Directory.GetFileSystemEntries(ws.Root));
        var report = JsonSerializer.SerializeToElement(result);
        CollectionAssert.AreEquivalent(new[] { "Orientation", "Auto", "Preview", "Full" },
            report.EnumerateObject().Select(p => p.Name).ToArray());
        CheckNumbers(report);

        static void CheckNumbers(JsonElement value)
        {
            if (value.ValueKind == JsonValueKind.Object)
                foreach (var field in value.EnumerateObject()) CheckNumbers(field.Value);
            else Assert.AreEqual(JsonValueKind.Number, value.ValueKind);
        }
    }

    [TestMethod]
    public async Task RejectsMissingAndNonRawInputsWithoutCreatingOutputs()
    {
        using var ws = new TestWorkspace();
        await Assert.ThrowsAsync<FileNotFoundException>(() => ToneAblation.InspectAsync(Path.Combine(ws.Root, "missing.dng")));
        string path = ws.CreateFile("not-raw.jpg");
        await Assert.ThrowsAsync<ArgumentException>(() => ToneAblation.InspectAsync(path));
        Assert.HasCount(1, Directory.GetFileSystemEntries(ws.Root));
    }
}
