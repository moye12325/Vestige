using System.Diagnostics;
using System.Text.Json.Serialization;
using System.Security.Cryptography;
using System.Text;

namespace VestigeAiLab;

internal sealed record ShootItem(string Id, int Copies, int Group, string Media, bool Edited, string Status, string Reason);
internal sealed record ShootDraft(int Version, string Source, string Snapshot, int Files, int Limit,
    string[] Selected, ShootItem[] Items,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ShootDecision? Decision = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ShootHistory? History = null);

// Local only. Never serialize paths, block signatures or content IDs into provider prompts.
internal sealed record Observation(string Id, string? Path, int Copies, int Aspect, Metrics? Stats,
    double[] Blocks, int Group = 0, string Media = "image", string? Issue = null)
{
    public static Observation Analyze(string id, string? path, Raster pixels)
    {
        var stats = pixels.Measure(out var blocks);
        return new(id, path, 1, (int)Math.Round(100d * pixels.Width / pixels.Height), stats, blocks);
    }

    public bool Similar(Observation other)
    {
        if (Stats == null || other.Stats == null || Math.Abs(Aspect - other.Aspect) > 2 ||
            Math.Abs(Stats.RedBlue - other.Stats.RedBlue) > 14) return false;
        double total = 0;
        for (int i = 0; i < Blocks.Length; i++) total += Math.Abs(Blocks[i] - other.Blocks[i]);
        return total < Blocks.Length * 7;
    }
}

internal sealed record ShootCatalog(string Snapshot, int Files, Observation[] Rows, Inventory? Inventory, int DecodeAttempts = 0)
{
    // Bound the working set: decode one preview at a time; chunk boundaries never reset grouping.
    public static ShootCatalog Scan(string? folder, int chunk, bool pair, CancellationToken ct)
    {
        int attempts = 0;
        Inventory? inventory = null;
        Dictionary<string, Observation> byId = new(StringComparer.Ordinal);
        if (folder == null)
        {
            foreach (var raster in Samples())
            {
                ct.ThrowIfCancellationRequested();
                string id = Convert.ToHexString(SHA256.HashData(raster.Bgr));
                byId.Add(id, Observation.Analyze(id, null, raster));
            }
        }
        else
        {
            inventory = Inventory.Read(folder, pair, ct);
            foreach (var part in inventory.Entries.Chunk(chunk))
            foreach (var entry in part)
            {
                ct.ThrowIfCancellationRequested();
                if (byId.TryGetValue(entry.Id, out var same))
                {
                    byId[entry.Id] = same with { Copies = same.Copies + 1 };
                    continue;
                }
                var observation = new Observation(entry.Id, entry.Path, 1, 0, null, [], Media: entry.Media, Issue: entry.Issue);
                if (entry.Issue == null)
                {
                    attempts++;
                    try { observation = Observation.Analyze(entry.Id, entry.Path, entry.Load(ct)) with { Media = entry.Media }; }
                    catch (LabError e) when (e.Message is "format" or "dimensions") { observation = observation with { Issue = "decode" }; }
                    catch (Exception e) when (e is ArgumentException or EndOfStreamException) { observation = observation with { Issue = "decode" }; }
                }
                byId.Add(entry.Id, observation);
            }
        }
        var rows = byId.Values.OrderBy(r => r.Id, StringComparer.Ordinal).ToArray();
        var representatives = new List<Observation>();
        for (int i = 0; i < rows.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            var row = rows[i];
            if (row.Stats == null) continue;
            // Compare to the same canonical representatives regardless of enumeration order.
            int group = representatives.FindIndex(row.Similar);
            if (group < 0) { group = representatives.Count; representatives.Add(row); }
            rows[i] = row with { Group = group + 1 };
        }
        var manifest = rows.Select(r => new { r.Id, r.Copies, r.Group, r.Stats, r.Media, r.Issue });
        var snapshot = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Wire.Json(manifest))));
        return new(snapshot, inventory?.Files ?? rows.Length, rows, inventory, attempts);
    }

    public int RenderLoads { get; private set; }
    public Raster Load(string id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        RenderLoads++;
        if (Inventory != null) return Inventory.Entries.First(x => x.Id == id).Load(ct);
        return Samples().First(r => Convert.ToHexString(SHA256.HashData(r.Bgr)) == id);
    }

    // Fixed technical test patterns, not a benchmark of photographic taste.
    internal static IEnumerable<Raster> Samples()
    {
        for (int i = 1; i <= 100; i++)
        {
            var random = new Random(i is 21 or 25 ? i-1 : i);
            var bytes = new byte[128*96*3];
            for (int block = 0; block < 64; block++)
            {
                int light = random.Next(32,211);
                for (int y=0; y<12; y++) for (int x=0; x<16; x++)
                {
                    int k = ((block/8*12+y)*128 + block%8*16+x)*3;
                    int v = light + ((x+y)%4) + (i is 21 or 25 ? 2 : 0);
                    bytes[k]=(byte)(v+8); bytes[k+1]=(byte)v; bytes[k+2]=(byte)(v-8);
                }
            }
            yield return new(128,96,bytes);
        }
    }
}

