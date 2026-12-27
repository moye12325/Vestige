using Vestige.Proof;

bool guard = args.FirstOrDefault() == "--guard";
if (guard) args = args[1..];
if (args.Length == 0)
{
    Console.Error.WriteLine("Provide individual authorized input files; no directory scans.");
    return 2;
}

string root = Path.Combine(Path.GetTempPath(), "Vestige.AutoTone", Guid.NewGuid().ToString("N"));
Console.WriteLine(root);
for (int i = 0; i < args.Length; i++)
{
    try
    {
        await AutoComparison.WriteAsync(args[i], root, i + 1, guard);
    }
    catch (Exception error)
    {
        Console.Error.WriteLine($"Incomplete run at #{i + 1}: {error.GetType().Name}");
        return 1;
    }
}
return 0;
