using Vestige.Library;

namespace Vestige.Tests;

[TestClass]
public sealed class VestigeDataLockTests
{
    [TestMethod]
    public void SecondOwnerWaitsUntilFirstOwnerReleases()
    {
        using var ws = new TestWorkspace();
        using var first = VestigeDataLock.Acquire(ws.Root);
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var rejected = VestigeDataLock.Acquire(ws.Root, TimeSpan.FromMilliseconds(80));
            }
            catch (Exception exception) { error = exception; }
        });
        thread.Start();
        thread.Join();
        Assert.IsInstanceOfType<IOException>(error);
    }

    [TestMethod]
    public void SameThreadCanNestTheDataLockForRestoreSafetyBackup()
    {
        using var ws = new TestWorkspace();
        using var first = VestigeDataLock.Acquire(ws.Root);
        using var second = VestigeDataLock.Acquire(ws.Root, TimeSpan.FromMilliseconds(80));
    }
}
