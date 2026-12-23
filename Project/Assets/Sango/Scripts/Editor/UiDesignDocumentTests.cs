using System;
using NUnit.Framework;
using Sango.UI;
using Node = Sango.UI.JsonWindowLayout.Node;

namespace Sango.Tests.EditMode
{
    public sealed class UiDesignDocumentTests
    {
        static JsonWindowLayout Sample() => new JsonWindowLayout
        {
            version = 1,
            mode = "create",
            nodes = new[]
            {
                new Node { name = "window_mod_designer", kind = "panel" },
                new Node { name = "A", kind = "ui.panel", parent = 0, pos = new[] { 20f, 10f, 3f },
                    layout = new JsonWindowLayout.Layout { type = "row", spacing = new[] { 4f, 0f } } },
                new Node { name = "B", kind = "ui.panel", parent = 0, pos = new[] { 40f, 30f } },
                new Node { name = "Label", kind = "ui.label", parent = 1, text = "文字", pos = new[] { 5f, 6f } },
                new Node { name = "Button", kind = "ui.button", parent = 1, sibling = 0, text = "测试",
                    highlighted = "button_high", pressed = "button_down", disabled = "button_off", sliced = true }
            }
        };

        static void CheckRoundTrip(UiDesignDocument doc)
        {
            // 解析器会把二维 pos 补成 [x,y,0]。
            string json = JsonWindowLayout.Parse(doc.Layout.ToJson()).ToJson();
            Assert.AreEqual(json, JsonWindowLayout.Parse(json).ToJson());
            for (int i = 0; i < doc.Count; ++i)
                Assert.AreEqual(i, doc.IndexOfId(doc.IdAt(i)));
        }

        [Test]
        public void NormalizesSiblingOrderAndClonesInputs()
        {
            var input = Sample();
            var doc = new UiDesignDocument(input);
            Assert.AreEqual("Button", doc.Nodes[2].name);
            Assert.AreEqual("Label", doc.Nodes[3].name);
            Assert.AreEqual("B", doc.Nodes[4].name);
            Assert.IsNull(doc.Nodes[2].sibling);
            Assert.AreEqual(0, input.nodes[4].sibling);
            Assert.AreEqual("button_high", doc.Nodes[2].highlighted);
            Assert.AreEqual("button_down", doc.Nodes[2].pressed);
            Assert.AreEqual("button_off", doc.Nodes[2].disabled);
            Assert.AreEqual(true, doc.Nodes[2].sliced);
            input.nodes[1].pos[0] = 99;
            input.nodes[1].layout.spacing[0] = 99;
            Assert.AreEqual(20f, doc.Nodes[1].pos[0]);
            Assert.AreEqual(4f, doc.Nodes[1].layout.spacing[0]);
            Assert.IsFalse(doc.Dirty);
            CheckRoundTrip(doc);
        }

        [Test]
        public void MultiEditIsOneAtomicStepAndDoesNotReplaceUntouchedNodes()
        {
            var doc = new UiDesignDocument(Sample());
            var array = doc.Nodes;
            var untouched = doc.Nodes[2];
            doc.Edit(new[] { 1, 4, 1 }, (node, index) =>
            {
                node.pos[0] += index;
                if (node.layout != null) node.layout.spacing[0] = 8;
            });
            Assert.AreSame(array, doc.Nodes);
            Assert.AreSame(untouched, doc.Nodes[2]);
            Assert.AreEqual(21f, doc.Nodes[1].pos[0]);
            Assert.AreEqual(44f, doc.Nodes[4].pos[0]);
            Assert.IsTrue(doc.Dirty);
            doc.MarkSaved();
            Assert.IsTrue(doc.Undo());
            Assert.IsTrue(doc.Dirty);
            Assert.AreEqual(4f, doc.Nodes[1].layout.spacing[0]);
            Assert.AreEqual(40f, doc.Nodes[4].pos[0]);
            Assert.IsFalse(doc.CanUndo);
            Assert.IsTrue(doc.Redo());
            Assert.IsFalse(doc.Dirty);
            int revision = doc.Revision;
            Assert.Throws<InvalidOperationException>(() =>
                doc.Edit(new[] { 1, 4 }, (node, index) => node.name = index == 4 ? "bad/name" : "Valid"));
            Assert.AreEqual("A", doc.Nodes[1].name);
            Assert.AreEqual(revision, doc.Revision);
            Assert.Throws<InvalidOperationException>(() => doc.Edit(3, n => n.parent = 4));
            CheckRoundTrip(doc);
        }

