using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
public sealed class RawFileAssociationsTests
{
    [TestMethod]
    [DataRow("DSC0001.JPG", "DSC0001.ARW")]
    [DataRow("DSC0001.jpeg", "dsc0001.arw")]
    [DataRow("DSC0001.JpEg", "dsc0001.ArW")]
    public void MatchesUniqueJpegAndRawInSameDirectory(string imageName, string rawName)
    {
        using var workspace = new TestWorkspace();
        workspace.CreateFile(imageName);
        var raw = workspace.CreateFile(rawName);
        var image = FolderCatalog.Read(workspace.Root, CancellationToken.None).Single();

        var association = RawFileAssociations.Find(image);

        Assert.AreEqual(image, association.ReviewImage);
        Assert.AreEqual(raw, association.MatchedRawPath);
        Assert.IsFalse(association.IsAmbiguous);
        CollectionAssert.AreEqual(new[] { raw }, association.RawCandidates);
    }

    [TestMethod]
    [DataRow(".ARW")]
    [DataRow(".SR2")]
    [DataRow(".SRF")]
    [DataRow(".CRW")]
    [DataRow(".CR2")]
    [DataRow(".CR3")]
    [DataRow(".NEF")]
    [DataRow(".NRW")]
    [DataRow(".RAF")]
    [DataRow(".ORF")]
    [DataRow(".RW2")]
    [DataRow(".RAW")]
    [DataRow(".PEF")]
    [DataRow(".DNG")]
    [DataRow(".RWL")]
    [DataRow(".3FR")]
    [DataRow(".FFF")]
    [DataRow(".IIQ")]
    [DataRow(".SRW")]
    [DataRow(".X3F")]
    [DataRow(".MRW")]
    [DataRow(".ERF")]
    [DataRow(".MEF")]
    [DataRow(".MOS")]
    [DataRow(".KDC")]
    [DataRow(".DCR")]
    [DataRow(".GPR")]
    [DataRow(".ORI")]
    [DataRow(".MFW")]
    public void BindsMainstreamRawFormatsWithoutOpeningContent(string extension)
    {
        using var workspace = new TestWorkspace();
        workspace.CreateFile("photo.JPG");
        var raw = workspace.CreateFile("photo" + extension);
        var image = FolderCatalog.Read(workspace.Root, CancellationToken.None).Single();
        using var rawLock = new FileStream(raw, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var association = RawFileAssociations.Find(image);

        Assert.AreEqual(raw, association.MatchedRawPath);
        Assert.IsFalse(association.IsAmbiguous);
    }

    [TestMethod]
    public void DifferentRawFormatsWithSameStemAreAmbiguous()
    {
        using var workspace = new TestWorkspace();
        workspace.CreateFile("photo.jpg");
        workspace.CreateFile("photo.CR3");
        workspace.CreateFile("photo.DNG");
        var image = FolderCatalog.Read(workspace.Root, CancellationToken.None).Single();

        var association = RawFileAssociations.Find(image);

        Assert.IsTrue(association.IsAmbiguous);
        Assert.IsNull(association.MatchedRawPath);
        Assert.HasCount(2, association.RawCandidates);
    }

    [TestMethod]
    public void DoesNotMatchOtherDirectoriesOrSimilarNames()
    {
        using var workspace = new TestWorkspace();
        workspace.CreateFile(@"a\DSC0001.jpg");
        workspace.CreateFile(@"b\DSC0001.ARW");
        workspace.CreateFile(@"a\sub\DSC0001.ARW");
        workspace.CreateFile(@"a\DSC00010.ARW");
        workspace.CreateFile(@"a\DSC0001-edit.ARW");
        Directory.CreateDirectory(Path.Combine(workspace.Root, "a", "DSC0001.ARW"));
        var image = FolderCatalog.Read(workspace.Root, CancellationToken.None).Single();

        var association = RawFileAssociations.Find(image);

        Assert.IsNull(association.MatchedRawPath);
        Assert.IsEmpty(association.RawCandidates);
        Assert.IsFalse(association.IsAmbiguous);
    }

    [TestMethod]
    [DataRow("DSC0001.jpg")]
    [DataRow("DSC0001.jpeg")]
    public void MultipleReviewImagesMakeRawAssociationAmbiguous(string imageName)
    {
        using var workspace = new TestWorkspace();
        workspace.CreateFile("DSC0001.jpg");
        workspace.CreateFile("DSC0001.jpeg");
        var raw = workspace.CreateFile("DSC0001.ARW");
        var image = FolderCatalog.Read(workspace.Root, CancellationToken.None)
            .Single(photo => photo.Name == imageName);

        var association = RawFileAssociations.Find(image);

        Assert.IsTrue(association.IsAmbiguous);
        Assert.IsNull(association.MatchedRawPath);
        Assert.HasCount(2, association.ReviewImageCandidates);
        CollectionAssert.AreEqual(new[] { raw }, association.RawCandidates);
    }

    [TestMethod]
    public void MissingReviewImageCannotAcquireAnotherImagesRaw()
    {
        using var workspace = new TestWorkspace();
        var path = workspace.CreateFile("DSC0001.jpg");
        var image = FolderCatalog.Read(workspace.Root, CancellationToken.None).Single();
        File.Delete(path);
        workspace.CreateFile("DSC0001.jpeg");
        workspace.CreateFile("DSC0001.ARW");

        var association = RawFileAssociations.Find(image);

        Assert.IsNull(association.MatchedRawPath);
        Assert.IsTrue(association.IsAmbiguous);
    }

    [TestMethod]
    [DataRow(".png")]
    [DataRow(".tiff")]
    [DataRow(".ARW")]
    public void DoesNotAutomaticallyAssociateOtherFormats(string extension)
    {
        using var workspace = new TestWorkspace();
        var path = workspace.CreateFile("photo" + extension);
        workspace.CreateFile("photo.arw");
        var image = new PhotoFile("photo" + extension, path, 3, 0);

        var association = RawFileAssociations.Find(image);

        Assert.IsNull(association.MatchedRawPath);
        Assert.IsEmpty(association.RawCandidates);
        Assert.IsFalse(association.IsAmbiguous);
    }

    [TestMethod]
    public void AssociationOnlyReadsMetadataAndDoesNotChangeReviewIdentityOrDecision()
    {
        using var workspace = new TestWorkspace();
        workspace.CreateFile("DSC0001.jpg");
        var image = FolderCatalog.Read(workspace.Root, CancellationToken.None).Single();
        var identity = PhotoIdentity.From(image);
        var store = new ReviewStore(workspace.DatabasePath);
        Assert.IsTrue(store.SaveDecisions(workspace.Root, [new(identity, Decision.Pending, Decision.Kept)]));
        var raw = workspace.CreateFile("DSC0001.ARW");
        using (var imageLock = new FileStream(image.FullPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        using (var rawLock = new FileStream(raw, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.AreEqual(raw, RawFileAssociations.Find(image).MatchedRawPath);
            Assert.AreEqual(identity, PhotoIdentity.From(
                FolderCatalog.Read(workspace.Root, CancellationToken.None).Single()));
            Assert.AreEqual(Decision.Kept, new ReviewStore(workspace.DatabasePath).Load(workspace.Root).Decisions[identity]);
        }
        File.Delete(raw);

        Assert.IsNull(RawFileAssociations.Find(image).MatchedRawPath);
        Assert.AreEqual(Decision.Kept, store.Load(workspace.Root).Decisions[identity]);
    }

    [TestMethod]
    public void MultipleRawCandidatesNeverProduceAnAutomaticMatch()
    {
        // A case-sensitive directory can contain both names; exercise the candidate snapshot
        // without requiring per-directory NTFS settings on the test machine.
        using var workspace = new TestWorkspace();
        var path = workspace.CreateFile("photo.jpg");
        var image = FolderCatalog.Read(workspace.Root, CancellationToken.None).Single();
        var association = new RawFileAssociation(image, [path],
            [Path.Combine(workspace.Root, "photo.ARW"), Path.Combine(workspace.Root, "photo.arw")]);

        Assert.IsTrue(association.IsAmbiguous);
        Assert.IsNull(association.MatchedRawPath);
    }

    [TestMethod]
    public void MissingDirectoryIsReportedInsteadOfClaimingNoRawExists()
    {
        using var workspace = new TestWorkspace();
        var image = new PhotoFile("photo.jpg", Path.Combine(workspace.Root, "missing", "photo.jpg"), 3, 0);

        Assert.ThrowsExactly<DirectoryNotFoundException>(() => RawFileAssociations.Find(image));
    }
}
