using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using Sango.Mod;
using IOPath = System.IO.Path;

namespace Sango.Tests.EditMode
{
    public sealed class LocalModInstallTests
    {
        private string tempRoot;
        private string modsDir;
        private string zipDir;

        [SetUp]
        public void SetUp()
        {
            tempRoot = IOPath.Combine(IOPath.GetTempPath(), "SangoLocalModTests_" + Guid.NewGuid().ToString("N"));
            modsDir = IOPath.Combine(tempRoot, "Mods");
            zipDir = IOPath.Combine(tempRoot, "Zips");
            System.IO.Directory.CreateDirectory(modsDir);
            System.IO.Directory.CreateDirectory(zipDir);
        }

        [TearDown]
        public void TearDown()
        {
            if (!string.IsNullOrEmpty(tempRoot) && System.IO.Directory.Exists(tempRoot))
            {
                try { System.IO.Directory.Delete(tempRoot, true); } catch { }
            }
        }

        [Test]
        public void InstallFlatAndNestedModZipSucceedsAndSkipsMacOsx()
        {
            string flatZip = CreateZip("flat.zip", new Dictionary<string, string>
            {
                { "mod.info", "id=flat_mod\nname=Flat Mod\nversion=1.0\nauthor=tester\n" },
                { "Data/hello.json", "{}" }
            });

            var flatRes = GitDownloader.InstallModFromLocalZipSync(flatZip, modsDir);
            Assert.IsTrue(flatRes.IsSuccess, flatRes.ErrorMessage);
            CollectionAssert.AreEqual(new[] { "flat_mod" }, flatRes.InstalledModIds);
            Assert.IsTrue(System.IO.File.Exists(IOPath.Combine(modsDir, "flat_mod", "mod.info")));
            Assert.IsTrue(System.IO.File.Exists(IOPath.Combine(modsDir, "flat_mod", "Data", "hello.json")));

            string nestedZip = CreateZip("nested.zip", new Dictionary<string, string>
            {
                { "__MACOSX/._mod.info", "junk" },
                { "__MACOSX/nested_pkg/._mod.info", "id=bad_junk\n" },
                { "nested_pkg/mod.info", "id=nested_mod\nname=Nested Mod\nversion=1.2\n" },
                { "nested_pkg/Assets/readme.txt", "ok" }
            });

            var nestedRes = GitDownloader.InstallModFromLocalZipSync(nestedZip, modsDir);
            Assert.IsTrue(nestedRes.IsSuccess, nestedRes.ErrorMessage);
            CollectionAssert.AreEqual(new[] { "nested_mod" }, nestedRes.InstalledModIds);
            Assert.IsTrue(System.IO.File.Exists(IOPath.Combine(modsDir, "nested_mod", "Assets", "readme.txt")));
            Assert.IsFalse(System.IO.Directory.Exists(IOPath.Combine(modsDir, "bad_junk")));
            Assert.IsFalse(System.IO.Directory.Exists(IOPath.Combine(modsDir, "__MACOSX")));
        }

        [Test]
        public void OverwriteExistingModReplacesOldFilesCleanly()
        {
            string v1Zip = CreateZip("v1.zip", new Dictionary<string, string>
            {
                { "mod.info", "id=update_mod\nname=Update Mod\nversion=1.0\n" },
                { "old_file.txt", "v1" }
            });
            var r1 = GitDownloader.InstallModFromLocalZipSync(v1Zip, modsDir);
            Assert.IsTrue(r1.IsSuccess, r1.ErrorMessage);
            Assert.IsTrue(System.IO.File.Exists(IOPath.Combine(modsDir, "update_mod", "old_file.txt")));

            string v2Zip = CreateZip("v2.zip", new Dictionary<string, string>
            {
                { "mod.info", "id=update_mod\nname=Update Mod\nversion=2.0\n" },
                { "new_file.txt", "v2" }
            });
            var r2 = GitDownloader.InstallModFromLocalZipSync(v2Zip, modsDir);
            Assert.IsTrue(r2.IsSuccess, r2.ErrorMessage);
            Assert.IsFalse(System.IO.File.Exists(IOPath.Combine(modsDir, "update_mod", "old_file.txt")));
            Assert.IsTrue(System.IO.File.Exists(IOPath.Combine(modsDir, "update_mod", "new_file.txt")));

            foreach (var dir in System.IO.Directory.GetDirectories(modsDir))
                Assert.IsFalse(GitDownloader.IsTempModDirectory(dir), $"Leftover temp dir: {dir}");
        }

