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

    [TestMethod]
    public async Task EmptySelectionShowsReasonsWithoutRenderingRejectedOrUnavailableFiles()
    {
        var folder = root.CreateSubdirectory("input");
        foreach (string name in new[]{"black","white"})
        {
            using var bitmap = new System.Drawing.Bitmap(96,96);
            using (var g=System.Drawing.Graphics.FromImage(bitmap))
                g.Clear(name=="black" ? System.Drawing.Color.Black : System.Drawing.Color.White);
            bitmap.Save(Path.Combine(folder.FullName,name+".png"),System.Drawing.Imaging.ImageFormat.Png);
        }
        File.WriteAllText(Path.Combine(folder.FullName,"missing.nef"),"placeholder");
        var catalog = ShootCatalog.Scan(folder.FullName,20,false,default);
        var rejected = catalog.Rows.First(x=>x.Stats!=null);
        var opted = new[]{"--input",folder.FullName,"--snapshot",catalog.Snapshot,"--reject",rejected.Id};
        var dry=JsonNode.Parse(await Run(opted,"preview\nquit"))!;
        Assert.AreEqual(1,events.Last()["detail"]!["thumbnails"]!.GetValue<int>());
        Assert.IsTrue(events.Last()["detail"]!["reviewOnly"]!.GetValue<bool>());
        Assert.AreEqual(1,dry["reasons"]!["technical-risk"]!.GetValue<int>());
        Assert.AreEqual(1,dry["reasons"]!["rejected"]!.GetValue<int>());
        Assert.AreEqual(1,dry["counts"]!["unprocessed"]!.GetValue<int>());
        Assert.IsFalse(Path.Exists(proofs));
        var error=await Assert.ThrowsAsync<LabError>(()=>Run(opted,"preview\nwrite\nexport\ndeliver"));
        Assert.AreEqual("empty-selection",error.Message);
        Assert.IsFalse(Path.Exists(share));
        Assert.AreEqual("review-only",events[^1]["status"]!.ToString());
        using var board = new System.Drawing.Bitmap(Path.Combine(proofs,"collection.png"));
        var draft = Wire.Read<ShootDraft>(File.ReadAllText(Path.Combine(proofs,"draft.json")));
        Assert.HasCount(3,draft.Items);
        for(int i=0;i<draft.Items.Length;i++)
        {
            var item = draft.Items[i];
            if(item.Reason=="technical-risk")
            {
                Assert.AreNotEqual(board.GetPixel(0,0),board.GetPixel(120+240*i,80));
                continue;
            }
            Assert.AreEqual(board.GetPixel(0,0),board.GetPixel(120+240*i,80));
            await Assert.ThrowsAsync<LabError>(()=>Run(opted,$"rescue {i+1}"));
        }
        Assert.IsEmpty(Directory.GetFiles(proofs,"*-frame.png"));
    }

    [TestMethod]
    public async Task ExplicitRescueIsReversibleAndFullBoardCoversLastCandidate()
    {
        var catalog=ShootCatalog.Scan(null,20,false,default);
        var basis = new ShootDecision([],[],[],Enumerable.Range(1,100).ToArray()).Bind(catalog,new(10,[],[],[]));
        var path=Path.Combine(root.FullName,"zero.json");
        File.WriteAllText(path,Wire.Json(basis));
        var closed=JsonNode.Parse(await Run(["--demo","--draft",path],
            "preview\nwrite\nrescue 100\nundo\nredo\nall\nwrite\nquit"))!;
        Assert.AreEqual(200,closed["renderLoads"]!.GetValue<int>());
        Assert.AreEqual(100,closed["picks"]![0]!.GetValue<int>());
        CollectionAssert.AreEqual(new[]{1,0,1},events.Where(x=>x["status"]!.ToString()=="revised")
            .Select(x=>x["picks"]!.AsArray().Count).ToArray());
        using var board=new System.Drawing.Bitmap(Path.Combine(proofs,"collection.png"));
        Assert.AreEqual(4200,board.Height);
        Assert.AreNotEqual(board.GetPixel(0,0),board.GetPixel(1080,4070));
        var report=Wire.Read<ShootProof>(File.ReadAllText(Path.Combine(proofs+"-02","report.json")));
        Assert.AreEqual("rules",report.Results.Single().Origin);
        Assert.AreEqual(catalog.Rows[^1].Id,report.Results.Single().Pick.Id);
        Assert.IsFalse(Path.Exists(share));
    }

    [TestMethod]
    public async Task SinglePickRetainsItsLookAcrossReloadGroupChangeAndJpegDelivery()
    {
        var (draft,opts,_,_) = ShootReviewTests.Golden();
        int n=Array.FindIndex(draft.Items,x=>x.Id==draft.Selected[0])+1;
        string saved = Path.Combine(root.FullName,"approved.json");
        File.WriteAllText(saved,Wire.Json(draft));
        await Run([..opts,"--draft",saved],$"lighter\ndark\npin {n}\npreview\nwrite\nexport\ndeliver\nquit");
        var snapshot=Path.Combine(proofs,"draft.json");
        var original=Wire.Read<ShootProof>(File.ReadAllText(Path.Combine(proofs,"report.json")));
        Assert.AreEqual(5,original.Results[0].Pick.Exposure);
        Assert.AreEqual("dark",original.Results[0].Pick.Frame);
        var next=Path.Combine(root.FullName,"new");
        var finalShare=Path.Combine(root.FullName,"final");
        args=["shoot-session","--out",next,"--share",finalShare];
        string result=await Run([..opts,"--draft",snapshot],$"original\nunpin {n}\nundo\npreview\nwrite\nexport\ndeliver\nquit");
        Assert.AreEqual(n,JsonNode.Parse(result)!["pinned"]![0]!.GetValue<int>());
        var after=Wire.Read<ShootProof>(File.ReadAllText(Path.Combine(next,"report.json")));
        Assert.AreEqual(original.Results[0],after.Results[0]);
        Assert.IsTrue(after.Results.Skip(1).All(x=>x.Pick.Frame=="none" && x.Pick.Exposure==0));
        Assert.AreNotEqual(original.Results[2].FrameDigest,after.Results[2].FrameDigest);
        // Compare the actual deliveries: converting the preview PNG back to JPEG can add metadata.
        CollectionAssert.AreEqual(File.ReadAllBytes(Path.Combine(share,"01.jpg")),File.ReadAllBytes(Path.Combine(finalShare,"01.jpg")));
        CollectionAssert.AreNotEqual(File.ReadAllBytes(Path.Combine(share,"03.jpg")),File.ReadAllBytes(Path.Combine(finalShare,"03.jpg")));
        var written=File.ReadAllText(Path.Combine(next,"draft.json"));
        var redo=await ShootReviewTests.Run(written,["shoot-review",..opts,"--action","redo"]);
        var unlocked=ShootPreview.Render(ShootCatalog.Scan(null,20,false,default),Wire.Read<ShootDraft>(redo),(_,_,_,_)=>{},default);
        Assert.AreEqual("none",unlocked.Results[0].Pick.Frame);
        Assert.AreEqual(0,unlocked.Results[0].Pick.Exposure);
        var altered=JsonNode.Parse(written)!;
        altered["history"]!["pins"]![0]!["strength"]=100;
        await Assert.ThrowsAsync<LabError>(()=>ShootReviewTests.Run(altered.ToJsonString(),["shoot-check",..opts]));
    }

    [TestMethod]
    public async Task CannotSwapOrDropPinnedPickOrRemoveUserProtectionByUnpinning()
    {
        var (draft,opts,other,promote)=ShootReviewTests.Golden();
        string id=draft.Selected[0], locked=draft.Items.Single(x=>x.Edited).Id;
        Task<string> Edit(string doc,string action,string target)=>ShootReviewTests.Run(doc,
            ["shoot-review",..opts,"--action",action,"--id",target]);
        string json=Wire.Json(draft);
        var pinned=await Edit(json,"pin",id);
        foreach(var (action,target) in new[]{("pin",id),("pin",promote),("drop",id),("swap",other),("unpin",locked)})
            await Assert.ThrowsAsync<LabError>(()=>Edit(pinned,action,target));
        var released=await Edit(await Edit(pinned,"pin",locked),"unpin",locked);
        await Assert.ThrowsAsync<LabError>(()=>Edit(released,"drop",locked));
        var replaced=await Edit(await Edit(released,"unpin",id),"swap",other);
        Assert.AreEqual(other,Wire.Read<ShootDraft>(replaced).Selected[0]);
        var reset=await ShootReviewTests.Run(pinned,["shoot-review",..opts,"--action","reset"]);
        Assert.DoesNotContain("\"pins\"",reset);
        Assert.AreEqual(id,Wire.Read<ShootDraft>(reset).Selected[0]);
    }

    [TestMethod]
    public async Task FullBoardCanReturnOneToReserveAndChooseAnotherGroupWithoutChangingOthers()
    {
        var draft=Wire.Read<ShootDraft>(await ShootReviewTests.Run("","shoot","--demo"));
        Assert.HasCount(10,draft.Selected);
        int Index(string id)=>Array.FindIndex(draft.Items,x=>x.Id==id)+1;
        var groups=draft.Items.Where(x=>x.Status=="pick").Select(x=>x.Group).ToHashSet();
        var extra=draft.Items.First(x=>x.Status=="reserve" && !groups.Contains(x.Group));
        string remove=$"drop {Index(draft.Selected[3])}",add=$"promote {Index(extra.Id)}";
        await Assert.ThrowsAsync<LabError>(()=>Run(["--demo"],$"{add}\nquit"));
        await Assert.ThrowsAsync<LabError>(()=>Run(["--demo"],$"preview\n{remove}\nwrite"));
        Assert.IsFalse(Directory.Exists(proofs));
        await Run(["--demo"],$"{remove}\n{add}\nundo\nredo\npreview\nwrite\nquit");
        var after=Wire.Read<ShootDraft>(File.ReadAllText(Path.Combine(proofs,"draft.json")));
        CollectionAssert.AreEqual(draft.Selected.Where((_,i)=>i!=3).Append(extra.Id).ToArray(),after.Selected);
        Assert.AreEqual("reserve",after.Items.Single(x=>x.Id==draft.Selected[3]).Status);
        Assert.HasCount(100,after.Items);
        Assert.IsFalse(Path.Exists(share));
    }
}
