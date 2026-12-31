namespace VestigeAiLab;

internal sealed record ReviewChange(string Action, string? Id)
{
    internal static ReviewChange Read(Func<string,string?> take) =>
        new(take("action") ?? throw new LabError("action"),take("id"));
}

// Derived fields are always reconstructed, including the undone tail. The selected IDs
// are never accepted as an editable instruction and no operation invokes the provider.
internal sealed record ShootHistory(ReviewChange[] Changes, int Cursor, string Template, int Strength)
{
    private const int Limit = 128;
    internal static ShootDraft Apply(ShootDraft basis, ShootHistory? history, ReviewChange? change = null)
    {
        if (history == null && change == null) return basis;
        ReviewChange[] events = history?.Changes ?? [];
        int cursor = history?.Cursor ?? 0;
        if (events.Length > Limit || cursor<0 || cursor>events.Length) throw new LabError("history");
        if (change != null)
        {
            if (change.Action is "undo" or "redo")
            {
                if (change.Id!=null) throw new LabError("action");
                cursor += change.Action=="undo" ? -1 : 1;
                if (cursor<0 || cursor>events.Length) throw new LabError("history");
            }
            else
            {
                if (cursor>=Limit) throw new LabError("history-full");
                events = [..events[..cursor],change];
                cursor++;
            }
        }
        var current = basis;
        string template = "auto";
        int strength = 100;
        ShootDraft? result = null;
        for (int i=0; i<=events.Length; i++)
        {
            if (i==cursor) result = current with { History = new(events,cursor,template,strength) };
            if (i==events.Length) break;
            var e = events[i] ?? throw new LabError("history");
            if (e.Action is "swap" or "promote" or "rescue")
            {
                current = ChangeSelection(current,e);
                continue;
            }
            if (e.Id!=null) throw new LabError("action");
            switch(e.Action)
            {
                case "reset": current=basis; template="auto"; strength=100; break;
                case "white": case "dark": case "none": template=e.Action; break;
                case "lighter": strength=50; break;
                case "original": strength=0; template="none"; break;
                default: throw new LabError("action");
            }
        }
        return result!;
    }

    private static ShootDraft ChangeSelection(ShootDraft draft, ReviewChange change)
    {
        var incoming = draft.Items.SingleOrDefault(x=>x.Id==change.Id) ?? throw new LabError("selection");
        var group = draft.Items.Where(x=>x.Group==incoming.Group && x.Status=="pick").ToArray();
        var ids = draft.Selected.ToList();
        ShootItem? outgoing = null;
        if (change.Action=="swap")
        {
            if (incoming.Status!="reserve" || group.Length!=1 || group[0].Reason=="locked" || group[0].Edited)
                throw new LabError("selection");
            outgoing = group[0];
            ids[ids.IndexOf(outgoing.Id)] = incoming.Id;
        }
        else
        {
            bool allowed = change.Action=="rescue" ? incoming is {Status:"skip",Reason:"technical-risk"} :
                incoming.Status is "review" or "reserve";
            if (!allowed || group.Length!=0 || ids.Count>=draft.Limit)
                throw new LabError("selection");
            ids.Add(incoming.Id);
        }
        var items = draft.Items.Select(x => x==incoming ? x with {Status="pick",Reason=change.Action} :
            x==outgoing ? x with {Status="reserve",Reason="replaced"} : x).ToArray();
        return draft with { Selected=ids.ToArray(), Items=items };
    }
}
