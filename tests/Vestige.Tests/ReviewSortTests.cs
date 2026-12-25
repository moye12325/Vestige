using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
public sealed class ReviewSortTests
{
    internal static string Jpeg(TestWorkspace ws, string name, string? original, string? fraction = null,
        string? offset = null, bool otherDates = false)
    {
        var metadata = new BitmapMetadata("jpg");
        if (original != null) metadata.SetQuery("/app1/ifd/exif/{ushort=36867}", original);
        if (fraction != null) metadata.SetQuery("/app1/ifd/exif/{ushort=37521}", fraction);
        if (offset != null) metadata.SetQuery("/app1/ifd/exif/{ushort=36881}", offset);
        if (otherDates)
        {
            metadata.SetQuery("/app1/ifd/exif/{ushort=36868}", "2000:01:01 00:00:00");
            metadata.SetQuery("/app1/ifd/{ushort=306}", "2001:01:01 00:00:00");
        }
        var encoder = new JpegBitmapEncoder();
        var image = BitmapSource.Create(8, 8, 96, 96, PixelFormats.Bgr24, null, new byte[192], 24);
        encoder.Frames.Add(BitmapFrame.Create(image, null, metadata, null));
        string path = ws.CreateFile(name);
        using var output = File.Create(path);
        encoder.Save(output);
        return path;
    }

    private static void Check(PhotoFile[] files, ReviewOrder order, params string[] expected)
    {
        var before = files.ToArray();
        var sorted = ReviewSort.Apply(files, order, CancellationToken.None);
        CollectionAssert.AreEqual(expected, sorted.Select(f => f.RelativePath.Replace('\\', '/')).ToArray());
        CollectionAssert.AreEqual(before, files);
    }

    [TestMethod]
    public void CameraTimeIgnoresOffsetsAndModificationTimeAcrossDates()
    {
        using var ws = new TestWorkspace();
        string a = Jpeg(ws, "a.JPG", "2026:12:01 10:00:00", offset: "+08:00");
        Jpeg(ws, "b.jpeg", "2026:12:01 09:30:00", offset: "+02:00");
        Jpeg(ws, "c.jpg", "2026:12:01 09:45:00");
        Jpeg(ws, "d.jpg", "2026:12:02 00:01:00");
        Jpeg(ws, "0.jpg", null);
        File.SetLastWriteTimeUtc(a, new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var original = File.ReadAllBytes(a);
        var files = FolderCatalog.Read(ws.Root, default);
        Check(files, ReviewOrder.Earliest, "b.jpeg", "c.jpg", "a.JPG", "d.jpg", "0.jpg");
        Check(files, ReviewOrder.Latest, "d.jpg", "a.JPG", "c.jpg", "b.jpeg", "0.jpg");
        CollectionAssert.AreEqual(original, File.ReadAllBytes(a));
    }

    [TestMethod]
    public void BurstFractionsAndCameraTiesUseStablePathsInBothDirections()
    {
        using var ws = new TestWorkspace();
        const string stamp = "2024:02:29 12:00:00";
        Jpeg(ws, "a/1.jpg", stamp, "120");
        Jpeg(ws, "B/1.jpg", stamp, "12");
        Jpeg(ws, "C.jpg", stamp, "09");
        Jpeg(ws, "d.jpg", stamp, "12x");
        Jpeg(ws, "e.jpg", stamp);
        var files = FolderCatalog.Read(ws.Root, default).Reverse().ToArray();
        Check(files, ReviewOrder.Earliest, "d.jpg", "e.jpg", "C.jpg", "a/1.jpg", "B/1.jpg");
        Check(files, ReviewOrder.Latest, "a/1.jpg", "B/1.jpg", "C.jpg", "d.jpg", "e.jpg");
    }

    [TestMethod]
    public void UnknownsStayLastWithoutBorrowingDatesOrLosingBrokenFiles()
    {
        using var ws = new TestWorkspace();
        Jpeg(ws, "a.jpg", null, otherDates: true);
        Jpeg(ws, "b.jpg", "2026:02:29 10:00:00");
        ws.CreateFile("c.jpg");
        string locked = Jpeg(ws, "d.jpg", "2020:01:01 01:00:00");
        string removed = Jpeg(ws, "e.jpg", "2020:01:01 01:00:00");
        Jpeg(ws, "z.jpg", "2026:12:01 10:00:00");
        ws.CreateFile("z.nef");
        var files = FolderCatalog.Read(ws.Root, default, includeRaw: true);
        File.Delete(removed);
        using var held = File.Open(locked, FileMode.Open, FileAccess.Read, FileShare.None);
        foreach (var order in new[] { ReviewOrder.Earliest, ReviewOrder.Latest })
            Check(files, order, "z.jpg", "a.jpg", "b.jpg", "c.jpg", "d.jpg", "e.jpg", "z.nef");
    }

    [TestMethod]
    public void OnlyTimeOrderReadsJpegsOnceAndCancellationStopsBeforeNextFile()
    {
        using var ws = new TestWorkspace();
        foreach (string file in new[] { "b.jpg", "A.jpeg", "c.nef", "d.png" }) ws.CreateFile(file);
        var files = FolderCatalog.Read(ws.Root, default, includeRaw: true);
        var reads = new List<string>();
        string? Read(PhotoFile file) { reads.Add(file.Name); return null; }
        CollectionAssert.AreEqual(files, ReviewSort.Apply(files.Reverse().ToArray(), ReviewOrder.Path, default, Read));
        Assert.IsEmpty(reads);
        CollectionAssert.AreEqual(files, ReviewSort.Apply(files, ReviewOrder.Latest, default, Read));
        CollectionAssert.AreEqual(new[] { "A.jpeg", "b.jpg" }, reads);
        using var cancel = new CancellationTokenSource();
        reads.Clear();
        Assert.ThrowsExactly<OperationCanceledException>(() => ReviewSort.Apply(files, ReviewOrder.Earliest,
            cancel.Token, file => { cancel.Cancel(); return Read(file); }));
        Assert.HasCount(1, reads);
    }
}
