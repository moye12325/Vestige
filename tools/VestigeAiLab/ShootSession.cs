using System.Drawing.Imaging;
using System.Text.Json;

namespace VestigeAiLab;

// Fixed destinations at startup, no command execution or network options in the review protocol.
internal sealed record ShootSession(string Out, string Share, string? Draft)
{
    internal static ShootSession Parse(Func<string,string?> take) => new(take("out") ?? throw new LabError("output-required"),
        take("share") ?? throw new LabError("output-required"),take("draft"));

    private static async Task<string?> ReadAction(TextReader input,CancellationToken ct)
    {
        char[] buffer=new char[34];
        for (int n=0; n<buffer.Length; n++)
        {
            if (await input.ReadAsync(buffer.AsMemory(n,1),ct)==0)
                return n==0 ? null : new string(buffer,0,n);
            if (buffer[n]=='\n') return new string(buffer,0,n).TrimEnd('\r');
        }
        throw new LabError("action");
    }

    internal async Task<string> Run(ShootCatalog catalog,ShootPolicy policy,TextReader input,Action<string> emit,CancellationToken ct)
    {
        var first = ShootPreview.Destination(catalog,Out);
        var share = ShootPreview.Destination(catalog,Share);
        if (first.Equals(share,StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.GetDirectoryName(first),Path.GetDirectoryName(share),StringComparison.OrdinalIgnoreCase))
            throw new LabError("sibling-required");
        ShootDraft? saved = null;
        if (Draft!=null)
        {
            var path = Inputs.Local(Draft,true);
            if (!path.EndsWith(".json",StringComparison.OrdinalIgnoreCase)) throw new LabError("draft");
            using var stream = Inputs.Open(path,ct,1);
            using var reader = new StreamReader(stream);
            saved = Wire.Read<ShootDraft>(await Cli.ReadInput(reader,ct,262144));
            if (saved.Snapshot!=catalog.Snapshot) throw new LabError("stale");
        }
        var basis = saved?.Decision?.Bind(catalog,policy) ?? Shoot.Curate(catalog,policy);
        var draft = ShootHistory.Apply(basis,saved?.History);
        if (saved!=null && Wire.Json(saved)!=Wire.Json(draft)) throw new LabError("draft");
        string Summary(string status) => Wire.Json(new { status, draft.Source, catalog.DecodeAttempts,catalog.RenderLoads,
            revision=Inventory.Bind(Wire.Json(draft)),picks=draft.Selected.Select(id=>Array.FindIndex(draft.Items,r=>r.Id==id)+1),
            pinned=draft.Items.Select((item,i)=>draft.History?.PinFor(item.Id)!=null ? i+1 : 0).Where(n=>n!=0),
            counts=draft.Items.GroupBy(r=>r.Status).ToDictionary(g=>g.Key,g=>g.Count()),
            reasons=draft.Items.GroupBy(r=>r.Reason).ToDictionary(g=>g.Key,g=>g.Count()),
            next="preview | all | pin N | unpin N | drop N | swap N | promote N | rescue N | lighter | white | dark | none | original | reset | undo | redo | export | quit" });
        emit(Summary("ready"));
        int published = 0;
        string? gallery = null, pending = null, review = null;
        // Bounded input from the operator. EOF never confirms an action.
        for(int turn=0;turn<128;turn++)
        {
            var line = await ReadAction(input,ct);
            if (line is null or "quit") break;
            if (line.Length==0) throw new LabError("action");
            ct.ThrowIfCancellationRequested();
            catalog.Inventory?.Recheck(ct);
            if (line is "preview" or "all" or "export")
            {
                bool preview = line!="export";
                if (!preview && draft.Selected.Length==0) throw new LabError("empty-selection");
                var target = preview ? (published==0 ? first : $"{first}-{published+1:00}") : share;
                if (preview && target.Equals(share,StringComparison.OrdinalIgnoreCase)) throw new LabError("exists");
                var dry = preview ? ShootPreview.Publish(new(target,false,null),catalog,draft,ct,true,line=="all") :
                    new ShootDelivery(new(share,false,null),gallery ?? throw new LabError("preview-required"),false).Publish(catalog,draft,ct,null);
                using var check = JsonDocument.Parse(dry);
                review = check.RootElement.GetProperty("review").GetString();
                pending = line;
                emit(Wire.Json(new {status="dry-run",operation=line,directory=Path.GetFileName(target),
                    confirm=preview ? "write" : "deliver", detail=check.RootElement}));
                continue;
            }
            if (line=="write" && pending is "preview" or "all")
            {
                gallery = published==0 ? first : $"{first}-{published+1:00}";
                var proof = Wire.Read<ShootProof>(ShootPreview.Publish(new(gallery,true,review),catalog,draft,ct,true,pending=="all"));
                published++;
                emit(Wire.Json(new {status=proof.Status,directory=Path.GetFileName(gallery),open="collection.png",
                    inspect=proof.Results.Where(x=>x.Risk || x.Pick.Confidence<75).Select(x=>x.Number)}));
            }
            else if (line=="deliver" && pending=="export" && gallery!=null)
            {
                emit(new ShootDelivery(new(share,true,review),gallery,false).Publish(catalog,draft,ct,null));
            }
            else
            {
                var parts = line.Split(' ');
                string? id = null;
                if (parts.Length>1)
                {
                    if (parts.Length!=2 || !int.TryParse(parts[1],out int n) || n<1 || n>draft.Items.Length)
                        throw new LabError("selection");
                    id=draft.Items[n-1].Id;
                }
                draft = ShootHistory.Apply(basis,draft.History,new(parts[0],id));
                gallery=null;
                emit(Summary("revised"));
            }
            pending=review=null;
        }
        return Summary("closed");
    }
}

