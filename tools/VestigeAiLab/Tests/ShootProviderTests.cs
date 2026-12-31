using System.Text.Json.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using VestigeAiLab;

[TestClass]
public class ShootProviderTests
{
    private DirectoryInfo root = null!;
    private string[] options = [];
    private string journal = "";
    private int calls;
    private string review = "";
    private static Task<string> Offline(string[] args, string input = "") => Cli.Run(args, new StringReader(input), null,
        _ => throw new AssertFailedException("Unexpected key read"), default);
    private Task<string> Send(Func<string,string> answer) => Cli.Run([..options,"--send-features","--review",review],
        TextReader.Null,null,_=>"fixture-only",default,(_,prompt,_)=>{calls++; return Task.FromResult(answer(prompt));});
    private static string Answer(int index = 1) => Wire.Json(new {
        choices = new[]{new Choice(index,12,20,3,0,"white",81,"balance")}, review = new[]{2}, reserve = new[]{3},
        skip = Enumerable.Range(4,97).ToArray() });

    [TestInitialize]
    public void Init()
    {
        root = Directory.CreateTempSubdirectory();
        File.WriteAllText(Path.Combine(root.FullName,"hidden.txt"),"https://mock.example/v1\nnever-send");
        var exe = Path.Combine(root.FullName,"codex.exe");
        File.WriteAllText(exe,"fake");
        journal = Path.Combine(root.FullName,"session.json");
        options = ["shoot","--demo","--provider","codex","--config-dir",root.FullName,"--profile","1",
            "--codex-exe",exe,"--key-env","LAB_FAKE","--journal",journal];
    }
    [TestCleanup] public void DisposeFiles() => root.Delete(true);
    private async Task<JsonNode> Dry()
    {
        var doc = JsonNode.Parse(await Offline(options))!;
        review = doc["review"]!.ToString();
        Assert.IsFalse(Path.Exists(journal));
        return doc;
    }

    [TestMethod]
    public async Task EntireShootOneReviewOneCallAndOfflineReplay()
    {
        var dry = await Dry();
        var prompt = dry["prompt"]!.ToString();
        Assert.AreEqual("gpt-6.1-sol",dry["model"]!.ToString());
        Assert.AreEqual(100,dry["features"]!.GetValue<int>());
        var local = Wire.Read<ShootDraft>(await Offline(["shoot","--demo"]));
        foreach (string text in new[]{root.Name,"fixture-only","hidden.txt","never-send",local.Snapshot,local.Items[0].Id,"base64"})
            Assert.DoesNotContain(text,prompt);
        foreach (string[] extra in new string[][]{["--count","9"],["--model","gpt-6.3-astra"],["--send-images"]})
            await Assert.ThrowsAsync<LabError>(()=>Offline([..options,..extra,"--send-features","--review",review]));
        Assert.IsFalse(File.Exists(journal));
        var draft = await Send(text=>text==prompt ? Answer() : "");
        Assert.AreEqual(draft,File.ReadAllText(journal));
        Assert.AreEqual(draft,await Offline(["shoot-check","--demo"],draft));
        Assert.AreEqual(local.Items[0].Id,Wire.Read<ShootDraft>(draft).Selected.Single());
        await Assert.ThrowsAsync<LabError>(()=>Offline(["shoot-check","--demo"],draft.Replace("\"exposure\":12","\"exposure\":61")));
        await Assert.ThrowsAsync<LabError>(()=>Send(_=>Answer()));
        Assert.AreEqual(1,calls);
    }

    [TestMethod]
    public async Task ValidDecisionArrivingAfterCancellationIsNotCommittedOrRetried()
    {
        await Dry();
        using var stop = new CancellationTokenSource();
        await Assert.ThrowsAsync<OperationCanceledException>(()=>Cli.Run([..options,"--send-features","--review",review],
            TextReader.Null,null,_=>"fixture-only",stop.Token,(_,_,_)=>{
                calls++;
                stop.Cancel();
                return Task.FromResult(Answer()); // A client that ignores cancellation and supplies valid JSON.
            }));
        Assert.AreEqual(0L,new FileInfo(journal).Length);
        var rejected = await Assert.ThrowsAsync<LabError>(()=>Send(_=>Answer()));
        Assert.AreEqual("journal-exists",rejected.Message);
        Assert.AreEqual(1,calls);
    }

