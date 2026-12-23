using System;
using NUnit.Framework;
using Sango.UI;
using IO = System.IO;
using Node = Sango.UI.JsonWindowLayout.Node;

namespace Sango.Tests.EditMode
{
    public sealed class UiOriginalStoreTests
    {
        const string Title = "window_start";
        const string Original = "window_game_setting";
        const string First = "window_mod_first";
        const string Second = "window_mod_second";
        UiDesignStore store;
        string root;
        string FileFor(string name) => IO.Path.Combine(store.ModDirectory, "UI", "Windows", name + ".json");

        [SetUp]
        public void SetUp()
        {
            root = IO.Path.Combine(IO.Path.GetTempPath(), "UiOriginalStore-" + Guid.NewGuid().ToString("N"));
            store = new UiDesignStore(root);
        }

        [TearDown]
        public void TearDown()
        {
            if (IO.Directory.Exists(root)) IO.Directory.Delete(root, true);
        }

        static JsonWindowLayout Patch(float x) => new JsonWindowLayout
        {
            version = 1, mode = "patch", nodes = new[] { new Node { path = "", pos = new[] { x, 8f, 0f } } }
        };

        static JsonWindowLayout Reset() => new JsonWindowLayout
        {
            version = 1, mode = "patch", nodes = Array.Empty<Node>()
        };

        static JsonWindowLayout Create() => new JsonWindowLayout
        {
            version = 1, mode = "create", nodes = new[] { new Node { name = "Window" } }
        };

