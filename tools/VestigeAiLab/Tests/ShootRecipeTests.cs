using System.Drawing.Imaging;
using System.Text.Json.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using VestigeAiLab;
using static ShootReviewTests;

[TestClass]
public class ShootRecipeTests
{
    private DirectoryInfo root=null!;
    private string input="", gallery="", share="", target="", json="", jpeg="";
    private string[] opts=[];
    private string[] Command(string n) => ["shoot-recipe",..opts,"--preview",gallery,"--share",share,"--number",n,"--out",target];
    [TestInitialize]
    public void Init()
    {
        root=Directory.CreateTempSubdirectory();
        input=root.CreateSubdirectory("input").FullName;
        gallery=Path.Combine(root.FullName,"proof");
        share=Path.Combine(root.FullName,"share");
        target=Path.Combine(root.FullName,"new.vestige-edit");
        jpeg=Path.Combine(input,"private.jpg");
    }
    [TestCleanup] public void End()=>root.Delete(true);

    private async Task Deliver(bool duplicate=false,bool edited=false)
    {
        using var bitmap=ShootCatalog.Samples().First().Bitmap();
        bitmap.Save(jpeg,ImageFormat.Jpeg);
        File.WriteAllText(Path.ChangeExtension(jpeg,".NEF"),"raw placeholder");
        if(duplicate) File.Copy(jpeg,Path.Combine(input,"duplicate.jpg"));
        int i=1;
        foreach(var sample in ShootCatalog.Samples().Skip(1))
        {
            using var tile=sample.Bitmap();
            tile.Save(Path.Combine(input,$"{++i}.png"),ImageFormat.Png);
        }
        var catalog=ShootCatalog.Scan(input,20,true,default);
        var pair=catalog.Rows.Single(x=>x.Media=="jpeg-with-raw");
        opts=["--input",input,"--pair-by-stem","--snapshot",catalog.Snapshot,"--keep",pair.Id];
        if(edited) opts=[..opts,"--edited",pair.Id];
        string initial=await Run("",["shoot",..opts]);
        json=await Run(initial,["shoot-review",..opts,"--action","lighter"]);
        Assert.AreEqual(pair.Id,Wire.Read<ShootDraft>(json).Selected[0]);
        await Run(json,await ShootDeliveryTests.Approve(json,["shoot-preview",..opts,"--out",gallery]));
        await Run(json,await ShootDeliveryTests.Approve(json,["shoot-export",..opts,"--preview",gallery,"--out",share]));
    }

    [TestMethod]
    public async Task ReviewedOrdinalBindsToPairedJpegAndScaledRecipeOnly()
    {
        await Deliver();
        var dry=JsonNode.Parse(await Run(json,Command("1")))!;
        Assert.IsFalse(File.Exists(target));
        Assert.AreEqual("dry-run",dry["status"]!.ToString());
        Assert.IsTrue(dry["replacesSettings"]!.GetValue<bool>());
        Assert.AreEqual(ShootPreview.Digest(File.ReadAllBytes(jpeg)),dry["sourceSha256"]!.ToString());
        Assert.AreNotEqual(dry["id"]!.ToString(),dry["sourceSha256"]!.ToString());
        Assert.DoesNotContain("private",dry.ToJsonString());
        string[] confirm=["--confirm-recipe","--review",dry["review"]!.ToString()];
        foreach(var n in new[]{"2","11","0"})
            await Assert.ThrowsAsync<LabError>(()=>Run(json,[..Command(n),..confirm]));
        await Assert.ThrowsAsync<LabError>(()=>Run(json,[..Command("1"),"--confirm-write"]));
        Assert.IsFalse(Path.Exists(target));
        var args=Command("1").Concat(confirm).ToArray();
        await Run(json,args);
        var recipe=JsonNode.Parse(File.ReadAllText(target))!.AsObject();
        Assert.AreEqual(8,recipe.Count);
        Assert.AreEqual(1,recipe["Schema"]!.GetValue<int>());
        Assert.AreEqual(-13,recipe["Highlights"]!.GetValue<int>());
        Assert.AreEqual(2,recipe["Saturation"]!.GetValue<int>());
        var report=Wire.Read<ShootProof>(File.ReadAllText(Path.Combine(gallery,"report.json")));
        Assert.AreEqual(report.Results[0].Pick.Exposure,recipe["Exposure"]!.GetValue<int>());
        await Assert.ThrowsAsync<LabError>(()=>Run(json,args));
    }

    [TestMethod]
    public async Task StaleOrIncompleteDeliveryCannotReturnARecipe()
    {
        await Deliver();
        var dry=JsonNode.Parse(await Run(json,Command("2")))!;
        string[] args=[..Command("2"),"--confirm-recipe","--review",dry["review"]!.ToString()];
        var changed=await Run(json,["shoot-review",..opts,"--action","white"]);
        await Assert.ThrowsAsync<LabError>(()=>Run(changed,args));
        string receipt=Path.Combine(share,"02.entry.json");
        File.Delete(receipt);
        var incomplete=await Assert.ThrowsAsync<LabError>(()=>Run(json,args));
        Assert.AreEqual("delivery-incomplete",incomplete.Message);
        Assert.IsFalse(File.Exists(receipt));
        File.WriteAllText(receipt,"{}");
        Assert.AreEqual("mismatch",(await Assert.ThrowsAsync<LabError>(()=>Run(json,args))).Message);
        File.AppendAllText(jpeg,"stale");
        Assert.AreEqual("stale",(await Assert.ThrowsAsync<LabError>(()=>Run(json,args))).Message);
        Assert.IsFalse(File.Exists(target));
    }

    [TestMethod]
    [DataRow(true,false,"ambiguous")]
    [DataRow(false,true,"locked-edit")]
    public async Task NoReplacingProtectedOrAmbiguousOriginal(bool duplicate,bool edited,string error)
    {
        await Deliver(duplicate,edited);
        Assert.AreEqual(error,(await Assert.ThrowsAsync<LabError>(()=>Run(json,Command("1")))).Message);
        Assert.IsFalse(File.Exists(target));
    }
}
