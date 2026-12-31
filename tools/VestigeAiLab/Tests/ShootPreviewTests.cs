using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Text.Json.Nodes;
using VestigeAiLab;
using static ShootReviewTests;

[TestClass]
public class ShootPreviewTests
{
    [TestMethod]
    public async Task EightPreviewsMatchTheReviewedDraftAndLockedPixels()
    {
        var (draft,opts,_,_) = Golden();
        var root = Directory.CreateTempSubdirectory();
        try
        {
            string output = Path.Combine(root.FullName,"gallery");
            string[] args = ["shoot-preview",..opts,"--out",output];
            string json = Wire.Json(draft);
            var dry = JsonNode.Parse(await Run(json,args))!;
            Assert.IsFalse(Path.Exists(output));
            string[] write = [..args,"--confirm-write","--review",dry["review"]!.ToString()];
            string bare = await Run(json,["shoot-review",..opts,"--action","none"]);
            await Assert.ThrowsAsync<LabError>(()=>Run(bare,write));
            Assert.IsFalse(Path.Exists(output));
            var report = await Run(json,write);
            Assert.AreEqual(report,File.ReadAllText(Path.Combine(output,"report.json")));
            var results = JsonNode.Parse(report)!["results"]!.AsArray();
            Assert.HasCount(8,results);
            for(int i=0;i<results.Count;i++)
            {
                var row = results[i]!;
                var id = draft.Selected[i];
                bool locked = draft.Items.Single(x=>x.Id==id).Edited;
                Assert.AreEqual(id,row["pick"]!["id"]!.ToString());
                Assert.AreEqual(locked ? 0 : 10,row["pick"]!["exposure"]!.GetValue<int>());
                Assert.AreEqual("no-region",row["retouch"]!.ToString());
                using var pair = new Bitmap(Path.Combine(output,$"{i+1:00}-compare.png"));
                using var frame = new Bitmap(Path.Combine(output,$"{i+1:00}-frame.png"));
                Assert.AreEqual(256,pair.Width);
                Assert.AreEqual(144,frame.Width);
                int changed=0, covered=0;
                for(int y=0;y<96;y++) for(int x=0;x<128;x++)
                {
                    var edited = pair.GetPixel(x+128,y);
                    if(edited!=pair.GetPixel(x,y)) changed++;
                    if(frame.GetPixel(x+8,y+8)!=edited) covered++;
                }
                Assert.AreEqual(0,covered);
                Assert.AreEqual(locked,changed==0);
            }
            await Assert.ThrowsAsync<LabError>(()=>Run(json,write));
        }
        finally { root.Delete(true); }
    }

    [TestMethod]
    public async Task RiskyEditsAreFlaggedAndOriginalUsesBarePixels()
    {
        var (draft,opts,_,_) = Golden();
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var catalog = ShootCatalog.Scan(null,20,false,default);
            var policy = new ShootPolicy(10,[opts[4]],[opts[8]],[opts[6]]);
            var decision = draft.Decision!;
            var extreme = decision with { Choices=decision.Choices.Select((c,i)=>i==1 ? c : c with { Exposure=60,Protect=0,Saturation=20 }).ToArray() };
            string json = Wire.Json(extreme.Bind(catalog,policy));
            async Task<JsonArray> Render(string text,string name)
            {
                string[] args = ["shoot-preview",..opts,"--out",Path.Combine(root.FullName,name)];
                var dry = JsonNode.Parse(await Run(text,args))!;
                var report = await Run(text,[..args,"--confirm-write","--review",dry["review"]!.ToString()]);
                return JsonNode.Parse(report)!["results"]!.AsArray();
            }
            var rows = await Render(json,"strong");
            Assert.IsTrue(rows.Any(row=>row!["risk"]!.GetValue<bool>()));
            var bare = await Run(json,["shoot-review",..opts,"--action","original"]);
            foreach(var row in await Render(bare,"original"))
            {
                Assert.AreEqual("none",row!["pick"]!["frame"]!.ToString());
                Assert.AreEqual(row["before"]!.ToString(),row["after"]!.ToString());
                Assert.AreEqual(128,row["width"]!.GetValue<int>());
            }
        }
        finally { root.Delete(true); }
    }
}
