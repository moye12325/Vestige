using Vestige.Library;

namespace Vestige.Proof;

internal static partial class Program
{
    // Only numbered, imported copies may be moved. Never call the Windows shell here.
    private static void VerifyPairedDecisions(DirectoryInfo work, PhotoFile[] photos, string input,
        Dictionary<string, byte[]> original)
    {
        stage = "pairkeep";
        Check(input == Path.Combine(work.FullName, "imported"));
        var all = FolderCatalog.Read(input, default, includeRaw: true);
        Check(all.Length == photos.Length * 2 && all.All(p => p.FullPath == Path.Combine(input, p.Name)));
        var raws = all.Where(IsRaw).ToArray();
        var db = new ReviewStore(Path.Combine(work.FullName, "paired.db"));
        ReviewSnapshot Load() => db.Load(input);
        Check(db.SaveDecisions(input, all.Select(p => new DecisionChange(PhotoIdentity.From(p), Decision.Pending,
            IsRaw(p) ? Decision.Kept : Decision.Rejected)).ToArray()));
        foreach (var visible in new[] { photos, all })
        {
            var blocked = RejectedReviewOperation.Prepare(input, visible, Load());
            Check(blocked.Groups.Count == 0 && blocked.Diagnostics.Count == photos.Length);
        }
        Check(db.SaveDecisions(input, raws.Select(p => new DecisionChange(PhotoIdentity.From(p), Decision.Kept,
            Decision.Pending)).ToArray()));
        var plan = RejectedReviewOperation.Prepare(input, photos, Load());
        Check(plan.Groups.Count == photos.Length && plan.Diagnostics.Count == 0);
        var paths = plan.Groups.SelectMany(g => g.Files).Select(p => p.FullPath).ToArray();
        Check(paths.Length == all.Length && paths.ToHashSet().SetEquals(all.Select(p => p.FullPath)));
        Console.WriteLine($"PASS pairkeep count={photos.Length}");

        stage = "pairlock";
        var parked = work.CreateSubdirectory("simulated-bin").FullName;
        using var pins = new KeptRawFiles();
        pins.PinDirectory(parked);
        var calls = new List<string>();
        var locks = new List<FileStream>();
        try
        {
            foreach (var raw in raws) locks.Add(File.Open(raw.FullPath, FileMode.Open, FileAccess.Read, FileShare.Read));
            var failed = plan.Execute(Load, Park);
            Check(failed.Count == all.Length && failed.All(item => !item.Succeeded));
            Check(calls.SequenceEqual(raws.Select(p => p.FullPath)) && !Directory.EnumerateFileSystemEntries(parked).Any());
        }
        finally { foreach (var stream in locks) stream.Dispose(); }
        Console.WriteLine($"PASS pairlock count={photos.Length}");

        stage = "pairrestore";
        calls.Clear();
        var moved = plan.Execute(Load, Park);
        Check(calls.SequenceEqual(paths) && moved.Count == all.Length && moved.All(r => r.Succeeded));
        Check(!Directory.EnumerateFileSystemEntries(input).Any());
        foreach (var file in all)
        {
            var copy = KeptRawFiles.Snapshot(parked, Path.Combine(parked, file.Name));
            Check(original[file.Name].SequenceEqual(Digest(parked, copy.Photo)));
            File.Move(copy.Photo.FullPath, file.FullPath);
            Check(original[file.Name].SequenceEqual(Digest(input, file)));
        }
        Check(FolderCatalog.Read(input, default, includeRaw: true).SequenceEqual(all));
        Console.WriteLine($"PASS pairrestore count={all.Length}");

        IReadOnlyList<RecycleFileResult> Park(IReadOnlyList<string> batch)
        {
            var path = batch.Single();
            Check(paths.Contains(path) && Path.GetDirectoryName(path) == input);
            calls.Add(path);
            try { File.Move(path, Path.Combine(parked, Path.GetFileName(path))); }
            catch (IOException e) when (e.HResult == unchecked((int)0x80070020)) { return [new(path, false, "locked")]; }
            return [new(path, true, null)];
        }
    }
}
