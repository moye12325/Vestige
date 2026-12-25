using Vestige.Library;
using Vestige.Imaging;
using Microsoft.Data.Sqlite;

namespace Vestige.Tests;

[TestClass]
public sealed class ProcessedLibraryTests
{
    [TestMethod]
    public void DestinationGroupsSourceFoldersByProcessingKindWithoutTouchingOriginals()
    {
        string root = Path.Combine(Path.GetTempPath(), "Vestige-processed", Guid.NewGuid().ToString("N"));
        string source = Path.Combine(root, "shoot-2026", "DSC01234.ARW");
        string outputRoot = Path.Combine(root, "finished");

        string develop = ProcessedLibrary.Destination(outputRoot, source, ProcessedKind.Develop, "DSC01234-ARW-调色.png", ".png");
        string frame = ProcessedLibrary.Destination(outputRoot, source, ProcessedKind.Frame, "DSC01234-ARW-装裱.jpg", ".jpg");

        Assert.AreEqual(Path.Combine(outputRoot, ProcessedLibrary.SourceFolderName(source), "调色", "DSC01234-ARW-调色.png"), develop);
        Assert.AreEqual(Path.Combine(outputRoot, ProcessedLibrary.SourceFolderName(source), "装裱", "DSC01234-ARW-装裱.jpg"), frame);
        Assert.IsFalse(Directory.Exists(outputRoot));
        Assert.IsFalse(File.Exists(source));
    }

    [TestMethod]
    public void SameNamedSourceFoldersRemainSeparatedAndRawTypeIsVisibleInOutputName()
    {
        string root = Path.Combine(Path.GetTempPath(), "Vestige-processed", Guid.NewGuid().ToString("N"));
        string firstSource = Path.Combine(root, "Card A", "DSC01234.ARW");
        string secondSource = Path.Combine(root, "Card B", "DSC01234.ARW");
        string firstFolder = ProcessedLibrary.SourceFolderName(firstSource);
        string secondFolder = ProcessedLibrary.SourceFolderName(secondSource);

        Assert.AreNotEqual(firstFolder, secondFolder);
        Assert.AreEqual("DSC01234-ARW-调色.png", ProcessedLibrary.OutputName(firstSource, ProcessedKind.Develop, "DSC01234-调色.png"));
        Assert.AreEqual("DSC01234-ARW-装裱.jpg", ProcessedLibrary.OutputName(firstSource, ProcessedKind.Frame, "DSC01234-装裱.jpg"));
        Assert.IsFalse(ProcessedLibrary.OutputName(firstSource, ProcessedKind.Develop, "DSC01234-ARW-调色.png").Contains("ARW-ARW", StringComparison.Ordinal));
    }

    [TestMethod]
    public void CatalogPersistsSourceRelationshipAndSearchesProcessedOutputs()
    {
        using var workspace = new ProcessedWorkspace();
        string source = Path.Combine(workspace.Root, "Portraits", "A001.JPG");
        string output = Path.Combine(workspace.Root, "Finished", "Portraits", "调色", "A001-调色.png");
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        File.WriteAllBytes(output, [1, 2, 3]);

        var catalog = new ProcessedLibrary(workspace.DatabasePath);
        catalog.Register(source, output, ProcessedKind.Develop);
        var reopened = new ProcessedLibrary(workspace.DatabasePath);

        var results = reopened.Search("A001", null);
        Assert.HasCount(1, results);
        Assert.AreEqual(source, results[0].SourcePath);
        Assert.AreEqual(output, results[0].OutputPath);
        Assert.AreEqual(ProcessedKind.Develop, results[0].Kind);
        Assert.HasCount(1, reopened.Search("A001", ProcessedKind.Develop));
        Assert.IsEmpty(reopened.Search("A001", ProcessedKind.Frame));
        Assert.IsEmpty(reopened.Search("missing", null));
    }

    [TestMethod]
    public void RootSettingPersistsAndRejectsBlankPaths()
    {
        using var workspace = new ProcessedWorkspace();
        var settings = new ProcessedLibrarySettings(workspace.SettingsPath, Path.Combine(workspace.Root, "Default"));
        string chosen = Path.Combine(workspace.Root, "My Finished Work");

        settings.SetRoot(chosen);

        Assert.AreEqual(Path.GetFullPath(chosen), new ProcessedLibrarySettings(workspace.SettingsPath, "ignored").Root);
        Assert.Throws<ArgumentException>(() => settings.SetRoot("  "));
    }

