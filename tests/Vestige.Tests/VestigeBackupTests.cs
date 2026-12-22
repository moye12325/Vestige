using Vestige.Imaging;
using Vestige.Library;
using Microsoft.Data.Sqlite;

namespace Vestige.Tests;

[TestClass]
public sealed class VestigeBackupTests
{
    [TestMethod]
    public void BackupShowsAllComponentsAndMergeKeepsLocalConflicts()
    {
        using var sourceWs = new BackupWorkspace();
        using var targetWs = new BackupWorkspace();
        string sourceDir = Path.Combine(sourceWs.Root, "data");
        string targetDir = Path.Combine(targetWs.Root, "data");
        Directory.CreateDirectory(sourceDir);
        Directory.CreateDirectory(targetDir);
        string archivePath = Path.Combine(sourceWs.Root, "transfer.vbackup");

        var sourceReview = new ReviewStore(Path.Combine(sourceDir, "review.db"));
        sourceReview.SavePosition("shoot", new(2, 3, ReviewFilter.All, 1, "source.jpg", true));
        sourceReview.SaveDecisions("shoot", [new(new("same.jpg", 100, 200), Decision.Pending, Decision.Kept),
            new(new("import.jpg", 101, 201), Decision.Pending, Decision.Rejected)]);
        var sourceProcessed = new ProcessedLibrary(Path.Combine(sourceDir, "processed.db"));
        sourceProcessed.Register("source.jpg", "same-output.png", ProcessedKind.Develop);
        sourceProcessed.Register("source.jpg", "import-output.png", ProcessedKind.Frame);
        File.WriteAllText(Path.Combine(sourceDir, "frame-presets.json"), "{\"shared\":{\"from\":\"backup\"},\"travel\":{\"from\":\"backup\"}}");
        File.WriteAllText(Path.Combine(sourceDir, "photoshop.path"), "backup-photoshop.exe");
        File.WriteAllText(Path.Combine(sourceDir, "processed-settings.json"), "{\"Version\":1,\"Root\":\"backup-output\"}");

        var backup = new VestigeBackup(sourceDir);
        backup.Create(archivePath);
        var contents = backup.Inspect(archivePath);
        Assert.HasCount(6, contents.Files);
        Assert.IsTrue(contents.Files.Any(file => file.Name == "review.db" && file.Records == 3));
        Assert.IsTrue(contents.Files.Any(file => file.Name == "develop.db"));

        var targetReview = new ReviewStore(Path.Combine(targetDir, "review.db"));
        targetReview.SavePosition("shoot", new(4, 5, ReviewFilter.Kept, 3, "local.jpg", false));
        targetReview.SaveDecisions("shoot", [new(new("same.jpg", 100, 200), Decision.Pending, Decision.Rejected),
            new(new("local.jpg", 102, 202), Decision.Pending, Decision.Kept)]);
        var targetProcessed = new ProcessedLibrary(Path.Combine(targetDir, "processed.db"));
        targetProcessed.Register("local.jpg", "same-output.png", ProcessedKind.Frame);
        var presets = "{\"shared\":{\"from\":\"local\"},\"local\":{\"from\":\"local\"}}";
        File.WriteAllText(Path.Combine(targetDir, "frame-presets.json"), presets);
        File.WriteAllText(Path.Combine(targetDir, "photoshop.path"), "local-photoshop.exe");

        string safety = new VestigeBackup(targetDir).Restore(archivePath, merge: true);

        Assert.IsTrue(File.Exists(safety));
        var snapshot = targetReview.Load("shoot");
        Assert.AreEqual("local.jpg", snapshot.Position!.Image);
        Assert.IsFalse(snapshot.Position.IncludeRaw);
        Assert.AreEqual(Decision.Rejected, snapshot.Decisions[new("same.jpg", 100, 200)]);
        Assert.AreEqual(Decision.Rejected, snapshot.Decisions[new("import.jpg", 101, 201)]);
        Assert.AreEqual(Decision.Kept, snapshot.Decisions[new("local.jpg", 102, 202)]);
        Assert.HasCount(2, targetProcessed.Search(null, null));
        var mergedPresets = File.ReadAllText(Path.Combine(targetDir, "frame-presets.json"));
        StringAssert.Contains(mergedPresets, "travel");
        StringAssert.Contains(mergedPresets, "shared");
        Assert.IsFalse(mergedPresets.Contains("backup", StringComparison.Ordinal));
        Assert.AreEqual("local-photoshop.exe", File.ReadAllText(Path.Combine(targetDir, "photoshop.path")));
    }

