using Vestige.Library;

namespace Vestige.Tests;

// Test-only, single-run projection. The caller has already validated the frozen plan and reserved
// all targets. A completion supplies one item, not the whole batch or a remaining-work ordinal.
internal sealed class IncrementalCaptureProbe
{
    private readonly PhotoTaskRecord state;
    private readonly Action<int, PhotoTaskItem?>? commit;
    private int cursor;
    private bool active, ended;

    private static InvalidDataException Invalid() => new("Invalid incremental capture transition.");

    internal IncrementalCaptureProbe(PhotoTaskRecord reserved, PhotoBatch batch, Action<int, PhotoTaskItem?>? commit = null)
    {
        this.commit = commit;
        state = IndexedRecoveryProbe.Capture(reserved, batch);
        if (state.Items.Length != reserved.Items.Length) throw Invalid();
        for (int i = 0; i < state.Items.Length; i++)
        {
            var before = reserved.Items[i];
            var current = state.Items[i];
            if (before.SourceDigest == null || before.OutputPath == null) throw Invalid();
            if (current == before) continue;
            // Only the in-memory probe can represent newly skipped inputs; the B8 ledger cannot.
            if (commit != null) throw Invalid();
            if (before.Status is not ("pending" or "failed") || current.Status != "skipped" ||
                current with { Status = before.Status, Error = before.Error } != before) throw Invalid();
        }
        SkipTerminalItems();
    }

    private void SkipTerminalItems()
    {
        while (cursor < state.Items.Length && state.Items[cursor].Status is "succeeded" or "skipped") cursor++;
    }

    private void Store(PhotoTaskItem next)
    {
        commit?.Invoke(cursor, next);
        state.Items[cursor] = next;
    }

    internal void Begin(string path)
    {
        if (active || ended || cursor >= state.Items.Length || state.Items[cursor].FullPath != path) throw Invalid();
        // A retry must be durable before processing: cancellation may skip the completion callback.
        if (commit != null && state.Items[cursor].Status == "failed")
            Store(state.Items[cursor] with { Status = "pending", Error = null });
        active = true;
    }

    internal void Complete(int number, PhotoBatch.ItemSnapshot item)
    {
        if (!active || number != cursor + 1 || item.Skipped || (item.Output == null) == (item.Error == null))
            throw Invalid();
        var before = state.Items[cursor];
        var file = item.File;
        if (file.FullPath != before.FullPath || file.RelativePath != before.RelativePath ||
            file.Length != before.Length || file.ModifiedTicks != before.ModifiedTicks ||
            item.Output != null && item.Output.Path != before.OutputPath) throw Invalid();
        Store(IndexedRecoveryProbe.ProjectItem(item, before));
        cursor++;
        active = false;
        SkipTerminalItems();
    }

    internal void End(bool cancelled)
    {
        if (ended || !cancelled && cursor != state.Items.Length) throw Invalid();
        // PhotoBatch clears the previous error immediately after the start callback. If cancellation
        // interrupts this item, there is no completion event, even when process never ran.
        if (active && state.Items[cursor].Status == "failed")
            state.Items[cursor] = state.Items[cursor] with { Status = "pending", Error = null };
        if (commit != null && !state.Pending) commit(-1, null);
        active = false;
        ended = true;
    }

    internal PhotoTaskRecord Checkpoint() => state with { Items = state.Items.ToArray(), UpdatedAt = DateTimeOffset.UtcNow };
}
