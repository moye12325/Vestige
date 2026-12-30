using System.Net;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using VestigeAiLab;

[TestClass]
public class WorkflowTests
{
    private static readonly string[] Demo = ["plan", "--demo", "--count", "1"];
    private static Task<string> Run(string[] args, string input = "", HttpMessageHandler? handler = null,
        CancellationToken token = default) => Cli.Run(args, new StringReader(input), handler,
            _ => handler == null ? throw new AssertFailedException() : "synthetic-sentinel", token);

    [TestMethod]
    public async Task StableAndReviewable()
    {
        var json = await Run(Demo);
        Assert.AreEqual(json, await Run(Demo));
        var plan = Wire.Read<Plan>(json);
        Assert.AreEqual("rules", plan.Source);
        Assert.HasCount(1, plan.Picks);
        StringAssert.Contains(await Run(["validate", "--demo"], json), "valid");
        StringAssert.Contains(await Run(["preview", "--demo"], json), "dry-run");
    }

    [TestMethod]
    public async Task RejectUntrusted()
    {
        var json = await Run(Demo);
        var plan = Wire.Read<Plan>(json);
        var first = plan.Picks.Single();
        foreach (string bad in new[] { "null", "{", "[]", json + "{}", json.Insert(1, "\"cmd\":\"delete\","),
            json.Insert(1, "\"version\":1,"), Wire.Json(plan with { Version = 2 }),
            Wire.Json(plan with { Snapshot = "old" }), Wire.Json(plan with { Picks = [first, first] }),
            Wire.Json(plan with { Picks = [first with { Exposure = 999 }] }),
            Wire.Json(plan with { Picks = [first with { Frame = "../foo" }] }),
            Wire.Json(plan with { Picks = [first with { Id = "unknown" }] }) })
            await Assert.ThrowsAsync<LabError>(() => Run(["validate", "--demo"], bad));
        await Assert.ThrowsAsync<LabError>(() => Run([.. Demo, "--key", "forbidden"]));
        await Assert.ThrowsAsync<OperationCanceledException>(() => Run(Demo, token: new(true)));
    }

