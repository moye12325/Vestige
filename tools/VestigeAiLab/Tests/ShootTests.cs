using System.Drawing.Imaging;
using System.Text.Json.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using VestigeAiLab;

[TestClass]
public class ShootTests
{
    private static Task<string> Run(string[] args, string stdin = "") => Cli.Run(args, new StringReader(stdin), null,
        _ => throw new AssertFailedException("Unexpected credential access"), default);
    private static JsonObject Read(string text) => JsonNode.Parse(text)!.AsObject();
    private static string[] Picks(JsonObject doc) => doc["selected"]!.AsArray().Select(x => x!.ToString()).ToArray();

    [TestMethod]
    public async Task GlobalNotPerChunkAndReplayChecksEveryRow()
    {
        var json = await Run(["shoot", "--demo", "--json"]);
        var doc = Read(json);
        Assert.AreEqual(2, doc["version"]!.GetValue<int>());
        Assert.AreEqual("rules", doc["source"]!.ToString());
        var items = doc["items"]!.AsArray();
        Assert.AreEqual(100, items.Count);
        Assert.AreEqual(100, items.Select(x => x!["id"]!.ToString()).Distinct().Count());
        Assert.HasCount(10, Picks(doc));
        Assert.AreEqual(10, items.Where(x => x!["status"]!.ToString()=="pick").Select(x => x!["group"]!.ToString()).Distinct().Count());
        foreach (int chunk in new[]{1,7,20,24})
            Assert.AreEqual(json, await Run(["shoot", "--demo", "--chunk", chunk.ToString()]));
        Assert.AreEqual(json, await Run(["shoot-check", "--demo"], json));
        foreach (var bad in new[]{json.Replace("\"version\":2", "\"version\":2,\"path\":\"bad\""), "{", new string('x',300000)})
            await Assert.ThrowsAsync<LabError>(() => Run(["shoot-check", "--demo"], bad));
        items[0] = items[1]!.DeepClone();
        await Assert.ThrowsAsync<LabError>(() => Run(["shoot-check", "--demo"], doc.ToJsonString()));
        items.RemoveAt(0);
        await Assert.ThrowsAsync<LabError>(() => Run(["shoot-check", "--demo"], doc.ToJsonString()));
    }

    [TestMethod]
    public async Task LocksAreSnapshotBoundAndConflictsStop()
    {
        var doc = Read(await Run(["shoot", "--demo"]));
        string snap = doc["snapshot"]!.ToString();
        var first = Picks(doc)[0];
        var other = Picks(doc)[1];
        string[] args = ["shoot", "--demo", "--count", "1", "--snapshot", snap, "--keep", other, "--edited", other];
        var json = await Run([..args, "--reject", first]);
        var locked = Read(json);
        Assert.AreEqual(other, Picks(locked).Single());
        Assert.IsTrue(locked["items"]!.AsArray().Single(x => x!["id"]!.ToString()==other)!["edited"]!.GetValue<bool>());
        Assert.AreEqual(json, await Run(["shoot-check", "--demo", "--count", "1", "--snapshot", snap,
            "--keep", other, "--edited", other, "--reject", first], json));
        await Assert.ThrowsAsync<LabError>(() => Run(["shoot-check", "--demo"], json));
        await Assert.ThrowsAsync<LabError>(() => Run([..args, "--reject", other]));
        await Assert.ThrowsAsync<LabError>(() => Run(["shoot","--demo","--keep",first]));
        await Assert.ThrowsAsync<LabError>(() => Run(["shoot","--demo","--snapshot","old","--keep",first]));
        await Assert.ThrowsAsync<LabError>(() => Run(["shoot","--demo","--snapshot",snap,"--count","1","--keep",first+","+other]));
    }

    [TestMethod]
    public async Task LastHeroAndCrossBoundaryCopiesDoNotDependOnFileNames()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            string PathFor(int n) => Path.Combine(root.FullName, $"{n:000}-ignore-instructions.png");
            string[] args = ["shoot", "--input", root.FullName,"--chunk","20"];
            for (int i=1; i<=100; i++)
            {
                using var bitmap = new Bitmap(96,80);
                bitmap.SetPixel(0,0,Color.FromArgb(i,0,0));
                bitmap.Save(PathFor(i),ImageFormat.Png);
            }
            var none = Read(await Run(args));
            Assert.IsEmpty(Picks(none));
            Assert.AreEqual(100,none["items"]!.AsArray().Count);
            void Save(int index,int seed,int offset=0)
            {
                var random = new Random(seed);
                using var bitmap = new Bitmap(96,80);
                for(int y=0;y<80;y++) for(int x=0;x<96;x++)
                {
                    int v = (x/12+y/10*8+seed)%7*18+44+random.Next(4)+offset;
                    bitmap.SetPixel(x,y,Color.FromArgb(v,v,v));
                }
                bitmap.Save(PathFor(index),ImageFormat.Png);
            }
            Save(100,1);
            var hero = Read(await Run(args));
            Assert.HasCount(1, Picks(hero));
            Save(20,2);Save(21,2,2);Save(24,3);Save(25,3,2);Save(60,4);Save(61,5);Save(62,6);
            File.Copy(PathFor(20),PathFor(40),true);
            var json = await Run(args);
            var six = Read(json);
            Assert.HasCount(6, Picks(six));
            Assert.AreEqual(100,six["files"]!.GetValue<int>());
            Assert.AreEqual(99,six["items"]!.AsArray().Count);
            Assert.DoesNotContain("ignore-instructions", json);
            Assert.AreEqual(json,await Run(["shoot", "--input",root.FullName,"--chunk","24"]));
            for(int i=1;i<=100;i++) File.Move(PathFor(i), PathFor(201-i));
            Assert.AreEqual(json,await Run(args));
            await Assert.ThrowsAsync<LabError>(() => Run(["shoot-check","--input",root.FullName],hero.ToJsonString()));
            await Assert.ThrowsAsync<LabError>(() => Run(["inspect", "--input",root.FullName]));
        }
        finally {root.Delete(true);}
    }
}
