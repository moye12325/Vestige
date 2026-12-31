using System.Diagnostics;
using System.Drawing.Imaging;
using System.Security.Cryptography;
using System.Text;

namespace VestigeAiLab;

internal record Pick(string Id, int Exposure, int Protect, int Saturation, int Smooth, string Frame, int Confidence, string Reason);
internal record AgentDecision(string Snapshot, Choice[] Choices);
internal record Plan(int Version, string Snapshot, string Source, string Style, Pick[] Picks);

internal sealed class Batch(Photo[] photos)
{
    public string Snapshot { get; } = Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(
        string.Join(':', photos.Select(p => p.Id)))));
    public Feature[] Features { get; } = photos.Select((p,i) => new Feature(i+1,p.Group,p.Stats)).ToArray();
    public object Inspect() => new { snapshot = Snapshot, photos = photos.Select((p,i) => new { p.Id, feature = Features[i] }) };
    public Request Request(int count, string style) => new(style, Math.Min(count, photos.Max(p => p.Group)), Features);

    public Plan Bind(Request request, Response response, string vendor)
    {
        if (response.Choices.Length != request.Count) throw new LabError("count");
        var picks = response.Choices.Select(c => c == null || c.Index < 1 || c.Index > photos.Length ? throw new LabError("index") :
            new Pick(photos[c.Index-1].Id, c.Exposure, c.Protect, c.Saturation, c.Smooth, c.Frame, c.Confidence, c.Reason));
        return Validate(new(1, Snapshot, vendor, request.Style, picks.ToArray()));
    }

    public Plan Validate(Plan plan)
    {
        if (plan.Version != 1 || plan.Source is not ("rules" or "openai" or "anthropic" or "codex" or "agent" or "manual") ||
            plan.Style is not ("natural" or "sunset") || plan.Picks.Length is < 1 or > 10) throw new LabError("plan");
        if (plan.Snapshot != Snapshot) throw new LabError("stale");
        HashSet<int> used = [];
        foreach (var p in plan.Picks)
        {
            if (p == null || p.Exposure is < -60 or > 60 || p.Protect is < 0 or > 60 || p.Saturation is < -20 or > 20 ||
                p.Smooth is < 0 or > 20 || p.Confidence is < 0 or > 100 || p.Frame is not ("white" or "dark" or "none") ||
                p.Reason is not ("detail" or "exposure" or "balance" or "diversity")) throw new LabError("range");
            var photo = photos.SingleOrDefault(x => x.Id == p.Id);
            if (photo == null || !used.Add(photo.Group)) throw new LabError("selection");
        }
        return plan;
    }

    public void CheckCurrent(string source, CancellationToken ct, string? uniqueId = null)
    {
        if (!Inputs.CurrentIds(source, ct, uniqueId).SequenceEqual(photos.Select(p => p.Id)))
            throw new LabError("stale");
    }

    public string Write(Plan plan, string path, string? source, Region? area, CancellationToken ct)
    {
        Validate(plan);
        ct.ThrowIfCancellationRequested();
        var target = Inputs.Local(path, true);
        var parent = Path.GetDirectoryName(target)!;
        if (source != null && !string.Equals(Path.GetDirectoryName(source), parent, StringComparison.OrdinalIgnoreCase))
            throw new LabError("sibling-required");
        if (Directory.Exists(target) || File.Exists(target)) throw new LabError("exists");
        var staging = Path.Combine(parent, ".vestige-lab-" + Guid.NewGuid().ToString("N"));
        var watch = Stopwatch.StartNew();
        Directory.CreateDirectory(staging);
        var results = new List<object>();
        foreach (var pick in plan.Picks)
        {
            ct.ThrowIfCancellationRequested();
            int number = results.Count + 1;
            var photo = photos.Single(x => x.Id == pick.Id);
            var toned = photo.Pixels.Develop(pick, ct);
            bool apply = pick.Smooth > 0 && area != null;
            var final = apply ? toned.Retouch(area!, pick.Smooth, ct) : toned;
            using var original = photo.Pixels.Bitmap();
            using var edited = final.Bitmap();
            using var frame = final.Frame(pick.Frame, number);
            using var pair = new Bitmap(2 * edited.Width, edited.Height);
            using (var g = Graphics.FromImage(pair))
            {
                g.DrawImageUnscaled(original, 0, 0);
                g.DrawImageUnscaled(edited, edited.Width, 0);
            }
            var prefix = Path.Combine(staging, $"{number:00}-");
            pair.Save(prefix + "compare.png", ImageFormat.Png);
            frame.Save(prefix + "frame.png", ImageFormat.Png);
            results.Add(new { number, pick.Id, review = pick.Confidence < 75, before = photo.Stats, after = final.Measure(out _),
                retouch = apply ? "manual-region" : pick.Smooth == 0 ? "off" : "no-region", frame.Width, frame.Height });
        }
        ct.ThrowIfCancellationRequested();
        var report = Wire.Json(new { status = "preview", plan, area, results, renderMs = watch.ElapsedMilliseconds,
            peakWorkingSet = Process.GetCurrentProcess().PeakWorkingSet64 });
        File.WriteAllText(Path.Combine(staging, "report.json"), report);
        ct.ThrowIfCancellationRequested();
        if (source != null) CheckCurrent(source, ct);
        ct.ThrowIfCancellationRequested();
        Directory.Move(staging, target); // no replace, even if another process won the race
        return report;
    }
}

