using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using VestigeAiLab;

[TestClass]
public class CodexTests
{
    private DirectoryInfo root = null!;
    private string[] args = [];
    private string First => Path.Combine(root.FullName, "private-a.txt");
    private static Task<string> Run(string[] args) => Cli.Run(args, TextReader.Null, null,
        _ => throw new AssertFailedException("unexpected key access"), default);

    [TestInitialize]
    public void Init()
    {
        root = Directory.CreateTempSubdirectory();
        File.WriteAllText(First, "https://one.example/v1\r\nignored-sentinel");
        File.WriteAllText(Path.Combine(root.FullName,"private-b.txt"), "base_url = \"https://two.example\"\n");
        File.WriteAllText(Path.Combine(root.FullName,"ignored.json"), "{}");
        var exe = Path.Combine(root.FullName,"codex.exe");
        File.WriteAllText(exe,"not executable");
        args = ["plan","--demo","--provider","codex","--config-dir",root.FullName,
            "--profile","1","--codex-exe",exe,"--model","gpt-6.1-sol","--key-env","LAB_TEST"];
    }

    [TestCleanup]
    public void Clean() => root.Delete(true);

    [TestMethod]
    public async Task ListIsMetadataOnlyAndExplicitChoiceIsDry()
    {
        string list;
        using (File.Open(First,FileMode.Open,FileAccess.Read,FileShare.None))
            list = await Run(["profiles","--config-dir",root.FullName]);
        using var doc = JsonDocument.Parse(list);
        Assert.AreEqual(2, doc.RootElement.GetProperty("profiles").GetArrayLength());
        var dry = await Run(args);
        foreach (string text in new[]{list,dry})
            Assert.IsFalse(text.Contains("private-") || text.Contains("sentinel") || text.Contains(root.Name));
        StringAssert.Contains(dry, "dry-run");
        StringAssert.Contains(dry, "https://one.example/v1/responses");
        StringAssert.Contains(dry, "gpt-6.1-sol");
        StringAssert.Contains(await Run(args.Select(a => a=="1" ? "2" : a).ToArray()),"https://two.example/v1/responses");
    }

    [TestMethod]
    public async Task RecheckProfileAndModelBeforeKeyOrProcess()
    {
        using var dry = JsonDocument.Parse(await Run(args));
        string[] send = [..args,"--send-features","--review",dry.RootElement.GetProperty("review").GetString()!];
        foreach (var change in new[]{("1","2"),("gpt-6.1-sol","gpt-6.3-astra"),("LAB_TEST","LAB_OTHER")})
        {
            var err = await Assert.ThrowsAsync<LabError>(() => Run(send.Select(x => x==change.Item1 ? change.Item2 : x).ToArray()));
            Assert.AreEqual("review-required",err.Message);
        }
        File.WriteAllText(Path.Combine(root.FullName,"codex.exe"),"changed binary");
        Assert.AreEqual("review-required",(await Assert.ThrowsAsync<LabError>(() => Run(send))).Message);
        File.WriteAllText(Path.Combine(root.FullName,"codex.exe"),"not executable");
        File.WriteAllText(First,"https://changed.example");
        Assert.AreEqual("review-required",(await Assert.ThrowsAsync<LabError>(() => Run(send))).Message);
        foreach (string bad in new[]{"http://test.example","https://user@test.example", "https://a.example/?key=test",
            "https://localhost", "https://127.0.0.1", "https://a.example/key", "secret-only", "https://a.example\" # note"})
        {
            File.WriteAllText(First,bad);
            Assert.AreEqual("profile-format",(await Assert.ThrowsAsync<LabError>(() => Run(args))).Message);
        }
    }

    private async Task<string[]> Approved()
    {
        using var doc = JsonDocument.Parse(await Run(args));
        return [..args,"--send-features","--review",doc.RootElement.GetProperty("review").GetString()!];
    }

