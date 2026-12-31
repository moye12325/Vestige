using System.Text.Json.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using VestigeAiLab;
using static ShootReviewTests;

[TestClass]
public class ShootDeliveryTests
{
    private DirectoryInfo root = null!;
    private string[] options = [];
    private string nine = "";
    private string gallery = "";
    private string target = "";
    private string[] Export => ["shoot-export",..options,"--preview",gallery,"--out",target];
    internal static async Task<string[]> Approve(string json,string[] args)
    {
        var dry = JsonNode.Parse(await Run(json,args))!;
        Assert.AreEqual("dry-run",dry["status"]!.ToString());
        return [..args,"--review",dry["review"]!.ToString(),"--confirm-write"];
    }
    [TestInitialize]
    public async Task Prepare()
    {
        root = Directory.CreateTempSubdirectory();
        gallery = Path.Combine(root.FullName,"proof");
        target = Path.Combine(root.FullName,"share");
        var (draft,opts,other,promote) = Golden();
        options = opts;
        var eight = await Run(Wire.Json(draft),["shoot-review",..opts,"--action","swap","--id",other]);
        nine = await Run(eight,["shoot-review",..opts,"--action","promote","--id",promote]);
        await Run(nine, await Approve(nine,["shoot-preview",..opts,"--out",gallery]));
    }
    [TestCleanup] public void Cleanup() => root.Delete(true);

    [TestMethod]
    public async Task FourthFileInterruptedBeforeRegistrationRecoversOnlyMissingWork()
    {
        var args = await Approve(nine,Export);
        Assert.IsFalse(Path.Exists(target));
        await Assert.ThrowsAsync<IOException>(()=>Cli.Run(args,new StringReader(nine),null,_=>null,default,
            afterJpeg:n=>{if (n==4) throw new IOException("simulated write failure");}));
        Assert.HasCount(4,Directory.GetFiles(target,"*.jpg"));
        Assert.HasCount(3,Directory.GetFiles(target,"*.entry.json"));
        await Assert.ThrowsAsync<LabError>(()=>Run(nine,args));
        var previous = Directory.GetFiles(target).ToDictionary(p=>p,p=>(File.GetLastWriteTimeUtc(p),ShootPreview.Digest(File.ReadAllBytes(p))));
        string[] resume = [..Export,"--resume"];
        var check = JsonNode.Parse(await Run(nine,resume))!;
        Assert.AreEqual(5,check["missing"]!.GetValue<int>());
        Assert.AreEqual(1,check["unregistered"]!.GetValue<int>());
        var ok = await Run(nine,await Approve(nine,resume));
        Assert.AreEqual("delivered",JsonNode.Parse(ok)!["status"]!.ToString());
        foreach(var pair in previous)
            Assert.AreEqual(pair.Value,(File.GetLastWriteTimeUtc(pair.Key),ShootPreview.Digest(File.ReadAllBytes(pair.Key))));
        Assert.HasCount(9,Directory.GetFiles(target,"*.entry.json"));
        Assert.HasCount(9,Directory.GetFiles(target,"*.jpg"));
        var selected = Wire.Read<ShootDraft>(nine).Selected;
        for(int i=0;i<9;i++)
        {
            using var image = new Bitmap(Path.Combine(target,$"{i+1:00}.jpg"));
            Assert.AreEqual(144,image.Width);
            Assert.AreEqual(142,image.Height);
            Assert.IsFalse(image.PropertyIdList.Intersect(new[]{0x010F,0x0110,0x8825,0x9003,0xA431}).Any());
            var entry = JsonNode.Parse(File.ReadAllText(Path.Combine(target,$"{i+1:00}.entry.json")))!;
            Assert.AreEqual(selected[i],entry["id"]!.ToString());
        }
        Assert.AreEqual("complete",JsonNode.Parse(await Run(nine,resume))!["status"]!.ToString());
        await Run(nine,["shoot-review",..options,"--action","reset"]);
        Assert.HasCount(9,Directory.GetFiles(target,"*.jpg"));
    }

    [TestMethod]
    public async Task NoApprovalForReplacedProofOrStaleTemplate()
    {
        var args = await Approve(nine,Export);
        var different = await Run(nine,["shoot-review",..options,"--action","dark"]);
        await Assert.ThrowsAsync<LabError>(()=>Run(different,Export));
        File.AppendAllText(Path.Combine(gallery,"01-frame.png"),"tampered");
        await Assert.ThrowsAsync<LabError>(()=>Run(nine,args));
        Assert.IsFalse(Path.Exists(target));
    }

    [TestMethod]
    public async Task CancellationAndForeignBytesNeverResumeBlindly()
    {
        var args = await Approve(nine,Export);
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAsync<OperationCanceledException>(()=>Cli.Run(args,new StringReader(nine),null,_=>null,cancel.Token,
            afterJpeg:n=>cancel.Cancel()));
        Assert.HasCount(1,Directory.GetFiles(target,"*.jpg"));
        Assert.IsEmpty(Directory.GetFiles(target,"*.entry.json"));
        var path = Path.Combine(target,"01.jpg");
        File.AppendAllText(path,"foreign");
        await Assert.ThrowsAsync<LabError>(()=>Run(nine,[..Export,"--resume"]));
        Assert.IsEmpty(Directory.GetFiles(target,"*.entry.json"));
    }

    [TestMethod]
    public async Task ResumeRejectsForeignDirectoryMarkerOrUnexpectedEntries()
    {
        var args = await Approve(nine,Export);
        await Run(nine,args);
        var extra = Path.Combine(target,"foreign.txt");
        File.WriteAllText(extra,"test");
        await Assert.ThrowsAsync<LabError>(()=>Run(nine,[..Export,"--resume"]));
        File.Delete(extra);
        File.AppendAllText(Path.Combine(target,"job.json"),"tampered");
        await Assert.ThrowsAsync<LabError>(()=>Run(nine,[..Export,"--resume"]));
    }

    [TestMethod]
    public async Task ChangedSourceAfterJpegIsNotRegistered()
    {
        var folder = root.CreateSubdirectory("source");
        var photo = Path.Combine(folder.FullName,"sample.png");
        using(var sample = ShootCatalog.Samples().First().Bitmap()) sample.Save(photo,System.Drawing.Imaging.ImageFormat.Png);
        string[] sourceArgs = ["--input",folder.FullName];
        var local = Wire.Read<ShootDraft>(await Run("",["shoot",..sourceArgs]));
        options = [..sourceArgs,"--keep",local.Items.Single().Id,"--snapshot",local.Snapshot];
        gallery = Path.Combine(root.FullName,"other");
        var selected = await Run("",["shoot",..options]);
        await Run(selected,await Approve(selected,["shoot-preview",..options,"--out",gallery]));
        var args = await Approve(selected,Export);
        var stale = await Assert.ThrowsAsync<LabError>(()=>Cli.Run(args,new StringReader(selected),null,_=>null,default,
            afterJpeg:n=>File.AppendAllText(photo,"changed")));
        Assert.AreEqual("stale",stale.Message);
        Assert.IsEmpty(Directory.GetFiles(target,"*.entry.json"));
    }
}
