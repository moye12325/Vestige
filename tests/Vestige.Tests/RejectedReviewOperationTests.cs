using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
public sealed class RejectedReviewOperationTests
{
    [TestMethod]
    public void ChangedRawAfterConfirmationPreventsWholePairFromExecuting()
    {
        using var w = new TestWorkspace();
        var jpg = Photo(w.CreateFile("photo.jpg"));
        var rawPath = w.CreateFile("photo.nef");
        var snapshot = Snapshot(jpg);
        var plan = RejectedReviewOperation.Prepare(w.Root, [jpg], snapshot);
        Assert.HasCount(1, plan.Groups);
        File.WriteAllBytes(rawPath, [8, 7, 6, 5]);
        int calls = 0;
        var result = plan.Execute(() => snapshot, paths => { calls++; return []; });
        Assert.AreEqual(0, calls);
        Assert.IsTrue(File.Exists(jpg.FullPath));
        Assert.IsTrue(result.Any(r => !r.Succeeded));
    }

    [TestMethod]
    public void ExplicitRawKeepBlocksPairEvenWhenRawReviewIsOff()
    {
        using var w = new TestWorkspace();
        var jpg = Photo(w.CreateFile("photo.jpg"));
        var raw = Photo(w.CreateFile("photo.cr3"));
        var snapshot = Snapshot(jpg);
        snapshot.Decisions[PhotoIdentity.From(raw)] = Decision.Kept;
        var plan = RejectedReviewOperation.Prepare(w.Root, [jpg], snapshot);
        Assert.IsEmpty(plan.Groups);
        Assert.IsTrue(plan.Diagnostics.Any(d => d.Contains("保留")));
    }

    [TestMethod]
    public void NewAssociationOrDecisionChangeCannotExpandConfirmedList()
    {
        using var w = new TestWorkspace();
        var jpg = Photo(w.CreateFile("photo.jpg"));
        var snapshot = Snapshot(jpg);
        var plan = RejectedReviewOperation.Prepare(w.Root, [jpg], snapshot);
        w.CreateFile("photo.arw");
        int calls = 0;
        plan.Execute(() => snapshot, _ => { calls++; return []; });
        Assert.AreEqual(0, calls);
        var updatedPlan = RejectedReviewOperation.Prepare(w.Root, [jpg], snapshot);
        snapshot.Decisions[PhotoIdentity.From(jpg)] = Decision.Kept;
        updatedPlan.Execute(() => snapshot, _ => { calls++; return []; });
        Assert.AreEqual(0, calls);
    }

    [TestMethod]
    public void RawFailureLeavesJpegAndReportsPartialResult()
    {
        using var w = new TestWorkspace();
        var jpg = Photo(w.CreateFile("photo.jpg"));
        var raw = w.CreateFile("photo.rw2");
        var snapshot = Snapshot(jpg);
        var plan = RejectedReviewOperation.Prepare(w.Root, [jpg], snapshot);
        var called = new List<string>();
        var result = plan.Execute(() => snapshot, paths =>
        {
            called.AddRange(paths);
            return paths.Select(p => new RecycleFileResult(p, false, "locked")).ToArray();
        });
        CollectionAssert.AreEqual(new[] { raw }, called);
        Assert.IsTrue(result.Any(r => !r.Succeeded));
        Assert.IsTrue(File.Exists(jpg.FullPath));
    }

    [TestMethod]
    public void JpegMarkedKeptWhileRawRecyclesIsPreserved()
    {
        using var w = new TestWorkspace();
        var jpg = Photo(w.CreateFile("photo.jpg"));
        var raw = w.CreateFile("photo.nef");
        var snapshot = Snapshot(jpg);
        var plan = RejectedReviewOperation.Prepare(w.Root, [jpg], snapshot);
        var called = new List<string>();
        var result = plan.Execute(() => snapshot, paths =>
        {
            called.AddRange(paths);
            snapshot.Decisions[PhotoIdentity.From(jpg)] = Decision.Kept;
            return paths.Select(p => new RecycleFileResult(p, true, null)).ToArray();
        });
        CollectionAssert.AreEqual(new[] { raw }, called);
        Assert.IsTrue(result.Single(r => r.Path == raw).Succeeded);
        Assert.IsFalse(result.Single(r => r.Path == jpg.FullPath).Succeeded);
        Assert.IsTrue(File.Exists(jpg.FullPath));
    }

    private static ReviewSnapshot Snapshot(PhotoFile jpg) => new(null, new() { [PhotoIdentity.From(jpg)] = Decision.Rejected });
    private static PhotoFile Photo(string path) { var i = new FileInfo(path); return new(i.Name, path, i.Length, i.LastWriteTimeUtc.Ticks); }
}
