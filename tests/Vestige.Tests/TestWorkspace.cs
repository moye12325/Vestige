using Microsoft.Data.Sqlite;

namespace Vestige.Tests;

internal sealed class TestWorkspace : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "Vestige.Tests", Guid.NewGuid().ToString("N"));
    public string DatabasePath => Path.Combine(Root, "state", "review.db");

    public TestWorkspace() => Directory.CreateDirectory(Root);

    public string CreateFile(string relativePath, byte[]? contents = null)
    {
        var path = Path.Combine(Root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, contents ?? [1, 2, 3]);
        return path;
    }

    public void Dispose()
    {
        // Release only this test's pool so parallel tests keep their own connections.
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            DefaultTimeout = 1
        }.ToString());
        SqliteConnection.ClearPool(connection);
        Directory.Delete(Root, recursive: true);
    }
}
