using Vestige.Library;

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
}
