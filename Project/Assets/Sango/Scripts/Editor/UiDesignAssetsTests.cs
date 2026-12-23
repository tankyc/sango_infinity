using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Sango.UI;
using Sango.UI.Editor;
using UnityEngine;
using UnityEngine.UI;
using Node = Sango.UI.JsonWindowLayout.Node;
using UObject = UnityEngine.Object;

namespace Sango.Tests.EditMode
{
    public class UiDesignAssetsTests
    {
        const string Tools = UiDesignAssets.Folder + "4846-6/4846-6_";
        const string Story = UiDesignAssets.Folder + "4848-2/4848-2_";

        static UiDesignAssets.Item Find(string path)
        {
            Assert.IsTrue(UiDesignAssets.TryGet(path, out var item), path);
            return item;
        }

        static JsonWindowLayout Create(Node child)
        {
            var layout = new JsonWindowLayout
            {
                version = 1, mode = "create", nodes = new[] { new Node { name = "Window" }, child }
            };
            return JsonWindowLayout.Parse(layout.ToJson());
        }

        [Test]
        public void IndexMatchesSourceAndReleasesWithoutLoadingAllSprites()
        {
            Assert.AreEqual(UiDesignAtlasBuilder.BuildJson(),
                System.IO.File.ReadAllText(UiDesignAtlasBuilder.Output).Replace("\r\n", "\n"));
            var items = UiDesignAssets.Items;
            var names = new HashSet<string>();
            var sets = new HashSet<string>();
            int borders = 0;
            foreach (var item in items)
            {
                Assert.IsTrue(names.Add(item.Name));
                if (item.HasBorder) ++borders;
                if (item.Family != null) sets.Add(item.Family);
            }
            Assert.AreEqual(968, items.Count);
            Assert.AreEqual(144, borders);
            Assert.AreEqual(11, sets.Count);
            var tool = Find(Tools + "18.png");
            Assert.AreEqual(110, tool.Width);
            Assert.AreEqual(36, tool.Height);
            Assert.IsTrue(tool.Matches("九宫格 按钮 底纹"));
            Assert.IsTrue(tool.Matches("4846-6_18.PNG"));
            Assert.IsFalse(tool.Matches("套图"));
            Assert.IsTrue(Find(Story + "10.png").Matches("故事 套图 高亮"));
            Assert.IsFalse(UiDesignAssets.TryGet("../test.png", out _));
            UiDesignAssets.Release();
            Assert.AreNotSame(items, UiDesignAssets.Items);
        }

        [Test]
        public void ThreeStateSetUsesExplicitOrderAndClearsOldHighlight()
        {
            var node = new Node { kind = "ui.confirm", highlighted = "old" };
            var pressed = Find(Tools + "58.png");
            Assert.AreEqual("地图", pressed.Family);
            Assert.AreEqual("按下", pressed.State);
            pressed.Apply(node, true);
            Assert.AreEqual(Tools + "54.png", node.sprite);
            Assert.AreEqual(Tools + "58.png", node.pressed);
            Assert.AreEqual(Tools + "57.png", node.disabled);
            Assert.AreEqual("", node.highlighted);
            Find(Tools + "18.png").Apply(node);
            Assert.AreEqual(true, node.sliced);
            Assert.AreEqual(Tools + "58.png", node.pressed);
            Assert.Throws<InvalidDataException>(() => pressed.Apply(new Node { kind = "ui.tab" }, true));
        }

        [TestCase("button", false)]
        [TestCase("ui.confirm", true)]
        public void PreviewPreservesAllFourStatesWithoutGameEvents(string kind, bool interactive)
        {
            var owner = new GameObject("Designer", typeof(RectTransform));
            try
            {
                var node = new Node { kind = kind, name = "Action", parent = 0, click = "close" };
                Find(Story + "4.png").Apply(node, true);
                var layout = Create(node);
                var slots = layout.BuildPreview((RectTransform)owner.transform, interactive);
                Assert.IsFalse(slots[0].GetComponent<UGUIWindow>());
                Assert.IsFalse(slots[0].GetComponent<GraphicRaycaster>());
                Assert.IsFalse(slots[1].GetComponent<JsonWindowButton>());
                var group = slots[0].GetComponent<CanvasGroup>();
                if (interactive) Assert.IsFalse(group);
                else
                {
                    Assert.IsFalse(group.blocksRaycasts);
                    Assert.IsTrue(group.interactable);
                }
                var button = slots[1].GetComponent<Button>();
                Assert.AreEqual(Selectable.Transition.SpriteSwap, button.transition);
                Assert.AreEqual(Find(Story + "12.png").Load(), button.image.sprite);
                Assert.AreEqual(Find(Story + "11.png").Load(), button.spriteState.pressedSprite);
                Assert.AreEqual(Find(Story + "4.png").Load(), button.spriteState.disabledSprite);
                Assert.AreEqual(Find(Story + "10.png").Load(), button.spriteState.highlightedSprite);
                Assert.AreEqual(button.spriteState.highlightedSprite, button.spriteState.selectedSprite);
                if (kind == "ui.confirm")
                {
                    button.image.type = Image.Type.Sliced;
                    slots[1].GetComponent<JsonWidget>().Capture(layout.nodes[1]);
                    var saved = JsonWindowLayout.Parse(layout.ToJson()).nodes[1];
                    Assert.AreEqual(true, saved.sliced);
                    Assert.AreEqual(node.sprite, saved.sprite);
                    Assert.AreEqual(node.pressed, saved.pressed);
                    Assert.AreEqual(node.disabled, saved.disabled);
                    Assert.AreEqual(node.highlighted, saved.highlighted);
                    Assert.AreEqual("close", saved.click);
                }
            }
            finally { UObject.DestroyImmediate(owner); }
        }