internal sealed record ShootPolicy(int Limit, HashSet<string> Keep, HashSet<string> Reject, HashSet<string> Edited)
{
    public static ShootPolicy Read(ShootCatalog catalog, int limit, string? snapshot, string? keep,
        string? reject, string? edited)
    {
        if ((snapshot != null || keep != null || reject != null || edited != null) && snapshot != catalog.Snapshot)
            throw new LabError("stale");
        var known = catalog.Rows.Where(r => r.Stats != null).Select(r => r.Id).ToHashSet();
        HashSet<string> Bound(string? text)
        {
            var set = new HashSet<string>();
            if (text != null) foreach (var id in text.Split(','))
                if (!known.Contains(id) || !set.Add(id)) throw new LabError("selection");
            return set;
        }
        var policy = new ShootPolicy(limit, Bound(keep), Bound(reject), Bound(edited));
        if (policy.Keep.Count > limit || policy.Keep.Overlaps(policy.Reject)) throw new LabError("lock-conflict");
        return policy;
    }
}

internal static class Shoot
{
    public static async Task<string> Run(string command, string? folder, Func<string,string?> take,
        Action done, TextReader input, Func<string,string?> key,
        Func<ProcessStartInfo,string,CancellationToken,Task<string>>? runCodex, CancellationToken ct, Action<int>? afterJpeg, Action<string> emit)
    {
        if (!int.TryParse(take("count") ?? "10", out int limit) || limit is < 1 or > 10 ||
            !int.TryParse(take("chunk") ?? "20", out int chunk) || chunk is < 1 or > 24) throw new LabError("intent");
        var snapshot = take("snapshot"); var keep = take("keep"); var reject = take("reject"); var edited = take("edited");
        bool pair = take("pair-by-stem") != null;
        if (pair && folder == null) throw new LabError("source");
        var output = command is "shoot-sheet" or "shoot-preview" ? SheetOutput.Parse(take) : null;
        var session = command=="shoot-session" ? ShootSession.Parse(take) : null;
        var delivery = command=="shoot-export" ? ShootDelivery.Parse(take) : null;
        var recipe = command=="shoot-recipe" ? ShootRecipe.Parse(take) : null;
        var change = command == "shoot-review" ? ReviewChange.Read(take) : null;
        var external = command == "shoot" ? ShootDispatch.Parse(take) : null;
        done();
        var clock = Stopwatch.StartNew();
        var catalog = ShootCatalog.Scan(folder, chunk, pair, ct);
        var policy = ShootPolicy.Read(catalog, limit, snapshot, keep, reject, edited);
        if (external != null)
            return await external.Dispatch(catalog, policy, clock.ElapsedMilliseconds, new(external.Profile,key,runCodex), ct);
        ShootDraft draft;
        if (session!=null) return await session.Run(catalog,policy,input,emit,ct);
        if (command != "shoot")
        {
            var replay = Wire.Read<ShootDraft>(await Cli.ReadInput(input, ct, 262144));
            if (replay.Snapshot != catalog.Snapshot) throw new LabError("stale");
            // Replay all local decisions. A supplied document cannot promote itself to a user lock.
            var basis = replay.Decision?.Bind(catalog,policy) ?? Curate(catalog,policy);
            draft = ShootHistory.Apply(basis,replay.History);
            if (Wire.Json(replay) != Wire.Json(draft)) throw new LabError("draft");
            if (change!=null) draft = ShootHistory.Apply(basis,replay.History,change);
        }
        else draft = Curate(catalog,policy);
        ct.ThrowIfCancellationRequested();
        if (recipe!=null) return recipe.Publish(catalog,draft,ct);
        if (delivery!=null) return delivery.Publish(catalog,draft,ct,afterJpeg);
        if (command=="shoot-preview") return ShootPreview.Publish(output!,catalog,draft,ct);
        return output?.Publish(catalog, draft, ct) ?? Wire.Json(draft);
    }

    internal static ShootDraft Curate(ShootCatalog catalog, ShootPolicy policy)
    {
        static double Score(Metrics m) => Math.Min(m.Edge,12) - .7*m.Noise - Math.Abs(m.Mean-120)/25 - 20*(m.Dark+m.Clipped);
        static bool Candidate(Metrics m) => m.Edge >= .8 && m.Dark+m.Clipped < .5 && Score(m) > -2;
        var selected = policy.Keep.Order(StringComparer.Ordinal).ToList();
        var groups = catalog.Rows.Where(r => policy.Keep.Contains(r.Id)).Select(r => r.Group).ToHashSet();
        var ranked = catalog.Rows.Where(r => r.Stats != null && !policy.Reject.Contains(r.Id) && Candidate(r.Stats))
            .OrderByDescending(r => Score(r.Stats!)).ThenBy(r => r.Id, StringComparer.Ordinal);
        foreach (var r in ranked)
        {
            if (selected.Count == policy.Limit) break;
            if (groups.Add(r.Group)) selected.Add(r.Id);
        }
        ShootItem Item(Observation r)
        {
            ShootItem Row(string status, string reason) => new(r.Id, r.Copies, r.Group, r.Media, policy.Edited.Contains(r.Id), status, reason);
            if (r.Stats == null) return Row("unprocessed", r.Issue ?? "decode");
            if (policy.Reject.Contains(r.Id)) return Row("skip", "rejected");
            if (selected.Contains(r.Id)) return Row("pick", policy.Keep.Contains(r.Id) ? "locked" : "technical");
            if (r.Stats.Edge < .1 || r.Stats.Clipped + r.Stats.Dark > .98) return Row("skip", "technical-risk");
            if (!Candidate(r.Stats)) return Row("review", "uncertain");
            return Row("reserve", groups.Contains(r.Group) ? "similar" : "limit");
        }
        return new(2, "rules", catalog.Snapshot, catalog.Files, policy.Limit, selected.ToArray(), catalog.Rows.Select(Item).ToArray());
    }
}
