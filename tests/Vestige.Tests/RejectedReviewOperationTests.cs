using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
public sealed class RejectedReviewOperationTests
{
    [STATestMethod]
    public void ConfirmationListsOnlyActualTypesAndRequiresConsentForPendingCompanion()
    {
        using var w = new TestWorkspace();
        var jpg = Photo(w.CreateFile("photo.jpg"));
        var snapshot = Snapshot(jpg);
        var first = new RejectedFilesWindow(RejectedReviewOperation.Prepare(w.Root, [jpg], snapshot));
        StringAssert.Contains(first.Summary.Text, "JPEG 1");
        Assert.DoesNotContain("RAW", first.Summary.Text);
        Assert.IsTrue(first.ConfirmButton.IsEnabled);
        first.Close();

        var raw = Photo(w.CreateFile("photo.nef"));
        var alone = Photo(w.CreateFile("other.dng"));
        var png = Photo(w.CreateFile("third.png"));
        foreach (var photo in new[] { alone, png })
            snapshot.Decisions[PhotoIdentity.From(photo)] = Decision.Rejected;
        var mixed = new RejectedFilesWindow(RejectedReviewOperation.Prepare(w.Root, [jpg, alone, png], snapshot));
        foreach (string label in new[] { "4 个文件", "配对 RAW 1", "独立 RAW 1", "其他图片 1" })
            StringAssert.Contains(mixed.Summary.Text, label);
        StringAssert.Contains(mixed.FileList.Text, "未单独淘汰");
        StringAssert.Contains(mixed.FileList.Text, raw.FullPath);
        Assert.IsFalse(mixed.ConfirmButton.IsEnabled);
        var consent = (System.Windows.Controls.CheckBox)mixed.FindName("PendingConsent");
        consent.IsChecked = true;
        Assert.IsTrue(mixed.ConfirmButton.IsEnabled);
        consent.IsChecked = false;
        Assert.IsFalse(mixed.ConfirmButton.IsEnabled);
        mixed.Close();

        snapshot.Decisions[PhotoIdentity.From(raw)] = Decision.Rejected;
        var explicitPair = new RejectedFilesWindow(RejectedReviewOperation.Prepare(w.Root, [jpg, raw], snapshot));
        Assert.IsTrue(explicitPair.ConfirmButton.IsEnabled);
        Assert.DoesNotContain("未单独淘汰", explicitPair.FileList.Text);
        explicitPair.Close();
    }

    [TestMethod]
    public void RejectedCompanionIsNotAlsoReportedAsRetained()
    {
        using var w = new TestWorkspace();
        var jpg = Photo(w.CreateFile("photo.jpg"));
        var raw = Photo(w.CreateFile("photo.nef"));
        var other = Photo(w.CreateFile("alone.dng"));
        PhotoFile[] files = [raw, other, jpg];
        var plan = RejectedReviewOperation.Prepare(w.Root, files,
            new(null, files.ToDictionary(PhotoIdentity.From, _ => Decision.Rejected)));
        Assert.AreEqual(raw, plan.Groups.Single(group => group.Image == jpg).Raw);
        Assert.AreEqual(other, plan.Groups.Single(group => group.Image == other).Image);
        Assert.IsEmpty(plan.Diagnostics);
    }

    [TestMethod]
    [DataRow("alone.dng")]
    [DataRow("alone.png")]
    public void RejectedRawOnlyAndNonJpegFilesAreExplicitStandaloneGroups(string name)
    {
        using var w = new TestWorkspace();
        var photo = Photo(w.CreateFile(name));
        var plan = RejectedReviewOperation.Prepare(w.Root, [photo], Snapshot(photo));

        Assert.HasCount(1, plan.Groups);
        Assert.AreEqual(photo, plan.Groups[0].Image);
        Assert.IsTrue(plan.Groups[0].Standalone);
        Assert.HasCount(1, plan.Groups[0].Files);
        Assert.IsEmpty(plan.Diagnostics);
    }