        [Test]
        public void MoveAndReparentKeepIdsAndUndoBothDirections()
        {
            var doc = new UiDesignDocument(Sample());
            int panel = doc.IdAt(1), button = doc.IdAt(2);
            string original = doc.Layout.ToJson();
            Assert.AreEqual(2, doc.Move(1, 1));
            Assert.AreEqual(2, doc.IndexOfId(panel));
            Assert.AreEqual(2, doc.Nodes[3].parent);
            Assert.AreEqual(3, doc.IndexOfId(button));
            Assert.AreEqual(2, doc.Reparent(2, 1));
            Assert.AreEqual(1, doc.Nodes[2].parent);
            Assert.AreEqual(2, doc.Nodes[3].parent);
            CheckRoundTrip(doc);
            Assert.Throws<InvalidOperationException>(() => doc.Reparent(1, 2));
            Assert.Throws<InvalidOperationException>(() => doc.Reparent(2, 2));
            Assert.IsTrue(doc.Undo());
            Assert.IsTrue(doc.Undo());
            Assert.AreEqual(original, doc.Layout.ToJson());
            Assert.AreEqual(2, doc.Reparent(1, 4));
            Assert.AreEqual(1, doc.Nodes[2].parent);
            Assert.AreEqual(3, doc.IndexOfId(button));
            Assert.IsFalse(doc.CanRedo);
            Assert.IsTrue(doc.Undo());
            Assert.AreEqual(original, doc.Layout.ToJson());
            Assert.IsTrue(doc.Redo());
            CheckRoundTrip(doc);
        }

        [Test]
        public void DuplicateAndDeleteDisjointSubtreesOnlyOnce()
        {
            var doc = new UiDesignDocument(Sample());
            var copies = doc.Duplicate(new[] { 4, 3, 1, 1 });
            CollectionAssert.AreEqual(new[] { 4, 8 }, copies);
            Assert.AreEqual(9, doc.Count);
            Assert.AreEqual("A_2", doc.Nodes[4].name);
            Assert.AreEqual("B_2", doc.Nodes[8].name);
            Assert.AreEqual(4, doc.Nodes[5].parent);
            Assert.AreEqual(4, doc.Nodes[6].parent);
            CollectionAssert.AreEqual(new[] { 36f, -6f, 3f }, doc.Nodes[4].pos);
            Assert.AreNotSame(doc.Nodes[3].pos, doc.Nodes[6].pos);
            int copy = doc.IdAt(6);
            doc.Delete(new[] { 6, 4, 8 });
            Assert.AreEqual(5, doc.Count);
            Assert.AreEqual(-1, doc.IndexOfId(copy));
            Assert.IsTrue(doc.Undo());
            Assert.AreEqual(6, doc.IndexOfId(copy));
            Assert.IsTrue(doc.Undo());
            Assert.IsFalse(doc.Dirty);
            Assert.AreEqual(-1, doc.IndexOfId(copy));
            Assert.IsTrue(doc.Redo());
            Assert.AreEqual(6, doc.IndexOfId(copy));
            Assert.IsTrue(doc.Redo());
            CheckRoundTrip(doc);
        }

        [Test]
        public void LockedParentProtectsDescendantsAndLockedChildProtectsSubtree()
        {
            var doc = new UiDesignDocument(Sample());
            doc.SetLocked(1, true);
            Assert.IsTrue(doc.IsLocked(3));
            Assert.IsFalse(doc.IsSelfLocked(3));
            Assert.IsFalse(doc.Dirty);
            Assert.Throws<InvalidOperationException>(() => doc.SetVisible(3, false));
            Assert.Throws<InvalidOperationException>(() => doc.Delete(new[] { 1, 4 }));
            Assert.Throws<InvalidOperationException>(() => doc.Add(new Node(), 1));
            Assert.AreEqual(5, doc.Count);
            Assert.IsTrue(doc.Undo());
            doc.SetLocked(3, true);
            Assert.Throws<InvalidOperationException>(() => doc.Move(1, 1));
            Assert.Throws<InvalidOperationException>(() => doc.Delete(new[] { 1 }));
            Assert.Throws<InvalidOperationException>(() => doc.Reparent(1, 4));
            Assert.IsTrue(doc.Undo());
            doc.SetVisible(3, false);
            Assert.AreEqual(false, doc.Nodes[3].active);
            Assert.IsTrue(doc.Dirty);
            Assert.IsTrue(doc.Undo());
            Assert.IsNull(doc.Nodes[3].active);
            Assert.IsFalse(doc.Dirty);
        }

        [Test]
        public void InsertAndExtractRoundTripNestedSelectionWithFreshIds()
        {
            var doc = new UiDesignDocument(Sample());
            var one = doc.Extract(new[] { 1, 3 });
            Assert.AreEqual(4, one.nodes.Length);
            CollectionAssert.AreEqual(new[] { 0f, 0f, 3f }, one.nodes[1].pos);
            CollectionAssert.AreEqual(new[] { 5f, 6f }, one.nodes[3].pos);
            var group = JsonWindowLayout.Parse(doc.Extract(new[] { 1, 4 }).ToJson());
            CollectionAssert.AreEqual(new[] { -10f, -10f, 3f }, group.nodes[1].pos);
            CollectionAssert.AreEqual(new[] { 10f, 10f, 0f }, group.nodes[4].pos);
            var added = doc.Insert(group, 1);
            CollectionAssert.AreEqual(new[] { 4, 7 }, added);
            Assert.AreEqual(1, doc.Nodes[4].parent);
            Assert.AreEqual(4, doc.Nodes[6].parent);
            Assert.AreEqual(1, doc.Nodes[7].parent);
            Assert.AreNotSame(group.nodes[3].pos, doc.Nodes[6].pos);
            CheckRoundTrip(doc);
            Assert.IsTrue(doc.Undo());
            Assert.AreEqual(5, doc.Count);
            Assert.IsFalse(doc.Dirty);
        }