        [Test]
        public void RejectsInvalidZipMissingModInfoInvalidIdAndZipSlip()
        {
            // 非 zip 文件
            string fakeZip = IOPath.Combine(zipDir, "fake.zip");
            System.IO.File.WriteAllText(fakeZip, "<html>not a zip</html>");
            var fakeRes = GitDownloader.InstallModFromLocalZipSync(fakeZip, modsDir);
            Assert.IsFalse(fakeRes.IsSuccess);

            // 缺少 mod.info
            string noInfoZip = CreateZip("no_info.zip", new Dictionary<string, string>
            {
                { "readme.txt", "hello" }
            });
            var noInfoRes = GitDownloader.InstallModFromLocalZipSync(noInfoZip, modsDir);
            Assert.IsFalse(noInfoRes.IsSuccess);

            // 非法 id
            string badIdZip = CreateZip("bad_id.zip", new Dictionary<string, string>
            {
                { "mod.info", "id=../escape\nname=Bad\n" }
            });
            var badIdRes = GitDownloader.InstallModFromLocalZipSync(badIdZip, modsDir);
            Assert.IsFalse(badIdRes.IsSuccess);

            // Zip Slip
            string slipZip = CreateZip("slip.zip", new Dictionary<string, string>
            {
                { "mod.info", "id=slip_mod\nname=Slip\n" },
                { "../../evil.txt", "boom" }
            });
            var slipRes = GitDownloader.InstallModFromLocalZipSync(slipZip, modsDir);
            Assert.IsFalse(slipRes.IsSuccess);
            Assert.IsFalse(System.IO.File.Exists(IOPath.Combine(tempRoot, "evil.txt")));
        }

        [Test]
        public void DeleteSourceZipOptionRespectsFlag()
        {
            string keepZip = CreateZip("keep.zip", new Dictionary<string, string>
            {
                { "mod.info", "id=keep_mod\nname=Keep\nversion=1.0\n" }
            });
            var rKeep = GitDownloader.InstallModFromLocalZipSync(keepZip, modsDir, deleteSourceZip: false);
            Assert.IsTrue(rKeep.IsSuccess);
            Assert.IsTrue(System.IO.File.Exists(keepZip));

            string delZip = CreateZip("del.zip", new Dictionary<string, string>
            {
                { "mod.info", "id=del_mod\nname=Del\nversion=1.0\n" }
            });
            var rDel = GitDownloader.InstallModFromLocalZipSync(delZip, modsDir, deleteSourceZip: true);
            Assert.IsTrue(rDel.IsSuccess);
            Assert.IsFalse(System.IO.File.Exists(delZip));
        }

        [Test]
        public void ModManagerRegisterInstalledModDirUpdatesAndAddsEntries()
        {
            var manager = ModManager.Instance;
            var prevMap = manager.mModMap;
            try
            {
                manager.mModMap = new Dictionary<string, Mod.Mod>();

                string oldDir = IOPath.Combine(modsDir, "reg_old");
                System.IO.Directory.CreateDirectory(oldDir);
                System.IO.File.WriteAllText(IOPath.Combine(oldDir, "mod.info"), "id=reg_mod\nname=Reg\nversion=1.0\n");

                var first = manager.RegisterInstalledModDir(oldDir);
                Assert.IsNotNull(first);
                Assert.AreEqual("reg_mod", first.Id);
                Assert.AreEqual("1.0", first.Version);
                Assert.IsTrue(manager.HasMod(first));

                string newDir = IOPath.Combine(modsDir, "reg_mod");
                System.IO.Directory.CreateDirectory(newDir);
                System.IO.File.WriteAllText(IOPath.Combine(newDir, "mod.info"), "id=reg_mod\nname=Reg\nversion=2.0\n");

                var second = manager.RegisterInstalledModDir(newDir);
                Assert.AreSame(first, second);
                Assert.AreEqual("2.0", second.Version);
                Assert.IsFalse(System.IO.Directory.Exists(oldDir));
            }
            finally
            {
                manager.mModMap = prevMap;
            }
        }

