using System.Text.Json.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using VestigeAiLab;

[TestClass]
public class ShootSessionTests
{
    private DirectoryInfo root = null!;
    private string proofs = "",share = "";
    private string[] args = [];
    private readonly List<JsonNode> events = [];
    [TestInitialize]
    public void Init()
    {
        root = Directory.CreateTempSubdirectory();
        proofs = Path.Combine(root.FullName,"proof"); share = Path.Combine(root.FullName,"share");
        args = ["shoot-session","--out",proofs,"--share",share];
    }
    [TestCleanup] public void Cleanup() => root.Delete(true);
    private Task<string> Run(string[] opts,string actions,Action<JsonNode>? onEvent=null) => Cli.Run([..args,..opts],
        new StringReader(actions),null,_=>throw new AssertFailedException("offline"),default,emit:line=>{
            var row = JsonNode.Parse(line)!;
            events.Add(row);
            onEvent?.Invoke(row);
        });

    [TestMethod]
    public async Task SessionUsesOneAnalysisAcrossReviewPreviewAndDelivery()
    {
        var folder = root.CreateSubdirectory("source");
        int i=0;
        foreach(var sample in ShootCatalog.Samples())
        {
            using var bmp = sample.Bitmap();
            bmp.Save(Path.Combine(folder.FullName,$"{++i}.png"),System.Drawing.Imaging.ImageFormat.Png);
        }
        var result = JsonNode.Parse(await Run(["--input",folder.FullName],
            "preview\nwrite\nlighter\nundo\nredo\npreview\nwrite\nexport\ndeliver\nquit\n"))!;
        Assert.AreEqual(100,result["decodeAttempts"]!.GetValue<int>());
        Assert.AreEqual(100,result["renderLoads"]!.GetValue<int>()); // two boards (10+30) + two frozen render checks (10)
        Assert.IsTrue(events.Where(x=>x["decodeAttempts"]!=null).All(x=>x["decodeAttempts"]!.GetValue<int>()==100));
        Assert.AreEqual("delivered",events.Last()["status"]!.ToString());
        Assert.HasCount(10,Directory.GetFiles(share,"*.jpg"));
        Assert.IsTrue(File.Exists(Path.Combine(proofs,"draft.json")));
        var revised = Path.Combine(proofs+"-02","draft.json");
        var draft = Wire.Read<ShootDraft>(File.ReadAllText(revised));
        Assert.AreEqual(50,draft.History!.Strength);
        Assert.IsTrue(File.Exists(Path.Combine(proofs+"-02","collection.png")));
        var reopened = await Run(["--input",folder.FullName,"--draft",revised],"quit\n");
        Assert.AreEqual(result["revision"]!.ToString(),JsonNode.Parse(reopened)!["revision"]!.ToString());
    }

    [TestMethod]
    public async Task NeverWritesOnDryOrStaleConsentAndCannotSend()
    {
        await Run(["--demo"],"preview\nquit\n");
        Assert.IsFalse(Directory.Exists(proofs));
        foreach(string actions in new[]{"write","preview\nwhite\nwrite","export","deliver","preview\ndeliver","send-features","swap 999","write c:/bad"})
            await Assert.ThrowsAsync<LabError>(()=>Run(["--demo"],actions));
        await Assert.ThrowsAsync<LabError>(()=>Run(["--demo","--provider","codex"],"preview\nwrite"));
        Assert.IsFalse(Path.Exists(proofs) || Path.Exists(share));
    }

    [TestMethod]
    public async Task CatalogCannotOutliveChangedBytes()
    {
        var folder = root.CreateSubdirectory("input");
        string path = Path.Combine(folder.FullName,"one.png");
        using(var bmp = ShootCatalog.Samples().First().Bitmap()) bmp.Save(path,System.Drawing.Imaging.ImageFormat.Png);
        var error = await Assert.ThrowsAsync<LabError>(()=>Run(["--input",folder.FullName],"preview\nwrite",row=>{
            if (row["status"]!.ToString()=="dry-run") File.AppendAllText(path,"different");
        }));
        Assert.AreEqual("stale",error.Message);
        Assert.IsFalse(Path.Exists(proofs));
    }

    [TestMethod]
    public async Task ReloadDecisionThenSwapAndPromoteByVisualIndex()
    {
        var (draft,opts,other,promote) = ShootReviewTests.Golden();
        string receipt = Path.Combine(root.FullName,"approved.json");
        File.WriteAllText(receipt,Wire.Json(draft));
        int Index(string id) => Array.FindIndex(draft.Items,r=>r.Id==id)+1;
        await Run([..opts,"--draft",receipt],$"swap {Index(other)}\npromote {Index(promote)}\npreview\nwrite\nquit");
        var result = Wire.Read<ShootDraft>(File.ReadAllText(Path.Combine(proofs,"draft.json")));
        Assert.AreEqual(other,result.Selected[0]);
        Assert.AreEqual(promote,result.Selected[^1]);
        Assert.HasCount(9,result.Selected);
        Assert.IsFalse(Path.Exists(share));
    }
}