    [TestMethod]
    public void ExportReportsStagesAndCleansUpWhenCancelled()
    {
        using var ws = new BackupWorkspace();
        string data = Path.Combine(ws.Root, "data");
        Directory.CreateDirectory(data);
        new ReviewStore(Path.Combine(data, "review.db")).SavePosition("shoot", new(2, 2, ReviewFilter.All, 0, null));
        string archive = Path.Combine(ws.Root, "cancelled.vbackup");
        using var request = new CancellationTokenSource();
        var progress = new List<VestigeBackup.Progress>();
        Assert.Throws<OperationCanceledException>(() => new VestigeBackup(data).Create(archive, request.Token, item =>
        {
            progress.Add(item);
            if (item.Completed >= 1) request.Cancel();
        }));
        Assert.IsFalse(File.Exists(archive));
        Assert.IsTrue(progress.Any(item => item.Operation == "导出" && item.Phase == "复制数据"));
    }

    [TestMethod]
    public void DetailedRestoreReportsPerComponentResults()
    {
        using var sourceWs = new BackupWorkspace();
        using var targetWs = new BackupWorkspace();
        string sourceDir = Path.Combine(sourceWs.Root, "data"), targetDir = Path.Combine(targetWs.Root, "data");
        Directory.CreateDirectory(sourceDir); Directory.CreateDirectory(targetDir);
        new ReviewStore(Path.Combine(sourceDir, "review.db")).SavePosition("backup", new(2, 2, ReviewFilter.All, 0, null));
        new ReviewStore(Path.Combine(targetDir, "review.db")).SavePosition("local", new(3, 3, ReviewFilter.All, 0, null));
        string archive = Path.Combine(sourceWs.Root, "transfer.vbackup");
        new VestigeBackup(sourceDir).Create(archive);

        var result = new VestigeBackup(targetDir).RestoreDetailed(archive, merge: true);

        Assert.IsTrue(File.Exists(result.SafetyArchive));
        Assert.HasCount(6, result.Components);
        Assert.IsTrue(result.Components.Any(item => item.Name == "review.db" && item.Added > 0));
        StringAssert.Contains(result.Describe(), "review.db");
    }

    [TestMethod]
    public void MergeRestoresDevelopHistoryByPathAndDigestWithoutCollapsingEqualContent()
    {
        using var sourceWs = new BackupWorkspace();
        using var targetWs = new BackupWorkspace();
        string sourceDir = Path.Combine(sourceWs.Root, "data"), targetDir = Path.Combine(targetWs.Root, "data");
        Directory.CreateDirectory(sourceDir);
        Directory.CreateDirectory(targetDir);
        string photoDir = Path.Combine(sourceWs.Root, "photos");
        Directory.CreateDirectory(photoDir);
        string firstPhoto = Path.Combine(photoDir, "first.jpg");
        string secondPhoto = Path.Combine(photoDir, "second.jpg");
        const string digest = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
        var sourceArchive = new DevelopArchive(Path.Combine(sourceDir, "develop.db"));
        var first = new DevelopSession();
        first.Set(new DevelopSettings(31));
        var second = new DevelopSession();
        second.Set(new DevelopSettings(62));
        sourceArchive.Save(DevelopArchive.Key(firstPhoto, digest), 0, first.Capture([]), firstPhoto, digest);
        sourceArchive.Save(DevelopArchive.Key(secondPhoto, digest), 0, second.Capture([]), secondPhoto, digest);
        string archive = Path.Combine(sourceWs.Root, "transfer.vbackup");
        new VestigeBackup(sourceDir).Create(archive);

        var localArchive = new DevelopArchive(Path.Combine(targetDir, "develop.db"));
        var localFirst = new DevelopSession();
        localFirst.Set(new DevelopSettings(88));
        localArchive.Save(DevelopArchive.Key(firstPhoto, digest), 0, localFirst.Capture([]), firstPhoto, digest);

        var result = new VestigeBackup(targetDir).RestoreDetailed(archive, merge: true);
        var restoredArchive = new DevelopArchive(Path.Combine(targetDir, "develop.db"));

        Assert.AreEqual(88, restoredArchive.Load(DevelopArchive.Key(firstPhoto, digest), firstPhoto, digest)!.State.Current.Exposure,
            "An exact path+digest conflict should retain the local edit history.");
        Assert.AreEqual(62, restoredArchive.Load(DevelopArchive.Key(secondPhoto, digest), secondPhoto, digest)!.State.Current.Exposure,
            "Identical content at a different path must remain a distinct history entry.");
        var component = result.Components.Single(item => item.Name == "develop.db");
        Assert.AreEqual(1L, component.Added);
        Assert.AreEqual(1L, component.Conflicts);
    }