    [TestMethod]
    public void RejectedRawWithExistingJpegOutsideConfirmedRejectedGroupIsNotRecycledAlone()
    {
        using var w = new TestWorkspace();
        var jpg = Photo(w.CreateFile("photo.jpg"));
        var raw = Photo(w.CreateFile("photo.nef"));
        var snapshot = new ReviewSnapshot(null, new() { [PhotoIdentity.From(raw)] = Decision.Rejected,
            [PhotoIdentity.From(jpg)] = Decision.Kept });

        var plan = RejectedReviewOperation.Prepare(w.Root, [jpg, raw], snapshot);

        Assert.IsEmpty(plan.Groups);
        Assert.IsTrue(plan.Diagnostics.Any(message => message.Contains("关联", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void StandaloneCandidateIsRecheckedAfterConfirmation()
    {
        using var w = new TestWorkspace();
        var raw = Photo(w.CreateFile("alone.dng"));
        var snapshot = Snapshot(raw);
        var plan = RejectedReviewOperation.Prepare(w.Root, [raw], snapshot);
        ChangeWithoutResizing(raw, false);
        int calls = 0;

        var result = plan.Execute(() => snapshot, _ => { calls++; return []; });

        Assert.AreEqual(0, calls);
        Assert.IsTrue(result.Single().Skipped);
        Assert.IsTrue(File.Exists(raw.FullPath));
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void IdenticalLengthAndWriteTimeDoNotAuthorizeReplacement(bool changeRaw, bool replace)
    {
        using var w = new TestWorkspace();
        var jpg = Photo(w.CreateFile("photo.jpg"));
        var raw = Photo(w.CreateFile("photo.cr3"));
        var snapshot = Snapshot(jpg);
        var plan = RejectedReviewOperation.Prepare(w.Root, [jpg], snapshot);
        Assert.HasCount(1, plan.Groups);
        var target = changeRaw ? raw : jpg;
        ChangeWithoutResizing(target, replace);
        Assert.AreEqual(target, Photo(target.FullPath));
        var result = plan.Execute(() => snapshot, _ => throw new AssertFailedException("Unexpected recycle"));
        Assert.HasCount(2, result);
        Assert.IsTrue(result.All(r => !r.Succeeded));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void ConfirmationDistinguishesContentEvenWhenAllMetadataMatches(bool changeRaw)
    {
        using var w = new TestWorkspace();
        var jpg = Photo(w.CreateFile("photo.jpg"));
        var raw = Photo(w.CreateFile("photo.cr3"));
        var snapshot = Snapshot(jpg);
        RejectedReviewGroup ReadGroup() => RejectedReviewOperation.Prepare(w.Root, [jpg], snapshot).Groups.Single();
        var before = ReadGroup();
        ChangeWithoutResizing(changeRaw ? raw : jpg, false);
        // Simulate a filesystem reporting the very same file ID and change time for both writes.
        var after = ReadGroup() with { JpegSource = before.JpegSource, RawSource = before.RawSource };
        Assert.AreNotEqual(before, after);
    }

    [TestMethod]
    public void AnUnreadableRawCannotBeApprovedOrRecycledByMetadataAlone()
    {
        using var w = new TestWorkspace();
        var jpg = Photo(w.CreateFile("photo.jpg"));
        var raw = w.CreateFile("photo.cr3");
        var snapshot = Snapshot(jpg);
        var plan = RejectedReviewOperation.Prepare(w.Root, [jpg], snapshot);
        Assert.HasCount(1, plan.Groups);
        using var writer = File.Open(raw, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
        var result = plan.Execute(() => snapshot, _ => throw new AssertFailedException("Unexpected recycle"));
        Assert.HasCount(2, result);
        Assert.IsTrue(result.All(r => !r.Succeeded));
        var locked = RejectedReviewOperation.Prepare(w.Root, [jpg], snapshot);
        Assert.IsEmpty(locked.Groups);
        Assert.HasCount(1, locked.Diagnostics);
    }

    [TestMethod]
    public void ReplacingJpegWhileRawIsProcessedPreservesNewFile()
    {
        using var w = new TestWorkspace();
        var jpg = Photo(w.CreateFile("photo.jpg"));
        var raw = Photo(w.CreateFile("photo.nef"));
        var snapshot = Snapshot(jpg);
        var plan = RejectedReviewOperation.Prepare(w.Root, [jpg], snapshot);
        var result = plan.Execute(() => snapshot, paths =>
        {
            Assert.AreEqual(raw.FullPath, paths.Single());
            ChangeWithoutResizing(jpg, true);
            return [new(raw.FullPath, true, null)];
        });
        Assert.IsTrue(result[0].Succeeded);
        Assert.IsFalse(result[1].Succeeded);
    }

    private static void ChangeWithoutResizing(PhotoFile target, bool replace)
    {
        if (replace) File.Move(target.FullPath, target.FullPath + ".old");
        File.WriteAllBytes(target.FullPath, [6, 7, 8]);
        File.SetLastWriteTimeUtc(target.FullPath, new DateTime(target.ModifiedTicks, DateTimeKind.Utc));
    }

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
