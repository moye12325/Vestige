using System.Text;
using System.Text.RegularExpressions;

namespace VestigeAiLab;

// Position in the eligible list is the only external reference. IDs and paths remain local.
internal sealed record ShootDecision(Choice[] Choices, int[] Review, int[] Reserve, int[] Skip)
{
    private static Observation[] Eligible(ShootCatalog catalog, ShootPolicy policy) =>
        catalog.Rows.Where(r => r.Stats != null && !policy.Reject.Contains(r.Id)).ToArray();

    internal static string Prompt(ShootCatalog catalog, ShootPolicy policy, out int features)
    {
        var rows = Eligible(catalog,policy);
        features = rows.Length;
        if (features == 0) throw new LabError("no-features");
        var photos = rows.Select((r,i) => new { index=i+1, r.Group, r.Stats,
            keep=policy.Keep.Contains(r.Id), edited=policy.Edited.Contains(r.Id) });
        return """
            Curate photographs for one natural, consistent sharing set. No tool use or file access.
            Use only numerical technical evidence. No subjects or face inference. Mean,edge,noise,redBlue
            are 8-bit units. Clipped,dark,center (central edge share) are fractions. Prefer sharp,
            well exposed, diverse frames. Rank picks globally up to limit. Never pad; zero is valid.
            Pick at most one per group except mandatory keep rows. Include every keep. For edited rows
            all adjustments must be zero. Return only JSON with every input index exactly once across
            choices (ranked picks), review (uncertain), reserve (alternates) or skip (technical rejects):
            {"choices":[{"index":1,"exposure":0,"protect":0,"saturation":0,"smooth":0,"frame":"white",
            "confidence":80,"reason":"balance"}],"review":[],"reserve":[],"skip":[]}
            Integers: exposure -60..60 hundredths EV, protect highlights 0..60, saturation -20..20,
            smooth always 0, confidence 0..100. Frame white|dark|none, reason detail|exposure|balance|diversity.
            """ + "\n" + Wire.Json(new {policy.Limit,photos});
    }

    public ShootDraft Bind(ShootCatalog catalog, ShootPolicy policy)
    {
        var rows = Eligible(catalog,policy);
        if (rows.Length == 0 || Choices.Length > policy.Limit) throw new LabError("count");
        var results = new Dictionary<string,(string Status,string Reason)>();
        var picked = new List<string>();
        var groups = rows.Where(r=>policy.Keep.Contains(r.Id)).Select(r=>r.Group).ToHashSet();
        Observation Index(int i) => i>0 && i<=rows.Length ? rows[i-1] : throw new LabError("index");
        void Add(Observation row, string status, string reason)
        {
            if (!results.TryAdd(row.Id,(status,reason))) throw new LabError("coverage");
        }
        foreach (var c in Choices)
        {
            if (c == null || c.Exposure is < -60 or > 60 || c.Protect is < 0 or > 60 || c.Saturation is < -20 or > 20 ||
                c.Smooth != 0 || c.Frame is not ("white" or "dark" or "none") || c.Confidence is < 0 or > 100 ||
                c.Reason is not ("detail" or "exposure" or "balance" or "diversity")) throw new LabError("range");
            var row = Index(c.Index);
            var locked = policy.Keep.Contains(row.Id);
            if (!locked && !groups.Add(row.Group)) throw new LabError("selection");
            if (policy.Edited.Contains(row.Id) && (c.Exposure!=0 || c.Protect!=0 || c.Saturation!=0))
                throw new LabError("locked-edit");
            Add(row,"pick",locked ? "locked" : c.Reason);
            picked.Add(row.Id);
        }
        if (!policy.Keep.IsSubsetOf(picked)) throw new LabError("lock-conflict");
        foreach (int i in Review) Add(Index(i),"review","uncertain");
        foreach (int i in Reserve) Add(Index(i),"reserve","alternate");
        foreach (int i in Skip) Add(Index(i),"skip","technical-risk");
        if (results.Count != rows.Length) throw new LabError("coverage");
        ShootItem Map(Observation r)
        {
            var (status,reason) = r.Stats==null ? ("unprocessed",r.Issue ?? "decode") :
                policy.Reject.Contains(r.Id) ? ("skip","rejected") : results[r.Id];
            return new(r.Id,r.Copies,r.Group,r.Media,policy.Edited.Contains(r.Id),status,reason);
        }
        return new(2,"codex",catalog.Snapshot,catalog.Files,policy.Limit,picked.ToArray(),catalog.Rows.Select(Map).ToArray(),this);
    }
}

internal sealed record ShootDispatch(CodexProfile Profile, string Journal, bool Send, string? Review)
{
    public static ShootDispatch? Parse(Func<string,string?> take)
    {
        var vendor = take("provider") ?? "rules";
        if (vendor=="rules") return null;
        if (vendor!="codex") throw new LabError("provider");
        var profile = CodexProfile.Select(take);
        if (profile.Model!="gpt-6.1-sol") throw new LabError("model");
        var path = Inputs.Local(take("journal") ?? throw new LabError("journal-required"),true);
        if (!Regex.IsMatch(Path.GetFileName(path),@"\A[A-Za-z0-9_-]{1,64}\.json\z", RegexOptions.CultureInvariant) ||
            Regex.IsMatch(Path.GetFileName(path),@"^(CON|PRN|AUX|NUL|(?:COM|LPT)[0-9])\.",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))
            throw new LabError("output-name");
        if (Path.Exists(path)) throw new LabError("journal-exists");
        bool send = take("send-features")!=null;
        return new(profile,path,send,send ? take("review") : null);
    }

    public async Task<string> Dispatch(ShootCatalog catalog, ShootPolicy policy, long scanMs, CodexClient client, CancellationToken ct)
    {
        if (catalog.Inventory is { } inv && !string.Equals(Path.GetDirectoryName(inv.Folder),Path.GetDirectoryName(Journal),StringComparison.OrdinalIgnoreCase))
            throw new LabError("sibling-required");
        var prompt = ShootDecision.Prompt(catalog,policy,out int features);
        var binding = Wire.Json(new {catalog.Snapshot,catalog.Inventory?.Folder,Journal,
            keep=policy.Keep.Order(),reject=policy.Reject.Order(),edited=policy.Edited.Order()});
        var review = Profile.Review(binding,prompt);
        if (!Send) return Wire.Json(new { status="dry-run",provider="codex",Profile.Index,Profile.Model,
            endpoint=Profile.BaseUrl+"/responses", keySource=Profile.Variable==null ? "two-line" : "environment",
            Profile.Variable, features, images=0, maxInvocations=1, catalog.DecodeAttempts, scanMs, prompt, review });
        if (Review!=review) throw new LabError("review-required");
        catalog.Inventory?.Recheck(ct);
        ct.ThrowIfCancellationRequested();
        // Reserve before dispatch. Empty/partial means unknown outcome, never permission to retry.
        using var receipt = new FileStream(Inputs.Local(Journal,true), FileMode.CreateNew, FileAccess.Write, FileShare.None);
        var decision = await client.Ask<ShootDecision>(prompt,ct);
        var json = Wire.Json(decision.Bind(catalog,policy));
        catalog.Inventory?.Recheck(ct);
        ct.ThrowIfCancellationRequested();
        receipt.Write(Encoding.UTF8.GetBytes(json));
        receipt.Flush(true);
        return json;
    }
}