internal static class Cli
{
    public static async Task<int> Main(string[] args)
    {
        using var cancel = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };
        try
        {
            Console.WriteLine(await Run(args, Console.In, null, Environment.GetEnvironmentVariable, cancel.Token));
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(Failure(e));
            return 1;
        }
    }

    internal static string Failure(Exception e)
    {
        var error = e switch { LabError lab => lab.Message, OperationCanceledException => "cancelled", _ => "input-or-io" };
        return e.Data["cleanup"] is "failed" ? Wire.Json(new { error, cleanup = "failed" }) : Wire.Json(new { error });
    }

    public static async Task<string> Run(string[] args, TextReader stdin, HttpMessageHandler? transport,
        Func<string,string?> key, CancellationToken ct,
        Func<ProcessStartInfo,string,CancellationToken,Task<string>>? runCodex = null, Action<int>? afterJpeg = null, Action<string>? emit = null)
    {
        ct.ThrowIfCancellationRequested();
        if (args.Length == 0 || args[0] is not ("inspect" or "plan" or "demo" or "validate" or "preview" or "recipe" or "profiles" or "shoot" or "shoot-check" or "shoot-sheet" or "shoot-review" or "shoot-preview" or "shoot-export" or "shoot-session" or "shoot-recipe")) throw new LabError("command");
        string command = args[0];
        var options = new Dictionary<string,string>();
        for (int i = 1; i < args.Length; i++)
        {
            string name = args[i];
            bool flag = name is "--demo" or "--json" or "--two-line" or "--send-features" or "--confirm-write" or "--confirm-recipe" or "--pair-by-stem" or "--resume";
            if (!flag && (++i == args.Length || args[i].StartsWith("--", StringComparison.Ordinal))) throw new LabError("arguments");
            if (!options.TryAdd(name, flag ? "yes" : args[i])) throw new LabError("arguments");
        }
        string? Take(string name) => options.Remove("--"+name, out var value) ? value : null;
        void Done() { if (options.Count != 0) throw new LabError("arguments"); }
        Take("json");
        if (command == "profiles")
        {
            string? folder = Take("config-dir");
            Done();
            return CodexProfile.List(folder);
        }
        bool demo = command == "demo" || Take("demo") != null;
        string? input = Take("input");
        if (demo == (input != null) || input is "") throw new LabError("source");
        string? source = input == null ? null : Inputs.Local(input);
        if (command is "shoot" or "shoot-check" or "shoot-sheet" or "shoot-review" or "shoot-preview" or "shoot-export" or "shoot-session" or "shoot-recipe")
            return await Shoot.Run(command, source, Take, Done, stdin, key, runCodex, ct, afterJpeg, emit ?? Console.WriteLine);
        var batch = new Batch(Inputs.Scan(source, ct));
        if (command == "inspect") { Done(); return Wire.Json(batch.Inspect()); }
        if (command is "plan" or "demo")
        {
            string vendor = Take("provider") ?? "rules", style = Take("style") ?? "natural";
            if (style is not ("natural" or "sunset") || !int.TryParse(Take("count") ?? "10", out int count) || count is < 1 or > 10)
                throw new LabError("intent");
            var request = batch.Request(count, style);
            if (vendor == "agent")
            {
                Done();
                var decision = Wire.Read<AgentDecision>(await ReadInput(stdin, ct));
                if (decision.Snapshot != batch.Snapshot) throw new LabError("stale");
                return Wire.Json(batch.Bind(request, new Response(decision.Choices), vendor));
            }
            IProvider provider = new Rules();
            if (vendor == "codex")
            {
                var profile = CodexProfile.Select(Take);
                var prompt = CodexClient.Prompt(request);
                var review = profile.Review(batch.Snapshot, prompt);
                if (Take("send-features") == null)
                {
                    Done();
                    return Wire.Json(new { status = "dry-run", provider = vendor, profile.Index, profile.Model,
                        keySource = profile.Variable == null ? "two-line" : "environment",
                        profile.Variable, endpoint = profile.BaseUrl + "/responses", prompt, review });
                }
                if (Take("review") != review) throw new LabError("review-required");
                provider = new CodexClient(profile, key, runCodex);
            }
            else if (vendor != "rules")
            {
                var model = Take("model") ?? "";
                var variable = Take("key-env") ?? "";
                Service.Check(vendor, model, variable, Take("endpoint"));
                var endpoint = Service.Endpoint(vendor);
                var prompt = Service.Prompt(request);
                // Local change detector only. Never include the key or send this digest to the service.
                var reviewed = Wire.Json(new { batch.Snapshot, endpoint, model, variable, prompt, maxTokens = Service.MaxTokens });
                var review = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(reviewed)));
                if (Take("send-features") == null)
                {
                    Done();
                    return Wire.Json(new { status = "dry-run", endpoint, model, prompt, maxTokens = Service.MaxTokens, review });
                }
                if (Take("review") != review) throw new LabError("review-required");
                provider = new Service(vendor, model, variable, key, transport);
            }
            Done();
            var plan = batch.Bind(request, await provider.Decide(request, ct), vendor);
            return command == "demo" ? Wire.Json(new { inspect = batch.Inspect(), plan }) : Wire.Json(plan);
        }
        var checkedPlan = batch.Validate(Wire.Read<Plan>(await ReadInput(stdin, ct)));
        if (command == "validate") { Done(); return Wire.Json(new { status = "valid", plan = checkedPlan }); }
        string? path = Take("out");
        if (command == "recipe")
        {
            var id = Take("id") ?? throw new LabError("selection");
            bool confirm = Take("confirm-recipe") != null;
            var review = confirm ? Take("review") : null;
            Done();
            return RecipeHandoff.Run(batch, checkedPlan, source ?? throw new LabError("source"), id,
                path ?? throw new LabError("output-required"), confirm, review, ct);
        }
        var area = ParseArea(Take("region"));
        if (area != null && checkedPlan.Picks.Length != 1) throw new LabError("single-only");
        bool commit = Take("confirm-write") != null;
        Done();
        if (!commit) return Wire.Json(new { status = "dry-run", plan = checkedPlan, area });
        return batch.Write(checkedPlan, path ?? throw new LabError("output-required"), source, area, ct);
    }

    internal static async Task<string> ReadInput(TextReader stdin, CancellationToken ct, int max = 16384)
    {
        var buffer = new char[max + 1];
        int size = await stdin.ReadBlockAsync(buffer.AsMemory(), ct);
        if (size >= buffer.Length) throw new LabError("plan-size");
        return new string(buffer, 0, size);
    }

    private static Region? ParseArea(string? text)
    {
        if (text == null) return null;
        var parts = text.Split(',');
        if (parts.Length != 3 || !int.TryParse(parts[0], out int x) || !int.TryParse(parts[1], out int y) ||
            !int.TryParse(parts[2], out int radius) || radius is < 20 or > 200 || x < radius || y < radius ||
            x > 1000-radius || y > 1000-radius) throw new LabError("region");
        return new(x,y,radius);
    }
}
