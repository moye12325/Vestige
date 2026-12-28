using System.Text.Json;
using Vestige.Proof;

bool guard = args.FirstOrDefault() == "--guard";
bool scales = args.FirstOrDefault() == "--scales";
bool risk = args.FirstOrDefault() == "--risk";
bool shoulder = args.FirstOrDefault() == "--shoulder";
bool measure = shoulder || risk || scales || args.FirstOrDefault() == "--measure";
bool singleRaw = args.FirstOrDefault() is "--raw-reset" or "--tone-ablation";
using var cancel = new CancellationTokenSource();
if (measure || singleRaw) Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };
// Neither RAW diagnostic creates or prints the private output directory used by the other modes.
if (singleRaw)
{
    if (args.Length != 2 || args[1].StartsWith("--", StringComparison.Ordinal))
    {
        Console.Error.WriteLine($"Usage: AutoToneProof {args[0]} <one authorized RAW file>");
        return 2;
    }
    bool ablation = args[0] == "--tone-ablation";
    try
    {
        object report = ablation ? await ToneAblation.InspectAsync(args[1], cancel.Token)
                                 : await RawResetComparison.InspectAsync(args[1], cancel.Token);
        Console.WriteLine(JsonSerializer.Serialize(report));
        return 0;
    }
    catch (Exception error)
    {
        Console.Error.WriteLine(error.Message switch
        {
            RawResetComparison.OrientationMismatch => RawResetComparison.OrientationMismatch,
            RawResetComparison.CanvasMismatch => RawResetComparison.CanvasMismatch,
            _ => ablation ? "RAW tone ablation failed." : "RAW reset comparison failed."
        });
        return 1;
    }
}

if (guard || measure) args = args[1..];
if (args.Length == 0 || args.Any(arg => arg.StartsWith("--", StringComparison.Ordinal)))
{
    Console.Error.WriteLine("Usage: AutoToneProof [--guard | --measure | --scales | --risk | --shoulder] <individual authorized files>; no directory scans.");
    return 2;
}

string root = Path.Combine(Path.GetTempPath(), "Vestige.AutoTone", Guid.NewGuid().ToString("N"));
Console.WriteLine(root);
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
