using System;
using System.Reflection;
using System.Threading.Tasks;
using NUnit.Framework;
using Sango.Core;
using IO = System.IO;

namespace Sango.Tests.EditMode
{
    public sealed class ShortScenarioCacheInvalidationTests
    {
        const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Static;
        static readonly PropertyInfo SaveRoot = typeof(Sango.Path).GetProperty(nameof(Sango.Path.SaveRootPath));
        static readonly MethodInfo ClearSource = typeof(ShortScenarioCache).GetMethod("Invalidate", Hidden);
        static readonly MethodInfo Queue = typeof(ShortScenarioCache).GetMethod("QueueSave", Hidden);
        static readonly FieldInfo Entries = typeof(ShortScenarioCache).GetField("invalidations", Hidden);
        static readonly FieldInfo LogFlag = typeof(ShortScenarioCache).GetField("logEnabled", Hidden);

        string root, previousRoot;
        object previousEntries, previousLogFlag;
        bool previousLog;

        [SetUp]
        public void SetUp()
        {
            root = IO.Path.Combine(IO.Path.GetTempPath(), "ShortScenarioCache-" + Guid.NewGuid().ToString("N"));
            previousRoot = (string)SaveRoot.GetValue(null);
            previousEntries = Entries.GetValue(null);
            previousLog = Log.IsEnabled(LogModule.Scenario);
            previousLogFlag = LogFlag.GetValue(null);
            SaveRoot.SetValue(null, root);
            Entries.SetValue(null, null);
        }

        [TearDown]
        public void TearDown()
        {
            SaveRoot.SetValue(null, previousRoot);
            Entries.SetValue(null, previousEntries);
            LogFlag.SetValue(null, previousLogFlag);
            Log.SetEnabled(LogModule.Scenario, previousLog);
            if (IO.Directory.Exists(root)) IO.Directory.Delete(root, true);
        }

        string Source(string dir)
        {
            string folder = IO.Path.Combine(root, dir);
            IO.Directory.CreateDirectory(folder);
            string path = IO.Path.Combine(folder, "Scenario1.json");
            IO.File.WriteAllText(path, "{\"n\":1}");
            return path;
        }

        static ShortScenarioCacheFile Snapshot(string path, int gold)
        {
            var scenario = ShortScenario.FromInfo(new ScenarioInfo { name = "测试" }, path);
            scenario.citySet.Add(new ShortCity { Id = 1, Name = "洛阳", gold = gold });
            var file = ShortScenarioCache.CreateSnapshot(scenario, path);
            Assert.IsNotNull(file);
            return file;
        }

        // 等待实际写盘任务结束，旧任务后到的用例不依赖线程池调度顺序。
        static void Write(ShortScenarioCacheFile file) =>
            ((Task)Queue.Invoke(null, new object[] { file })).GetAwaiter().GetResult();

        static void Invalidate(string path) => ClearSource.Invoke(null, new object[] { path });

        static void CheckGold(string path, int expected)
        {
            Assert.IsTrue(ShortScenarioCache.TryLoad(path, out _, out _, out var cities));
            Assert.AreEqual(expected, cities.Get(1).gold);
        }

        [Test]
        public void SameLengthAndTimestampEditRejectsOldSnapshotButLeavesOtherPathsValid()
        {
            string first = Source("A"), second = Source("B");
            var old = Snapshot(first, 100);
            var pendingOther = Snapshot(second, 200);
            Write(old);
            CheckGold(first, 100);
            var timestamp = IO.File.GetLastWriteTimeUtc(first);
            IO.File.WriteAllText(first, "{\"n\":2}");
            IO.File.SetLastWriteTimeUtc(first, timestamp);
            Invalidate(first.Replace('\\', '/'));
            Write(old);
            Assert.IsEmpty(IO.Directory.GetFiles(ShortScenarioCache.CacheDir));
            Write(pendingOther);
            CheckGold(second, 200);
            Write(Snapshot(first, 300));
            Write(old);
            CheckGold(first, 300);
            CheckGold(second, 200);
        }

        [Test]
        public void StaleFileCannotBeReusedUntilRebuiltAndDeletedSourceStillInvalidates()
        {
            string path = Source("A");
            Write(Snapshot(path, 100));
            string file = IO.Directory.GetFiles(ShortScenarioCache.CacheDir, "*.json")[0];
            byte[] stale = IO.File.ReadAllBytes(file);
            using (IO.File.Open(file, IO.FileMode.Open, IO.FileAccess.Read, IO.FileShare.Read))
                Assert.DoesNotThrow(() => Invalidate(path));
            // 在允许删除打开文件的平台模拟旧文件仍在。
            if (!IO.File.Exists(file)) IO.File.WriteAllBytes(file, stale);
            Assert.IsFalse(ShortScenarioCache.TryLoad(path, out _, out _, out _));
            Write(Snapshot(path, 400));
            CheckGold(path, 400);
            IO.File.Delete(path);
            Invalidate(path);
            Assert.IsFalse(IO.File.Exists(file));
        }
    }
}
