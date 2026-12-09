using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
public sealed class ReviewBoundaryTests
{
    [TestMethod]
    public void MixedFolderOnlyReturnsReviewImages()
    {
        using var workspace = new TestWorkspace();
        foreach (var name in new[] { "DSC0001.JPG", "DSC0001.ARW", "DSC0002.jpeg", "DSC0002.arw",
            "RAW-only.ARW", "other.dng", "other.nef", "other.cr3", "other.raw", @"sub\photo.png" })
            workspace.CreateFile(name);

        var photos = FolderCatalog.Read(workspace.Root, CancellationToken.None);

        CollectionAssert.AreEqual(new[] { "DSC0001.JPG", "DSC0002.jpeg", @"sub\photo.png" },
            photos.Select(photo => photo.RelativePath).ToArray());
    }

    [TestMethod]
    [DataRow(".arw") ]
    [DataRow(".cr3") ]
    [DataRow(".cr2") ]
    [DataRow(".nef") ]
    [DataRow(".nrw") ]
    [DataRow(".raf") ]
    [DataRow(".orf") ]
    [DataRow(".rw2") ]
    [DataRow(".raw") ]
    [DataRow(".pef") ]
    [DataRow(".dng") ]
    [DataRow(".rwl") ]
    [DataRow(".3fr") ]
    [DataRow(".fff") ]
    [DataRow(".iiq") ]
    [DataRow(".srw") ]
    [DataRow(".x3f") ]
    [DataRow(".ori") ]
    [DataRow(".mfw") ]
    public void DefaultReviewExcludesRawFromEveryBrand(string extension)
    {
        using var workspace = new TestWorkspace();
        workspace.CreateFile("photo.jpg");
        workspace.CreateFile("photo" + extension);
        Assert.AreEqual("photo.jpg", FolderCatalog.Read(workspace.Root, CancellationToken.None).Single().Name);
    }

    [TestMethod]
    public void RawOnlyFolderHasNoReviewImages()
    {
        using var workspace = new TestWorkspace();
        workspace.CreateFile("DSC0001.ARW");
        workspace.CreateFile(@"sub\DSC0002.arw");

        Assert.IsEmpty(FolderCatalog.Read(workspace.Root, CancellationToken.None));
    }

    [TestMethod]
    public void LockedRawDoesNotAffectScanningSavingOrUndoingImageDecision()
    {
        using var workspace = new TestWorkspace();
        workspace.CreateFile("DSC0001.JPG");
        var rawPath = workspace.CreateFile("DSC0001.ARW");
        using var rawLock = new FileStream(rawPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var photo = FolderCatalog.Read(workspace.Root, CancellationToken.None).Single();
        var identity = PhotoIdentity.From(photo);
        var store = new ReviewStore(workspace.DatabasePath);

        Assert.IsTrue(store.SaveDecisions(workspace.Root, [new(identity, Decision.Pending, Decision.Kept)]));
        var saved = new ReviewStore(workspace.DatabasePath).Load(workspace.Root).Decisions;
        Assert.HasCount(1, saved);
        Assert.AreEqual(Decision.Kept, saved[identity]);
        Assert.IsTrue(store.SaveDecisions(workspace.Root, [new(identity, Decision.Kept, Decision.Pending)]));
        Assert.IsEmpty(new ReviewStore(workspace.DatabasePath).Load(workspace.Root).Decisions);
        Assert.AreEqual(3L, rawLock.Length);
    }

    [TestMethod]
    [DataRow(".ARW", "thumbnail")]
    [DataRow(".ARW", "fit")]
    [DataRow(".ARW", "actual")]
    [DataRow(".dng", "thumbnail")]
    [DataRow(".dng", "fit")]
    [DataRow(".dng", "actual")]
    [DataRow(".txt", "thumbnail")]
    [DataRow(".txt", "fit")]
    [DataRow(".txt", "actual")]
    public async Task DecoderRejectsUnsupportedExtensionEvenWhenContentIsDecodable(string extension, string mode)
    {
        using var workspace = new TestWorkspace();
        var photo = CreateBitmap(workspace, "photo" + extension);

        var result = await Decode(new ImageThumbnails(), photo, mode);

        Assert.IsNull(result, "Review decoders must check the extension before opening image content.");
    }

    [TestMethod]
    [DataRow("thumbnail")]
    [DataRow("fit")]
    [DataRow("actual")]
    public async Task SupportedBitmapStillDecodesWhenMatchingRawIsLocked(string mode)
    {
        using var workspace = new TestWorkspace();
        var photo = CreateBitmap(workspace, "photo.jpg");
        var rawPath = workspace.CreateFile("photo.ARW");
        using var rawLock = new FileStream(rawPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        // WIC detects BMP content; the JPG name also exercises the companion-RAW boundary.
        Assert.IsNotNull(await Decode(new ImageThumbnails(), photo, mode));
    }

    private static async Task<object?> Decode(ImageThumbnails thumbnails, PhotoFile photo, string mode) => mode switch
    {
        "thumbnail" => await thumbnails.LoadAsync(photo, 100, 100, CancellationToken.None),
        "fit" => (await thumbnails.LoadPreviewAsync(photo, 100, 100, false, CancellationToken.None))?.Image,
        "actual" => (await thumbnails.LoadPreviewAsync(photo, 100, 100, true, CancellationToken.None))?.Image,
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };

    private static PhotoFile CreateBitmap(TestWorkspace workspace, string relativePath)
    {
        // One valid 1x1 24-bit BMP, not a camera or performance fixture.
        using var data = new MemoryStream();
        using (var writer = new BinaryWriter(data, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write((ushort)0x4D42);
            writer.Write(58);
            writer.Write(0);
            writer.Write(54);
            writer.Write(40);
            writer.Write(1);
            writer.Write(1);
            writer.Write((ushort)1);
            writer.Write((ushort)24);
            writer.Write(0);
            writer.Write(4);
            writer.Write(2835);
            writer.Write(2835);
            writer.Write(0);
            writer.Write(0);
            writer.Write(new byte[] { 0x33, 0x66, 0x99, 0 });
        }
        var path = workspace.CreateFile(relativePath, data.ToArray());
        var info = new FileInfo(path);
        return new PhotoFile(relativePath, path, info.Length, info.LastWriteTimeUtc.Ticks);
    }
}
