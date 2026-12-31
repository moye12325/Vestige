using System.Globalization;

namespace VestigeAiLab;

// Return one completed delivery ordinal to its unique developed input, never to the share JPEG or a RAW companion.
internal sealed record ShootRecipe(string Preview,string Share,int Number,string Output,bool Confirm,string? Review)
{
    internal static ShootRecipe Parse(Func<string,string?> take)
    {
        if (!int.TryParse(take("number"),NumberStyles.None,CultureInfo.InvariantCulture,out int n) || n is <1 or >10)
            throw new LabError("selection");
        bool confirm=take("confirm-recipe")!=null;
        return new(take("preview") ?? throw new LabError("preview-required"),
            take("share") ?? throw new LabError("delivery-required"),n,
            take("out") ?? throw new LabError("output-required"),confirm,confirm ? take("review") : null);
    }

    internal string Publish(ShootCatalog catalog,ShootDraft draft,CancellationToken ct)
    {
        var inventory=catalog.Inventory ?? throw new LabError("source");
        if (Number>draft.Selected.Length) throw new LabError("selection");
        string id=draft.Selected[Number-1];
        if (draft.Items.Single(x=>x.Id==id).Edited) throw new LabError("locked-edit");
        var source=inventory.Entries.First(x=>x.Id==id);
        // Paired IDs include the RAW digest; two different IDs can still mean the same JPEG bytes.
        if (inventory.Entries.Count(e=>e.Digest==source.Digest)!=1) throw new LabError("ambiguous");
        string target=RecipeHandoff.Destination(inventory.Folder,Output);
        var (job,proof)=ShootDelivery.VerifyComplete(Share,Preview,catalog,draft,ct);
        var row=proof.Results[Number-1];
        if (row.Number!=Number || row.Pick.Id!=id) throw new LabError("mismatch");
        var recipe=RecipeHandoff.Encode(row.Pick);
        string review=Inventory.Bind(Wire.Json(new {command="shoot-recipe",job,Number,id,source.Path,source.Digest,target,recipe}));
        if (Confirm)
        {
            if (Review!=review) throw new LabError("review-required");
            RecipeHandoff.WriteNew(target,recipe,()=>{
                inventory.Recheck(ct);
                RecipeHandoff.Destination(inventory.Folder,target);
            },ct);
        }
        return Wire.Json(new {status=Confirm ? "written" : "dry-run",Number,id,source.Media,sourceSha256=source.Digest,
            row.Origin,row.Risk,recipe,excluded=new[]{"smooth","frame"},replacesSettings=true,review});
    }
}