        [Test]
        public void InsertAndRenameDisambiguateSiblingsOnly()
        {
            var doc = new UiDesignDocument(Sample());
            doc.Edit(new[] { 1, 4 }, (n, i) => n.name = i == 1 ? "B" : "A");
            Assert.AreEqual("B", doc.Nodes[1].name);
            Assert.AreEqual("A", doc.Nodes[4].name);
            doc.Undo();
            var node = new Node { kind = "ui.dropdown", name = "A", options = new[] { "一", "二" }, selected = 1 };
            int index = doc.Add(node, 0);
            Assert.AreEqual("A_2", doc.Nodes[index].name);
            node.options[0] = "changed";
            Assert.AreEqual("一", doc.Nodes[index].options[0]);
            doc.Edit(4, n => n.name = "A");
            Assert.AreEqual("A_3", doc.Nodes[4].name);
            int nested = doc.Add(node, 1);
            Assert.AreEqual("A", doc.Nodes[nested].name);
            CheckRoundTrip(doc);
        }

        [Test]
        public void RejectRestoresPreviousRedoBranchAndHistoryIsBounded()
        {
            var doc = new UiDesignDocument(Sample());
            doc.Edit(3, n => n.text = "before");
            doc.MarkSaved();
            doc.Edit(3, n => n.text = "after");
            doc.Undo();
            doc.Delete(new[] { 1 });
            doc.RejectLastEdit();
            Assert.IsFalse(doc.Dirty);
            Assert.IsTrue(doc.Redo());
            Assert.AreEqual("after", doc.Nodes[3].text);
            for (int i = 0; i <= UiDesignDocument.HistoryLimit; ++i) doc.Edit(3, n => n.text = i.ToString());
            doc.Delete(new[] { 1 });
            doc.RejectLastEdit();
            int count = 0;
            while (doc.Undo()) ++count;
            Assert.AreEqual(UiDesignDocument.HistoryLimit, count);
            Assert.AreEqual("0", doc.Nodes[3].text);
        }

        [Test]
        public void InvalidPropertiesFailBeforeHistoryOrPreviewChanges()
        {
            var doc = new UiDesignDocument(Sample());
            Assert.Throws<InvalidOperationException>(() => doc.Edit(2, n => n.pressed = "../outside"));
            Assert.Throws<InvalidOperationException>(() => doc.Edit(2, n => n.click = "run:bad"));
            Assert.Throws<InvalidOperationException>(() => doc.Edit(3, n => n.outlineWidth = 9));
            Assert.Throws<InvalidOperationException>(() => doc.Edit(3, n => n.fontSize = -1));
            Assert.Throws<InvalidOperationException>(() => doc.Edit(3, n => n.sliced = true));
            Assert.Throws<InvalidOperationException>(() => doc.Edit(3, n => n.pos = new[] { float.NaN, 0f }));
            Assert.Throws<InvalidOperationException>(() => doc.Edit(1, n => n.layout.spacing = new[] { 4f }));
            Assert.Throws<InvalidOperationException>(() => doc.Edit(1, n => n.layout.columns = 2));
            Assert.Throws<InvalidOperationException>(() => doc.Add(new Node
                { kind = "ui.dropdown", name = "Bad", options = new[] { "选项" }, selected = 1 }, 0));
            Assert.AreEqual("button_down", doc.Nodes[2].pressed);
            Assert.IsFalse(doc.CanUndo);
            Assert.IsFalse(doc.Dirty);
            CheckRoundTrip(doc);
        }

        [Test]
        public void RejectsInvalidHierarchyBeforeCommit()
        {
            var source = Sample();
            source.mode = "patch";
            Assert.Throws<InvalidOperationException>(() => new UiDesignDocument(source));
            var doc = new UiDesignDocument(Sample());
            Assert.Throws<InvalidOperationException>(() => doc.Delete(new[] { 0 }));
            Assert.Throws<InvalidOperationException>(() => doc.SetVisible(0, false));
            Assert.Throws<InvalidOperationException>(() => doc.Add(new Node { name = "Child" }, 3));
            Assert.Throws<InvalidOperationException>(() => doc.Reparent(4, 3));
            Assert.Throws<InvalidOperationException>(() => doc.Edit(1, n => n.kind = "ui.label"));
            Assert.IsFalse(doc.CanUndo);
            var deep = new Node[65];
            deep[0] = new Node { name = "Root" };
            for (int i = 1; i < deep.Length; ++i) deep[i] = new Node { name = "Child", parent = i - 1 };
            doc = new UiDesignDocument(new JsonWindowLayout { version = 1, mode = "create", nodes = deep });
            Assert.Throws<InvalidOperationException>(() => doc.Add(new Node { name = "TooDeep" }, 64));
            Assert.Throws<InvalidOperationException>(() => doc.Insert(Sample(), 63));
            Assert.IsFalse(doc.CanUndo);
        }
    }
}
