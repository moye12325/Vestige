using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Text.Json.Nodes;
using VestigeAiLab;

[TestClass]
public class ShootReviewTests
{
    internal static Task<string> Run(string input, params string[] args) => Cli.Run(args,new StringReader(input),null,
        _ => throw new AssertFailedException("unexpected key access"), default);

    internal static (ShootDraft Draft, string[] Options, string Other, string Promote) Golden()
    {
        var catalog = ShootCatalog.Scan(null,20,false,default);
        var groups = catalog.Rows.GroupBy(x=>x.Group).ToArray();
        var pair = groups.First(g=>g.Count()==2).ToArray();
        var single = groups.Where(g=>g.Count()==1).Select(g=>g.First()).ToArray();
        var picked = new[]{pair[0]}.Concat(single.Take(7)).ToArray();
        var locked = single[0]; var reject = single[^1];
        var policy = new ShootPolicy(10,[locked.Id],[reject.Id],[locked.Id]);
        var rows = catalog.Rows.Where(x=>x.Id!=reject.Id).ToArray();
        int N(Observation r) => Array.IndexOf(rows,r)+1;
        var choices = picked.Select(x=>new Choice(N(x),x==locked?0:10,x==locked?0:35,x==locked?0:4,0,"white",85,"balance")).ToArray();
        var review = single.Skip(7).Take(3).Select(N).ToArray();
        var reserve = new[]{N(pair[1])}.Concat(single.Skip(10).Take(23).Select(N)).ToArray();
        var skip = Enumerable.Range(1,99).Except(choices.Select(x=>x.Index)).Except(review).Except(reserve).ToArray();
        var decision = new ShootDecision(choices,review,reserve,skip);
        return (decision.Bind(catalog,policy),["--demo","--snapshot",catalog.Snapshot,"--keep",locked.Id,
            "--edited",locked.Id,"--reject",reject.Id],pair[1].Id,single[7].Id);
    }

    [TestMethod]
    public async Task EightToNineSurvivesUndoReopenRedoAndTemplateChange()
    {
        var (draft,opts,other,promote) = Golden();
        void Verify(ShootDraft d,int n)
        {
            Assert.HasCount(n,d.Selected);
            Assert.AreEqual(11-n,d.Items.Count(x=>x.Status=="review"));
            Assert.AreEqual(24,d.Items.Count(x=>x.Status=="reserve"));
            Assert.AreEqual(65,d.Items.Count(x=>x.Status=="skip"));
            Assert.AreEqual("locked",d.Items.Single(x=>x.Edited).Reason);
        }
        Verify(draft,8);
        Task<string> Edit(string json,string action,params string[] rest) => Run(json,["shoot-review",..opts,"--action",action,..rest]);
        var swapped = await Edit(Wire.Json(draft),"swap","--id",other);
        var expected = new[]{other}.Concat(draft.Selected.Skip(1)).ToArray();
        var afterSwap = Wire.Read<ShootDraft>(swapped);
        Verify(afterSwap,8);
        CollectionAssert.AreEqual(expected,afterSwap.Selected);
        Assert.AreEqual("reserve",afterSwap.Items.Single(x=>x.Id==draft.Selected[0]).Status);
        var nine = await Edit(swapped,"promote","--id",promote);
        var after = Wire.Read<ShootDraft>(nine);
        Verify(after,9);
        CollectionAssert.AreEqual(expected.Append(promote).ToArray(),after.Selected);
        var undone = await Edit(nine,"undo");
        CollectionAssert.AreEqual(expected,Wire.Read<ShootDraft>(undone).Selected);
        var reopened = await Run(undone,["shoot-check",..opts]);
        Assert.AreEqual(nine,await Edit(reopened,"redo"));
        var less = await Edit(nine,"lighter");
        StringAssert.Contains(less,"\"strength\":50");
        var bare = await Edit(less,"none");
        StringAssert.Contains(bare,"\"template\":\"none\"");
        Assert.AreEqual(bare,await Edit(await Edit(bare,"undo"),"redo"));
        var newBranch = await Edit(undone,"dark");
        await Assert.ThrowsAsync<LabError>(()=>Edit(newBranch,"redo"));
        CollectionAssert.AreEqual(draft.Selected,Wire.Read<ShootDraft>(await Edit(bare,"reset")).Selected);
    }

    [TestMethod]
    public async Task ForbidInvalidHistoryLockedOrRejectedChangesAndUnrelatedSwaps()
    {
        var (draft,opts,other,promote) = Golden();
        var json = Wire.Json(draft);
        foreach(var id in new[]{draft.Items.Single(x=>x.Edited).Id,draft.Items.Single(x=>x.Reason=="rejected").Id,promote,"unexpected"})
            await Assert.ThrowsAsync<LabError>(()=>Run(json,["shoot-review",..opts,"--action","swap","--id",id]));
        var edit = await Run(json,["shoot-review",..opts,"--action","swap","--id",other]);
        var undo = await Run(edit,["shoot-review",..opts,"--action","undo"]);
        var stale = JsonNode.Parse(undo)!;
        stale["history"]!["changes"]![0]!["id"] = "not-selected";
        await Assert.ThrowsAsync<LabError>(()=>Run(stale.ToJsonString(),["shoot-check",..opts]));
        await Assert.ThrowsAsync<LabError>(()=>Run(edit,["shoot-check","--demo"]));
    }
}
