using System.Text.Json.Nodes;
using Vestige.Imaging;

namespace Vestige.Tests;

[TestClass]
public sealed class DevelopMissingCoordinatesTests
{
    [TestMethod]
    [DataRow("Brush", "{}")]
    [DataRow("Brush", "{\"X\":0.25}")]
    [DataRow("Brush", "{\"Y\":0.75}")]
    [DataRow("Linear", "{}")]
    [DataRow("Radial", "{}")]
    public void IncompletePointMustNotApplyOrDiscardRedo(string kind, string point)
    {
        using var ws = new TestWorkspace();
        string path = Path.Combine(ws.Root, "synthetic.vestige-edit");
        DevelopMask mask = kind switch
        {
            "Brush" => new DevelopBrushMask([new(.4, .2)], .125),
            "Linear" => new DevelopLinearMask(new(.4, .2), new(1, 1)),
            _ => new DevelopRadialMask(new(.4, .2), .25, .25)
        };
        var edit = new DevelopSettings { Layers = new([new(mask, new(100))]) };
        var session = new DevelopSession();
        session.Set(edit);
        session.Set(new(50));
        session.Undo();
        DevelopRecipe.SaveNew(path, edit);
        var json = JsonNode.Parse(File.ReadAllText(path))!;
        var shape = json["Layers"]![0]!["Mask"]!;
        if (kind == "Brush") shape["Strokes"]![0]![0] = JsonNode.Parse(point);
        else shape[kind == "Linear" ? "Start" : "Center"] = JsonNode.Parse(point);
        File.WriteAllText(path, json.ToJsonString());
        Assert.ThrowsExactly<InvalidDataException>(() => session.Set(DevelopRecipe.Read(path)));
        Assert.AreEqual(edit, session.Current);
        Assert.IsTrue(session.CanRedo);
    }

    [TestMethod]
    public void ExplicitZeroCoordinatesRemainValid()
    {
        using var ws = new TestWorkspace();
        string path = Path.Combine(ws.Root, "origin.vestige-edit");
        var brush = new DevelopBrushMask([new(0, 0)], .125);
        var edit = new DevelopSettings { Layers = new([new(brush, new(100))]) };
        DevelopRecipe.SaveNew(path, edit);
        Assert.AreEqual(edit, DevelopRecipe.Read(path));
    }
}
