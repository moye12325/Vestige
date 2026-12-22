using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
public sealed class FolderCatalogTests
{
    private readonly TestWorkspace workspace = new();

    [TestCleanup]
    public void Cleanup() => workspace.Dispose();

    [TestMethod]
    public void ScansSupportedFormatsRecursivelyInRelativePathOrder()
    {
        string[] expected = ["a.JPG", @"nested\a.tiff", @"nested\b.PNG", "z.jpeg"];
        foreach (var path in expected.Reverse())
            workspace.CreateFile(path);
        foreach (var path in new[] { "notes.txt", "raw.ARW", "image.webp", "image.jpg.txt" })
            workspace.CreateFile(path);

        var photos = FolderCatalog.Read(workspace.Root, CancellationToken.None);

        CollectionAssert.AreEqual(expected, photos.Select(photo => photo.RelativePath).ToArray());
    }

    [TestMethod]
    public void ExcludesRawByDefault()
    {
        workspace.CreateFile("photo.jpg");
        workspace.CreateFile("photo.cr3");

        var photos = FolderCatalog.Read(workspace.Root, CancellationToken.None);

        CollectionAssert.AreEqual(new[] { "photo.jpg" },
            photos.Select(photo => photo.RelativePath).ToArray());
    }

    [TestMethod]
    [DataRow("arw")]
    [DataRow("CR3")]
    [DataRow("nef")]
    [DataRow("raf")]
    [DataRow("orf")]
    [DataRow("rw2")]
    [DataRow("pef")]
    [DataRow("dng")]
    public void IncludesRawWhenEnabled(string extension)
    {
        workspace.CreateFile("a.jpg");
        workspace.CreateFile($@"nested\photo.{extension}");
        workspace.CreateFile("notes.txt");
        workspace.CreateFile("unsupported.webp");

        var photos = FolderCatalog.Read(workspace.Root, CancellationToken.None, includeRaw: true);

        CollectionAssert.AreEqual(new[] { "a.jpg", $@"nested\photo.{extension}" },
            photos.Select(photo => photo.RelativePath).ToArray());
    }

    [TestMethod]
    public void ExplicitlyDisablingRawExcludesRawAndKeepsOtherImages()
    {
        workspace.CreateFile("photo.png");
        workspace.CreateFile("photo.ARW");

        CollectionAssert.AreEqual(new[] { "photo.png" },
            FolderCatalog.Read(workspace.Root, CancellationToken.None, includeRaw: false)
                .Select(photo => photo.RelativePath).ToArray());
    }

    [TestMethod]
    public void IncludesRawOnlyWhenEnabled()
    {
        workspace.CreateFile("photo.nef");

        Assert.IsEmpty(FolderCatalog.Read(workspace.Root, CancellationToken.None));
        CollectionAssert.AreEqual(new[] { "photo.nef" },
            FolderCatalog.Read(workspace.Root, CancellationToken.None, includeRaw: true)
                .Select(photo => photo.RelativePath).ToArray());
    }

