using System;
using NUnit.Framework;
using Sango.UI;
using Sango.UI.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using UObject = UnityEngine.Object;

namespace Sango.Tests.EditMode
{
    public sealed class UiOriginalPreviewTests
    {
        [TestCase("window_start")]
        [TestCase("window_dialog5")]
        public void OriginalWindowsKeepVisualSlotsWithoutControllersOrEvents(string name)
        {
            var original = AssetDatabase.LoadAssetAtPath<GameObject>($"{JsonWindowExporter.Source}/{name}.prefab");
            Assert.IsTrue(original, name);
            var sources = original.GetComponentsInChildren<Transform>(true);
            var parent = new GameObject("Preview", typeof(RectTransform));
            try
            {
                // 先检查静态变换，避免 LayoutGroup 启用后改变子节点的布局。
                parent.SetActive(false);
                var views = UiOriginalPreview.Build(sources, (RectTransform)parent.transform);
                Assert.AreEqual(sources.Length, views.Length);
                CollectionAssert.AreEqual(views, views[0].GetComponentsInChildren<RectTransform>(true));
                int labels = 0, pictures = 0, buttons = 0;
                for (int i = 0; i < sources.Length; ++i)
                {
                    var source = sources[i];
                    var copy = views[i];
                    Assert.AreNotSame(source, copy);
                    Assert.AreEqual(source.name, copy.name);
                    Assert.AreEqual(source.gameObject.activeSelf, copy.gameObject.activeSelf);
                    Assert.AreEqual(source.localScale, copy.localScale);
                    Assert.Less(Quaternion.Angle(source.localRotation, copy.localRotation), .1f);
                    Assert.AreSame(i == 0 ? parent.transform : views[Array.IndexOf(sources, source.parent)], copy.parent);
                    if (source is RectTransform r)
                    {
                        Assert.AreEqual(r.anchorMin, copy.anchorMin);
                        Assert.AreEqual(r.anchorMax, copy.anchorMax);
                        Assert.AreEqual(r.pivot, copy.pivot);
                        Assert.AreEqual(r.sizeDelta, copy.sizeDelta);
                        Assert.Less((r.anchoredPosition3D - copy.anchoredPosition3D).sqrMagnitude, 1e-5f);
                    }
                    if (source.TryGetComponent<Text>(out var text))
                    {
                        var label = copy.GetComponent<Text>();
                        Assert.AreEqual(text.text, label.text);
                        Assert.AreEqual(text.font, label.font);
                        Assert.AreEqual(text.fontSize, label.fontSize);
                        Assert.AreEqual(text.alignment, label.alignment);
                        Assert.AreEqual(text.color, label.color);
                        Assert.AreEqual(text.enabled, label.enabled);
                        ++labels;
                    }
                    if (source.TryGetComponent<TextOutline>(out var edge))
                    {
                        var effect = copy.GetComponent<TextOutline>();
                        Assert.AreEqual(edge.m_OutlineColor, effect.m_OutlineColor);
                        Assert.AreEqual(edge.m_OutlineWidth, effect.m_OutlineWidth);
                        Assert.AreEqual(edge.m_gray, effect.m_gray);
                    }
                    if (source.TryGetComponent<Image>(out var image))
                    {
                        var picture = copy.GetComponent<Image>();
                        Assert.AreEqual(image.sprite, picture.sprite);
                        Assert.AreEqual(image.type, picture.type);
                        Assert.AreEqual(image.color, picture.color);
                        Assert.AreEqual(image.enabled, picture.enabled);
                        ++pictures;
                    }
                    if (source.TryGetComponent<LayoutGroup>(out var layout))
                    {
                        var group = copy.GetComponent<LayoutGroup>();
                        Assert.AreNotSame(layout.padding, group.padding);
                        Assert.AreEqual(layout.padding.left, group.padding.left);
                        Assert.AreEqual(layout.childAlignment, group.childAlignment);
                    }
                    if (source.TryGetComponent<Button>(out var originalButton))
                    {
                        var button = copy.GetComponent<Button>();
                        Assert.AreEqual(0, button.onClick.GetPersistentEventCount());
                        Assert.AreEqual(Navigation.Mode.None, button.navigation.mode);
                        if (originalButton.targetGraphic)
                            Assert.AreSame(views[Array.IndexOf(sources, originalButton.targetGraphic.transform)],
                                button.targetGraphic.transform);
                        ++buttons;
                    }
                }
                Assert.Greater(labels, 0);
                Assert.Greater(pictures, 0);
                Assert.Greater(buttons, 0);
                parent.SetActive(true);
                var root = views[0];
                Assert.IsFalse(root.GetComponent<CanvasGroup>().blocksRaycasts);
                Assert.IsEmpty(root.GetComponentsInChildren<Canvas>(true));
                Assert.IsEmpty(root.GetComponentsInChildren<GraphicRaycaster>(true));
                foreach (var graphic in root.GetComponentsInChildren<Graphic>(true)) Assert.IsFalse(graphic.raycastTarget);
                foreach (var behaviour in root.GetComponentsInChildren<MonoBehaviour>(true))
                    Assert.IsTrue(behaviour is TextOutline || behaviour.GetType().Assembly == typeof(Button).Assembly,
                        behaviour.GetType().FullName);
                if (name == "window_dialog5")
                {
                    Assert.Greater(original.transform.Find("bg").GetComponent<Button>().onClick.GetPersistentEventCount(), 0);
                    Assert.AreEqual(0, root.Find("bg").GetComponent<Button>().onClick.GetPersistentEventCount());
                    Assert.IsFalse(root.Find("bg").GetComponent<Graphic>().enabled);
                }
            }
            finally { UObject.DestroyImmediate(parent); }
        }