    [TestMethod]
    public async Task NoFallbackNoRawErrorsAndCancellation()
    {
        string[] send = await Approved();
        var err = await Assert.ThrowsAsync<LabError>(()=>Cli.Run(send,TextReader.Null,null,_=>null,default));
        Assert.AreEqual("key-unavailable",err.Message);
        int calls = 0;
        err = await Assert.ThrowsAsync<LabError>(()=>Cli.Run(send,TextReader.Null,null,_=>"synthetic",default,
            (_,_,_) => { calls++; throw new IOException("private-data"); }));
        Assert.AreEqual("codex-failed",err.Message);
        Assert.AreEqual(1,calls);
        err = await Assert.ThrowsAsync<LabError>(()=>Cli.Run(send,TextReader.Null,null,_=>"synthetic",default,
            (_,_,_) => throw new OperationCanceledException()));
        Assert.AreEqual("timeout",err.Message);
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAsync<OperationCanceledException>(()=>Cli.Run(send,TextReader.Null,null,_=>"synthetic",cancel.Token,
            (_,_,ct) => { cancel.Cancel(); ct.ThrowIfCancellationRequested(); return Task.FromResult(""); }));
    }

    [TestMethod]
    public async Task ReviewedSelectionBindsToBatch()
    {
        using var doc = JsonDocument.Parse(await Run(args));
        var plan = await Cli.Run(await Approved(),TextReader.Null,null,name => name == "LAB_TEST" ? "synthetic" : null,
            default, (start, prompt, ct) =>
            {
                if (start.UseShellExecute || !start.CreateNoWindow || prompt.Contains("private-") ||
                    prompt != doc.RootElement.GetProperty("prompt").GetString()) throw new InvalidOperationException();
                var choices = new[]{1,3,4}.Select(i => new Choice(i,10,30,3,0,"white",80,"detail")).ToArray();
                return Task.FromResult(Wire.Json(new Response(choices)));
            });
        Assert.AreEqual("codex",Wire.Read<Plan>(plan).Source);
        StringAssert.Contains(await Cli.Run(["preview","--demo"],new StringReader(plan),null,_=>null,default),"dry-run");
    }

    [TestMethod]
    [DataRow("timeout")]
    [DataRow("cancelled")]
    [DataRow("http-403")]
    public async Task PreservePrimaryFailureWhenClientLeavesReadOnlyFile(string expected)
    {
        string[] send = await Approved();
        using var cancel = new CancellationTokenSource();
        string? left = null;
        int calls = 0;
        try
        {
            var ex = await Assert.ThrowsAsync<Exception>(() => Cli.Run(send,TextReader.Null,null,_=>"synthetic",cancel.Token,
                (start,_,_) =>
                {
                    calls++;
                    left = Path.Combine(start.WorkingDirectory, "fixture.tmp");
                    File.WriteAllText(left, "");
                    File.SetAttributes(left, FileAttributes.ReadOnly);
                    if (expected == "cancelled") cancel.Cancel();
                    if (expected == "http-403") throw new LabError("http-403");
                    throw new OperationCanceledException("synthetic-sensitive-text");
                }));
            if (expected == "cancelled") Assert.IsInstanceOfType<OperationCanceledException>(ex);
            else { Assert.IsInstanceOfType<LabError>(ex); Assert.AreEqual(expected, ex.Message); }
            Assert.AreEqual("failed", ex.Data["cleanup"]);
            Assert.AreEqual(Wire.Json(new { error = expected, cleanup = "failed" }), Cli.Failure(ex));
            Assert.AreEqual(1, calls);
        }
        finally
        {
            if (left != null && File.Exists(left))
            {
                File.SetAttributes(left,FileAttributes.Normal);
                File.Delete(left);
                var work = Directory.GetParent(left)!;
                work.Delete();
                work.Parent!.Delete();
            }
        }
    }

    [TestMethod]
    public async Task RejectResultThatArrivesAfterCancellation()
    {
        var send = await Approved();
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAsync<OperationCanceledException>(() => Cli.Run(send,TextReader.Null,null,_=>"synthetic",cancel.Token,
            (_,_,_) =>
            {
                cancel.Cancel();
                return Task.FromResult(Wire.Json(new Response([new(1,0,0,0,0,"none",80,"detail")])));
            }));
    }

    [TestMethod]
    public async Task BlockedPipeDoesNotOutliveCancellationBudget()
    {
        var heldOpen = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var limit = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        try
        {
            await Assert.ThrowsAsync<OperationCanceledException>(() => CodexClient.Collect(
                heldOpen.Task, Task.FromResult(""), 0, limit.Token).WaitAsync(TimeSpan.FromSeconds(3)));
        }
        finally { heldOpen.TrySetResult(""); }
    }

    private string[] TwoLine => [..args[..^2], "--two-line"];

    private async Task<string[]> ConfirmFile()
    {
        using var dry = JsonDocument.Parse(await Run(TwoLine));
        return [..TwoLine,"--send-features","--review",dry.RootElement.GetProperty("review").GetString()!];
    }

