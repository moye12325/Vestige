using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
public sealed class RejectedFilePlanTests
{
    [TestMethod]
    [DataRow("photo.JPG", "photo.CR3")]
    [DataRow("photo.jpeg", "PHOTO.NEF")]
    [DataRow("photo.JpEg", "photo.ArW")]
    public void IncludesJpegAndExactlyOneMatchingRaw(string imageName, string rawName)
    {
        using var workspace = new TestWorkspace();
        var jpg = workspace.CreateFile(imageName);
        var photo = ReadPhoto(jpg);
        var raw = workspace.CreateFile(rawName);

        var plan = RejectedFilePlan.Build([photo]);

        var entry = plan.Entries.Single();
        Assert.AreEqual(photo, entry.ReviewImage);
        Assert.AreEqual(RejectedFilePlanEntryStatus.Ready, entry.Status);
        Assert.AreEqual(raw, entry.MatchedRawPath);
        CollectionAssert.AreEqual(new[] { jpg, raw }, entry.FilePaths.ToArray());
        CollectionAssert.AreEqual(new[] { raw }, entry.RawCandidates.ToArray());
        CollectionAssert.AreEqual(new[] { jpg, raw }, plan.FilePaths.ToArray());
    }

    [TestMethod]
    public void RescansCompanionsAddedAfterReview()
    {
        using var workspace = new TestWorkspace();
        var jpg = workspace.CreateFile("photo.jpg");
        var photo = ReadPhoto(jpg);
        Assert.IsNull(RawFileAssociations.Find(photo).MatchedRawPath);
        var raw = workspace.CreateFile("photo.CR3");

        var plan = RejectedFilePlan.Build([photo]);

        CollectionAssert.AreEqual(new[] { jpg, raw }, plan.FilePaths.ToArray());
    }

    [TestMethod]
    public void RescansCompanionsRemovedSincePreviousPreparation()
    {
        using var workspace = new TestWorkspace();
        var jpg = workspace.CreateFile("photo.jpg");
        var raw = workspace.CreateFile("photo.CR3");
        var photo = ReadPhoto(jpg);
        var previous = RejectedFilePlan.Build([photo]);
        File.Delete(raw);

        var current = RejectedFilePlan.Build([photo]);

        CollectionAssert.AreEqual(new[] { jpg, raw }, previous.FilePaths.ToArray());
        CollectionAssert.AreEqual(new[] { jpg }, current.FilePaths.ToArray());
        Assert.AreEqual(RejectedFilePlanEntryStatus.MissingRaw, current.Entries.Single().Status);
    }

    [TestMethod]
    public void ReportsNewAmbiguityInsteadOfUsingAPreviousMatch()
    {
        using var workspace = new TestWorkspace();
        var jpg = workspace.CreateFile("photo.jpg");
        workspace.CreateFile("photo.CR3");
        var photo = ReadPhoto(jpg);
        Assert.AreEqual(RejectedFilePlanEntryStatus.Ready, RejectedFilePlan.Build([photo]).Entries.Single().Status);
        workspace.CreateFile("photo.DNG");

        var current = RejectedFilePlan.Build([photo]);

        Assert.AreEqual(RejectedFilePlanEntryStatus.AmbiguousRaw, current.Entries.Single().Status);
        CollectionAssert.AreEqual(new[] { jpg }, current.FilePaths.ToArray());
        Assert.IsNull(current.Entries.Single().MatchedRawPath);
    }

    [TestMethod]
    [DataRow("photo.NEF")]
    [DataRow("photo.ARW")]
    [DataRow("photo.png")]
    [DataRow("photo.tiff")]
    public void ExcludesNonJpegRejectedItems(string name)
    {
        using var workspace = new TestWorkspace();
        var path = workspace.CreateFile(name);

        var plan = RejectedFilePlan.Build([ReadPhoto(path)]);

        Assert.IsEmpty(plan.Entries);
        Assert.IsEmpty(plan.FilePaths);
    }

    [TestMethod]
    public void MissingRawIsReportedAndOnlyJpegIsIncluded()
    {
        using var workspace = new TestWorkspace();
        var jpg = workspace.CreateFile("photo.jpeg");

        var plan = RejectedFilePlan.Build([ReadPhoto(jpg)]);

        var entry = plan.Entries.Single();
        Assert.AreEqual(RejectedFilePlanEntryStatus.MissingRaw, entry.Status);
        CollectionAssert.AreEqual(new[] { jpg }, entry.FilePaths.ToArray());
        CollectionAssert.AreEqual(new[] { jpg }, plan.FilePaths.ToArray());
        Assert.IsEmpty(entry.RawCandidates);
        Assert.IsNull(entry.MatchedRawPath);
    }

    [TestMethod]
    public void MultipleRawCandidatesAreReportedWithoutGuessing()
    {
        using var workspace = new TestWorkspace();
        var jpg = workspace.CreateFile("photo.JPG");
        var firstRaw = workspace.CreateFile("photo.ARW");
        var secondRaw = workspace.CreateFile("photo.CR3");

        var plan = RejectedFilePlan.Build([ReadPhoto(jpg)]);

        var entry = plan.Entries.Single();
        Assert.AreEqual(RejectedFilePlanEntryStatus.AmbiguousRaw, entry.Status);
        CollectionAssert.AreEqual(new[] { jpg }, plan.FilePaths.ToArray());
        Assert.IsNull(entry.MatchedRawPath);
        CollectionAssert.AreEqual(new[] { firstRaw, secondRaw }, entry.RawCandidates.ToArray());
    }

