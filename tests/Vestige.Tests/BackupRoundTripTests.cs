using Vestige.Imaging;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
public sealed class BackupRoundTripTests
{
    private sealed class Library(TestWorkspace workspace)
    {
        private string Data => Path.GetDirectoryName(workspace.DatabasePath)!;
        public ReviewStore Reviews => new(workspace.DatabasePath);
        public DevelopArchive History => new(Path.Combine(Data, "develop.db"));
        public FramePresets Presets => new(Path.Combine(Data, "frame-presets.json"));
        public ProcessedLibrary Outputs => new(Path.Combine(Data, "processed.db"));
        public ProcessedLibrarySettings Settings => new(Path.Combine(Data, "processed-settings.json"), workspace.Root);
        public VestigeBackup Backup => new(Data);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void RestoreReopensPhotoRecordsAndSafetyArchiveRecoversLocalState(bool merge)
    {
        using var photos = new TestWorkspace();
        using var source = new TestWorkspace();
        using var target = new TestWorkspace();
        var original = new Library(source);
        var local = new Library(target);
        var jpg = FramingTests.Sample(photos, "春日.jpg");
        photos.CreateFile("春日.dng"); // Catalog identity only; no RAW decoding.
        var raw = FolderCatalog.Read(photos.Root, default, includeRaw: true).Single(file => file.Name == "春日.dng");
        var position = new ReviewPosition(2, 3, ReviewFilter.All, 0, raw.Name, IncludeRaw: true);
        original.Reviews.SavePosition(photos.Root, position);
        Assert.IsTrue(original.Reviews.SaveDecisions(photos.Root, [
            new(PhotoIdentity.From(jpg), Decision.Pending, Decision.Kept),
            new(PhotoIdentity.From(raw), Decision.Pending, Decision.Rejected)]));
        string digest = FramePhoto.Load(jpg, 64).SourceDigest!;
        string key = DevelopArchive.Key(jpg.FullPath, digest);
        var session = new DevelopSession();
        session.Set(new DevelopSettings(24));
        session.Set(new DevelopSettings(36));
        session.Undo();
        original.History.Save(key, 0, session.Capture([new DevelopSettings(12)]), jpg.FullPath, digest);
        DevelopRecipe.SaveNew(Path.Combine(original.Backup.DataDirectory, "单独配方.vestige-edit"), session.Current);
        original.Presets.Save("共享", new(Title: "源库"));
        original.Presets.Save("旅行", new(Border: 9));
        string input = Path.Combine(source.Root, "调色.png"), output = Path.Combine(source.Root, "装裱.png");
        original.Outputs.Register(jpg.FullPath, input, output, ProcessedKind.Frame);
        original.Settings.SetRoot(source.Root);
        string archive = Path.Combine(source.Root, "transfer.vbackup");
        original.Backup.Create(archive);
        var contents = local.Backup.Inspect(archive);
        Assert.HasCount(6, contents.Files);
        Assert.AreEqual(3L, contents.Files.Single(file => file.Name == "review.db").Records);
        Assert.AreEqual(2L, contents.Files.Single(file => file.Name == "frame-presets.json").Records);

        var prior = new ReviewPosition(1, 2, ReviewFilter.Rejected, 0, jpg.Name);
        local.Reviews.SavePosition(photos.Root, prior);
        Assert.IsTrue(local.Reviews.SaveDecisions(photos.Root, [new(PhotoIdentity.From(jpg), Decision.Pending, Decision.Rejected)]));
        local.Presets.Save("共享", new(Title: "本机"));
        local.Settings.SetRoot(Path.Combine(target.Root, "本机"));
        var result = local.Backup.RestoreDetailed(archive, merge);

        var restored = local.Reviews.Load(photos.Root);
        Assert.AreEqual(merge ? prior : position, restored.Position);
        Assert.AreEqual(merge ? Decision.Rejected : Decision.Kept, restored.Decisions[PhotoIdentity.From(jpg)]);
        Assert.AreEqual(Decision.Rejected, restored.Decisions[PhotoIdentity.From(raw)]);
        var history = local.History.Load(key, jpg.FullPath, digest)!.State;
        Assert.AreEqual(24, history.Current.Exposure);
        Assert.AreEqual(0, history.Undo.Single().Exposure);
        Assert.AreEqual(36, history.Redo.Single().Exposure);
        Assert.AreEqual(12, history.Snapshots.Single().Exposure);
        Assert.IsFalse(File.Exists(Path.Combine(local.Backup.DataDirectory, "单独配方.vestige-edit")));
        Assert.AreEqual(merge ? "本机" : "源库", local.Presets.Get("共享").Title);
        Assert.AreEqual(9, local.Presets.Get("旅行").Border);
        Assert.AreEqual(merge ? Path.Combine(target.Root, "本机") : source.Root, local.Settings.Root);
        var index = local.Outputs.Search(null, ProcessedKind.Frame).Single();
        Assert.AreEqual(jpg.FullPath, index.SourcePath);
        Assert.AreEqual(input, index.InputPath);
        Assert.AreEqual(output, index.OutputPath);
        Assert.IsFalse(File.Exists(output));

        local.Backup.Restore(result.SafetyArchive, merge: false);
        var before = local.Reviews.Load(photos.Root);
        Assert.AreEqual(prior, before.Position);
        Assert.AreEqual(Decision.Rejected, before.Decisions.Single().Value);
        Assert.IsNull(local.History.Load(key));
        Assert.AreEqual("本机", local.Presets.Get("共享").Title);
        Assert.HasCount(1, local.Presets.Names);
        Assert.IsEmpty(local.Outputs.Search(null, null));
        Assert.AreEqual(Path.Combine(target.Root, "本机"), local.Settings.Root);
        Assert.AreEqual(digest, FramePhoto.Load(jpg, 64).SourceDigest);
        StringAssert.Contains(result.Describe(), merge ? "review.db：导入 1，冲突/保留 2" : "review.db：导入 3，替换本机 2");
        Assert.AreEqual(merge ? 2L : 0L, result.Components.Single(item => item.Name == "review.db").Conflicts);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void RestoredHistoryMustStillBeUniqueWhenMigrationIsConfirmed(bool competingHistory)
    {
        using var source = new TestWorkspace();
        using var target = new TestWorkspace();
        var original = new Library(source);
        var local = new Library(target);
        var photo = FramingTests.Sample(source);
        string digest = FramePhoto.Load(photo, 64).SourceDigest!;
        string key = DevelopArchive.Key(photo.FullPath, digest);
        var session = new DevelopSession();
        session.Set(new DevelopSettings(31));
        original.History.Save(key, 0, session.Capture([new DevelopSettings(17)]), photo.FullPath, digest);
        original.Reviews.SavePosition(source.Root, new(2, 2, ReviewFilter.All, 0, photo.Name, true));
        Assert.IsTrue(original.Reviews.SaveDecisions(source.Root, [new(PhotoIdentity.From(photo), Decision.Pending, Decision.Kept)]));
        original.Outputs.Register(photo.FullPath, Path.Combine(source.Root, "成片.png"), ProcessedKind.Develop);
        string archive = Path.Combine(source.Root, "transfer.vbackup");
        original.Backup.Create(archive);
        local.Backup.Restore(archive, merge: true);

        File.Copy(photo.FullPath, Path.Combine(target.Root, photo.Name));
        var copy = FolderCatalog.Read(target.Root, default).Single();
        Assert.AreEqual(PhotoIdentity.From(photo), PhotoIdentity.From(copy));
        string copyDigest = FramePhoto.Load(copy, 64).SourceDigest!;
        Assert.AreEqual(digest, copyDigest);
        string newKey = DevelopArchive.Key(copy.FullPath, copyDigest);
        var history = local.History;
        Assert.IsNull(history.Load(newKey, copy.FullPath, copyDigest));
        var candidate = history.FindByDigest(copyDigest).Single();
        Assert.AreEqual(photo.FullPath, candidate.SourcePath);
        Assert.AreEqual(31, history.Load(key)!.State.Current.Exposure);
        void Confirm() => history.Migrate(candidate.Key, candidate.Revision, newKey, copy.FullPath, copyDigest);

        if (competingHistory)
        {
            // A second window saves another copy while the confirmation prompt is open.
            string other = Path.Combine(target.Root, "同内容.jpg");
            File.Copy(photo.FullPath, other);
            string otherKey = DevelopArchive.Key(other, digest);
            session.Set(new DevelopSettings(62));
            local.History.Save(otherKey, 0, session.Capture([]), other, digest);
            Assert.Throws<IOException>(Confirm);
            Assert.HasCount(2, history.FindByDigest(digest));
            Assert.AreEqual(31, history.Load(key)!.State.Current.Exposure);
            Assert.AreEqual(62, history.Load(otherKey)!.State.Current.Exposure);
            Assert.IsNull(history.Load(newKey));
        }
        else
        {
            Confirm();
            Assert.IsNull(history.Load(key));
            var moved = local.History.Load(newKey, copy.FullPath, copyDigest)!.State;
            Assert.AreEqual(31, moved.Current.Exposure);
            Assert.AreEqual(17, moved.Snapshots.Single().Exposure);
            Assert.AreEqual(copy.FullPath, history.FindByDigest(digest).Single().SourcePath);
        }

        var oldReview = local.Reviews.Load(source.Root);
        Assert.IsTrue(oldReview.Position!.IncludeRaw);
        Assert.AreEqual(Decision.Kept, oldReview.Decisions[PhotoIdentity.From(photo)]);
        var newReview = local.Reviews.Load(target.Root);
        Assert.IsNull(newReview.Position);
        Assert.IsEmpty(newReview.Decisions);
        Assert.AreEqual(photo.FullPath, local.Outputs.Search(null, null).Single().SourcePath);
        Assert.AreEqual(digest, FramePhoto.Load(photo, 64).SourceDigest);
        Assert.AreEqual(digest, FramePhoto.Load(copy, 64).SourceDigest);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void LateFailureRollsBackDatabaseSettingsAndPresets(bool merge)
    {
        using var source = new TestWorkspace();
        using var target = new TestWorkspace();
        var original = new Library(source);
        var local = new Library(target);
        original.Reviews.SavePosition(source.Root, new(2, 3, ReviewFilter.All, 0, null, true));
        original.Presets.Save("导入", new());
        original.Settings.SetRoot(source.Root);
        string archive = Path.Combine(source.Root, "transfer.vbackup");
        original.Backup.Create(archive);
        local.Reviews.SavePosition(target.Root, new(1, 1, ReviewFilter.All, 0, null));
        local.Presets.Save("本机", new(Border: 6));
        var backup = new VestigeBackup(local.Backup.DataDirectory, name =>
        {
            if (name == "frame-presets.json") throw new IOException("after presets");
        });

        var error = Assert.Throws<IOException>(() => backup.Restore(archive, merge));
        Assert.AreEqual("after presets", error.Message);
        Assert.IsNull(local.Reviews.Load(source.Root).Position);
        Assert.IsNotNull(local.Reviews.Load(target.Root).Position);
        Assert.AreEqual(target.Root, local.Settings.Root);
        Assert.HasCount(1, local.Presets.Names);
        Assert.AreEqual(6, local.Presets.Get("本机").Border);
    }
}