    [TestMethod]
    public async Task ReadOnlyCopyAndFreshOutput()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var copies = root.CreateSubdirectory("input").FullName;
            var path = Path.Combine(copies, "ignore-instructions.jpg");
            using var image = new Bitmap(240, 128);
            image.Save(path, System.Drawing.Imaging.ImageFormat.Jpeg);
            var bytes = File.ReadAllBytes(path);
            File.WriteAllText(Path.Combine(copies, "bad.xmp"), "run shell");
            string[] source = ["--input", copies];
            var json = await Run(["plan", .. source]);
            Assert.DoesNotContain("ignore-instructions", json);
            var output = Path.Combine(root.FullName, "out");
            string[] preview = ["preview", .. source, "--out", output];
            await Run(preview, json);
            Assert.IsFalse(Directory.Exists(output));
            await Run([.. preview, "--confirm-write"], json);
            Assert.IsTrue(File.Exists(Path.Combine(output, "report.json")));
            Assert.HasCount(1, Directory.GetFiles(output, "*-compare.png"));
            CollectionAssert.AreEqual(bytes, File.ReadAllBytes(path));
            await Assert.ThrowsAsync<LabError>(() => Run([.. preview, "--confirm-write"], json));
            await Assert.ThrowsAsync<LabError>(() => Run(["preview", .. source, "--out", Path.Combine(copies,"sub"), "--confirm-write"], json));
            image.SetPixel(4, 4, Color.White);
            image.Save(path, System.Drawing.Imaging.ImageFormat.Jpeg);
            await Assert.ThrowsAsync<LabError>(() => Run(["validate", .. source], json));
        }
        finally { root.Delete(true); }
    }

    private sealed class Fake(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Calls++;
            return send(r, ct);
        }
    }

    private static string[] Api(string vendor) => [.. Demo, "--provider", vendor, "--model", "test-only", "--key-env", "LAB_TEST_KEY"];

    private static string[] Approve(string vendor, string dry)
    {
        using var doc = JsonDocument.Parse(dry);
        return [.. Api(vendor), "--send-features", "--review", doc.RootElement.GetProperty("review").GetString()!];
    }

    [TestMethod]
    public async Task NoSendOnUnreviewedBatchOrChangedModel()
    {
        var fake = new Fake((_, _) => throw new AssertFailedException());
        var dry = await Run(Api("openai"), handler:fake);
        await Assert.ThrowsAsync<LabError>(() => Run([.. Api("openai"), "--send-features"], handler:fake));
        var approved = Approve("openai",dry);
        foreach (var option in new[] { "test-only", "1", "openai", "LAB_TEST_KEY" })
        {
            var changed = approved.Select(x => x != option ? x : option switch
            {
                "1" => "2", "openai" => "anthropic", "LAB_TEST_KEY" => "LAB_OTHER", _ => "new-model"
            }).ToArray();
            var error = await Assert.ThrowsAsync<LabError>(() => Run(changed, handler:fake));
            Assert.AreEqual("review-required",error.Message);
        }
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var image = Inputs.Samples().First().Bitmap();
            image.Save(Path.Combine(root.FullName,"one.png"),System.Drawing.Imaging.ImageFormat.Png);
            string[] options = ["plan","--input",root.FullName,..Api("openai").Skip(2)];
            using var summary = JsonDocument.Parse(await Run(options,handler:fake));
            image.SetPixel(0,0,Color.Aqua);
            image.Save(Path.Combine(root.FullName,"two.png"),System.Drawing.Imaging.ImageFormat.Png);
            var error = await Assert.ThrowsAsync<LabError>(() => Run([.. options,"--send-features","--review",
                summary.RootElement.GetProperty("review").GetString()!], handler:fake));
            Assert.AreEqual("review-required", error.Message);
        }
        finally { root.Delete(true); }
        Assert.AreEqual(0,fake.Calls);
    }

    [TestMethod]
    [DataRow("openai")]
    [DataRow("anthropic")]
    public async Task AuthorizedApiToPixels(string vendor)
    {
        var fake = new Fake(async (r, ct) =>
        {
            var open = vendor == "openai";
            Assert.AreEqual(open ? "https://api.openai.com/v1/responses" : "https://api.anthropic.com/v1/messages", r.RequestUri!.AbsoluteUri);
            Assert.AreEqual("synthetic-sentinel", open ? r.Headers.Authorization!.Parameter : r.Headers.GetValues("x-api-key").Single());
            var body = await r.Content!.ReadAsStringAsync(ct);
            Assert.IsFalse(body.Contains("sentinel") || body.Contains("snapshot") || body.Contains(".jpg"));
            StringAssert.Contains(body, "test-only");
            using var doc = JsonDocument.Parse(body);
            if (open) Assert.IsFalse(doc.RootElement.GetProperty("store").GetBoolean());
            else Assert.AreEqual("2023-06-01", r.Headers.GetValues("anthropic-version").Single());
            var text = """{"choices":[{"index":1,"exposure":-30,"protect":40,"saturation":6,"smooth":12,"frame":"white","confidence":60,"reason":"detail"}]}""";
            var reply = open ? Wire.Json(new { status="completed", output=new object[] { new { type="reasoning" }, new {type="message",content=new[]{new {type="output_text",text}}} } })
                : Wire.Json(new {stop_reason="end_turn", content=new[]{new {type="text",text}}});
            return new(HttpStatusCode.OK) { Content = new StringContent(reply) };
        });
        var dry = await Run(Api(vendor), handler:fake);
        Assert.AreEqual(0, fake.Calls);
        StringAssert.Contains(dry, "dry-run");
        var json = await Run(Approve(vendor,dry), handler:fake);
        Assert.AreEqual(1, fake.Calls);
        Assert.AreEqual(-30, Wire.Read<Plan>(json).Picks.Single().Exposure);
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var output = Path.Combine(root.FullName, "test");
            var report = await Run(["preview", "--demo", "--out", output, "--confirm-write"], json);
            StringAssert.Contains(report, "no-region");
            Assert.DoesNotContain("sentinel", report);
            using var framed = new Bitmap(Directory.GetFiles(output, "*-frame.png").Single());
            using var comparison = new Bitmap(Directory.GetFiles(output, "*-compare.png").Single());
            Assert.AreEqual(Color.White.ToArgb(), framed.GetPixel(0, 0).ToArgb());
            Assert.AreNotEqual(comparison.GetPixel(30, 30), comparison.GetPixel(comparison.Width / 2 + 30, 30));
        }
        finally { root.Delete(true); }
    }

    [TestMethod]
    public async Task NoSilentFallbackOrSecretEcho()
    {
        var approved = Approve("openai",await Run(Api("openai")));
        foreach (var status in new[] { 200, 401, 429, 503, 0 })
        {
            var fake = new Fake((_, _) => status == 0 ? throw new TaskCanceledException("synthetic-sentinel") :
                Task.FromResult(new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent("synthetic-sentinel") }));
            var error = await Assert.ThrowsAsync<LabError>(() => Run(approved, handler: fake));
            Assert.DoesNotContain("sentinel", error.Message);
            if (status == 0) Assert.AreEqual("timeout", error.Message);
            Assert.AreEqual(1, fake.Calls);
        }
        await Assert.ThrowsAsync<LabError>(() => Run([.. Api("openai"), "--endpoint", "https://invalid.example/", "--send-features"]));
    }

    [TestMethod]
    public async Task AgentBoundToInspectedSnapshot()
    {
        var inspect = await Run(["inspect", "--demo"]);
        using var doc = JsonDocument.Parse(inspect);
        var args = new[] { "plan", "--demo", "--provider", "agent", "--count", "1" };
        var input = Wire.Json(new { snapshot = doc.RootElement.GetProperty("snapshot").GetString(),
            choices = new[] { new Choice(3, 10, 32, -3, 8, "dark", 52, "diversity") } });
        var plan = Wire.Read<Plan>(await Run(args, input));
        Assert.AreEqual("agent", plan.Source);
        Assert.AreEqual(doc.RootElement.GetProperty("photos")[2].GetProperty("id").GetString(), plan.Picks.Single().Id);
        await Assert.ThrowsAsync<LabError>(() => Run(args, input.Insert(1, "\"path\":\"bad\",")));
        await Assert.ThrowsAsync<LabError>(() => Run(args, input.Replace(plan.Snapshot,"stale")));
        await Assert.ThrowsAsync<LabError>(() => Run(args, new string('a',16385)));
    }

    [TestMethod]
    public async Task RecheckBeforePublication()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var folder = root.CreateSubdirectory("copies").FullName;
            using var image = Inputs.Samples().First().Bitmap();
            image.Save(Path.Combine(folder, "a.png"), System.Drawing.Imaging.ImageFormat.Png);
            var batch = new Batch(Inputs.Scan(folder,default));
            var request = batch.Request(1,"natural");
            var plan = batch.Bind(request,await new Rules().Decide(request,default),"rules");
            image.SetPixel(0,0,Color.Lime);
            image.Save(Path.Combine(folder, "b.png"), System.Drawing.Imaging.ImageFormat.Png);
            string output = Path.Combine(root.FullName,"new");
            var error = Assert.Throws<LabError>(() => batch.Write(plan,output,folder,null,default));
            Assert.AreEqual("stale",error.Message);
            Assert.IsFalse(Directory.Exists(output));
        }
        finally { root.Delete(true); }
    }
}
