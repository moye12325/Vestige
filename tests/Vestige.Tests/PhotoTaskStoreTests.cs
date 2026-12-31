using Vestige.Library;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class PhotoTaskStoreTests
{
    [TestMethod]
    public void SavesAtomicallyAndLoadsOnlyPendingTasks()
    {
        using var ws = new TestWorkspace();
        var store = new PhotoTaskStore(Path.Combine(ws.Root, "tasks"));
        var now = DateTimeOffset.UtcNow;
        var pending = new PhotoTaskRecord("pending", "批量调色", ws.Root, "payload", now, now,
            [new("a.jpg", Path.Combine(ws.Root, "a.jpg"), 1, 2, "pending")]);
        var done = new PhotoTaskRecord("done", "批量装裱", ws.Root, "payload", now, now,
            [new("b.jpg", Path.Combine(ws.Root, "b.jpg"), 1, 2, "succeeded", "b.png")]);

        store.Save(pending);
        store.Save(done);

        var loaded = store.LoadPending();
        Assert.HasCount(1, loaded);
        Assert.AreEqual("pending", loaded[0].Id);
        Assert.IsTrue(File.Exists(Path.Combine(store.DirectoryPath, "pending.json")));
    }

    [TestMethod]
    public void CorruptTaskDoesNotPreventOtherTasksFromLoading()
    {
        using var ws = new TestWorkspace();
        string root = Path.Combine(ws.Root, "tasks");
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "broken.json"), "not json");
        var now = DateTimeOffset.UtcNow;
        File.WriteAllText(Path.Combine(root, "good.json"), System.Text.Json.JsonSerializer.Serialize(
            new PhotoTaskRecord("good", "导出", null, "", now, now,
                [new("a.jpg", "a.jpg", 1, 1, "failed")])));

        var loaded = new PhotoTaskStore(root).LoadPending();
        Assert.HasCount(1, loaded);
        Assert.AreEqual("good", loaded[0].Id);
    }

    [TestMethod]
    public void UpdatingTaskPreservesOriginalCreationTime()
    {
        using var ws = new TestWorkspace();
        var store = new PhotoTaskStore(Path.Combine(ws.Root, "tasks"));
        DateTimeOffset created = DateTimeOffset.UtcNow.AddMinutes(-2);
        var item = new PhotoTaskItem("a.jpg", Path.Combine(ws.Root, "a.jpg"), 1, 2, "pending");
        store.Save(new("task", "导出", ws.Root, "payload", created, created, [item]));

        DateTimeOffset updated = DateTimeOffset.UtcNow;
        store.Save(new("task", "导出", ws.Root, "payload", updated, updated, [item with { Status = "succeeded" }]));

        var saved = store.LoadPending();
        Assert.IsEmpty(saved);
        using var input = File.OpenRead(Path.Combine(store.DirectoryPath, "task.json"));
        var record = System.Text.Json.JsonSerializer.Deserialize<PhotoTaskRecord>(input,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        Assert.IsNotNull(record);
        Assert.AreEqual(created, record.CreatedAt);
        Assert.AreEqual(updated, record.UpdatedAt);
    }

    [TestMethod]
    public async Task RecoveryRebuildsCompletedItemsAndSkipsChangedSources()
    {
        using var ws = new TestWorkspace();
        string completedPath = Path.Combine(ws.Root, "done.jpg");
        string pendingPath = Path.Combine(ws.Root, "changed.jpg");
        File.WriteAllText(completedPath, "completed");
        File.WriteAllText(pendingPath, "original");
        var completedInfo = new FileInfo(completedPath);
        var pendingInfo = new FileInfo(pendingPath);
        var now = DateTimeOffset.UtcNow;
        var task = new PhotoTaskRecord("recover", "导出", ws.Root, "payload", now, now,
        [
            new("done.jpg", completedPath, completedInfo.Length, completedInfo.LastWriteTimeUtc.Ticks,
                "succeeded", Path.Combine(ws.Root, "done.png")),
            new("changed.jpg", pendingPath, pendingInfo.Length, pendingInfo.LastWriteTimeUtc.Ticks, "pending")
        ]);
        File.WriteAllText(pendingPath, "changed size after task interruption");
        int processed = 0;

        PhotoBatch batch = PhotoTaskRecovery.Rebuild(task, (file, _, _) =>
        {
            processed++;
            return Task.FromResult(new BatchOutput(file.Name + ".png"));
        });
        await batch.RunAsync(default, (_, _, _) => { });
        PhotoTaskRecord updated = PhotoTaskRecovery.Capture(task, batch);

        Assert.AreEqual(0, processed);
        Assert.AreEqual(1, batch.Succeeded);
        Assert.AreEqual(1, batch.Skipped);
        Assert.AreEqual(0, batch.Failed, "Skipped source diagnostics are not failures.");
        Assert.AreEqual(0, batch.Pending);
        Assert.AreEqual(2, batch.GetSummary("导出", false).Total);
        StringAssert.Contains(batch.Summary(false, false), "跳过 1 张");
        Assert.IsFalse(batch.Summary(false, false).Contains("冲突", StringComparison.Ordinal));
        StringAssert.Contains(updated.Items.Single(item => item.FullPath == pendingPath).Error!, "发生变化");
        Assert.AreEqual(Path.Combine(ws.Root, "done.png"), updated.Items.Single(item => item.FullPath == completedPath).OutputPath);
    }

    [TestMethod]
    public void RecoveryLabelsDistinguishBatchesWithoutExposingSerializedPayload()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        PhotoTaskRecord Task(string name, string output) => new("id", "批量装裱导出", output,
            "sensitive-recipe-payload", now, now,
            [new(name, Path.Combine("C:\\photos", name), 12, 34, "pending")]);

        string portrait = PhotoTaskRecoveryWindow.Describe(Task("portrait.jpg", "C:\\export\\gallery-a"));
        string landscape = PhotoTaskRecoveryWindow.Describe(Task("landscape.jpg", "C:\\export\\gallery-b"));

        Assert.AreNotEqual(portrait, landscape);
        Assert.IsFalse(portrait.Contains("sensitive-recipe-payload", StringComparison.Ordinal));
        StringAssert.Contains(portrait, "portrait.jpg");
        StringAssert.Contains(portrait, "gallery-a");
    }

    [TestMethod]
    public async Task TaskFingerprintDetectsContentChangesWithIdenticalLengthAndTimestamp()
    {
        using var ws = new TestWorkspace();
        string path = ws.CreateFile("source.jpg");
        DateTime modified = File.GetLastWriteTimeUtc(path);
        string before = await PhotoTaskFingerprint.ComputeAsync(path, CancellationToken.None);
        File.WriteAllBytes(path, [7, 6, 5]);
        File.SetLastWriteTimeUtc(path, modified);

        string after = await PhotoTaskFingerprint.ComputeAsync(path, CancellationToken.None);

        Assert.AreNotEqual(before, after);
        Assert.AreEqual(3L, new FileInfo(path).Length);
        Assert.AreEqual(modified.Ticks, File.GetLastWriteTimeUtc(path).Ticks);
    }

    [TestMethod]
    public async Task ResumedTaskRejectsChangedSourceEvenWhenMetadataMatches()
    {
        using var ws = new TestWorkspace();
        string path = ws.CreateFile("source.jpg");
        var info = new FileInfo(path);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string digest = await PhotoTaskFingerprint.ComputeAsync(path, CancellationToken.None);
        var task = new PhotoTaskRecord("resume", "批量调色同步", null,
            System.Text.Json.JsonSerializer.Serialize(new
            {
                Sync = true,
                Groups = (int)SyncGroup.Tones,
                Jpeg = false,
                Settings = Convert.ToBase64String(DevelopRecipe.Encode(new DevelopSettings())),
                Source = path
            }), now, now,
            [new("source.jpg", path, info.Length, info.LastWriteTimeUtc.Ticks, "pending", SourceDigest: digest)]);
        File.WriteAllBytes(path, [7, 6, 5]);
        File.SetLastWriteTimeUtc(path, new DateTime(info.LastWriteTimeUtc.Ticks, DateTimeKind.Utc));
        var store = new PhotoTaskStore(Path.Combine(ws.Root, "tasks"));
        store.Save(task);

        PhotoBatch resumed = await PhotoTaskRecovery.ResumeAsync(task, store, _ => { }, CancellationToken.None);

        Assert.AreEqual(0, resumed.Succeeded);
        Assert.AreEqual(1, resumed.Failed);
        StringAssert.Contains(resumed.Rows.Single(), "内容在任务中断后发生变化");
    }

    [TestMethod]
    public async Task LegacyDevelopRecoveryDoesNotCreditOccupiedReservationOrChangeTask()
    {
        using var ws = new TestWorkspace();
        string source = ws.CreateFile("shoot/source.jpg");
        string output = ws.CreateFile("Finished/source-调色.png");
        string digest = await PhotoTaskFingerprint.ComputeAsync(source, CancellationToken.None);
        var info = new FileInfo(source);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        var library = new ProcessedLibrary(ws.DatabasePath);
        var task = new PhotoTaskRecord("published", "批量调色导出", Path.Combine(ws.Root, "Finished"),
            System.Text.Json.JsonSerializer.Serialize(new
            {
                Sync = false,
                Groups = (int)SyncGroup.Tones,
                Jpeg = false,
                Settings = Convert.ToBase64String(DevelopRecipe.Encode(new DevelopSettings())),
                Source = source
            }), now, now,
            [new("source.jpg", source, info.Length, info.LastWriteTimeUtc.Ticks, "pending",
                OutputPath: output, SourceDigest: digest)]);
        var store = new PhotoTaskStore(Path.Combine(ws.Root, "tasks"));
        store.Save(task);
        byte[] originalOutput = File.ReadAllBytes(output);

        await Assert.ThrowsAsync<InvalidDataException>(() => PhotoTaskRecovery.ResumeAsync(task, store, _ => { }, default, library));
        CollectionAssert.AreEqual(originalOutput, File.ReadAllBytes(output));
        Assert.IsEmpty(library.Search(null, null));
        Assert.AreEqual(task.Items.Single(), store.LoadPending().Single().Items.Single());
    }

    [TestMethod]
    [DataRow("source")]
    [DataRow("input")]
    [DataRow("kind")]
    [DataRow("case")]
    [DataRow("same")]
    public async Task EvenMatchingRegistrationDoesNotProveThePlannedEdit(string scenario)
    {
        using var ws = new TestWorkspace();
        string input = ws.CreateFile("shoot/source.jpg");
        string other = ws.CreateFile("shoot/other.jpg");
        string output = ws.CreateFile("Finished/É-调色.png");
        byte[] original = File.ReadAllBytes(output);
        var library = new ProcessedLibrary(ws.DatabasePath);
        var now = DateTimeOffset.UtcNow;
        library.Register(scenario is "source" or "case" ? other : input, scenario == "input" ? other : input,
            scenario == "case" ? output.Replace("É-", "é-") : output,
            scenario == "kind" ? ProcessedKind.Frame : ProcessedKind.Develop, now.AddDays(-1));
        var before = library.Search(null, null).Single();
        var info = new FileInfo(input);
        var task = new PhotoTaskRecord("published", "批量调色导出", ws.Root,
            System.Text.Json.JsonSerializer.Serialize(new
            {
                Sync = false, Groups = (int)SyncGroup.Tones, Jpeg = false,
                Settings = Convert.ToBase64String(DevelopRecipe.Encode(new DevelopSettings()))
            }), now, now,
            [new("source.jpg", input, info.Length, info.LastWriteTimeUtc.Ticks, "pending",
                OutputPath: output, SourceDigest: await PhotoTaskFingerprint.ComputeAsync(input, default))]);
        var store = new PhotoTaskStore(Path.Combine(ws.Root, "tasks"));
        var archive = new DevelopArchive(Path.Combine(ws.Root, "edits.db"));
        task = await DevelopExportPlan.FreezeAsync(task, archive, default);
        store.Save(task);
        var resumed = await PhotoTaskRecovery.ResumeAsync(task, store, _ => { }, default, library, archive);
        Assert.AreEqual((0, 1), (resumed.Succeeded, resumed.Failed));
        Assert.AreEqual(before, library.Search(null, null).Single());
        CollectionAssert.AreEqual(original, File.ReadAllBytes(output));
        Assert.AreEqual("failed", store.LoadPending().Single().Items.Single().Status);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task RecoveryRefusesBothOccupiedPathsEvenWhenIndexIsUnavailable(bool unavailable)
    {
        using var ws = new TestWorkspace();
        var store = new PhotoTaskStore(Path.Combine(ws.Root, "tasks"));
        var library = new ProcessedLibrary(ws.DatabasePath);
        async Task<PhotoTaskItem> Published(string name)
        {
            var file = new FileInfo(ws.CreateFile($"shoot/{name}.jpg"));
            return new(file.Name, file.FullName, file.Length, file.LastWriteTimeUtc.Ticks, "pending",
                OutputPath: ws.CreateFile($"prints/{name}.png"),
                SourceDigest: await PhotoTaskFingerprint.ComputeAsync(file.FullName, default));
        }
        var first = await Published("first");
        var second = await Published("second");
        if (unavailable) Directory.CreateDirectory(ws.DatabasePath);
        else library.Register(second.FullPath, second.FullPath, first.OutputPath!, ProcessedKind.Frame);
        var prior = unavailable ? null : library.Search(null, null).Single();
        var task = new PhotoTaskRecord("mixed", "批量装裱导出", ws.Root,
            System.Text.Json.JsonSerializer.Serialize(new { Jpeg = false, Style = new FrameStyle(), Folder = ws.Root }),
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, [first, second]);
        store.Save(task);
        var result = await PhotoTaskRecovery.ResumeAsync(task, store, _ => { }, default, library);
        Assert.AreEqual(2, result.Failed);
        Assert.AreEqual(0, result.Succeeded);
        var saved = store.LoadPending().Single().Items;
        Assert.AreEqual("failed", saved[0].Status);
        Assert.AreEqual("failed", saved[1].Status);
        if (!unavailable)
        {
            Assert.AreEqual(second.FullPath, library.ResolveSource(first.OutputPath!));
            Assert.AreEqual(prior, library.Search(null, null).Single());
        }
    }

    [TestMethod]
    [DataRow("file")]
    [DataRow("empty")]
    [DataRow("directory")]
    public async Task RecoveryRefusesOccupiedFrameEvenBeforeDigestIsRecorded(string occupant)
    {
        using var ws = new TestWorkspace();
        string source = ws.CreateFile("shoot/source.jpg");
        string output = Path.Combine(ws.Root, "Finished", "source-装裱.png");
        byte[] bytes = occupant == "empty" ? [] : [1, 2, 3];
        if (occupant == "directory") Directory.CreateDirectory(output);
        else ws.CreateFile("Finished/source-装裱.png", bytes);
        var info = new FileInfo(source);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        var library = new ProcessedLibrary(ws.DatabasePath);
        string folder = Path.GetDirectoryName(output)!;
        var task = new PhotoTaskRecord("planned-frame", "批量装裱导出", folder,
            System.Text.Json.JsonSerializer.Serialize(new { Jpeg = false, Style = new FrameStyle(), Folder = folder }),
            now, now, [new("source.jpg", source, info.Length, info.LastWriteTimeUtc.Ticks, "pending", output)]);
        var store = new PhotoTaskStore(Path.Combine(ws.Root, "tasks"));
        store.Save(task);

        var result = await PhotoTaskRecovery.ResumeAsync(task, store, _ => { }, default, library);
        Assert.AreEqual((0, 1), (result.Succeeded, result.Failed));
        var failed = store.LoadPending().Single().Items.Single();
        Assert.AreEqual(("failed", output), (failed.Status, failed.OutputPath));
        StringAssert.Contains(failed.Error!, "预留输出");
        if (occupant == "directory") Assert.IsEmpty(Directory.GetFileSystemEntries(output));
        else CollectionAssert.AreEqual(bytes, File.ReadAllBytes(output));
        Assert.IsEmpty(library.Search(null, null));
    }

    [TestMethod]
    public async Task FramingConflictRemainsLocalAcrossCancellationAndTwoRestarts()
    {
        using var ws = new TestWorkspace();
        var store = new PhotoTaskStore(Path.Combine(ws.Root, "tasks"));
        var library = new ProcessedLibrary(ws.DatabasePath);
        string folder = Directory.CreateDirectory(Path.Combine(ws.Root, "prints")).FullName;
        PhotoTaskItem Item(string name, string status)
        {
            var file = FramingTests.Sample(ws, name + ".jpg");
            return new(file.RelativePath, file.FullPath, file.Length, file.ModifiedTicks, status,
                Path.Combine(folder, name + ".png"));
        }
        var done = Item("done", "succeeded");
        var skipped = Item("skip", "skipped") with { OutputPath = null };
        var conflict = Item("conflict", "pending");
        var next = Item("next", "pending");
        File.WriteAllBytes(done.OutputPath!, [4, 5]);
        File.WriteAllBytes(conflict.OutputPath!, [1, 2, 3]);
        library.Register(done.FullPath, done.FullPath, done.OutputPath!, ProcessedKind.Frame);
        var prior = library.Search(null, null).Single();
        var payload = System.Text.Json.JsonSerializer.Serialize(new { Jpeg = false, Style = new FrameStyle(), Folder = folder });
        var now = DateTimeOffset.UtcNow;
        store.Save(new("restart", "批量装裱导出", folder, payload, now, now, [done, skipped, conflict, next]));
        using var cancel = new CancellationTokenSource();
        var before = await PhotoTaskRecovery.ResumeAsync(store.LoadPending().Single(), store, progress =>
        {
            if (progress.Phase == "项目已完成") cancel.Cancel();
        }, cancel.Token, library);
        Assert.AreEqual((1, 1, 1, 1), (before.Succeeded, before.Skipped, before.Failed, before.Pending));
        Assert.AreEqual(next, store.LoadPending().Single().Items[3]);
        Assert.IsFalse(File.Exists(next.OutputPath));
        Assert.AreEqual(prior, library.Search(null, null).Single());

        ProcessedOutput? newRow = null;
        for (int restart = 0; restart < 2; restart++)
        {
            store = new PhotoTaskStore(store.DirectoryPath);
            library = new ProcessedLibrary(ws.DatabasePath);
            var visited = new List<string>();
            var result = await PhotoTaskRecovery.ResumeAsync(store.LoadPending().Single(), store, update =>
            {
                if (update.Phase == "处理中") visited.Add(update.CurrentFile!);
            }, default, library);
            CollectionAssert.AreEqual(restart == 0 ? new[] { conflict.FullPath, next.FullPath } : [conflict.FullPath], visited);
            Assert.AreEqual((2, 1, 1, 0), (result.Succeeded, result.Skipped, result.Failed, result.Pending));
            var saved = store.LoadPending().Single().Items;
            Assert.AreEqual(done, saved[0]);
            Assert.AreEqual(skipped, saved[1]);
            Assert.AreEqual("failed", saved[2].Status);
            StringAssert.Contains(saved[2].Error!, conflict.OutputPath!);
            Assert.AreEqual("succeeded", saved[3].Status);
            CollectionAssert.AreEqual(new byte[] { 4, 5 }, File.ReadAllBytes(done.OutputPath!));
            CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, File.ReadAllBytes(conflict.OutputPath!));
            Assert.IsTrue(File.Exists(next.OutputPath));
            Assert.HasCount(3, Directory.GetFiles(folder));
            var rows = library.Search(null, null);
            Assert.HasCount(2, rows);
            Assert.Contains(prior, rows);
            newRow ??= rows.Single(row => row.OutputPath == next.OutputPath);
            Assert.Contains(newRow, rows);
        }
    }

    [TestMethod]
    public async Task MixedFrameRecoveryKeepsSameStemRawAndJpegSeparate()
    {
        using var ws = new TestWorkspace();
        var raw = FinalOnlyExportTests.Source(ws);
        var jpeg = FramingTests.Sample(ws, "source.jpg");
        var library = new ProcessedLibrary(ws.DatabasePath);
        var folder = Path.Combine(ws.Root, "Finished");
        var store = new PhotoTaskStore(Path.Combine(ws.Root, "tasks"));
        var items = new List<PhotoTaskItem>();
        foreach (var file in new[] { raw, jpeg })
            items.Add(new(file.RelativePath, file.FullPath, file.Length, file.ModifiedTicks, "pending",
                SourceDigest: await PhotoTaskFingerprint.ComputeAsync(file.FullPath, default)));
        var now = DateTimeOffset.UtcNow;
        var task = new PhotoTaskRecord("paired", "批量装裱导出", folder,
            FrameTaskPayload.Create(FinalOnlyExportTests.Style, folder, jpeg: false),
            now, now, items.ToArray());
        store.Save(task);
        var resumed = await PhotoTaskRecovery.ResumeAsync(task, store, _ => { }, default, library);
        Assert.AreEqual(2, resumed.Succeeded);
        var prints = library.Search(null, ProcessedKind.Frame).ToDictionary(x => x.SourcePath, x => x.OutputPath);
        Assert.AreEqual("source-DNG-装裱.png", Path.GetFileName(prints[raw.FullPath]));
        Assert.AreEqual("source-装裱.png", Path.GetFileName(prints[jpeg.FullPath]));
        Assert.IsTrue(prints.Values.All(File.Exists));
        Assert.IsEmpty(library.Search(null, ProcessedKind.Develop));
        Assert.IsEmpty(store.LoadPending());
    }

    [TestMethod]
    public async Task RecoveryRecreatesReservedMissingFramingOutputAndRegistersIt()
    {
        using var ws = new TestWorkspace();
        string source = FramingTests.Sample(ws, "shoot/source.jpg").FullPath;
        string output = Path.Combine(ws.Root, "Finished", "source-装裱.png");
        string digest = await PhotoTaskFingerprint.ComputeAsync(source, CancellationToken.None);
        var info = new FileInfo(source);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        var library = new ProcessedLibrary(ws.DatabasePath);
        var task = new PhotoTaskRecord("missing-frame", "批量装裱导出", Path.Combine(ws.Root, "Finished"),
            System.Text.Json.JsonSerializer.Serialize(new
            {
                Jpeg = false,
                Style = new FrameStyle(),
                Folder = Path.Combine(ws.Root, "Finished")
            }), now, now,
            [new("source.jpg", source, info.Length, info.LastWriteTimeUtc.Ticks, "pending",
                OutputPath: output, SourceDigest: digest)]);
        var store = new PhotoTaskStore(Path.Combine(ws.Root, "tasks"));
        store.Save(task);

        PhotoBatch resumed = await PhotoTaskRecovery.ResumeAsync(task, store, _ => { }, CancellationToken.None, library);

        Assert.AreEqual(1, resumed.Succeeded);
        Assert.AreEqual(0, resumed.Failed);
        Assert.IsTrue(File.Exists(output));
        Assert.IsGreaterThan(0L, new FileInfo(output).Length);
        var registered = library.Search(null, ProcessedKind.Frame).Single();
        Assert.AreEqual(Path.GetFullPath(source), registered.SourcePath);
        Assert.AreEqual(Path.GetFullPath(output), registered.OutputPath);
        Assert.IsEmpty(library.Search(null, ProcessedKind.Develop));
        Assert.IsEmpty(store.LoadPending());
    }

    [TestMethod]
    public async Task RecoveryDoesNotRegisterOrOverwritePublishedFrameWhenSourceDigestChanged()
    {
        using var ws = new TestWorkspace();
        string source = ws.CreateFile("shoot/source.jpg");
        string output = ws.CreateFile("Finished/source-装裱.png");
        byte[] publishedBytes = File.ReadAllBytes(output);
        DateTime modified = File.GetLastWriteTimeUtc(source);
        string digest = await PhotoTaskFingerprint.ComputeAsync(source, CancellationToken.None);
        File.WriteAllBytes(source, [7, 6, 5]);
        File.SetLastWriteTimeUtc(source, modified);
        var info = new FileInfo(source);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        var library = new ProcessedLibrary(ws.DatabasePath);
        var task = new PhotoTaskRecord("changed-frame", "批量装裱导出", Path.Combine(ws.Root, "Finished"),
            System.Text.Json.JsonSerializer.Serialize(new
            {
                Jpeg = false,
                Style = new FrameStyle(),
                Folder = Path.Combine(ws.Root, "Finished")
            }), now, now,
            [new("source.jpg", source, info.Length, info.LastWriteTimeUtc.Ticks, "pending",
                OutputPath: output, SourceDigest: digest)]);
        var store = new PhotoTaskStore(Path.Combine(ws.Root, "tasks"));
        store.Save(task);

        PhotoBatch resumed = await PhotoTaskRecovery.ResumeAsync(task, store, _ => { }, CancellationToken.None, library);

        Assert.AreEqual(0, resumed.Succeeded);
        Assert.AreEqual(1, resumed.Failed);
        CollectionAssert.AreEqual(publishedBytes, File.ReadAllBytes(output));
        Assert.IsEmpty(library.Search(null, ProcessedKind.Frame));
        Assert.HasCount(1, store.LoadPending());
        StringAssert.Contains(resumed.Rows.Single(), "源文件内容在任务中断后发生变化");
    }
}
