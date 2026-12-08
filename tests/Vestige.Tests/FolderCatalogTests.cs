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
