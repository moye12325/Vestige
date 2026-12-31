using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using VestigeAiLab;

[TestClass]
public partial class CodexLoopback
{
    // Opt-in: invoke a trusted, installed CLI, never a user provider or an account.
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task NativeSolResponsesToPreview(bool twoLine)
    {
        var exe = Environment.GetEnvironmentVariable("LAB_TEST_CODEX_EXE");
        Assert.IsTrue(Path.IsPathFullyQualified(exe!) && File.Exists(exe) && Path.GetFileName(exe)=="codex.exe");
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = limit.Token;
        using var listener = new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var binary = File.OpenRead(exe!);
        // Only the fixture constructs an HTTP profile. Public profiles require HTTPS.
        var profile = new CodexProfile(1,"fixture",$"http://127.0.0.1:{port}/v1",exe!,
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(binary)),"gpt-6.1-sol","LAB_MOCK");
        var batch = new Batch(Inputs.Scan(null,ct));
        var request = batch.Request(1,"sunset");
        var server = Serve(listener,ct);
        // Bridge only the synthetic credential into the loopback-only fixture.
        var fixture = Directory.CreateTempSubdirectory();
        Response response;
        try
        {
            string path = Path.Combine(fixture.FullName,"service.txt");
            await File.WriteAllTextAsync(path,"https://test.example/v1\nfixture-only",ct);
            var options = new Dictionary<string,string> { ["config-dir"]=fixture.FullName,
                ["profile"]="1", ["codex-exe"]=exe!, ["two-line"]="yes" };
            var selected = CodexProfile.Select(name => options.GetValueOrDefault(name));
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var client = new CodexClient(profile,_=>twoLine ? selected.RuntimeKey(_=>null) : "fixture-only",
                trace: stage => Console.WriteLine($"{clock.ElapsedMilliseconds} ms: {stage}"));
            response = await client.Decide(request,ct);
        }
        catch (OperationCanceledException)
        {
            Console.WriteLine($"Loopback timeout; server status={server.Status}; pending={listener.Pending()}");
            if (server.IsFaulted) await server;
            throw;
        }
        finally { fixture.Delete(true); }
        await server;
        var plan = batch.Bind(request,response,"codex");
        Assert.AreEqual(12,plan.Picks.Single().Exposure);
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var target = Path.Combine(root.FullName,"fresh");
            await Cli.Run(["preview","--demo","--out",target,"--confirm-write"], new StringReader(Wire.Json(plan)),null,_=>null,ct);
            Assert.IsTrue(File.Exists(Path.Combine(target,"01-frame.png")) && File.Exists(Path.Combine(target,"01-compare.png")));
        }
        finally { root.Delete(true); }
    }

    [TestMethod]
    public async Task HundredAnonymousFeaturesOneNativeInvocation()
    {
        var exe = Environment.GetEnvironmentVariable("LAB_TEST_CODEX_EXE");
        Assert.IsTrue(Path.IsPathFullyQualified(exe!) && File.Exists(exe) && Path.GetFileName(exe)=="codex.exe");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = timeout.Token;
        using var listener = new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        using var binary = File.OpenRead(exe!);
        var profile = new CodexProfile(1,"fixture",$"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/v1",exe!,
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(binary)),"gpt-6.1-sol","LAB_MOCK");
        var catalog = ShootCatalog.Scan(null,20,false,ct);
        var policy = new ShootPolicy(10,[],[],[]);
        var prompt = ShootDecision.Prompt(catalog,policy,out int features);
        Assert.AreEqual(100,features);
        var response = Wire.Json(new ShootDecision([new(100,15,25,5,0,"white",80,"detail")], [1],[2],Enumerable.Range(3,97).ToArray()));
        var server = Serve(listener,ct,response,prompt);
        var client = new CodexClient(profile,_=>"fixture-only");
        var draft = (await client.Ask<ShootDecision>(prompt,ct)).Bind(catalog,policy);
        await server;
        Assert.AreEqual(catalog.Rows[99].Id,draft.Selected.Single());
        Assert.AreEqual(97,draft.Items.Count(x=>x.Status=="skip"));
        Assert.IsFalse(listener.Pending());
    }

    [TestMethod, DoNotParallelize]
    [DataRow(403,"http-403")]
    [DataRow(429,"http-429")]
    [DataRow(200,"codex-failed")] // stream closes after a valid item, without response.completed
    public async Task NativeFailureNeverReplaysOrCommitsPartialDecision(int status,string expected)
    {
        var exe = Environment.GetEnvironmentVariable("LAB_TEST_CODEX_EXE");
        Assert.IsTrue(Path.IsPathFullyQualified(exe!) && File.Exists(exe) && Path.GetFileName(exe)=="codex.exe");
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = limit.Token;
        using var listener = new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        using var binary = File.OpenRead(exe!);
        var profile = new CodexProfile(1,"fixture",$"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/v1",exe!,
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(binary)),"gpt-6.1-sol","LAB_MOCK");
        var catalog = ShootCatalog.Scan(null,20,false,ct);
        var policy = new ShootPolicy(10,[],[],[]);
        var prompt = ShootDecision.Prompt(catalog,policy,out int features);
        Assert.AreEqual(100,features);
        string valid=Wire.Json(new ShootDecision([],[],[],Enumerable.Range(1,100).ToArray()));
        Assert.IsEmpty(Wire.Read<ShootDecision>(valid).Bind(catalog,policy).Selected);
        var root=Directory.CreateTempSubdirectory();
        try
        {
            string journal=Path.Combine(root.FullName,"attempt.json");
            var plan=new ShootDispatch(profile,journal,false,null);
            var client=new CodexClient(profile,_=>"fixture-only");
            using var dry=JsonDocument.Parse(await plan.Dispatch(catalog,policy,0,client,ct));
            Assert.IsFalse(listener.Pending() || File.Exists(journal));
            var dispatch=plan with {Send=true,Review=dry.RootElement.GetProperty("review").GetString()};
            var first=Serve(listener,ct,valid,prompt,status);
            var outcome=dispatch.Dispatch(catalog,policy,0,client,ct);
            await first;
            // A closed HTTP connection forces any retry to open a new socket. Count it even if the CLI hangs.
            using var watch=CancellationTokenSource.CreateLinkedTokenSource(ct);
            var second=listener.AcceptTcpClientAsync(watch.Token).AsTask();
            if (await Task.WhenAny(second,outcome)==second && second.IsCompletedSuccessfully)
            {
                using var unexpected=await second;
                limit.Cancel();
                try { await outcome; } catch (Exception) when (ct.IsCancellationRequested) { }
                Assert.Fail("Unexpected second connection after failed response");
            }
            watch.Cancel();
            try { using var extra=await second; Assert.Fail("Unexpected second connection at exit"); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
            var error=await Assert.ThrowsAsync<LabError>(()=>outcome);
            Console.WriteLine($"Local HTTP {status}: one request; classified {error.Message}; journal bytes={new FileInfo(journal).Length}");
            Assert.AreEqual(expected,error.Message);
            Assert.AreEqual(0L,new FileInfo(journal).Length);
            await Assert.ThrowsAsync<IOException>(()=>dispatch.Dispatch(catalog,policy,0,client,ct));
            Assert.IsFalse(listener.Pending());
        }
        finally { root.Delete(true); }
    }

    private static async Task Serve(TcpListener listener, CancellationToken ct, string? answer=null, string? prompt=null,int? fault=null)
    {
        using var peer = await listener.AcceptTcpClientAsync(ct);
        Console.WriteLine("Loopback accepted");
        await using var stream = peer.GetStream();
        using var input = new StreamReader(stream,Encoding.Latin1);
        string? request = await input.ReadLineAsync(ct);
        bool marker = false, authorized = false;
        int bytes = 0;
        while (await input.ReadLineAsync(ct) is {Length:>0} line)
        {
            if (line.StartsWith("content-length:",StringComparison.OrdinalIgnoreCase)) bytes = int.Parse(line.Split(':')[1]);
            if (line.Equals("Authorization: Bearer fixture-only",StringComparison.OrdinalIgnoreCase)) authorized = true;
            if (line.StartsWith("user-agent:",StringComparison.OrdinalIgnoreCase)) marker = line.Contains("codex",StringComparison.OrdinalIgnoreCase);
        }
        if (bytes is <1 or >2_000_000) throw new InvalidDataException();
        char[] buf = new char[bytes];
        Assert.AreEqual(bytes,await input.ReadBlockAsync(buf,ct));
        string body = new(buf);
        var text = answer ?? Wire.Json(new Response([new Choice(1,12,35,4,0,"white",71,"detail")]));
        var item = new { type="message",id="msg_lab",role="assistant",status="completed",
            content=new[]{new {type="output_text",text}} };
        string Event(object data) => "data: "+Wire.Json(data)+"\n\n";
        string events = Event(new {type="response.created",response=new {id="resp_lab",status="in_progress"}})
            + Event(new {type="response.output_item.done",output_index=0,item})
            + Event(new {type="response.completed",response=new {id="resp_lab",status="completed",output=new[]{item}}});
        string headers = "HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nConnection: close\r\nContent-Length: "
            + Encoding.UTF8.GetByteCount(events) + "\r\n\r\n";
        if (fault==200)
        {
            // Keep the full Content-Length: transport must not accept the incomplete stream.
            events=events[..events.LastIndexOf("data: ",StringComparison.Ordinal)];
        }
        else if (fault is 403 or 429)
        {
            events=Wire.Json(new {error=new {message="fixture-only sensitive failure body",type="test"}});
            string status=fault==403 ? "403 Forbidden" : "429 Too Many Requests";
            headers=$"HTTP/1.1 {status}\r\nContent-Type: application/json\r\nConnection: close\r\nContent-Length: "
                + Encoding.UTF8.GetByteCount(events) + "\r\n\r\n";
        }
        await stream.WriteAsync(Encoding.UTF8.GetBytes(headers+events),ct);
        Console.WriteLine("Loopback response sent");
        Assert.AreEqual("POST /v1/responses HTTP/1.1",request);
        Assert.IsTrue(marker);
        Assert.IsTrue(authorized);
        using var doc = JsonDocument.Parse(body);
        Assert.AreEqual("gpt-6.1-sol",doc.RootElement.GetProperty("model").GetString());
        if (prompt!=null)
        {
            Assert.IsTrue(doc.RootElement.GetProperty("input").EnumerateArray().Any(item =>
                item.TryGetProperty("content",out var content) && content.ValueKind==JsonValueKind.Array &&
                content.EnumerateArray().Any(part=>part.TryGetProperty("text",out var value) && value.GetString()==prompt)));
        }
        Assert.IsTrue(body.Contains("Curate photographs") && !body.Contains("fixture-only"));
    }
}