    [TestMethod]
    public void DerivedFrameKeepsOriginalSourceAndImmediateInputEvenAfterOriginalGoesOffline()
    {
        using var ws = new TestWorkspace();
        var library = new ProcessedLibrary(ws.DatabasePath);
        string original = ws.CreateFile("shoot/a.JPG");
        original = Path.GetFullPath(original);
        string developed = ws.CreateFile("outputs/a-调色.png");
        library.Register(original, original, developed, ProcessedKind.Develop);
        File.Delete(original);
        string framed = ws.CreateFile("outputs/a-装裱.png");
        library.Register(original, developed, framed, ProcessedKind.Frame);
        var result = library.Search(null, ProcessedKind.Frame).Single();
        Assert.AreEqual(original, result.SourcePath);
        Assert.AreEqual(Path.GetFullPath(developed), result.InputPath);
        Assert.AreEqual(original, library.ResolveSource(developed));
    }

    [TestMethod]
    public void ReplacedOutputIsNotMistakenForItsOldOriginal()
    {
        using var ws = new TestWorkspace();
        var library = new ProcessedLibrary(ws.DatabasePath);
        string unrelated = ws.CreateFile("shoot/a.JPG");
        string developed = ws.CreateFile("outputs/a.png");
        Assert.AreEqual(Path.GetFullPath(developed), library.ResolveSource(developed));
    }

