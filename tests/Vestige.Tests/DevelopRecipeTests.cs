using System.Text.Json.Nodes;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class DevelopRecipeTests
{
    private const string Sample = """
        {"Schema":1,"Exposure":-287,"Contrast":14,"Highlights":-43,"Shadows":67,"Temperature":88,"Tint":-3,"Saturation":100}
        """;
    private const string CurrentSample = """
        {"Schema":4,"Exposure":-287,"Contrast":14,"Highlights":-43,"Shadows":67,"Temperature":88,"Tint":-3,"Saturation":100,"Blacks":0,"Whites":0}
        """;

    [TestMethod]
    public void StoresSchemaFourAndNineIntegerAdjustments()
    {
        using var workspace = new TestWorkspace();
        string path = Path.Combine(workspace.Root, "合成样本.VESTIGE-EDIT");
        var settings = new DevelopSettings(-287, 14, -43, 67, 88, -3, 100);
        DevelopRecipe.SaveNew(path, settings);
        Assert.IsTrue(JsonNode.DeepEquals(JsonNode.Parse(CurrentSample), JsonNode.Parse(File.ReadAllBytes(path))));
        Assert.AreEqual(settings, DevelopRecipe.Read(path));
    }

    [TestMethod]
    public void RoundTripsNeutralAndInclusiveLimits()
    {
        using var workspace = new TestWorkspace();
        foreach (int sign in new[] { -1, 0, 1 })
        {
            int n = sign * 100;
            var settings = new DevelopSettings(3 * n, n, n, n, n, n, n);
            string path = Path.Combine(workspace.Root, $"{sign}.vestige-edit");
            DevelopRecipe.SaveNew(path, settings);
            Assert.AreEqual(settings, DevelopRecipe.Read(path));
        }
    }

    [TestMethod]
    public void SchemaFourPersistsBlackAndWhiteControlsAndLegacyRecipesDefaultThem()
    {
        using var workspace = new TestWorkspace();
        string path = Path.Combine(workspace.Root, "tone.vestige-edit");
        var settings = new DevelopSettings(Blacks: -64, Whites: 72);
        DevelopRecipe.SaveNew(path, settings);
        var json = JsonNode.Parse(File.ReadAllBytes(path))!.AsObject();
        Assert.AreEqual(4, (int)json["Schema"]!);
        Assert.AreEqual(-64, (int)json["Blacks"]!);
        Assert.AreEqual(72, (int)json["Whites"]!);
        Assert.AreEqual(settings, DevelopRecipe.Read(path));

        File.WriteAllText(path, Sample);
        var legacy = DevelopRecipe.Read(path);
        Assert.AreEqual(0, legacy.Blacks);
        Assert.AreEqual(0, legacy.Whites);
    }

    [TestMethod]
    public void ConflictPreservesExistingBytesAndLeavesNoTemporaryFile()
    {
        using var workspace = new TestWorkspace();
        byte[] original = [0, 255, 42];
        string path = workspace.CreateFile("taken.vestige-edit", original);
        Assert.Throws<IOException>(() => DevelopRecipe.SaveNew(path, new()));
        CollectionAssert.AreEqual(original, File.ReadAllBytes(path));
        CollectionAssert.AreEqual(new[] { path }, Directory.GetFileSystemEntries(workspace.Root));
    }

    [TestMethod]
    public void RejectsWrongExtensionOnBothOperations()
    {
        using var workspace = new TestWorkspace();
        string path = Path.Combine(workspace.Root, "sample.vestige-edit.jpg");
        Assert.Throws<InvalidDataException>(() => DevelopRecipe.SaveNew(path, new()));
        Assert.IsFalse(File.Exists(path));
        File.WriteAllText(path, Sample);
        Assert.Throws<InvalidDataException>(() => DevelopRecipe.Read(path));
    }

    [TestMethod]
    public void InvalidSettingsNeverCreateAFile()
    {
        using var workspace = new TestWorkspace();
        string path = Path.Combine(workspace.Root, "bad.vestige-edit");
        Assert.Throws<ArgumentNullException>(() => DevelopRecipe.SaveNew(path, null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => DevelopRecipe.SaveNew(path, new(301)));
        Assert.Throws<ArgumentOutOfRangeException>(() => DevelopRecipe.SaveNew(path, new(Tint: -101)));
        Assert.IsEmpty(Directory.GetFileSystemEntries(workspace.Root));
    }

    [TestMethod]
    public void RejectsMalformedOrNullDocuments()
    {
        using var workspace = new TestWorkspace();
        string path = Path.Combine(workspace.Root, "bad.vestige-edit");
        foreach (string text in new[] { "", "null", "[]", "{}", Sample[..^1], Sample + "{}" })
        {
            File.WriteAllText(path, text);
            Assert.Throws<InvalidDataException>(() => DevelopRecipe.Read(path), text);
        }
    }

    [TestMethod]
    [DataRow("\"Schema\":1,", "")]
    [DataRow("\"Schema\":1", "\"Schema\":2")]
    [DataRow("\"Schema\":1", "\"Schema\":1,\"Schema\":1")]
    [DataRow("\"Tint\":-3,", "")]
    [DataRow("\"Tint\"", "\"tint\"")]
    [DataRow("\"Tint\":-3", "\"Tint\":-3,\"Tint\":4")]
    [DataRow("{", "{\"SourcePath\":\"sample.jpg\",")]
    [DataRow("-287", "-301")]
    [DataRow("-287", "2147483648")]
    [DataRow("-287", "0.5")]
    [DataRow("-287", "\"12\"")]
    [DataRow("-287", "null")]
    [DataRow("100", "101")]
    public void RejectsUnsupportedSchemaAmbiguousFieldsAndInvalidValues(string original, string replacement)
    {
        using var workspace = new TestWorkspace();
        string path = Path.Combine(workspace.Root, "bad.vestige-edit");
        File.WriteAllText(path, Sample.Replace(original, replacement));
        Assert.Throws<InvalidDataException>(() => DevelopRecipe.Read(path));
    }

    [TestMethod]
    public void LimitsInputToSixteenKiBEvenForValidJson()
    {
        using var workspace = new TestWorkspace();
        string path = Path.Combine(workspace.Root, "large.vestige-edit");
        File.WriteAllText(path, Sample.PadRight(16 * 1024));
        Assert.AreEqual(-287, DevelopRecipe.Read(path).Exposure);
        File.AppendAllText(path, " ");
        Assert.Throws<InvalidDataException>(() => DevelopRecipe.Read(path));
    }
}
