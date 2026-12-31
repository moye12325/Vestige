using System.Drawing.Imaging;
using System.Text.Json.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using VestigeAiLab;

[TestClass]
public class ShootInventoryTests
{
    private DirectoryInfo root = null!;
    private string Folder => Path.Combine(root.FullName,"input");
    private static Task<string> Run(string[] args, string text = "") => Cli.Run(args, new StringReader(text), null,
        _ => throw new AssertFailedException("offline only"), default);
    private static JsonObject Read(string text) => JsonNode.Parse(text)!.AsObject();

    [TestInitialize]
    public void Init() { root = Directory.CreateTempSubdirectory(); Directory.CreateDirectory(Folder); }
    [TestCleanup]
    public void End() => root.Delete(true);

    [TestMethod]
    public async Task PairingRequiresExplicitTrustAndBindsRawBytes()
    {
        for(int i=1;i<=100;i++)
        {
            var path = Path.Combine(Folder, $"{i:000}");
            if (i<=90)
            {
                using var bitmap = new Bitmap(96,80);
                using var g = Graphics.FromImage(bitmap);
                g.Clear(Color.FromArgb(i*2,100,128));
                g.FillRectangle(Brushes.White,i%80,0,8,65);
                bitmap.Save(path+".jpg",ImageFormat.Jpeg);
            }
            if(i<=60 || i>90) File.WriteAllText(path+".ARW", $"not real RAW {i}");
        }
        string[] args = ["shoot","--input",Folder];
        var separate = Read(await Run(args));
        Assert.AreEqual(160,separate["items"]!.AsArray().Count);
        var paired = await Run([..args,"--pair-by-stem"]);
        var doc = Read(paired);
        Assert.AreEqual(160,doc["files"]!.GetValue<int>());
        var items = doc["items"]!.AsArray();
        Assert.AreEqual(100,items.Count);
        Assert.AreEqual(60,items.Count(r=>r!["media"]!.ToString()=="jpeg-with-raw"));
        Assert.AreEqual(10,items.Count(r=>r!["status"]!.ToString()=="unprocessed" && r["reason"]!.ToString()=="raw-only"));
        Assert.AreEqual(paired,await Run(["shoot-check","--input",Folder,"--pair-by-stem"],paired));
        File.AppendAllText(Path.Combine(Folder,"001.ARW"),"changed");
        var err = await Assert.ThrowsAsync<LabError>(() => Run(["shoot-check","--input",Folder,"--pair-by-stem"],paired));
        Assert.AreEqual("stale",err.Message);
        File.WriteAllText(Path.Combine(Folder,"001.NEF"),"different RAW");
        File.WriteAllText(Path.Combine(Folder,"broken.png"),"bad");
        var mixed = Read(await Run([..args,"--pair-by-stem"]))["items"]!.AsArray();
        Assert.AreEqual(103,mixed.Count);
        Assert.AreEqual(3,mixed.Count(r=>r!["reason"]!.ToString()=="ambiguous-pair"));
        Assert.AreEqual(1,mixed.Count(r=>r!["reason"]!.ToString()=="decode"));
    }

    [TestMethod]
    public async Task SheetIsReviewedFreshAndDoesNotOverwrite()
    {
        var input = await Run(["shoot","--demo"]);
        var path = Path.Combine(root.FullName,"sheet.png");
        string[] args = ["shoot-sheet","--demo","--out",path];
        var dry = Read(await Run(args,input));
        Assert.AreEqual("dry-run", dry["status"]!.ToString());
        Assert.IsFalse(File.Exists(path));
        string[] confirm = ["--confirm-write","--review",dry["review"]!.ToString()];
        await Assert.ThrowsAsync<LabError>(() => Run([..args,"--confirm-write"],input));
        await Assert.ThrowsAsync<LabError>(() => Run(["shoot-sheet","--demo","--out",path+".png",..confirm],input));
        Assert.AreEqual("written",Read(await Run([..args,..confirm],input))["status"]!.ToString());
        using var b = new Bitmap(path);
        Assert.AreEqual(1200,b.Width);
        Assert.AreEqual(400,b.Height);
        for(int i=0;i<10;i++) Assert.AreNotEqual(b.GetPixel(0,0),b.GetPixel(i%5*240+120,i/5*200+100));
        await Assert.ThrowsAsync<LabError>(() => Run([..args,..confirm],input));
        Assert.HasCount(1,root.GetFiles());
    }
}
