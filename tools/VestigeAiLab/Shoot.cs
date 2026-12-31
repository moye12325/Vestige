using System.Security.Cryptography;
using System.Text;

namespace VestigeAiLab;

internal sealed record ShootItem(string Id, int Copies, int Group, bool Edited, string Status, string Reason);
internal sealed record ShootDraft(int Version, string Source, string Snapshot, int Files, int Limit,
    string[] Selected, ShootItem[] Items);

// Local only. Never serialize paths, block signatures or content IDs into provider prompts.
internal sealed record Observation(string Id, string? Path, int Copies, int Aspect, Metrics? Stats,
    double[] Blocks, int Group = 0)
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

internal sealed record ShootCatalog(string Snapshot, int Files, Observation[] Rows)
{
    // Bound the working set: decode one preview at a time; chunk boundaries never reset grouping.
    public static ShootCatalog Scan(string? folder, int chunk, CancellationToken ct)
    {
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
            var files = Directory.EnumerateFiles(folder)
                .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png")
                .Take(201).Order(StringComparer.Ordinal).ToArray();
            if (files.Length is 0 or > 200) throw new LabError("shoot-size");
            foreach (var part in files.Chunk(chunk))
            foreach (var path in part)
            {
                using var stream = Inputs.Open(path, ct);
                var id = Convert.ToHexString(SHA256.HashData(stream));
                if (byId.TryGetValue(id, out var same))
                {
                    byId[id] = same with { Copies = same.Copies + 1 };
                    continue;
                }
                try { byId.Add(id, Observation.Analyze(id, path, Inputs.Decode(stream))); }
                catch (Exception error) when (error is LabError or ArgumentException or EndOfStreamException)
                {
                    byId.Add(id, new(id, path, 1, 0, null, []));
                }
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
        var manifest = rows.Select(r => new { r.Id, r.Copies, r.Group, r.Stats });
        var snapshot = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Wire.Json(manifest))));
        return new(snapshot, rows.Sum(x => x.Copies), rows);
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
        Action done, TextReader input, CancellationToken ct)
    {
        if (!int.TryParse(take("count") ?? "10", out int limit) || limit is < 1 or > 10 ||
            !int.TryParse(take("chunk") ?? "20", out int chunk) || chunk is < 1 or > 24) throw new LabError("intent");
        var snapshot = take("snapshot"); var keep = take("keep"); var reject = take("reject"); var edited = take("edited");
        done();
        var catalog = ShootCatalog.Scan(folder, chunk, ct);
        var policy = ShootPolicy.Read(catalog, limit, snapshot, keep, reject, edited);
        var draft = Curate(catalog, policy);
        var json = Wire.Json(draft);
        if (command == "shoot-check")
        {
            var replay = Wire.Read<ShootDraft>(await Cli.ReadInput(input, ct, 262144));
            if (replay.Snapshot != catalog.Snapshot) throw new LabError("stale");
            // Replay all local decisions. A supplied document cannot promote itself to a user lock.
            if (Wire.Json(replay) != json) throw new LabError("draft");
        }
        ct.ThrowIfCancellationRequested();
        return json;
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
            ShootItem Row(string status, string reason) => new(r.Id, r.Copies, r.Group, policy.Edited.Contains(r.Id), status, reason);
            if (r.Stats == null) return Row("unprocessed", "decode");
            if (policy.Reject.Contains(r.Id)) return Row("skip", "rejected");
            if (selected.Contains(r.Id)) return Row("pick", policy.Keep.Contains(r.Id) ? "locked" : "technical");
            if (r.Stats.Edge < .1 || r.Stats.Clipped + r.Stats.Dark > .98) return Row("skip", "technical-risk");
            if (!Candidate(r.Stats)) return Row("review", "uncertain");
            return Row("reserve", groups.Contains(r.Group) ? "similar" : "limit");
        }
        return new(2, "rules", catalog.Snapshot, catalog.Files, policy.Limit, selected.ToArray(), catalog.Rows.Select(Item).ToArray());
    }
}