    [TestMethod]
    public async Task ManagedSaveKeepsVersionsAndGroupsDevelopThenFrameUnderSameShoot()
    {
        using var ws = new TestWorkspace();
        var library = new ProcessedLibrary(ws.DatabasePath);
        var managed = new ManagedPhotoSave(library);
        string original = ws.CreateFile("shoot/a.JPG");
        string root = Path.Combine(ws.Root, "Finished");
        async Task<string> Write(string path, CancellationToken token)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllBytesAsync(path, [4, 5, 6], token);
            return path;
        }
        var first = await managed.SaveAsync(root, original, ProcessedKind.Develop, "a-调色.png", Write, default);
        var second = await managed.SaveAsync(root, original, ProcessedKind.Develop, "a-调色.png", Write, default);
        var frame = await managed.SaveAsync(root, first.Path, ProcessedKind.Frame, "a-调色-装裱.png", Write, default);
        Assert.AreNotEqual(first.Path, second.Path);
        Assert.IsTrue(File.Exists(first.Path));
        Assert.IsTrue(File.Exists(second.Path));
        Assert.AreEqual(Path.GetDirectoryName(Path.GetDirectoryName(first.Path)), Path.GetDirectoryName(Path.GetDirectoryName(frame.Path)));
        var frameRecord = library.Search(null, ProcessedKind.Frame).Single();
        Assert.AreEqual(Path.GetFullPath(original), frameRecord.SourcePath);
        Assert.AreEqual(Path.GetFullPath(first.Path), frameRecord.InputPath);
        Assert.HasCount(3, library.Search(null, null));
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, File.ReadAllBytes(original));
    }

    [TestMethod]
    public async Task FailedOrCancelledSaveDoesNotRegisterASuccess()
    {
        using var ws = new TestWorkspace();
        var library = new ProcessedLibrary(ws.DatabasePath);
        var managed = new ManagedPhotoSave(library);
        string original = ws.CreateFile("shoot/a.JPG");
        await Assert.ThrowsAsync<IOException>(() => managed.SaveAsync(ws.Root, original, ProcessedKind.Develop, "a.png",
            (_, _) => throw new IOException("write failed"), default));
        await Assert.ThrowsAsync<OperationCanceledException>(() => managed.SaveAsync(ws.Root, original, ProcessedKind.Develop, "a.png",
            (_, _) => throw new AssertFailedException("Should not write"), new CancellationToken(true)));
        Assert.IsEmpty(library.Search(null, null));
    }

    [TestMethod]
    public async Task IndexFailureAfterWriteReportsSavedPathAndWarningWithoutDeletingOutput()
    {
        using var ws = new TestWorkspace();
        string blockedDb = ws.CreateFile("blocked");
        var managed = new ManagedPhotoSave(new ProcessedLibrary(Path.Combine(ws.Root, "index.db")),
            (_, _, _, _) => throw new IOException("index unavailable"));
        string original = ws.CreateFile("shoot/a.JPG");
        var saved = await managed.SaveAsync(Path.Combine(ws.Root, "Finished"), original, ProcessedKind.Frame, "a.png", (path, _) =>
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, [4]);
            return Task.FromResult(path);
        }, default);
        Assert.IsTrue(File.Exists(saved.Path));
        Assert.IsFalse(string.IsNullOrWhiteSpace(saved.Warning));
    }

    [TestMethod]
    public void SearchTreatsWildcardsLiterallyAndRetainsMissingOutputHistory()
    {
        using var ws = new TestWorkspace();
        var library = new ProcessedLibrary(ws.DatabasePath);
        string source = ws.CreateFile("shoot/100%_a.JPG");
        string output = ws.CreateFile("output/a.png");
        library.Register(source, output, ProcessedKind.Develop);
        File.Delete(output);
        Assert.HasCount(1, library.Search("100%_a", null));
        Assert.IsEmpty(library.Search("100%_b", null));
        Assert.IsEmpty(library.Search("100xxa", null));
        Assert.HasCount(1, library.Search(null, null));
    }

    [TestMethod]
    public void ExistingCatalogWithoutInputPathIsMigratedAndKeepsHistory()
    {
        using var ws = new ProcessedWorkspace();
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = ws.DatabasePath, Pooling = false }.ToString()))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = """
                CREATE TABLE processed_outputs (
                    id INTEGER PRIMARY KEY,
                    source_path TEXT NOT NULL,
                    output_path TEXT NOT NULL UNIQUE,
                    kind INTEGER NOT NULL CHECK(kind IN (0, 1)),
                    created_at TEXT NOT NULL
                );
                INSERT INTO processed_outputs(source_path, output_path, kind, created_at)
                VALUES ('C:/shoot/a.JPG', 'C:/finished/a.png', 0, '2026-12-17T10:00:00.0000000+00:00');
                """;
            command.ExecuteNonQuery();
        }

        var results = new ProcessedLibrary(ws.DatabasePath).Search("a.JPG", null);

        Assert.HasCount(1, results);
        Assert.AreEqual("C:/shoot/a.JPG", results[0].SourcePath);
        Assert.AreEqual("C:/finished/a.png", results[0].InputPath);
    }

    [TestMethod]
    public void FramePreflightUsesOriginalShootForDevelopedInput()
    {
        using var ws = new TestWorkspace();
        var library = new ProcessedLibrary(ws.DatabasePath);
        string source = ws.CreateFile("shoot/a.JPG");
        string developed = ws.CreateFile("finished/a-调色.png");
        library.Register(source, source, developed, ProcessedKind.Develop);
        var info = new FileInfo(developed);
        var photo = new PhotoFile(info.Name, info.FullName, info.Length, info.LastWriteTimeUtc.Ticks);
        string root = Path.Combine(ws.Root, "Finished");
        string expected = ProcessedLibrary.Destination(root, source, ProcessedKind.Frame, "a-调色-装裱.png", ".png");
        Assert.AreEqual(expected, FrameExport.ManagedDestination(photo, root, library: library));
        Directory.CreateDirectory(Path.GetDirectoryName(expected)!);
        File.WriteAllBytes(expected, [7]);
        Assert.Contains(expected, FrameExport.ManagedConflicts([photo], root, library: library));
    }

    [TestMethod]
    public void FramePreflightChecksPhotoStemsWithinEachDestinationFolder()
    {
        using var ws = new TestWorkspace();
        var library = new ProcessedLibrary(ws.DatabasePath);
        var photos = new[] { @"A\IMG_01.JPG", @"B\IMG_01.JPG", @"A\two.jpg", @"A\same.jpg", @"A\same.JPEG" }
            .Select(name => FramingTests.Sample(ws, name)).ToArray();
        string root = Path.Combine(ws.Root, "output");
        string Target(int index) => FrameExport.ManagedDestination(photos[index], root, library: library);
        Directory.CreateDirectory(Path.GetDirectoryName(Target(0))!);
        File.WriteAllBytes(Path.ChangeExtension(Target(0), ".JPEG"), [1]);
        File.WriteAllBytes(Path.ChangeExtension(Target(2), ".dNg"), [2]);
        Directory.CreateDirectory(Path.GetDirectoryName(Target(1))!);
        File.WriteAllText(Path.ChangeExtension(Target(1), ".txt"), "notes");
        Assert.AreEqual(Target(3), Target(4));
        CollectionAssert.AreEquivalent(new[] { Target(0), Target(2), Target(3) },
            FrameExport.ManagedConflicts(photos, root, library: library).ToArray());
    }

    private sealed class ProcessedWorkspace : IDisposable
    {
        internal string Root { get; } = Path.Combine(Path.GetTempPath(), "Vestige-ProcessedTests", Guid.NewGuid().ToString("N"));
        internal string DatabasePath => Path.Combine(Root, "processed.db");
        internal string SettingsPath => Path.Combine(Root, "settings.json");
        internal ProcessedWorkspace() => Directory.CreateDirectory(Root);
        public void Dispose() => Directory.Delete(Root, recursive: true);
    }
}