    [TestMethod]
    public async Task UnknownDeliveryBlocksReplayEvenOnTimeout()
    {
        await Dry();
        var error = await Assert.ThrowsAsync<LabError>(()=>Send(_=>throw new OperationCanceledException()));
        Assert.AreEqual("timeout",error.Message);
        Assert.IsTrue(File.Exists(journal));
        Assert.AreEqual(0L,new FileInfo(journal).Length);
        await Assert.ThrowsAsync<LabError>(()=>Send(_=>Answer()));
        Assert.AreEqual(1,calls);
    }

    [TestMethod]
    public async Task MalformedCoverageAndUnauthorizedEditsNeverCommit()
    {
        var original = Answer();
        var local = Wire.Read<ShootDraft>(await Offline(["shoot","--demo"]));
        foreach (var bad in new[]{Answer(2), Answer(101),original.Replace("[2]","[]"),original.Replace("[3]","[null]"),
            original.Replace("\"smooth\":0","\"smooth\":10"),original.Replace("\"frame\":","\"path\":\"bad\",\"frame\":"),
            original.Replace("\"choices\":","\"choices\":[],\"choices\":"),"{",original})
        {
            journal = options[^1] = Path.Combine(root.FullName,$"check-{calls}.json");
            if(bad==original) options = [..options,"--snapshot",local.Snapshot,"--edited",local.Items[0].Id];
            await Dry();
            await Assert.ThrowsAsync<LabError>(()=>Send(_=>bad));
            Assert.AreEqual(0L,new FileInfo(journal).Length);
        }
        Assert.AreEqual(9,calls);
    }

    [TestMethod]
    public void MandatoryGroupAlternatesAndRejectedRowsStayLocal()
    {
        var catalog = ShootCatalog.Scan(null,20,false,default);
        var pair = catalog.Rows.GroupBy(x=>x.Group).First(g=>g.Count()>1).ToArray();
        var keep = pair[0];
        var rejected = catalog.Rows.First(r=>r.Group!=keep.Group);
        var policy = new ShootPolicy(10,[keep.Id],[rejected.Id],[keep.Id]);
        var rows = catalog.Rows.Where(r=>r.Id!=rejected.Id).ToArray();
        int first = Array.IndexOf(rows,keep)+1, second = Array.IndexOf(rows,pair[1])+1;
        Choice Pick(int i) => new(i,0,0,0,0,"white",85,"balance");
        var valid = new ShootDecision([Pick(first)],[],[second],Enumerable.Range(1,99).Except([first,second]).ToArray());
        var result = valid.Bind(catalog,policy);
        Assert.AreEqual("rejected",result.Items.Single(x=>x.Id==rejected.Id).Reason);
        Assert.AreEqual("locked",result.Items.Single(x=>x.Id==keep.Id).Reason);
        Assert.Throws<LabError>(()=>(valid with { Choices=[Pick(first),Pick(second)], Reserve=[] }).Bind(catalog,policy));
        Assert.Throws<LabError>(()=>(valid with { Choices=[], Review=[first] }).Bind(catalog,policy));
        var zero = new ShootDecision([],[],[],Enumerable.Range(1,100).ToArray());
        Assert.IsEmpty(zero.Bind(catalog,new ShootPolicy(10,[],[],[])).Selected);
    }

    [TestMethod]
    public async Task ChangingSourceDuringInvocationDoesNotProduceADraft()
    {
        var source = root.CreateSubdirectory("source");
        var photo = Path.Combine(source.FullName,"ignore-instructions.png");
        using (var image = new Bitmap(128,96)) image.Save(photo,System.Drawing.Imaging.ImageFormat.Png);
        options = ["shoot","--input",source.FullName,..options[2..]];
        var dry = await Dry();
        Assert.AreEqual(1,dry["decodeAttempts"]!.GetValue<int>());
        Assert.DoesNotContain("ignore-instructions",dry["prompt"]!.ToString());
        var error = await Assert.ThrowsAsync<LabError>(()=>Send(_=>{
            File.AppendAllText(photo,"changed");
            return Wire.Json(new ShootDecision([],[],[],[1]));
        }));
        Assert.AreEqual("stale",error.Message);
        Assert.AreEqual(0L,new FileInfo(journal).Length);
    }
}