    [TestMethod]
    public void PairHintsUseOnlyLocalNamesEvenWhenRawIsHiddenAndLocked()
    {
        workspace.CreateFile(@"a\photo.jpg");
        workspace.CreateFile(@"b\photo.jpg");
        using var locked = File.Open(workspace.CreateFile(@"a\PHOTO.ArW"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var pairs = new RawPairIndex();

        var photos = FolderCatalog.Read(workspace.Root, CancellationToken.None, pairs: pairs);

        Assert.HasCount(2, photos);
        Assert.AreEqual(1, pairs.RawCount);
        Assert.AreEqual("配对 RAW：PHOTO.ArW", pairs.Describe(photos[0]));
        Assert.AreEqual("无 RAW", pairs.Describe(photos[1]));
    }

    [TestMethod]
    [DataRow("photo.jpeg")]
    [DataRow("photo.nef")]
    public void PairHintsNeverChooseAmongMultipleCandidates(string extra)
    {
        workspace.CreateFile("photo.jpg");
        workspace.CreateFile("photo.arw");
        workspace.CreateFile(extra);
        var pairs = new RawPairIndex();
        var photos = FolderCatalog.Read(workspace.Root, CancellationToken.None, includeRaw: true, pairs: pairs);

        Assert.AreEqual("RAW 配对不明确", pairs.Describe(photos.Single(p => p.Name == "photo.jpg")));
        Assert.AreEqual("RAW 原片", pairs.Describe(photos.Single(p => p.Name == "photo.arw")));
    }

    private sealed class CancelOnProgress(CancellationTokenSource scan) : IProgress<int>
    {
        public int Checked { get; private set; }
        public void Report(int value) { Checked = value; scan.Cancel(); }
    }

    [TestMethod]
    public void ScanCanBeCancelledFromProgressEvenWithoutSupportedPhotos()
    {
        for (int i = 0; i < 300; i++) workspace.CreateFile($"{i}.txt");
        using var cancellation = new CancellationTokenSource();
        var progress = new CancelOnProgress(cancellation);

        Assert.ThrowsExactly<OperationCanceledException>(() =>
            FolderCatalog.Read(workspace.Root, cancellation.Token, progress: progress));
        Assert.IsTrue(progress.Checked is > 0 and < 300);
    }

    [TestMethod]
    public void ReportsFullPathSizeAndUtcModificationTime()
    {
        var path = workspace.CreateFile(@"旅行\照片.jpg", [1, 2, 3, 4, 5]);
        File.SetLastWriteTimeUtc(path, new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc));
        var expectedTicks = File.GetLastWriteTimeUtc(path).Ticks;

        var photos = FolderCatalog.Read(workspace.Root, CancellationToken.None);

        Assert.HasCount(1, photos);
        Assert.AreEqual(path, photos[0].FullPath);
        Assert.AreEqual(@"旅行\照片.jpg", photos[0].RelativePath);
        Assert.AreEqual("照片.jpg", photos[0].Name);
        Assert.AreEqual(5L, photos[0].Length);
        Assert.AreEqual(expectedTicks, photos[0].ModifiedTicks);
        Assert.AreEqual(new PhotoIdentity(@"旅行\照片.jpg", 5, expectedTicks), PhotoIdentity.From(photos[0]));
    }

    [TestMethod]
    public void SameFilenameInDifferentDirectoriesRemainsDistinct()
    {
        workspace.CreateFile(@"a\photo.jpg");
        workspace.CreateFile(@"b\photo.jpg");

        var photos = FolderCatalog.Read(workspace.Root, CancellationToken.None);

        Assert.HasCount(2, photos);
        Assert.AreNotEqual(PhotoIdentity.From(photos[0]), PhotoIdentity.From(photos[1]));
    }

    [TestMethod]
    public void EmptyDirectoryReturnsNoPhotos()
    {
        Assert.IsEmpty(FolderCatalog.Read(workspace.Root, CancellationToken.None));
    }

    [TestMethod]
    public void MissingDirectoryThrowsDirectoryNotFound()
    {
        Assert.ThrowsExactly<DirectoryNotFoundException>(() =>
            FolderCatalog.Read(Path.Combine(workspace.Root, "missing"), CancellationToken.None));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void PreCanceledScanThrowsEvenWhenDirectoryHasNoFiles(bool hasFile)
    {
        if (hasFile)
            workspace.CreateFile("photo.jpg");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.ThrowsExactly<OperationCanceledException>(() =>
            FolderCatalog.Read(workspace.Root, cancellation.Token));
    }

    [TestMethod]
    public void SkipsDirectoryJunctionsToOtherPhotoFolders()
    {
        workspace.CreateFile("photo.jpg");
        using var target = new TestWorkspace();
        target.CreateFile("outside.jpg");
        var link = Path.Combine(workspace.Root, "linked");
        try
        {
            // A local NTFS junction avoids requiring the symbolic-link privilege.
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "powershell.exe",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                ArgumentList = { "-NoProfile", "-NonInteractive", "-Command",
                    "New-Item -ItemType Junction -Path $env:VESTIGE_TEST_LINK -Target $env:VESTIGE_TEST_TARGET -ErrorAction Stop | Out-Null" },
                Environment = { ["VESTIGE_TEST_LINK"] = link, ["VESTIGE_TEST_TARGET"] = target.Root }
            })!;
            Assert.IsTrue(process.WaitForExit(10000), "Junction creation timed out.");
            Assert.AreEqual(0, process.ExitCode, process.StandardError.ReadToEnd());
            Assert.IsTrue(File.GetAttributes(link).HasFlag(FileAttributes.ReparsePoint));

            var photos = FolderCatalog.Read(workspace.Root, CancellationToken.None);

            Assert.HasCount(1, photos);
            Assert.AreEqual("photo.jpg", photos[0].RelativePath);
        }
        finally
        {
            if (Directory.Exists(link))
                Directory.Delete(link);
        }
    }
}