    [TestMethod]
    public void MultipleJpegsMakeTheRawAssociationAmbiguous()
    {
        using var workspace = new TestWorkspace();
        var jpg = workspace.CreateFile("photo.JPG");
        workspace.CreateFile("photo.jpeg");
        var raw = workspace.CreateFile("photo.NEF");

        var plan = RejectedFilePlan.Build([ReadPhoto(jpg)]);

        var entry = plan.Entries.Single();
        Assert.AreEqual(RejectedFilePlanEntryStatus.AmbiguousRaw, entry.Status);
        CollectionAssert.AreEqual(new[] { jpg }, plan.FilePaths.ToArray());
        Assert.IsNull(entry.MatchedRawPath);
        CollectionAssert.AreEqual(new[] { raw }, entry.RawCandidates.ToArray());
    }

    [TestMethod]
    public void MissingRejectedJpegCannotPlanItsFormerRaw()
    {
        using var workspace = new TestWorkspace();
        var jpg = workspace.CreateFile("photo.JPG");
        var photo = ReadPhoto(jpg);
        var raw = workspace.CreateFile("photo.ARW");
        File.Delete(jpg);
        workspace.CreateFile("photo.jpeg");

        var plan = RejectedFilePlan.Build([photo]);

        Assert.AreEqual(RejectedFilePlanEntryStatus.MissingReviewImage, plan.Entries.Single().Status);
        Assert.IsEmpty(plan.FilePaths);
        Assert.IsEmpty(plan.Entries.Single().FilePaths);
        Assert.IsNull(plan.Entries.Single().MatchedRawPath);
        Assert.IsTrue(File.Exists(raw));
    }

    [TestMethod]
    public void MissingDirectoryIsReportedAsMissingReviewImage()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.CreateFile(Path.Combine("session", "photo.jpg"));
        var photo = ReadPhoto(path);
        File.Delete(path);
        Directory.Delete(Path.GetDirectoryName(path)!);

        var plan = RejectedFilePlan.Build([photo]);

        Assert.AreEqual(RejectedFilePlanEntryStatus.MissingReviewImage, plan.Entries.Single().Status);
        Assert.IsEmpty(plan.FilePaths);
    }

    [TestMethod]
    public void DoesNotMatchOtherDirectoriesOrSimilarNames()
    {
        using var workspace = new TestWorkspace();
        var jpg = workspace.CreateFile(Path.Combine("session", "photo.jpg"));
        workspace.CreateFile(Path.Combine("other", "photo.NEF"));
        workspace.CreateFile(Path.Combine("session", "sub", "photo.NEF"));
        workspace.CreateFile(Path.Combine("session", "photo-edit.NEF"));
        workspace.CreateFile(Path.Combine("session", "photo1.NEF"));

        var plan = RejectedFilePlan.Build([ReadPhoto(jpg)]);

        Assert.AreEqual(RejectedFilePlanEntryStatus.MissingRaw, plan.Entries.Single().Status);
        CollectionAssert.AreEqual(new[] { jpg }, plan.FilePaths.ToArray());
    }

    [TestMethod]
    public void PreparesWithoutOpeningOrChangingImageContent()
    {
        using var workspace = new TestWorkspace();
        var jpg = workspace.CreateFile("photo.jpg");
        var raw = workspace.CreateFile("photo.NEF");
        var photo = ReadPhoto(jpg);
        using (var imageLock = new FileStream(jpg, FileMode.Open, FileAccess.Read, FileShare.None))
        using (var rawLock = new FileStream(raw, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var plan = RejectedFilePlan.Build([photo]);

            CollectionAssert.AreEqual(new[] { jpg, raw }, plan.FilePaths.ToArray());
        }
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, File.ReadAllBytes(jpg));
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, File.ReadAllBytes(raw));
    }

    [TestMethod]
    public void ChangedReviewImageCannotAcquireAnExecutablePlan()
    {
        using var workspace = new TestWorkspace();
        var jpg = workspace.CreateFile("photo.jpg");
        var photo = ReadPhoto(jpg);
        workspace.CreateFile("photo.NEF");
        File.WriteAllBytes(jpg, [1, 2, 3, 4]);

        var plan = RejectedFilePlan.Build([photo]);

        Assert.AreEqual(RejectedFilePlanEntryStatus.ChangedReviewImage, plan.Entries.Single().Status);
        Assert.IsEmpty(plan.FilePaths);
        Assert.IsEmpty(plan.Entries.Single().FilePaths);
    }

    [TestMethod]
    public void DuplicateRejectedInputsDoNotDuplicateFileOperations()
    {
        using var workspace = new TestWorkspace();
        var jpg = workspace.CreateFile("photo.jpg");
        var raw = workspace.CreateFile("photo.NEF");
        var photo = ReadPhoto(jpg);

        var plan = RejectedFilePlan.Build([photo, photo]);

        Assert.HasCount(1, plan.Entries);
        CollectionAssert.AreEqual(new[] { jpg, raw }, plan.FilePaths.ToArray());
    }

    [TestMethod]
    public void EmptyInputProducesAnEmptyPlan()
    {
        var plan = RejectedFilePlan.Build([]);

        Assert.IsEmpty(plan.Entries);
        Assert.IsEmpty(plan.FilePaths);
    }

    [TestMethod]
    public void NullInputIsRejected()
    {
        Assert.ThrowsExactly<ArgumentNullException>(() => RejectedFilePlan.Build(null!));
    }

    private static PhotoFile ReadPhoto(string path)
    {
        var file = new FileInfo(path);
        return new(file.Name, file.FullName, file.Length, file.LastWriteTimeUtc.Ticks);
    }
}
