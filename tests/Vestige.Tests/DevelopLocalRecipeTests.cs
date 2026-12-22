using System.Text.Json.Nodes;
using System.Windows;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class DevelopLocalRecipeTests
{
    private static DevelopSettings Sample => new DevelopSettings(29, -33, 78, 3, -4, -29, 11)
    {
        Layers = new([
            new(new DevelopLinearMask(new(.5, .2), new(.3, .8)), new(13, 30, 12, 8, -9, -10, 100, Blacks: 26, Whites: -37), .66, false),
            new(new DevelopRadialMask(new(.5, .5), .24, .37, .1, -33), new(Contrast: -30), inverted: true),
            new(DevelopBrushMask.FromStrokes([[new(.1, .7)], [new(.9, .1), new(.9, .9)]], .035, .9), new(-50))
        ])
    };

    [TestMethod]
    [DataRow(0)]
    [DataRow(3)]
    public void SchemaFourRoundTripsAllLayersAndOnlyEditParameters(int turns)
    {
        using var ws = new TestWorkspace();
        string path = Path.Combine(ws.Root, "private.vestige-edit");
        var edit = Sample with { Crop = turns == 0 ? new() : new(turns, .1, .2, .9, .75) };
        DevelopRecipe.SaveNew(path, edit);
        string body = File.ReadAllText(path);
        var json = JsonNode.Parse(body)!.AsObject();
        Assert.AreEqual(4, (int)json["Schema"]!);
        Assert.AreEqual(26, (int)json["Layers"]![0]!["Color"]!["Blacks"]!);
        Assert.AreEqual(-37, (int)json["Layers"]![0]!["Color"]!["Whites"]!);
        Assert.IsFalse(body.Contains("private", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(body.Contains("Path", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(body.Contains("Image", StringComparison.OrdinalIgnoreCase));
        var reload = DevelopRecipe.Read(path);
        Assert.AreEqual(edit, reload);
        Assert.AreEqual(0d, reload.Layers[2].Prepare(500, 500).Weight(.5, .4));
    }

    [TestMethod]
    public void SchemaThreeLocalRecipeDefaultsNewToneRegionsToZero()
    {
        using var ws = new TestWorkspace();
        string path = Path.Combine(ws.Root, "legacy-local.vestige-edit");
        DevelopRecipe.SaveNew(path, Sample);
        var json = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        json["Schema"] = 3;
        json["Blacks"]!.Parent!.AsObject().Remove("Blacks");
        json["Whites"]!.Parent!.AsObject().Remove("Whites");
        foreach (var layer in json["Layers"]!.AsArray())
        {
            var color = layer!["Color"]!.AsObject();
            color.Remove("Blacks");
            color.Remove("Whites");
        }
        File.WriteAllText(path, json.ToJsonString());
        var legacy = DevelopRecipe.Read(path);
        Assert.AreEqual(0, legacy.Blacks);
        Assert.AreEqual(0, legacy.Whites);
        Assert.AreEqual(0, legacy.Layers[0].Settings.Blacks);
        Assert.AreEqual(0, legacy.Layers[0].Settings.Whites);
    }

    [TestMethod]
    public void SupportsLargeBrushRecipesButKeepsLegacyAndAbsoluteSizeLimits()
    {
        using var ws = new TestWorkspace();
        string path = Path.Combine(ws.Root, "brush.vestige-edit");
        var strokes = Enumerable.Range(0, DevelopLayers.MaxPoints).Select(i =>
            new Point[] { new(i / (double)DevelopLayers.MaxPoints, Math.PI / 10) });
        var brush = DevelopBrushMask.FromStrokes(strokes, .05);
        var settings = new DevelopSettings { Layers = new([new(brush, new(-73))]) };
        DevelopRecipe.SaveNew(path, settings);
        Assert.IsGreaterThan(16384L, new FileInfo(path).Length);
        Assert.AreEqual(settings, DevelopRecipe.Read(path));
        File.WriteAllText(path, File.ReadAllText(path).PadRight(2 * 1024 * 1024 + 1));
        Assert.Throws<InvalidDataException>(() => DevelopRecipe.Read(path));
    }

    [TestMethod]
    public void RejectsIncompleteUnknownAmbiguousOrExcessiveLocalEdits()
    {
        using var ws = new TestWorkspace();
        string path = Path.Combine(ws.Root, "bad.vestige-edit");
        DevelopRecipe.SaveNew(path, Sample);
        string good = File.ReadAllText(path);
        void Check(Action<JsonNode> change)
        {
            var json = JsonNode.Parse(good)!;
            change(json);
            File.WriteAllText(path, json.ToJsonString());
            Assert.Throws<InvalidDataException>(() => DevelopRecipe.Read(path));
        }
        Check(doc => doc["Schema"] = 1);
        Check(doc => doc["Schema"] = 2);
        Check(doc => doc["Crop"] = null);
        Check(doc => doc["Layers"] = new JsonArray());
        Check(doc => doc["Layers"] = null);
        Check(doc => doc["Layers"]![0] = null);
        Check(doc => doc["Layers"]![0]!["Opacity"] = 1.01);
        Check(doc => doc["Layers"]![0]!["Mask"] = null);
        Check(doc => doc["Layers"]![0]!["Mask"]!.AsObject().Remove("Kind"));
        Check(doc => doc["Layers"]![0]!["Mask"]!["Kind"] = "Unknown");
        Check(doc => doc["Layers"]![0]!["Mask"]!["End"] = doc["Layers"]![0]!["Mask"]!["Start"]!.DeepClone());
        Check(doc => doc["Layers"]![0]!["Mask"]!["Start"]!["X"] = -1);
        Check(doc => doc["Layers"]![0]!["Mask"]!["Start"]!["Path"] = "photo.jpg");
        Check(doc => doc["Layers"]![0]!["Color"]!["Exposure"] = -301);
        Check(doc => doc["Layers"]![1]!["Mask"]!["RadiusY"] = 0);
        Check(doc => doc["Layers"]![2]!["Mask"]!["Strokes"]![0] = null);
        Check(doc => doc["Layers"]![2]!["Mask"]!["Strokes"] = new JsonArray());
        Check(doc => { var layers = doc["Layers"]!.AsArray(); while (layers.Count <= DevelopLayers.MaxCount) layers.Add(layers[0]!.DeepClone()); });
    }
}
