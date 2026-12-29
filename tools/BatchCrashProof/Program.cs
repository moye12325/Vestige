using Vestige.Tests;

[assembly: Microsoft.VisualStudio.TestTools.UnitTesting.DoNotParallelize]

// Separate opt-in executable: no test runner or Vestige process ever exits here.
if (args is ["--worker", var point])
{
    await BatchInterruptionProof.WriteAsync(point, () => Environment.Exit(73));
    throw new InvalidOperationException("Expected worker exit.");
}
if (args.Length != 0) throw new ArgumentException("Expected no arguments.");
await BatchInterruptionProof.VerifyAsync(Environment.ProcessPath!);
