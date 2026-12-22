using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class PackageVerificationTests
{
    [TestMethod]
    public async Task SyntheticCardRoundTripReportsVerifiedCopiesSignatureAndDecodedFrame()
    {
        using var workspace = new TestWorkspace();
        string fixture = workspace.CreateFile("合成 样本.dng");
        SyntheticDng.Write(fixture);
        var original = File.ReadAllBytes(fixture);
        var report = new Dictionary<string, object?>();

        await PackageVerification.VerifyWorkflowAsync(fixture, report);

        var json = JsonSerializer.SerializeToElement(report);
        var card = json.GetProperty("cardImport");
        Assert.AreEqual(3, card.GetProperty("copied").GetInt32());
        Assert.AreEqual(3, card.GetProperty("verifiedOnRetry").GetInt32());
        Assert.IsTrue(card.GetProperty("contentMatched").GetBoolean());
        var signature = json.GetProperty("signature");
        Assert.AreEqual(512, signature.GetProperty("width").GetInt32());
        Assert.IsGreaterThan(0, signature.GetProperty("height").GetInt32());
        Assert.IsTrue(signature.GetProperty("transparent").GetBoolean());
        var develop = json.GetProperty("develop");
        Assert.AreEqual(16, develop.GetProperty("bitsPerChannel").GetInt32());
        Assert.IsTrue(develop.GetProperty("matchedRaw").GetBoolean());
        Assert.IsTrue(develop.GetProperty("pixelMatch").GetBoolean());
        Assert.IsTrue(develop.GetProperty("framedPixelMatch").GetBoolean());
        Assert.IsTrue(develop.GetProperty("captureMetadataMatch").GetBoolean());
        var frame = json.GetProperty("frame");
        Assert.AreEqual(600, frame.GetProperty("sourceWidth").GetInt32());
        Assert.AreEqual(400, frame.GetProperty("sourceHeight").GetInt32());
        Assert.AreEqual(680, frame.GetProperty("width").GetInt32());
        Assert.AreEqual(680, frame.GetProperty("height").GetInt32());
        Assert.IsTrue(frame.GetProperty("signatureVisible").GetBoolean());
        Assert.IsTrue(frame.GetProperty("captureMetadataMatch").GetBoolean());
        AssertCleaned(json);
        CollectionAssert.AreEqual(original, File.ReadAllBytes(fixture));
        CollectionAssert.AreEqual(new[] { fixture }, Directory.GetFileSystemEntries(workspace.Root));
    }

    [TestMethod]
    public async Task FailedWorkflowCleansItsOwnFilesAndLeavesAdjacentFilesAlone()
    {
        using var workspace = new TestWorkspace();
        string sentinel = workspace.CreateFile("signature.png", [7, 8, 9]);
        var report = new Dictionary<string, object?>();
        await Assert.ThrowsAsync<FileNotFoundException>(() => PackageVerification.VerifyWorkflowAsync(
            Path.Combine(workspace.Root, "absent.dng"), report));

        AssertCleaned(JsonSerializer.SerializeToElement(report));
        Assert.IsFalse(report.ContainsKey("frame"));
        CollectionAssert.AreEqual(new byte[] { 7, 8, 9 }, File.ReadAllBytes(sentinel));
        CollectionAssert.AreEqual(new[] { sentinel }, Directory.GetFileSystemEntries(workspace.Root));
    }

    [TestMethod]
    [DataRow(680, 680, 255, "Signature missing")]
    [DataRow(680, 680, 0, "Signature missing")]
    [DataRow(680, 679, 255, "dimensions")]
    public void RejectsBlankOrWrongSizedExport(int width, int height, int gray, string diagnostic)
    {
        using var workspace = new TestWorkspace();
        string saved = Path.Combine(workspace.Root, "empty.jpg");
        var pixels = new byte[width * height];
        Array.Fill(pixels, (byte)gray);
        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Gray8, null, pixels, width);
        var encoder = new JpegBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using (var stream = File.Create(saved)) encoder.Save(stream);

        var error = Assert.Throws<InvalidDataException>(() => PackageVerification.ReadSignedFrame(saved));
        StringAssert.Contains(error.Message, diagnostic);
    }

    private static void AssertCleaned(JsonElement json)
    {
        var name = json.GetProperty("workspaceName").GetString()!;
        StringAssert.StartsWith(name, "Vestige.Package-");
        Assert.AreEqual(Path.GetFileName(name), name);
        Assert.IsFalse(Path.Exists(Path.Combine(Path.GetTempPath(), name)));
        Assert.IsTrue(json.GetProperty("cleanup").GetBoolean());
    }
}