// Selected frames first, then same-group alternatives and uncertain inputs. No original filenames.
internal sealed class ReviewBoard : IDisposable
{
    private readonly ShootDraft draft;
    private readonly ShootItem[] candidates;
    private readonly Bitmap canvas;
    private readonly Graphics graphics;
    private readonly Font caption = new("Microsoft YaHei UI",15,FontStyle.Bold,GraphicsUnit.Pixel);
    public ReviewBoard(ShootDraft draft,bool all)
    {
        this.draft=draft;
        var selectedGroups = draft.Items.Where(x=>x.Status=="pick").Select(x=>x.Group).ToHashSet();
        candidates=all ? draft.Items.Where(x=>x.Status!="pick").ToArray() : draft.Items.Where(x=>x.Status is "reserve" or "review")
            .OrderBy(x=>x.Status=="reserve" && selectedGroups.Contains(x.Group) ? 0 : x.Status=="review" ? 1 : 2)
            .Take(30).ToArray();
        canvas=new Bitmap(1200,((draft.Selected.Length+candidates.Length+4)/5)*210);
        graphics=Graphics.FromImage(canvas);
        graphics.Clear(Color.FromArgb(24,24,24));
        graphics.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
    }
    private void Draw(Bitmap? image,int position,ShootItem item,string label)
    {
        int x=position%5*240,y=position/5*210;
        if (image!=null)
        {
            double scale=Math.Min(224d/image.Width,168d/image.Height);
            int w=(int)(image.Width*scale),h=(int)(image.Height*scale);
            graphics.DrawImage(image,x+(240-w)/2,y+(176-h)/2,w,h);
        }
        var ink = item.Status switch { "pick" => Brushes.White, "review" => Brushes.Gold,
            "reserve" => Brushes.LightSkyBlue, _ => Brushes.Silver };
        graphics.DrawString($"{label}   #{Array.IndexOf(draft.Items,item)+1}   G{item.Group}",caption,ink,x+15,y+178);
    }
    public void AddSelected(Bitmap frame,int n)
    {
        var item = draft.Items.Single(x=>x.Id==draft.Selected[n-1]);
        string label = draft.History?.PinFor(item.Id)!=null ? "PIN" : "PICK";
        Draw(frame,n-1,item,$"{label} {n:00}");
    }
    public void Publish(ShootCatalog catalog,string stage,CancellationToken ct)
    {
        for(int i=0;i<candidates.Length;i++)
        {
            var item=candidates[i];
            ct.ThrowIfCancellationRequested();
            bool hidden=item.Reason=="rejected" || item.Status=="unprocessed";
            using var image=hidden ? null : catalog.Load(item.Id,ct).Bitmap();
            var label=hidden ? item.Reason : item.Status=="skip" ? "risk" : item.Status;
            Draw(image,draft.Selected.Length+i,item,label.ToUpperInvariant());
        }
        graphics.Flush();
        ShootPreview.WriteNew(Path.Combine(stage,"collection.png"),ShootPreview.Encode(canvas,ImageFormat.Png));
    }
    public void Dispose() { caption.Dispose(); graphics.Dispose(); canvas.Dispose(); }
}
