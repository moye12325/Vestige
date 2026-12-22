using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
public sealed class CardImportPlanTests
{
    [TestMethod]
    public void InventoryIsReadOnlyAndIncludesHiddenSidecarsUnknownFilesAndEmptyFolders()
    {
        using var sample = new CardSample();
        sample.Add("DCIM/100/IMG.JPG");
        sample.Add("DCIM/101/IMG.NEF");
        File.SetAttributes(sample.Add("private/.index", []), FileAttributes.Hidden);
        sample.Add("files/无后缀");
        sample.Add("files/movie.mp4");
        sample.Add("files/IMG.xmp");
        Directory.CreateDirectory(Path.Combine(sample.Card, "empty"));
        var plan = sample.Prepare();
        Assert.HasCount(6, plan.Files);
        Assert.AreEqual(15L, plan.TotalBytes);
        Assert.IsTrue(plan.Files.Any(f => f.RelativePath == @"DCIM\101\IMG.NEF"));
        Assert.IsEmpty(Directory.GetFileSystemEntries(sample.Output));
    }

    [TestMethod]
    [DataRow("equal")]
    [DataRow("nested")]
    [DataRow("parent")]
    [DataRow("traversal")]
    [DataRow("device")]
    [DataRow("relative")]
    [DataRow("stream")]
    [DataRow("trailing-dot")]
    public void RejectsUnsafePathsBeforeWriting(string kind)
    {
        using var sample = new CardSample();
        sample.Add("sub/a.raw");
        string target = kind switch
        {
            "equal" => sample.Card.ToUpperInvariant() + "\\",
            "nested" => Path.Combine(sample.Card, "sub"),
            "parent" => sample.Workspace.Root,
            "traversal" => Path.Combine(sample.Card, "..", "output"),
            "device" => @"\\?\" + sample.Output,
            "relative" => "output",
            "stream" => sample.Output + ":stream",
            _ => sample.Output + "."
        };
        Assert.Throws<IOException>(() => CardImportPlan.Prepare(sample.Card, target));
        Assert.IsEmpty(Directory.GetFileSystemEntries(sample.Output));
    }

    [TestMethod]
    public void EmptyAndCancelledScansCannotClaimSuccess()
    {
        using var sample = new CardSample();
        Assert.Throws<IOException>(() => sample.Prepare());
        sample.Add("a.raw");
        Assert.Throws<OperationCanceledException>(() => CardImportPlan.Prepare(sample.Card, sample.Output, new(true)));
    }
}

internal sealed class CardSample : IDisposable
{
    public TestWorkspace Workspace { get; } = new();
    public string Card { get; }
    public string Output { get; }

    public CardSample()
    {
        Card = Directory.CreateDirectory(Path.Combine(Workspace.Root, "card")).FullName;
        Output = Directory.CreateDirectory(Path.Combine(Workspace.Root, "output")).FullName;
    }

    public string Add(string name, byte[]? contents = null) => Workspace.CreateFile("card/" + name, contents);
    public string Target(string name) => Path.Combine(Output, name);
    public CardImportPlan Prepare() => CardImportPlan.Prepare(Card, Output);
    public void Dispose() => Workspace.Dispose();
}