        [Test]
        public void PlainTransformAndChildGraphicsRemapWithoutRuntimeListeners()
        {
            var parent = new GameObject("Preview", typeof(RectTransform));
            var root = new GameObject("Plain");
            try
            {
                root.transform.localPosition = new Vector3(12, 18, 3);
                var child = new GameObject("Button", typeof(RectTransform), typeof(Button));
                child.transform.SetParent(root.transform, false);
                var image = new GameObject("Image", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
                image.transform.SetParent(child.transform, false);
                var source = child.GetComponent<Button>();
                source.targetGraphic = image;
                source.transition = Selectable.Transition.SpriteSwap;
                int called = 0;
                source.onClick.AddListener(() => ++called);

                var views = UiOriginalPreview.Build(root.GetComponentsInChildren<Transform>(true), (RectTransform)parent.transform);
                Assert.AreEqual(root.transform.localPosition, views[0].localPosition);
                var button = views[1].GetComponent<Button>();
                Assert.AreSame(views[2].GetComponent<Image>(), button.targetGraphic);
                Assert.AreEqual(source.transition, button.transition);
                button.onClick.Invoke();
                Assert.AreEqual(0, called);
                button.image.color = Color.red;
                Assert.AreEqual(Color.white, image.color);
                source.onClick.Invoke();
                Assert.AreEqual(1, called);
            }
            finally
            {
                UObject.DestroyImmediate(parent);
                UObject.DestroyImmediate(root);
            }
        }

        [Test]
        public void FailedBuildRemovesOnlyItsOwnTemporaryHierarchy()
        {
            var parent = new GameObject("Preview", typeof(RectTransform));
            var original = new GameObject("Original");
            try
            {
                var existing = new GameObject("Existing");
                existing.transform.SetParent(parent.transform, false);
                var invalid = new[] { original.transform, original.transform };
                Assert.Throws<InvalidOperationException>(() => UiOriginalPreview.Build(invalid, (RectTransform)parent.transform));
                Assert.AreEqual(1, parent.transform.childCount);
                Assert.AreSame(existing.transform, parent.transform.GetChild(0));
                Assert.IsTrue(original.activeSelf);
            }
            finally
            {
                UObject.DestroyImmediate(parent);
                UObject.DestroyImmediate(original);
            }
        }
    }
}
