using System.Drawing.Imaging;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json.Serialization;

namespace VestigeAiLab;

internal sealed record ProofRow(int Number, Pick Pick, string Origin, string Retouch, Metrics Before, Metrics After,
    double NewHigh, double NewLow, double RedBlueShift, double EdgeChange, bool Risk, int Width, int Height,
    string FrameDigest, string CompareDigest,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? RedBlueDriftWarning = null);
internal sealed record ShootProof(string Status, string Version, string DraftDigest, ProofRow[] Results);

internal static class ShootPreview
{
    internal const string Version = "gdi-share-v1";
    internal static string Destination(ShootCatalog catalog, string path)
    {
        var target = Inputs.Local(path,true);
        string leaf = Path.GetFileName(target);
        if (!Regex.IsMatch(leaf,@"\A[A-Za-z0-9_-]{1,64}\z",RegexOptions.CultureInvariant) ||
            Regex.IsMatch(leaf,@"^(CON|PRN|AUX|NUL|(?:COM|LPT)[0-9])$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))
            throw new LabError("output-name");
        if (catalog.Inventory is { } inv && !string.Equals(Path.GetDirectoryName(inv.Folder),Path.GetDirectoryName(target),StringComparison.OrdinalIgnoreCase))
            throw new LabError("sibling-required");
        return target;
    }

    // Keep model choices linked to their actual input. A manually promoted alternate never
    // silently inherits someone else's settings. Use a labelled, conservative fallback instead.
    private static (Pick Pick,string Origin) Resolve(ShootDraft draft, Observation observation)
    {
        string id = observation.Id;
        var eligible = draft.Items.Where(x=>x.Status!="unprocessed" && x.Reason!="rejected").ToArray();
        int index = Array.FindIndex(eligible,x=>x.Id==id)+1;
        var choice = draft.Decision?.Choices.SingleOrDefault(c=>c.Index==index);
        var suggested = choice ?? new Choice(index,(int)Math.Clamp((120-observation.Stats!.Mean)*.45,-30,40),
            25,4,0,"white",55,"balance");
        var origin = choice!=null ? "decision" : "rules";
        var pin = draft.History?.PinFor(id);
        int strength = pin?.Strength ?? draft.History?.Strength ?? 100;
        if (eligible[index-1].Edited) { strength=0; origin="protected-input"; }
        int Scale(int value) => (int)Math.Round(value*strength/100d,MidpointRounding.AwayFromZero);
        var template = pin?.Template ?? draft.History?.Template ?? "auto";
        return (new(id,Scale(suggested.Exposure),Scale(suggested.Protect),Scale(suggested.Saturation),0,
            template=="auto" ? suggested.Frame : template,suggested.Confidence,suggested.Reason),origin);
    }

    internal static byte[] Encode(Bitmap image, ImageFormat format)
    {
        using var stream = new MemoryStream();
        image.Save(stream,format);
        return stream.ToArray();
    }
    internal static string Digest(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    internal static void WriteNew(string path, byte[] bytes)
    {
        using var stream = new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        stream.Write(bytes);
        stream.Flush(true);
    }

    private static (double High,double Low,double Drift) ComparePixels(Raster before, Raster after)
    {
        static bool High(byte[] b,int p) => Math.Max(b[p],Math.Max(b[p+1],b[p+2]))>=254;
        static bool Low(byte[] b,int p) => ((19*b[p]+183*b[p+1]+54*b[p+2])>>8)<12;
        int high=0,low=0;
        long absoluteShift=0;
        for (int i=0; i<before.Bgr.Length; i+=3)
        {
            // Cold and warm patches can cancel in the signed frame average.
            absoluteShift += Math.Abs((after.Bgr[i+2]-after.Bgr[i])-(before.Bgr[i+2]-before.Bgr[i]));
            if (!High(before.Bgr,i) && High(after.Bgr,i)) high++;
            if (!Low(before.Bgr,i) && Low(after.Bgr,i)) low++;
        }
        double area = before.Width*before.Height;
        return (high/area,low/area,absoluteShift/area);
    }

    internal static ShootProof Render(ShootCatalog catalog, ShootDraft draft,
        Action<int,Bitmap,byte[],byte[]> visit, CancellationToken ct)
    {
        if (draft.Selected.Length==0) throw new LabError("empty-selection");
        var results = new List<ProofRow>();
        foreach (string id in draft.Selected)
        {
            ct.ThrowIfCancellationRequested();
            int n = results.Count+1;
            var row = catalog.Rows.Single(r=>r.Id==id);
            var (pick,origin) = Resolve(draft,row);
            var input = catalog.Load(id,ct);
            var toned = input.Develop(pick,ct);
            var before = row.Stats!;
            var after = toned.Measure(out _);
            using var original = input.Bitmap();
            using var developed = toned.Bitmap();
            using var frame = toned.Frame(pick.Frame,n);
            using var pair = new Bitmap(2*input.Width,input.Height);
            using (var g = Graphics.FromImage(pair))
            {
                g.DrawImageUnscaled(original,0,0);
                g.DrawImageUnscaled(developed,input.Width,0);
            }
            var framed = Encode(frame,ImageFormat.Png);
            var compared = Encode(pair,ImageFormat.Png);
            var (high,low,drift) = ComparePixels(input,toned);
            double cast = after.RedBlue-before.RedBlue, edge = after.Edge-before.Edge;
            bool risk = high>.005 || low>.01 || Math.Abs(cast)>5 || drift>5 ||
                after.Noise>before.Noise+1 || after.Edge<.8*before.Edge;
            results.Add(new(n,pick,origin,"no-region",before,after,high,low,cast,edge,risk,
                frame.Width,frame.Height,Digest(framed),Digest(compared),drift>5 ? drift : null));
            ct.ThrowIfCancellationRequested();
            visit(n,frame,framed,compared);
        }
        return new("preview",Version,Inventory.Bind(Wire.Json(draft)),results.ToArray());
    }

    public static string Publish(SheetOutput output, ShootCatalog catalog, ShootDraft draft, CancellationToken ct, bool session = false, bool all = false)
    {
        bool empty = draft.Selected.Length==0;
        if (empty && !session) throw new LabError("empty-selection");
        all = session && (all || empty);
        var target = Destination(catalog,output.PathName);
        if (Path.Exists(target)) throw new LabError("exists");
        string review = Inventory.Bind(Wire.Json(new {command="shoot-preview",session,Version,catalog.Inventory?.Folder,target,draft})
            + (all ? ":all" : ""));
        if (!output.Confirm)
        {
            if (!session) return Wire.Json(new {status="dry-run",count=draft.Selected.Length,review});
            int otherImages = draft.Items.Count(x=>all ? x.Status is not ("unprocessed" or "pick") && x.Reason!="rejected" :
                x.Status is "review" or "reserve");
            int thumbnails = draft.Selected.Length + (all ? otherImages : Math.Min(30,otherImages));
            return Wire.Json(new {status="dry-run",count=draft.Selected.Length,all,thumbnails,reviewOnly=empty,review});
        }
        if (review!=output.Review) throw new LabError("review-required");
        var stage = Path.Combine(Path.GetDirectoryName(target)!,".lab-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        using var collection = session ? new ReviewBoard(draft,all) : null;
        var proof = empty ? new ShootProof("review-only",Version,Inventory.Bind(Wire.Json(draft)),[]) :
            Render(catalog,draft,(n,bitmap,frame,pair)=>{
                collection?.AddSelected(bitmap,n);
                WriteNew(Path.Combine(stage,$"{n:00}-frame.png"),frame);
                WriteNew(Path.Combine(stage,$"{n:00}-compare.png"),pair);
            },ct);
        if (collection!=null)
        {
            collection.Publish(catalog,stage,ct);
            WriteNew(Path.Combine(stage,"draft.json"),Encoding.UTF8.GetBytes(Wire.Json(draft)));
        }
        var report = Wire.Json(proof);
        WriteNew(Path.Combine(stage,"report.json"),Encoding.UTF8.GetBytes(report));
        catalog.Inventory?.Recheck(ct);
        Inputs.Local(target,true);
        ct.ThrowIfCancellationRequested();
        Directory.Move(stage,target);
        return report;
    }
}
