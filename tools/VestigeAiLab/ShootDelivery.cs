using System.Drawing.Imaging;
using System.Text;
using static VestigeAiLab.ShootPreview;

namespace VestigeAiLab;

// Local lab ledger, NOT a product-library transaction. All paths are fixed by the user
// and ordinal. Re-render and compare to fresh source rather than trusting any file manifest.
internal sealed record ShootDelivery(SheetOutput Output, string Preview, bool Resume)
{
    public static ShootDelivery Parse(Func<string,string?> take) => new(SheetOutput.Parse(take),
        take("preview") ?? throw new LabError("preview-required"),take("resume")!=null);

    private static void Verify(string path, byte[] expected, CancellationToken ct)
    {
        if (!File.Exists(path)) throw new LabError("missing");
        using var stream = Inputs.Open(path,ct);
        if (stream.Length!=expected.Length || Inventory.Hash(stream)!=Digest(expected)) throw new LabError("mismatch");
    }

    private static void Append(string root, string leaf, byte[] bytes, CancellationToken ct)
    {
        // Incomplete writes stay outside the numbered set. Never overwrite even after a race.
        string temp = Path.Combine(Path.GetDirectoryName(root)!,".lab-"+Guid.NewGuid().ToString("N")+".tmp");
        WriteNew(temp,bytes);
        ct.ThrowIfCancellationRequested();
        File.Move(temp,Path.Combine(Inputs.Local(root),leaf),false);
    }

    private sealed record FilePair(int Number,string Id,byte[] Image,byte[] Entry,bool HasImage,bool HasEntry)
    {
        internal string Status => HasEntry ? "registered" : HasImage ? "unregistered" : "missing";
    }

    // Recompute the exact same job and verify every byte and receipt. No repair or creation.
    internal static (string Job,ShootProof Proof) VerifyComplete(string share,string gallery,
        ShootCatalog catalog,ShootDraft draft,CancellationToken ct)
    {
        var readOnly = new ShootDelivery(new(share,false,null),gallery,true);
        readOnly.Execute(catalog,draft,ct,null,out var complete);
        return complete ?? throw new LabError("delivery-incomplete");
    }

    public string Publish(ShootCatalog catalog, ShootDraft draft, CancellationToken ct, Action<int>? afterJpeg) =>
        Execute(catalog,draft,ct,afterJpeg,out _);

    private string Execute(ShootCatalog catalog, ShootDraft draft, CancellationToken ct, Action<int>? afterJpeg,
        out (string Job,ShootProof Proof)? complete)
    {
        complete=null;
        var target = Destination(catalog,Output.PathName);
        var gallery = Inputs.Local(Destination(catalog,Preview));
        if (target.Equals(gallery,StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.GetDirectoryName(target),Path.GetDirectoryName(gallery),StringComparison.OrdinalIgnoreCase))
            throw new LabError("sibling-required");
        if (Resume) Inputs.Local(target);
        else if (Path.Exists(target)) throw new LabError("exists");

        var images = new List<byte[]>();
        var proof = Render(catalog,draft,(n,frame,framed,compared)=>{
            Verify(Path.Combine(gallery,$"{n:00}-frame.png"),framed,ct);
            Verify(Path.Combine(gallery,$"{n:00}-compare.png"),compared,ct);
            images.Add(Encode(frame,ImageFormat.Jpeg));
        },ct);
        string report = Wire.Json(proof);
        Verify(Path.Combine(gallery,"report.json"),Encoding.UTF8.GetBytes(report),ct);
        string job = Inventory.Bind(Wire.Json(new {command="shoot-export",catalog.Inventory?.Folder,target,gallery,
            proof, jpeg=images.Select(Digest)}));
        byte[] marker = Encoding.UTF8.GetBytes(Wire.Json(new {job,proof.Version,proof.DraftDigest,count=images.Count}));
        const string owner = "job.json";
        var allowed = new HashSet<string>(StringComparer.Ordinal) {owner};
        if (Resume) Verify(Path.Combine(target,owner),marker,ct);
        var files = new List<FilePair>();
        foreach (var row in proof.Results)
        {
            int n = row.Number;
            string jpg = $"{n:00}.jpg", record = $"{n:00}.entry.json";
            allowed.Add(jpg);
            allowed.Add(record);
            var image = images[n-1];
            var entry = Encoding.UTF8.GetBytes(Wire.Json(new {job,number=n,row.Pick.Id,sha256=Digest(image),
                row.Width,row.Height,row.Pick.Frame,proof.Version,proof.DraftDigest}));
            bool hasImage = Resume && File.Exists(Path.Combine(target,jpg));
            bool hasEntry = Resume && File.Exists(Path.Combine(target,record));
            if (hasEntry && !hasImage) throw new LabError("missing-registered-file");
            if (hasImage) Verify(Path.Combine(target,jpg),image,ct);
            if (hasEntry) Verify(Path.Combine(target,record),entry,ct);
            files.Add(new(n,row.Pick.Id,image,entry,hasImage,hasEntry));
        }
        if (Resume && Directory.EnumerateFileSystemEntries(target).Any(path=>!allowed.Contains(Path.GetFileName(path)) ||
            (File.GetAttributes(path)&(FileAttributes.Directory|FileAttributes.ReparsePoint))!=0)) throw new LabError("foreign-output");
        var rows = files.Select(f=>new {f.Number,f.Id,f.Status}).ToArray();
        var review = Inventory.Bind(Wire.Json(new {job,Resume,rows}));
        catalog.Inventory?.Recheck(ct);
        ct.ThrowIfCancellationRequested();
        if (files.All(f=>f.HasEntry))
        {
            complete=(job,proof);
            return Wire.Json(new {status="complete",job,rows});
        }
        if (!Output.Confirm) return Wire.Json(new {status="dry-run",review,rows,missing=files.Count(f=>!f.HasImage),
            unregistered=files.Count(f=>f.HasImage && !f.HasEntry),
            inspect=proof.Results.Where(r=>r.Risk || r.Pick.Confidence<75).Select(r=>r.Number)});
        if (Output.Review!=review) throw new LabError("review-required");
        if (!Resume)
        {
            var stage = Path.Combine(Path.GetDirectoryName(target)!,".lab-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            WriteNew(Path.Combine(stage,owner),marker);
            ct.ThrowIfCancellationRequested();
            Directory.Move(stage,target);
        }
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            if (file.HasEntry) continue;
            int n = file.Number;
            Verify(Path.Combine(Inputs.Local(target),owner),marker,ct);
            if (!file.HasImage)
            {
                Append(target,$"{n:00}.jpg",file.Image,ct);
                afterJpeg?.Invoke(n);
            }
            ct.ThrowIfCancellationRequested();
            // A write and registration are separate crash boundaries. Prefer an unregistered
            // JPEG to a receipt pointing at a source that changed during delivery.
            catalog.Inventory?.Recheck(ct);
            Verify(Path.Combine(Inputs.Local(target),$"{n:00}.jpg"),file.Image,ct);
            Append(target,$"{n:00}.entry.json",file.Entry,ct);
        }
        return Wire.Json(new {status="delivered",job,count=files.Count,written=files.Count(f=>!f.HasImage),
            registered=files.Count(f=>!f.HasEntry)});
    }
}
