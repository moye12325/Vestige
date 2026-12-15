using System.Text.Json.Nodes;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class DevelopColorRecipeTests
{
    [TestMethod]
    public void ReadsAndResavesSchemaFiveColorTools()
    {
        using var ws = new TestWorkspace();
        string path = Path.Combine(ws.Root, "color.vestige-edit");
        DevelopRecipe.SaveNew(path, new());
        var root = JsonNode.Parse(File.ReadAllBytes(path))!;
        root["Schema"] = 5;
        root["Vibrance"] = -85;
        root["Monochrome"] = true;
        root["Curve"] = JsonNode.Parse("""{"Shadows":100,"Darks":-50,"Lights":25,"Highlights":-100}""");
        var mixer = new JsonObject();
        foreach (string name in new[] { "Red", "Orange", "Yellow", "Green", "Aqua", "Blue", "Purple", "Magenta" })
            mixer[name] = new JsonObject { ["Hue"] = mixer.Count, ["Saturation"] = 100, ["Luminance"] = -100 };
        root["Mixer"] = mixer;
        File.WriteAllText(path, root.ToJsonString());
        var settings = DevelopRecipe.Read(path);
        string copy = Path.Combine(ws.Root, "copy.vestige-edit");
        DevelopRecipe.SaveNew(copy, settings);
        Assert.IsTrue(JsonNode.DeepEquals(root, JsonNode.Parse(File.ReadAllBytes(copy))));
    }

    private static DevelopSettings Layered => new(Exposure: 47)
    {
        Crop = new(2),
        Layers = new([new(new DevelopLinearMask(new(0, 0), new(1, 1)), new(Whites: 15)
        {
            Vibrance = 100, Curve = new(-100, 20, 100, -35), Monochrome = true,
            Mixer = new() { Blue = new(100, -100, 25), Green = new(-53, 91, 100) }
        }, .65, visible: false, inverted: true)])
    };

    [TestMethod]
    public void EvenHiddenLocalToolsRequireSchemaFiveAndRoundTripIndependently()
    {
        using var ws = new TestWorkspace();
        string path = Path.Combine(ws.Root, "layer.vestige-edit");
        DevelopRecipe.SaveNew(path, Layered);
        var json = JsonNode.Parse(File.ReadAllBytes(path))!;
        Assert.AreEqual(5, (int)json["Schema"]!);
        Assert.AreEqual(100, (int)json["Layers"]![0]!["Color"]!["Mixer"]!["Blue"]!["Hue"]!);
        Assert.AreEqual(Layered, DevelopRecipe.Read(path));
    }

    [TestMethod]
    public void InvalidOrMissingColorDataNeverSilentlyResetsAnEdit()
    {
        using var ws = new TestWorkspace();
        string path = Path.Combine(ws.Root, "invalid.vestige-edit");
        DevelopRecipe.SaveNew(path, Layered);
        string original = File.ReadAllText(path);
        void Reject(Action<JsonNode> change)
        {
            var json = JsonNode.Parse(original)!;
            change(json);
            File.WriteAllText(path, json.ToJsonString());
            Assert.Throws<InvalidDataException>(() => DevelopRecipe.Read(path));
        }
        static JsonNode Local(JsonNode root) => root["Layers"]![0]!["Color"]!;
        Reject(root => root["Schema"] = 4);
        Reject(root => root["Schema"] = 6);
        Reject(root => root["Vibrance"] = -101);
        Reject(root => root["Curve"] = null);
        Reject(root => root["Mixer"]!["Blue"]!["Hue"] = 101);
        Reject(root => root["Mixer"]!["Green"]!.AsObject().Remove("Saturation"));
        Reject(root => Local(root)["Mixer"]!["Aqua"] = null);
        Reject(root => Local(root)["Curve"]!["Lights"] = 101);
        Reject(root => Local(root)["Curve"]!.AsObject().Remove("Shadows"));
        Reject(root => Local(root)["Mixer"]!.AsObject().Remove("Yellow"));
        Reject(root => Local(root).AsObject().Remove("Monochrome"));
        Reject(root => Local(root)["Mixer"]!["Red"]!["FilePath"] = "private");
    }
}
