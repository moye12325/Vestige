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
}