        [Test]
        public void ByteLevelStreamingExtractReportsMonotonicProgressForLargeEntry()
        {
            string bigZip = IOPath.Combine(zipDir, "large_single.zip");
            const int bigSize = 640 * 1024;
            byte[] payload = new byte[bigSize];
            for (int i = 0; i < payload.Length; i++) payload[i] = (byte)(i % 251);

            using (var fs = new FileStream(bigZip, FileMode.Create, FileAccess.ReadWrite))
            using (var archive = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                var info = archive.CreateEntry("mod.info");
                using (var s = info.Open())
                {
                    byte[] infoBytes = Encoding.UTF8.GetBytes("id=stream_mod\nname=Stream\nversion=1.0\n");
                    s.Write(infoBytes, 0, infoBytes.Length);
                }
                var blob = archive.CreateEntry("big.pkg", CompressionLevel.NoCompression);
                using (var s = blob.Open())
                    s.Write(payload, 0, payload.Length);
            }

            string extractDir = IOPath.Combine(tempRoot, "stream_out");
            System.IO.Directory.CreateDirectory(extractDir);
            List<float> reports = new List<float>();

            var method = typeof(GitDownloader).GetMethod("ExtractZipToFolder", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.IsNotNull(method);
            method.Invoke(null, new object[] { bigZip, extractDir, null, (Action<float>)(p => reports.Add(p)) });

            Assert.GreaterOrEqual(reports.Count, 3, "Expected multiple byte-level progress updates for >512KB entry");
            for (int i = 1; i < reports.Count; i++)
                Assert.GreaterOrEqual(reports[i], reports[i - 1], "Progress must be monotonic");
            Assert.AreEqual(1f, reports[reports.Count - 1], 1e-4f);
            Assert.AreEqual(bigSize, new FileInfo(IOPath.Combine(extractDir, "big.pkg")).Length);
        }

        [Test]
        public void CommitExtractedLocalModsWorksForPreExtractedTempDir()
        {
            string preDir = IOPath.Combine(modsDir, ".tmp_local_preextracted");
            string modSub = IOPath.Combine(preDir, "wrap_dir");
            System.IO.Directory.CreateDirectory(modSub);
            System.IO.File.WriteAllText(IOPath.Combine(modSub, "mod.info"), "id=pre_mod\nname=Pre\nversion=1.0\n");
            System.IO.File.WriteAllText(IOPath.Combine(modSub, "data.txt"), "streamed");

            var res = GitDownloader.CommitExtractedLocalMods(preDir, modsDir);
            Assert.IsTrue(res.IsSuccess, res.ErrorMessage);
            CollectionAssert.AreEqual(new[] { "pre_mod" }, res.InstalledModIds);
            Assert.IsFalse(System.IO.Directory.Exists(preDir));
            Assert.IsTrue(System.IO.File.Exists(IOPath.Combine(modsDir, "pre_mod", "data.txt")));

            var manager = ModManager.Instance;
            var prevMap = manager.mModMap;
            try
            {
                manager.mModMap = new Dictionary<string, Mod.Mod>();
                var reg = manager.RegisterInstalledModDir(res.InstalledModDirs[0]);
                Assert.IsNotNull(reg);
                Assert.AreEqual("pre_mod", reg.Id);
                Assert.IsTrue(manager.HasMod(reg));
            }
            finally
            {
                manager.mModMap = prevMap;
            }
        }

        [Test]
        public void MultiModZipInstallsAtomicallyAndCleansTempDirs()
        {
            string bundleZip = CreateZip("multi_bundle.zip", new Dictionary<string, string>
            {
                { "mod_a/mod.info", "id=multi_a\nname=Multi A\nversion=1.0\n" },
                { "mod_a/Data/a.txt", "alpha" },
                { "mod_b/mod.info", "id=multi_b\nname=Multi B\nversion=1.0\n" },
                { "mod_b/Data/b.txt", "beta" }
            });

            var res = GitDownloader.InstallModFromLocalZipSync(bundleZip, modsDir);
            Assert.IsTrue(res.IsSuccess, res.ErrorMessage);
            CollectionAssert.AreEquivalent(new[] { "multi_a", "multi_b" }, res.InstalledModIds);
            Assert.IsTrue(System.IO.File.Exists(IOPath.Combine(modsDir, "multi_a", "Data", "a.txt")));
            Assert.IsTrue(System.IO.File.Exists(IOPath.Combine(modsDir, "multi_b", "Data", "b.txt")));

            foreach (var dir in System.IO.Directory.GetDirectories(modsDir))
                Assert.IsFalse(GitDownloader.IsTempModDirectory(dir), $"Leftover temp dir: {dir}");

            // 二次覆盖安装多模组合包，确保备份与临时目录同样清理干净
            string bundleZipV2 = CreateZip("multi_bundle_v2.zip", new Dictionary<string, string>
            {
                { "mod_a/mod.info", "id=multi_a\nname=Multi A\nversion=2.0\n" },
                { "mod_a/Data/a2.txt", "alpha2" },
                { "mod_b/mod.info", "id=multi_b\nname=Multi B\nversion=2.0\n" },
                { "mod_b/Data/b2.txt", "beta2" }
            });

            var res2 = GitDownloader.InstallModFromLocalZipSync(bundleZipV2, modsDir);
            Assert.IsTrue(res2.IsSuccess, res2.ErrorMessage);
            Assert.IsFalse(System.IO.File.Exists(IOPath.Combine(modsDir, "multi_a", "Data", "a.txt")));
            Assert.IsTrue(System.IO.File.Exists(IOPath.Combine(modsDir, "multi_a", "Data", "a2.txt")));
            Assert.IsFalse(System.IO.File.Exists(IOPath.Combine(modsDir, "multi_b", "Data", "b.txt")));
            Assert.IsTrue(System.IO.File.Exists(IOPath.Combine(modsDir, "multi_b", "Data", "b2.txt")));

            foreach (var dir in System.IO.Directory.GetDirectories(modsDir))
                Assert.IsFalse(GitDownloader.IsTempModDirectory(dir), $"Leftover temp dir after overwrite: {dir}");
        }

        private string CreateZip(string fileName, Dictionary<string, string> entries)
        {
            string path = IOPath.Combine(zipDir, fileName);
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.ReadWrite))
            using (var archive = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                foreach (var kv in entries)
                {
                    var entry = archive.CreateEntry(kv.Key);
                    using (var es = entry.Open())
                    {
                        byte[] data = Encoding.UTF8.GetBytes(kv.Value);
                        es.Write(data, 0, data.Length);
                    }
                }
            }
            return path;
        }
    }
}