    [TestMethod]
    public async Task TwoLineDryRunDoesNotReadLockedSecondLineOrUseEnvironment()
    {
        const string address = "https://one.example/v1\r\n";
        using var file = File.Open(First,FileMode.Open,FileAccess.Read,FileShare.Read);
        file.Lock(address.Length,file.Length-address.Length);
        try
        {
            string dry = await Run(TwoLine);
            using var doc = JsonDocument.Parse(dry);
            Assert.AreEqual("two-line",doc.RootElement.GetProperty("keySource").GetString());
            Assert.DoesNotContain("sentinel",dry);
            Assert.AreEqual("review-required",(await Assert.ThrowsAsync<LabError>(()=>Run([..TwoLine,"--send-features"]))).Message);
        }
        finally { file.Unlock(address.Length,file.Length-address.Length); }
    }

    [TestMethod]
    public async Task TwoLineRequiresExclusiveSourceAndUnchangedReview()
    {
        Assert.AreEqual("config",(await Assert.ThrowsAsync<LabError>(()=>Run([..args,"--two-line"]))).Message);
        var env = await Approved();
        Assert.AreEqual("review-required",(await Assert.ThrowsAsync<LabError>(()=>Run([..TwoLine,..env[^3..]]))).Message);
        var send = await ConfirmFile();
        File.WriteAllText(First,"https://one.example/v1\r\nreplacement-sentinel");
        Assert.AreEqual("review-required",(await Assert.ThrowsAsync<LabError>(()=>Run(send))).Message);
        foreach (string value in new[]{"", "\n", "with space", "line\nthird", "test\r\n\r\n", new string('x',4097)})
        {
            File.WriteAllText(First,"https://one.example\n"+value);
            var bad = await ConfirmFile();
            Assert.AreEqual("key-unavailable",(await Assert.ThrowsAsync<LabError>(()=>Run(bad))).Message);
        }
    }

    [TestMethod]
    public async Task OnlySelectedSecondLineReachesChildAndNeverPlanOrConfig()
    {
        const string sentinel = "fixture-second-only";
        using var locked = File.Open(First,FileMode.Open,FileAccess.Read,FileShare.None);
        args[Array.IndexOf(args,"--profile")+1] = "2";
        foreach (string eol in new[]{"\n","\r\n"})
        {
            File.WriteAllText(Path.Combine(root.FullName,"private-b.txt"),"https://two.example/v1/responses"+eol+sentinel+eol);
            bool verified = false;
            string plan = await Cli.Run(await ConfirmFile(),TextReader.Null,null,_=>throw new InvalidOperationException(),default,
                (start,prompt,ct) =>
                {
                    string config = File.ReadAllText(Path.Combine(start.Environment["CODEX_HOME"]!,"config.toml"));
                    verified = start.Environment["LAB_CODEX_RUNTIME"] == sentinel && !config.Contains(sentinel) &&
                        config.Contains("https://two.example/v1\"") && config.Contains("wire_api = \"responses\"") &&
                        !prompt.Contains(sentinel) && !start.ArgumentList.Any(x=>x.Contains(sentinel));
                    return Task.FromResult(Wire.Json(new Response(new[]{1,3,4}.Select(i=>new Choice(i,0,30,3,0,"white",80,"detail")).ToArray())));
                });
            Assert.IsTrue(verified);
            Assert.DoesNotContain(sentinel,plan);
            Assert.AreEqual("codex",Wire.Read<Plan>(plan).Source);
        }
    }

    [TestMethod]
    public async Task BoundStatusToExplicitMarkersWithoutEchoingTextOrGuessingFromStatistics()
    {
        foreach(var (diagnostic,result) in new[]{("{\"mean\":1.429,\"edge\":3.403} rate limit","codex-failed"),
            ("unexpected status 403 Forbidden: 429 Too Many Requests","http-403"),
            ("429 Too Many Requests","http-429"),("1429 Too Many Requests","codex-failed")})
        {
            var error=await Assert.ThrowsAsync<LabError>(()=>CodexClient.Collect(Task.FromResult("ignored"),
                Task.FromResult(diagnostic+" sensitive fixture"),1,default));
            Assert.AreEqual(result,error.Message);
        }
        var oversized=await Assert.ThrowsAsync<LabError>(()=>CodexClient.Collect(Task.FromResult(new string('x',16385)),
            Task.FromResult(""),0,default));
        Assert.AreEqual("response",oversized.Message);
    }
}
