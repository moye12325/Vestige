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
        Task<Exception?> second = Task.Run(() =>
        {
            try
            {
                using var rejected = VestigeDataLock.Acquire(ws.Root, TimeSpan.FromMilliseconds(80));
                return null;
            }
            catch (Exception error) { return error; }
        });

        Exception? error = second.GetAwaiter().GetResult();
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
