using System.IO;
using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
public sealed class TestDataIsolation
{
    private static string? root;

    [AssemblyInitialize]
    public static void IsolateLocalStores(TestContext _)
    {
        root = Path.Combine(Path.GetTempPath(), "Vestige.Tests.LocalIsolation", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        ProcessedLibrary.Local = new ProcessedLibrary(Path.Combine(root, "processed.db"));
        ProcessedLibrarySettings.Local = new ProcessedLibrarySettings(
            Path.Combine(root, "processed-settings.json"),
            Path.Combine(root, "Outputs"));
        PhotoTaskStore.DefaultDirectory = Path.Combine(root, "tasks");
    }

    [AssemblyCleanup]
    public static void CleanupLocalStores()
    {
        if (root is not null && Directory.Exists(root))
        {
            try { Directory.Delete(root, true); } catch { }
        }
    }
}
