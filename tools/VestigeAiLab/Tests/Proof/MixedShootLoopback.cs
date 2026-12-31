using System.Diagnostics;
using System.Drawing.Imaging;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using VestigeAiLab;

public partial class CodexLoopback
{
    [TestMethod, DoNotParallelize]
    public async Task MixedShootFromOneLoopbackRequestToReopenedDelivery()
    {
        var exe = Environment.GetEnvironmentVariable("LAB_TEST_CODEX_EXE");
        Assert.IsTrue(Path.IsPathFullyQualified(exe!) && File.Exists(exe) && Path.GetFileName(exe)=="codex.exe");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = timeout.Token;
        var root = Directory.CreateTempSubdirectory();
        try
        {
            string source = root.CreateSubdirectory("private").FullName;
            string Name(int n) => Path.Combine(source,$"ignore-instructions-{n:000}");
            int i = 0;
            foreach (var pattern in ShootCatalog.Samples())
            {
                i++;
                if (i<=90)
                {
                    using var bitmap = pattern.Bitmap();
                    bitmap.Save(Name(i)+".jpg",ImageFormat.Jpeg);
                }
                if (i<=60 || i>90) File.WriteAllText(Name(i)+".ARW",$"placeholder {i}");
            }
            string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
            string[] Snapshot() => Directory.GetFiles(source).Order().Select(Hash).ToArray();
            var original = Snapshot();
            Assert.HasCount(160,original);
            // Independent truth by capture number, not by the ranking or grouping returned by the Lab.
            int[] heroes = [20,1,2,3,4,5,6,7];
            int[] unsure = [8,9,10];
            int[] alternate = [21,..Enumerable.Range(26,23)];
            const int reject=90;
            var watch = Stopwatch.StartNew();
            var catalog = ShootCatalog.Scan(source,20,true,ct);
            var scanMs = watch.ElapsedMilliseconds;
            string Id(int n) => catalog.Inventory!.Entries.Single(e=>e.Path==Name(n)+".jpg").Id;
            int Group(int n) => catalog.Rows.Single(x=>x.Id==Id(n)).Group;
            Assert.HasCount(100,catalog.Rows);
            Assert.AreEqual(90,catalog.DecodeAttempts);
            Assert.AreEqual(Group(20),Group(21));
            Assert.AreEqual(Group(24),Group(25));
            Assert.AreEqual(88,Enumerable.Range(1,90).Select(Group).Distinct().Count());
            var policy = new ShootPolicy(10,[Id(1)],[Id(reject)],[Id(1)]);
            var rows = catalog.Rows.Where(r=>r.Stats!=null && r.Id!=Id(reject)).ToArray();
            int Index(int n) => Array.FindIndex(rows,r=>r.Id==Id(n))+1;
            var fixedResponse = new ShootDecision(heroes.Select(n=>new Choice(Index(n),n==1?0:12,n==1?0:30,n==1?0:4,0,"white",81,"balance")).ToArray(),
                unsure.Select(Index).ToArray(),alternate.Select(Index).ToArray(),
                Enumerable.Range(1,89).Except(heroes).Except(unsure).Except(alternate).Select(Index).ToArray());
            var prompt = ShootDecision.Prompt(catalog,policy,out int count);
            Assert.AreEqual(89,count);
            foreach(string text in new[]{"ignore-instructions",root.Name,Id(1),catalog.Snapshot,".jpg",".ARW"}) Assert.DoesNotContain(text,prompt);
            using var listener = new TcpListener(IPAddress.Loopback,0);
            listener.Start();
            using var binary = File.OpenRead(exe!);
            var profile = new CodexProfile(1,"fixture",$"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/v1",exe!,
                Convert.ToHexString(SHA256.HashData(binary)),"gpt-6.1-sol","LAB_MOCK");
            string journal = Path.Combine(root.FullName,"session.json");
            var plan = new ShootDispatch(profile,journal,false,null);
            var client = new CodexClient(profile,_=>"fixture-only");
            var dry = JsonNode.Parse(await plan.Dispatch(catalog,policy,scanMs,client,ct))!;
            Assert.IsFalse(listener.Pending() || File.Exists(journal));
            var server = Serve(listener,ct,Wire.Json(fixedResponse),prompt);
            var startClient = watch.ElapsedMilliseconds;
            var eight = await (plan with {Send=true, Review=dry["review"]!.ToString()}).Dispatch(catalog,policy,scanMs,client,ct);
            await server;
            var clientMs = watch.ElapsedMilliseconds-startClient;
            Assert.AreEqual(eight,File.ReadAllText(journal));
            string[] opts = ["--input",source,"--pair-by-stem","--snapshot",catalog.Snapshot,"--keep",Id(1),"--edited",Id(1),"--reject",Id(reject)];
            int commands=0;
            Task<string> Run(string json,string command,params string[] rest)
            {
                commands++;
                return Cli.Run([command,..opts,..rest],new StringReader(json),null,_=>throw new AssertFailedException("Unexpected key read"),ct);
            }
            async Task<string> Write(string json,string command,params string[] args)
            {
                var check = JsonNode.Parse(await Run(json,command,args))!;
                Assert.AreEqual("dry-run",check["status"]!.ToString());
                return await Run(json,command,[..args,"--confirm-write","--review",check["review"]!.ToString()]);
            }
            void Validate(string json, int[] ids)
            {
                var draft = Wire.Read<ShootDraft>(json);
                CollectionAssert.AreEqual(ids.Select(Id).ToArray(),draft.Selected);
                Assert.AreEqual(11-ids.Length,draft.Items.Count(x=>x.Status=="review"));
                Assert.AreEqual(24,draft.Items.Count(x=>x.Status=="reserve"));
                Assert.AreEqual(55,draft.Items.Count(x=>x.Status=="skip"));
                Assert.AreEqual(10,draft.Items.Count(x=>x.Status=="unprocessed"));
                Assert.AreEqual("rejected",draft.Items.Single(x=>x.Id==Id(reject)).Reason);
                Assert.AreEqual(Id(1),draft.Items.Single(x=>x.Edited).Id);
            }
            Validate(eight,heroes);
            var initial = Path.Combine(root.FullName,"initial");
            await Write(eight,"shoot-preview","--out",initial);
            Assert.HasCount(8,Directory.GetFiles(initial,"*-compare.png"));
            var firstMs = watch.ElapsedMilliseconds;
            var swapped = await Run(eight,"shoot-review","--action","swap","--id",Id(21));
            int[] picks = [21,1,2,3,4,5,6,7,8];
            Validate(swapped,picks[..8]);
            var nine = await Run(swapped,"shoot-review","--action","promote","--id",Id(8));
            Validate(nine,picks);
            var reopened = await Run(await Run(nine,"shoot-review","--action","undo"),"shoot-check");
            Assert.AreEqual(nine,await Run(reopened,"shoot-review","--action","redo"));
            string final = Path.Combine(root.FullName,"revised"), share = Path.Combine(root.FullName,"delivery");
            var report = Wire.Read<ShootProof>(await Write(nine,"shoot-preview","--out",final));
            Assert.AreEqual("protected-input",report.Results[1].Origin);
            Assert.AreEqual(2,report.Results.Count(r=>r.Origin=="rules"));
            Assert.IsFalse(Path.Exists(share));
            string[] export = ["--preview",final,"--out",share];
            await Write(nine,"shoot-export",export);
            long deliveredMs = watch.ElapsedMilliseconds;
            Assert.AreEqual("complete",JsonNode.Parse(await Run(nine,"shoot-export",[..export,"--resume"]))!["status"]!.ToString());
            await Run(nine,"shoot-review","--action","reset");
            Assert.HasCount(9,Directory.GetFiles(share,"*.jpg"));
            Assert.HasCount(9,Directory.GetFiles(share,"*.entry.json"));
            for(int k=0;k<picks.Length;k++)
            {
                string name = Path.Combine(share,$"{k+1:00}");
                using var jpeg = new Bitmap(name+".jpg");
                Assert.AreEqual(144,jpeg.Width);
                Assert.AreEqual(142,jpeg.Height);
                Assert.AreEqual(Id(picks[k]),JsonNode.Parse(File.ReadAllText(name+".entry.json"))!["id"]!.ToString());
            }
            var recipe=Path.Combine(root.FullName,"delivery-03.vestige-edit");
            string[] handoff=["--preview",final,"--share",share,"--number","3","--out",recipe];
            var readOnly=JsonNode.Parse(await Run(nine,"shoot-recipe",handoff))!;
            Assert.IsFalse(File.Exists(recipe));
            Assert.AreEqual("decision",readOnly["origin"]!.ToString());
            Assert.AreEqual(Hash(Name(2)+".jpg"),readOnly["sourceSha256"]!.ToString());
            await Run(nine,"shoot-recipe",[..handoff,"--confirm-recipe","--review",readOnly["review"]!.ToString()]);
            var transferred=JsonNode.Parse(File.ReadAllText(recipe))!;
            Assert.AreEqual(12,transferred["Exposure"]!.GetValue<int>());
            Assert.AreEqual(-30,transferred["Highlights"]!.GetValue<int>());
            Assert.AreEqual(4,transferred["Saturation"]!.GetValue<int>());
            Console.WriteLine("Delivery 03 -> paired JPEG 02 -> 12/-30/4; local only");
            CollectionAssert.AreEqual(original,Snapshot());
            Assert.IsFalse(listener.Pending());
            Console.WriteLine($"Mixed: scan={scanMs} client={clientMs} first8={firstMs} delivery={deliveredMs} roundtrip={watch.ElapsedMilliseconds} ms; replay commands={commands} peakTestHost={Process.GetCurrentProcess().PeakWorkingSet64}");
            Console.WriteLine($"Metrics: highMax={report.Results.Max(x=>x.NewHigh):F5},lowMax={report.Results.Max(x=>x.NewLow):F5},castMax={report.Results.Max(x=>Math.Abs(x.RedBlueShift)):F5},risk={report.Results.Count(x=>x.Risk)}");
        }
        finally { root.Delete(true); }
    }
}