        [TestCase(true, "18.png")]
        [TestCase(false, "19.png")]
        public void SamePngCanSupplyTextureAndSpriteInEitherOrder(bool textureFirst, string file)
        {
            var item = Find(Tools + file);
            var image = new Node { name = "Image", kind = "image", parent = 0 };
            item.Apply(image);
            var raw = new Node { name = "Raw", kind = "rawImage", parent = 0, texture = item.Path };
            var children = textureFirst ? new[] { new Node { name = "Window" }, raw, image }
                : new[] { new Node { name = "Window" }, image, raw };
            var draft = new JsonWindowLayout { version = 1, mode = "create", nodes = children };
            var root = JsonWindowLayout.Parse(draft.ToJson()).Build("window_mod_images");
            try
            {
                var graphic = root.transform.Find("Image").GetComponent<Image>();
                Assert.IsTrue(graphic.hasBorder);
                Assert.AreEqual(Image.Type.Sliced, graphic.type);
                Assert.AreEqual(item.Load(), graphic.sprite);
                Assert.IsTrue(root.transform.Find("Raw").GetComponent<RawImage>().texture);
            }
            finally { UObject.DestroyImmediate(root); }
        }

        [Test]
        public void PatchChangesOnlySpecifiedStatesOnExistingButton()
        {
            var prefab = new GameObject("Action", typeof(RectTransform), typeof(Button));
            try
            {
                var child = new GameObject("Face", typeof(RectTransform), typeof(Image));
                child.transform.SetParent(prefab.transform, false);
                var button = prefab.GetComponent<Button>();
                button.targetGraphic = child.GetComponent<Image>();
                button.image.type = Image.Type.Sliced;
                var initial = Find(Tools + "43.png").Load();
                button.spriteState = new SpriteState { highlightedSprite = initial, disabledSprite = initial };
                var patch = new JsonWindowLayout
                {
                    version = 1, mode = "patch", nodes = new[]
                    {
                        new Node { path = "", pressed = Tools + "42.png", highlighted = "", sliced = false }
                    }
                };
                var clone = JsonWindowLayout.Parse(patch.ToJson()).Build("Action", null, prefab);
                try
                {
                    var result = clone.GetComponent<Button>();
                    Assert.AreEqual(Image.Type.Simple, result.image.type);
                    Assert.IsNull(result.spriteState.highlightedSprite);
                    Assert.AreEqual(initial, result.spriteState.disabledSprite);
                    Assert.AreEqual(Find(Tools + "42.png").Load(), result.spriteState.pressedSprite);
                    Assert.AreEqual(initial, button.spriteState.highlightedSprite);
                }
                finally { UObject.DestroyImmediate(clone); }
            }
            finally { UObject.DestroyImmediate(prefab); }
        }

        [TestCase("button", @"""pressed"":""../bad.png""")]
        [TestCase("ui.confirm", @"""highlighted"":""mod://bad""")]
        [TestCase("button", @"""disabled"":""C:/bad.png""")]
        [TestCase("button", @"""pressed"":42")]
        [TestCase("button", @"""highlighted"":""a"",""highlighted"":""b""")]
        [TestCase("image", @"""disabled"":""x""")]
        [TestCase("image", @"""sliced"":1")]
        [TestCase("ui.slider", @"""pressed"":""x""")]
        [TestCase("ui.label", @"""sliced"":true")]
        [TestCase("rawImage", @"""sliced"":false")]
        public void InvalidStylesFailDuringParse(string kind, string fields)
        {
            Assert.Throws<InvalidDataException>(() => JsonWindowLayout.Parse(
                @"{""version"":1,""mode"":""create"",""nodes"":[{""name"":""root""}," +
                @"{""name"":""w"",""parent"":0,""kind"":""" + kind + "\"," + fields + "}]}"));
        }
    }
}
