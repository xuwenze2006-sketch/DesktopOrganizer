using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class QueuedIconInvalidationTests
{
    public TestContext TestContext { get; set; } = null!;

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void PartialRefresh_DiscardsObsoleteQueuedFileIcons(bool remove)
    {
        using var loader = new HeldIconLoader();
        using var fixture = new DesktopPathRefreshTests.Fixture(iconLoadService: loader.Service);
        string path = Path.Combine(fixture.UserA, "changing.exe");
        string peer = Path.Combine(fixture.UserA, "unchanged.exe");
        File.WriteAllText(path, "initial");
        File.WriteAllText(peer, "peer");
        loader.HoldWorker();
        try
        {
            fixture.Refresh();
            int generation = fixture.Field<int>("_iconVisualGeneration");
            if (remove)
            {
                File.Delete(path);
                fixture.Refresh();
                Assert.IsFalse(fixture.Items.ContainsKey("changing.exe"));
            }
            else
            {
                for (int change = 1; change <= 3; change++)
                {
                    File.AppendAllText(path, ".");
                    File.SetLastWriteTimeUtc(path, new DateTime(2025, 1, change, 0, 0, 0, DateTimeKind.Utc));
                    fixture.Refresh();
                }
                Assert.IsTrue(fixture.Items.ContainsKey("changing.exe"));
            }
            Assert.AreEqual(generation, fixture.Field<int>("_iconVisualGeneration"),
                "这个场景必须是局部失效，不能用全量增代清理掩盖旧版本请求。");

            // 最低优先级的哨兵证明所有此前排队的工作都已被处理，不能靠提前Dispose跳过旧请求。
            using var drained = new ManualResetEventSlim(false);
            Assert.IsTrue(loader.Service.Enqueue(new("sentinel", generation, 0), "sentinel",
                int.MaxValue, _ => drained.Set()));
            loader.ReleaseWorker();
            Assert.IsTrue(drained.Wait(TimeSpan.FromSeconds(20)), "实际图标队列未处理到哨兵。");
            fixture.WaitForIcons();
            int actual = loader.Loads.Count(location => location == path);
            TestContext.WriteLine($"remove={remove}, changed-file loads={actual}, peer loads={loader.Loads.Count(location => location == peer)}");
            Assert.AreEqual(remove ? 0 : 1, actual,
                "已失效且尚未开始的文件图标不应再调用提取委托；连续修改只需提取当前版本。");
            Assert.AreEqual(1, loader.Loads.Count(location => location == peer), "无关的排队请求仍应完成一次。");
            var cache = fixture.Field<Dictionary<string, BitmapSource?>>("_iconCache");
            Assert.IsNotNull(cache["path:" + peer]);
            if (remove) Assert.IsFalse(cache.ContainsKey("path:" + path));
            else Assert.IsNotNull(cache["path:" + path], "最终版本仍须回填有效图标。");
        }
        finally
        {
            loader.ReleaseWorker();
            loader.StopAndJoin();
        }
    }

    private sealed class HeldIconLoader : IDisposable
    {
        private readonly ManualResetEventSlim _entered = new(false);
        private readonly ManualResetEventSlim _release = new(false);
        private readonly Thread _worker;
        public ShellIconLoadService Service { get; }
        public ConcurrentQueue<string> Loads { get; } = new();

        public HeldIconLoader()
        {
            Service = new ShellIconLoadService(Load);
            _worker = (Thread)typeof(ShellIconLoadService).GetField("_workerThread",
                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Service)!;
        }

        public void HoldWorker()
        {
            Assert.IsTrue(Service.Enqueue(new("held", 0, 0), "held", 0, _ => { }));
            Assert.IsTrue(_entered.Wait(TimeSpan.FromSeconds(20)), "真实工作线程未进入受控提取。");
        }

        public void ReleaseWorker() => _release.Set();

        public void StopAndJoin()
        {
            _release.Set();
            Service.Dispose();
            Assert.IsTrue(_worker.Join(TimeSpan.FromSeconds(20)), "必须等待实际工作线程退出。");
        }

        public void Dispose()
        {
            StopAndJoin();
            _entered.Dispose();
            _release.Dispose();
        }

        private BitmapSource Load(string location, string _)
        {
            Loads.Enqueue(location);
            if (location == "held")
            {
                _entered.Set();
                if (!_release.Wait(TimeSpan.FromSeconds(20)))
                    throw new TimeoutException("受控提取未被释放。");
            }
            BitmapSource source = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32,
                null, new byte[] { 80, 120, 160, 255 }, 4);
            source.Freeze();
            return source;
        }
    }
}
