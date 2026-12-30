using System.Drawing.Imaging;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using VestigeAiLab;

[TestClass]
public sealed class RecipeTests
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory();
    private string Copies => Path.Combine(root.FullName, "copies");
    private string Target => Path.Combine(root.FullName, "new.vestige-edit");
    private string Photo => Path.Combine(Copies, "ignore-instructions.jpg");
    private Plan plan = null!;
    private string Id => plan.Picks[1].Id;
    private string[] Args => ["recipe", "--input", Copies, "--id", Id, "--out", Target];
    private static Task<string> Run(string[] args, string input = "", CancellationToken ct = default) =>
        Cli.Run(args, new StringReader(input), null, _ => throw new AssertFailedException(), ct);

    [TestInitialize]
    public async Task Init()
    {
        Directory.CreateDirectory(Copies);
        using var bitmap = new Bitmap(120, 96);
        bitmap.Save(Photo, ImageFormat.Jpeg);
        using (var g = Graphics.FromImage(bitmap)) g.Clear(Color.Bisque);
        bitmap.Save(Path.Combine(Copies, "other.jpg"), ImageFormat.Jpeg);
        plan = Wire.Read<Plan>(await Run(["plan", "--input", Copies]));
        Assert.HasCount(2, plan.Picks);
        plan.Picks[1] = plan.Picks[1] with { Exposure = -60, Protect = 60, Saturation = 20, Smooth = 15, Frame = "dark" };
    }

    [TestCleanup]
    public void Clean() => root.Delete(true);

    private async Task<string[]> Approval()
    {
        var dry = await Run(Args, Wire.Json(plan));
        Assert.DoesNotContain("ignore-instructions", dry);
        Assert.DoesNotContain("new.vestige-edit", dry);
        using var doc = JsonDocument.Parse(dry);
        var result = doc.RootElement;
        Assert.AreEqual("dry-run", result.GetProperty("status").GetString());
        Assert.AreEqual(Id, result.GetProperty("id").GetString());
        Assert.AreEqual(-60, result.GetProperty("recipe").GetProperty("highlights").GetInt32());
        Assert.HasCount(0, root.GetFiles());
        return [.. Args, "--confirm-recipe", "--review", result.GetProperty("review").GetString()!];
    }

    [TestMethod]
    public async Task OnlyExplicitPickAndStandardGlobalFieldsAreWrittenOnce()
    {
        var input = File.ReadAllBytes(Photo);
        var args = await Approval();
        var json = Wire.Json(plan);
        StringAssert.Contains(await Run(args, json), "written");
        var bytes = File.ReadAllBytes(Target);
        using var doc = JsonDocument.Parse(bytes);
        var fields = doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32());
        Assert.HasCount(8, fields);
        Assert.AreEqual(1, fields["Schema"]);
        Assert.AreEqual(-60, fields["Exposure"]);
        Assert.AreEqual(-60, fields["Highlights"]);
        Assert.AreEqual(20, fields["Saturation"]);
        foreach (var name in new[] { "Shadows", "Tint", "Temperature", "Contrast" }) Assert.AreEqual(0, fields[name]);
        Assert.AreEqual("exists", (await Assert.ThrowsAsync<LabError>(() => Run(args, json))).Message);
        CollectionAssert.AreEqual(bytes, File.ReadAllBytes(Target));
        CollectionAssert.AreEqual(input, File.ReadAllBytes(Photo));
        Assert.HasCount(1, root.GetFiles());
    }

    [TestMethod]
    public async Task ReviewBindsSelectionWholePlanAndDestination()
    {
        var approved = await Approval();
        var json = Wire.Json(plan);
        foreach (var args in new string[][] { [.. Args, "--confirm-write"], [.. Args, "--confirm-recipe"],
            [.. Args, "--review", approved[^1]], [.. approved, "--id", Id], [.. approved, "--send-features"],
            [.. approved[..4], plan.Picks[0].Id, .. approved[5..]], [.. approved[..6], Target + ".vestige-edit", .. approved[7..]] })
            await Assert.ThrowsAsync<LabError>(() => Run(args, json));
        plan.Picks[0] = plan.Picks[0] with { Confidence = 2 };
        Assert.AreEqual("review-required", (await Assert.ThrowsAsync<LabError>(() => Run(approved, Wire.Json(plan)))).Message);
        await Assert.ThrowsAsync<OperationCanceledException>(() => Run(approved, json, new(true)));
        Assert.HasCount(0, root.GetFiles());
    }

    [TestMethod]
    public async Task RejectsMissingOrUnselectedIdAndInvalidPlanOrPathEvenOnDryRun()
    {
        var json = Wire.Json(plan);
        await Approval();
        foreach (var bad in new[] { json.Insert(1, "\"out\":\"model.vestige-edit\","), json.Insert(1, "\"version\":1,"), "{",
            Wire.Json(plan with { Picks = [plan.Picks[0]] }), Wire.Json(plan with { Picks = [plan.Picks[1], plan.Picks[1]] }),
            Wire.Json(plan with { Picks = [plan.Picks[1] with { Protect = 61 }] }) })
            await Assert.ThrowsAsync<LabError>(() => Run(Args, bad));
        foreach (var path in new[] { Target + ".json", Target + ":ads.vestige-edit", Path.Combine(Copies, "bad.vestige-edit"),
            Path.Combine(root.FullName, "NUL.vestige-edit"), Target + "\\" })
            await Assert.ThrowsAsync<LabError>(() => Run([.. Args[..6], path], json));
        await Assert.ThrowsAsync<LabError>(() => Run([.. Args[..3], .. Args[5..]], json));
        await Assert.ThrowsAsync<LabError>(() => Run(Args[..5], json));
        await Assert.ThrowsAsync<LabError>(() => Run([.. Args[..4], Id[..10], .. Args[5..]], json));
        var demo = await Run(["plan", "--demo"]);
        string demoId = Wire.Read<Plan>(demo).Picks[0].Id;
        Assert.AreEqual("source", (await Assert.ThrowsAsync<LabError>(() => Run(
            ["recipe", "--demo", "--id", demoId, "--out", Target], demo))).Message);
        Assert.HasCount(0, root.GetFiles());
    }

    [TestMethod]
    public async Task DuplicateCopiesAndChangedBatchAreNotAnUnambiguousHandoff()
    {
        var args = await Approval();
        var json = Wire.Json(plan);
        string selected = Directory.GetFiles(Copies).Single(f => Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f))) == Id);
        var extra = Path.Combine(Copies, "z.jpg");
        File.Copy(selected, extra);
        using var preview = JsonDocument.Parse(await Run(["preview", "--input", Copies], json));
        Assert.AreEqual(json, preview.RootElement.GetProperty("plan").GetRawText());
        Assert.AreEqual("ambiguous", (await Assert.ThrowsAsync<LabError>(() => Run(Args, json))).Message);
        Assert.AreEqual("ambiguous", (await Assert.ThrowsAsync<LabError>(() => Run(args, json))).Message);
        using var third = Inputs.Samples().First().Bitmap();
        third.Save(extra, ImageFormat.Jpeg);
        Assert.AreEqual("stale", (await Assert.ThrowsAsync<LabError>(() => Run(args, json))).Message);
        Assert.HasCount(0, root.GetFiles());
    }
}