        [Test]
        public void OriginalPatchPersistsAcrossSessionsAndResetRemovesOnlyThisFile()
        {
            Assert.IsNull(store.OpenPatch(Original));
            store.SavePatch(Original, Reset());
            Assert.IsFalse(IO.Directory.Exists(root));
            string path = store.SavePatch(Original, Patch(42));
            Assert.AreEqual(FileFor(Original), path);
            Assert.AreEqual(Patch(42).ToJson(), IO.File.ReadAllText(path));
            var catalog = new JsonWindowCatalog();
            catalog.AddRoot(store.ModDirectory);
            Assert.IsTrue(catalog.Contains(Original));
            Assert.IsEmpty(store.ListWindows());
            var next = new UiDesignStore(root);
            var opened = next.OpenPatch(Original);
            Assert.AreEqual(Patch(42).ToJson(), opened.ToJson());
            IO.File.SetLastWriteTimeUtc(path, new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            var timestamp = IO.File.GetLastWriteTimeUtc(path);
            next.SavePatch(Original, opened);
            Assert.AreEqual(timestamp, IO.File.GetLastWriteTimeUtc(path));
            next.SavePatch(Original, Patch(99));
            Assert.AreEqual(Patch(99).ToJson(), IO.File.ReadAllText(path));
            string other = next.SaveWindow(First, Create(), false);
            Assert.AreEqual(path, next.SavePatch(Original, Reset()));
            Assert.IsFalse(IO.File.Exists(path));
            Assert.IsFalse(IO.File.Exists(path + ".workshop"));
            Assert.IsTrue(IO.File.Exists(other));
            Assert.IsNull(new UiDesignStore(root).OpenPatch(Original));
        }

        [Test]
        public void TitlePatchAndGeneratedEntriesRoundTripInBothDirections()
        {
            store.SaveWindow(First, Create(), true, "军报");
            Assert.IsNull(store.OpenPatch(Title));
            string path = store.SavePatch(Title, Patch(33));
            store.SaveWindow(Second, Create(), true, "计策");
            var merged = JsonWindowLayout.Parse(IO.File.ReadAllText(path));
            Assert.AreEqual(4, merged.nodes.Length);
            Assert.AreEqual(33, merged.nodes[0].pos[0]);
            Assert.AreEqual("ui.list", merged.nodes[1].kind);
            Assert.AreEqual("open:" + First, merged.nodes[2].click);
            Assert.AreEqual("open:" + Second, merged.nodes[3].click);

            var next = new UiDesignStore(root);
            var first = next.ListWindows().Find(e => e.Name == First);
            Assert.AreEqual("军报", first.Label);
            next.SaveWindow(First, next.Open(first), false, "隐藏军报");
            Assert.AreEqual(Patch(33).ToJson(), next.OpenPatch(Title).ToJson());
            next.SavePatch(Title, Reset());
            var menu = JsonWindowLayout.Parse(IO.File.ReadAllText(path));
            Assert.AreEqual(3, menu.nodes.Length);
            Assert.AreEqual("ui.list", menu.nodes[0].kind);
            Assert.AreEqual(false, menu.nodes[1].active);
            Assert.AreEqual("隐藏军报", menu.nodes[1].text);
            Assert.AreEqual("计策", menu.nodes[2].text);
            Assert.IsNull(store.OpenPatch(Title));
            store.SavePatch(Title, Patch(77));
            Assert.AreEqual(Patch(77).ToJson(), next.OpenPatch(Title).ToJson());
        }

        [Test]
        public void ExistingPatchRequiresOpeningAndConcurrentChangesPreventOverwriteOrReset()
        {
            string file = store.SavePatch(Original, Patch(1));
            var second = new UiDesignStore(root);
            Assert.Throws<IO.IOException>(() => second.SavePatch(Original, Patch(2)));
            second.OpenPatch(Original);
            store.SavePatch(Original, Patch(3));
            Assert.Throws<IO.IOException>(() => second.SavePatch(Original, Reset()));
            second.OpenPatch(Original);
            second.BeginNew();
            Assert.Throws<IO.IOException>(() => second.SavePatch(Original, Patch(4)));
            IO.File.WriteAllText(file, Patch(5).ToJson());
            Assert.Throws<IO.IOException>(() => store.SavePatch(Original, Reset()));
            Assert.Throws<IO.IOException>(() => second.OpenPatch(Original));
            Assert.AreEqual(Patch(5).ToJson(), IO.File.ReadAllText(file));
        }

        [Test]
        public void ChangedGeneratedButtonIsProtectedEvenWhenTheJsonStillLooksCanonical()
        {
            store.SaveWindow(First, Create(), true, "军报");
            store.OpenPatch(Title);
            string title = FileFor(Title);
            string outside = IO.File.ReadAllText(title).Replace("军报", "外部修改");
            IO.File.WriteAllText(title, outside);
            Assert.Throws<IO.IOException>(() => store.SavePatch(Title, Patch(2)));
            Assert.Throws<IO.IOException>(() => store.SaveWindow(Second, Create()));
            Assert.IsFalse(IO.File.Exists(FileFor(Second)));
            Assert.AreEqual(outside, IO.File.ReadAllText(title));
        }

        [Test]
        public void HandwrittenFilesWithoutWorkshopMetadataRemainUntouched()
        {
            store.SaveWindow(First, Create(), false);
            foreach (string window in new[] { Title, Original })
            {
                IO.File.WriteAllText(FileFor(window), Patch(13).ToJson());
                Assert.Throws<IO.IOException>(() => store.OpenPatch(window));
                Assert.Throws<IO.IOException>(() => store.SavePatch(window, Patch(99)));
                Assert.Throws<IO.IOException>(() => store.SavePatch(window, Reset()));
                Assert.AreEqual(Patch(13).ToJson(), IO.File.ReadAllText(FileFor(window)));
            }
        }

        [Test]
        public void LegacyGeneratedMenuIsPreservedWhenFirstAddingOriginalEdits()
        {
            store.SaveWindow(First, Create(), true, "旧入口");
            string info = IO.Path.Combine(store.ModDirectory, "mod.info");
            IO.File.WriteAllText(info, IO.File.ReadAllText(info).Replace("designerPatches=1\n", ""));
            string file = FileFor(Title);
            IO.File.Delete(file + ".workshop");
            string previous = IO.File.ReadAllText(file);
            Assert.IsNull(store.OpenPatch(Title));
            store.SavePatch(Title, Patch(12));
            Assert.AreEqual("旧入口", store.ListWindows()[0].Label);
            store.SavePatch(Title, Reset());
            Assert.AreEqual(previous, IO.File.ReadAllText(file));
            Assert.IsTrue(IO.File.Exists(file + ".workshop"));
        }

        [Test]
        public void FailedTitleMetadataCommitRollsBackNewWindow()
        {
            store.SaveWindow(First, Create(), false);
            string title = FileFor(Title);
            IO.Directory.CreateDirectory(title + ".workshop");
            var error = Assert.Catch(() => store.SaveWindow(Second, Create()));
            Assert.IsTrue(error is IO.IOException || error is UnauthorizedAccessException);
            Assert.IsTrue(IO.File.Exists(FileFor(First)));
            Assert.IsFalse(IO.File.Exists(FileFor(Second)));
            Assert.IsFalse(IO.File.Exists(title));
            Assert.IsEmpty(IO.Directory.GetFiles(IO.Path.GetDirectoryName(title), "*.tmp"));
        }

        [Test]
        public void RejectsNonOriginalNamesNonPatchLayoutsAndReservedLauncherBeforeWriting()
        {
            foreach (string name in new[] { "../window_start", First, "window_unknown_editor_test" })
            {
                Assert.Throws<IO.InvalidDataException>(() => store.OpenPatch(name));
                Assert.Throws<IO.InvalidDataException>(() => store.SavePatch(name, Patch(4)));
            }
            Assert.Throws<IO.InvalidDataException>(() => store.SavePatch(Original, Create()));
            var invalid = Patch(4);
            invalid.nodes[0].path = "UiDesignerEntries";
            Assert.Throws<IO.InvalidDataException>(() => store.SavePatch(Title, invalid));
            invalid.nodes[0].path = null;
            Assert.Throws<IO.InvalidDataException>(() => store.SavePatch(Original, invalid));
            Assert.IsFalse(IO.Directory.Exists(root));
        }
    }
}
