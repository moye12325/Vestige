using System.Drawing.Imaging;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Vestige.Library;

namespace VestigeAiLab;

internal sealed record Entry(string Id, string Path, string Digest, string Media, string? Issue)
{
    public Raster Load(CancellationToken ct)
    {
        if (Issue != null) throw new LabError("unprocessed");
        using var stream = Inputs.Open(Path, ct);
        if (Inventory.Hash(stream) != Digest) throw new LabError("stale");
        return Inputs.Decode(stream);
    }
}

// Same-stem association is opt-in and means JPEG analysis only. RAW is fingerprinted, never decoded.
internal sealed record Inventory(string Folder, bool Pair, int Files, Entry[] Entries)
{
    internal static string Hash(Stream data) => Convert.ToHexString(SHA256.HashData(data));
    internal static string Bind(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    private static bool Raw(string file) => RawFormats.Supports(Path.GetExtension(file));
    private static bool Jpeg(string file) => Path.GetExtension(file).ToLowerInvariant() is ".jpg" or ".jpeg";
    private static string Digest(string path, CancellationToken ct)
    {
        using var stream = Inputs.Open(path, ct, Raw(path) ? 256 : 32);
        return Hash(stream);
    }

    public static Inventory Read(string folder, bool pair, CancellationToken ct)
    {
        Inputs.Local(folder);
        var files = Directory.EnumerateFiles(folder)
            .Where(f => Raw(f) || Jpeg(f) || Path.GetExtension(f).Equals(".png", StringComparison.OrdinalIgnoreCase))
            .Take(201).Order(StringComparer.Ordinal).ToArray();
        if (files.Length is 0 or > 200) throw new LabError("shoot-size");
        var entries = new List<Entry>();
        foreach (var stem in files.GroupBy(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase))
        {
            var raw = stem.Where(Raw).ToArray();
            var jpeg = stem.Where(Jpeg).ToArray();
            bool linked = pair && raw.Length == 1 && jpeg.Length == 1;
            bool ambiguous = pair && !linked && raw.Length > 0 && jpeg.Length > 0;
            foreach (var path in stem)
            {
                ct.ThrowIfCancellationRequested();
                if (linked && Raw(path)) continue;
                string hash = Digest(path, ct);
                if (linked && Jpeg(path))
                    entries.Add(new(Bind($"pair:{hash}:{Digest(raw[0],ct)}"),path,hash,"jpeg-with-raw",null));
                else if (ambiguous && (Raw(path) || Jpeg(path)))
                    entries.Add(new(Bind($"ambiguous:{Raw(path)}:{hash}"),path,hash,Raw(path)?"raw":"image","ambiguous-pair"));
                else if (Raw(path)) entries.Add(new(Bind("raw:"+hash),path,hash,"raw","raw-only"));
                else entries.Add(new(hash,path,hash,"image",null));
            }
        }
        return new(folder, pair, files.Length, entries.ToArray());
    }

    public void Recheck(CancellationToken ct)
    {
        var latest = Read(Folder, Pair, ct);
        if (latest.Files != Files || !Entries.SequenceEqual(latest.Entries)) throw new LabError("stale");
    }
}

internal sealed record SheetOutput(string PathName, bool Confirm, string? Review)
{
    public static SheetOutput Parse(Func<string,string?> take)
    {
        var path = take("out") ?? throw new LabError("output-required");
        var confirm = take("confirm-write") != null;
        return new(path, confirm, confirm ? take("review") : null);
    }

    public string Publish(ShootCatalog catalog, ShootDraft draft, CancellationToken ct)
    {
        if (draft.Selected.Length == 0) throw new LabError("empty-selection");
        var target = Inputs.Local(PathName, true);
        var parent = Path.GetDirectoryName(target)!;
        if (!Regex.IsMatch(Path.GetFileName(target), @"\A[A-Za-z0-9_-]{1,64}\.png\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) ||
            Regex.IsMatch(Path.GetFileName(target), @"^(CON|PRN|AUX|NUL|(?:COM|LPT)[0-9])\.", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            throw new LabError("output-name");
        if (catalog.Inventory is { } inv && !parent.Equals(Path.GetDirectoryName(inv.Folder),StringComparison.OrdinalIgnoreCase))
            throw new LabError("sibling-required");
        if (Path.Exists(target)) throw new LabError("exists");
        var review = Inventory.Bind(Wire.Json(new { command = "shoot-sheet", catalog.Inventory?.Folder, target, draft }));
        if (!Confirm) return Wire.Json(new { status = "dry-run", review, count = draft.Selected.Length });
        if (review != Review) throw new LabError("review-required");
        using var canvas = new Bitmap(1200, ((draft.Selected.Length + 4)/5)*200);
        using (var graphics = Graphics.FromImage(canvas))
        {
            graphics.Clear(Color.FromArgb(24,24,24));
            for (int i=0; i<draft.Selected.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                using var image = catalog.Load(draft.Selected[i], ct).Bitmap();
                double scale = Math.Min(224d/image.Width, 168d/image.Height);
                int w = (int)(image.Width*scale), h = (int)(image.Height*scale);
                int x = i%5*240, y = i/5*200;
                graphics.DrawImage(image,x+(240-w)/2,y+(176-h)/2,w,h);
                graphics.DrawString($"{i+1:00}",SystemFonts.DefaultFont,Brushes.White,x+110,y+177);
            }
        }
        var stage = Path.Combine(parent,$".lab-{Guid.NewGuid():N}.tmp");
        var stream = new FileStream(stage,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        try
        {
            using (stream) canvas.Save(stream,ImageFormat.Png);
            catalog.Inventory?.Recheck(ct);
            Inputs.Local(target,true);
            ct.ThrowIfCancellationRequested();
            File.Move(stage,target,false);
        }
        catch { File.Delete(stage); throw; }
        return Wire.Json(new { status="written", count=draft.Selected.Length, canvas.Width, canvas.Height });
    }
}