    [TestMethod]
    public void ReplaceRestoresTheBackupSnapshotAndRejectsModifiedArchive()
    {
        using var sourceWs = new BackupWorkspace();
        using var targetWs = new BackupWorkspace();
        string sourceDir = Path.Combine(sourceWs.Root, "data"), targetDir = Path.Combine(targetWs.Root, "data");
        Directory.CreateDirectory(sourceDir); Directory.CreateDirectory(targetDir);
        new ReviewStore(Path.Combine(sourceDir, "review.db")).SavePosition("backup", new(2, 2, ReviewFilter.All, 0, null));
        new ReviewStore(Path.Combine(targetDir, "review.db")).SavePosition("local", new(3, 3, ReviewFilter.All, 0, null));
        string archive = Path.Combine(sourceWs.Root, "transfer.vbackup");
        new VestigeBackup(sourceDir).Create(archive);
        string safety = new VestigeBackup(targetDir).Restore(archive, merge: false);
        Assert.IsTrue(File.Exists(safety));
        var restored = new ReviewStore(Path.Combine(targetDir, "review.db"));
        Assert.IsNotNull(restored.Load("backup").Position);
        Assert.IsNull(restored.Load("local").Position);

        using (var file = new FileStream(archive, FileMode.Open, FileAccess.ReadWrite))
        { file.Position = file.Length - 1; file.WriteByte(0xFF); }
        Assert.Throws<InvalidDataException>(() => new VestigeBackup(targetDir).Inspect(archive));
    }

    [TestMethod]
    public void FailedRestoreRollsBackAlreadyAppliedComponents()
    {
        using var sourceWs = new BackupWorkspace();
        using var targetWs = new BackupWorkspace();
        string sourceDir = Path.Combine(sourceWs.Root, "data"), targetDir = Path.Combine(targetWs.Root, "data");
        Directory.CreateDirectory(sourceDir); Directory.CreateDirectory(targetDir);
        new ReviewStore(Path.Combine(sourceDir, "review.db")).SavePosition("backup", new(2, 2, ReviewFilter.All, 0, null));
        new ReviewStore(Path.Combine(targetDir, "review.db")).SavePosition("local", new(3, 3, ReviewFilter.All, 0, null));
        string archive = Path.Combine(sourceWs.Root, "transfer.vbackup");
        new VestigeBackup(sourceDir).Create(archive);
        var restoring = new VestigeBackup(targetDir, name =>
        {
            if (name == "review.db") throw new IOException("injected publication failure");
        });

        Assert.Throws<IOException>(() => restoring.Restore(archive, merge: false));
        var restored = new ReviewStore(Path.Combine(targetDir, "review.db"));
        Assert.IsNull(restored.Load("backup").Position);
        Assert.IsNotNull(restored.Load("local").Position);
    }

    private sealed class BackupWorkspace : IDisposable
    {
        internal string Root { get; } = Path.Combine(Path.GetTempPath(), "Vestige.Backup.Tests", Guid.NewGuid().ToString("N"));
        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            for (int attempt = 0; attempt < 10 && Directory.Exists(Root); attempt++)
            {
                try { Directory.Delete(Root, recursive: true); }
                catch (IOException) when (attempt < 9) { GC.Collect(); GC.WaitForPendingFinalizers(); Thread.Sleep(50); }
            }
            if (Directory.Exists(Root)) throw new IOException("备份测试目录仍被占用。");
        }
    }

}
