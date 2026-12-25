using System.IO;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class DesktopWatcherSetTests
{
    [TestMethod]
    public void Restart_OnlyCurrentBindingCanOwnAndFinishRecovery()
    {
        var root = Directory.CreateTempSubdirectory("DesktopWatcherSet-");
        var set = new DesktopWatcherSet((_, _) => { }, (_, _) => { }, (_, _) => { });
        try
        {
            set.Bind([root.FullName]);
            var first = set.Snapshot.Single();
            using var old = set.BeginRestart(first, CancellationToken.None);
            Assert.IsNotNull(old);
            Assert.IsNull(set.BeginRestart(first, CancellationToken.None));

            set.Bind([root.FullName]);
            Assert.IsTrue(old.IsCancellationRequested);
            Assert.IsFalse(set.RestartPending);
            Assert.IsNull(set.BeginRestart(first, CancellationToken.None));
            var second = set.Snapshot.Single();
            using var current = set.BeginRestart(second, CancellationToken.None);
            Assert.IsNotNull(current);
            Assert.IsFalse(set.EndRestart(old), "旧异步回调释放时不能清掉新任务。");
            Assert.IsTrue(set.RestartPending);
            Assert.IsFalse(current.IsCancellationRequested);
            Assert.IsTrue(set.EndRestart(current));
            Assert.IsFalse(set.RestartPending);
        }
        finally
        {
            set.Stop();
            root.Delete();
        }
    }
}
