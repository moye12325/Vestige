using System.Text.Json;
using Vestige.Proof;

bool guard = args.FirstOrDefault() == "--guard";
bool scales = args.FirstOrDefault() == "--scales";
bool risk = args.FirstOrDefault() == "--risk";
bool shoulder = args.FirstOrDefault() == "--shoulder";
bool measure = shoulder || risk || scales || args.FirstOrDefault() == "--measure";
if (guard || measure) args = args[1..];
if (args.Length == 0 || args.Any(arg => arg.StartsWith("--", StringComparison.Ordinal)))
{
    Console.Error.WriteLine("Usage: AutoToneProof [--guard | --measure | --scales | --risk | --shoulder] <individual authorized files>; no directory scans.");
    return 2;
}

string root = Path.Combine(Path.GetTempPath(), "Vestige.AutoTone", Guid.NewGuid().ToString("N"));
Console.WriteLine(root);
using var cancel = new CancellationTokenSource();
if (measure) Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };
for (int i = 0; i < args.Length; i++)
{
    try
    {
        if (measure)
        {
            object report = shoulder ? await ShoulderReport.InspectAsync(args[i], cancel.Token)
                                   : risk ? await ExposureRisk.InspectAsync(args[i], cancel.Token)
                                          : await AutoMeasurement.MeasureAsync(args[i], cancel.Token, scales);
            string dir = Directory.CreateDirectory(Path.Combine(root, "private")).FullName;
            using var output = File.Open(Path.Combine(dir, $"{i + 1:D3}.json"), FileMode.CreateNew);
            JsonSerializer.Serialize(output, report);
        }
        else await AutoComparison.WriteAsync(args[i], root, i + 1, guard);
    }
    catch (Exception error)
    {
        Console.Error.WriteLine($"Incomplete run at #{i + 1}: {error.GetType().Name}");
        return 1;
    }
}
return 0;
