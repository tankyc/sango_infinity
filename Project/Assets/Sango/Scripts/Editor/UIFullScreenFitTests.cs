using System.IO;
using NUnit.Framework;
using Sango.UI;
using UnityEngine;
using UnityEngine.UI;
using UObject = UnityEngine.Object;

namespace Sango.Tests.EditMode
{
    public sealed class UIFullScreenFitTests
    {
        RectTransform frame;

        [SetUp]
        public void Open()
        {
            frame = (RectTransform)new GameObject("Screen", typeof(RectTransform)).transform;
            frame.sizeDelta = new Vector2(1440, 1080);
        }

        [TearDown]
        public void Close() => UObject.DestroyImmediate(frame.gameObject);

        static JsonWindowLayout Read(string settings) => JsonWindowLayout.Parse(
            "{\"version\":1,\"mode\":\"create\",\"nodes\":[{\"name\":\"Root\",\"kind\":\"panel\"," +
            "\"min\":[0,0],\"max\":[1,1],\"size\":[0,0]}," +
            "{\"name\":\"Backdrop\",\"kind\":\"image\",\"parent\":0,\"pivot\":[0,1],\"size\":[220,160],\"pos\":[11,8]," +
            settings + "},{\"name\":\"Nested\",\"kind\":\"panel\",\"parent\":1,\"size\":[100,50]}]}");

        void Verify(RectTransform node, float scale)
        {
            Assert.AreEqual(1920, node.rect.width, .01);
            Assert.AreEqual(1080, node.rect.height, .01);
            Assert.AreEqual(scale, node.localScale.x, .0001);
            Assert.AreEqual(scale, node.localScale.y, .0001);
            var centered = frame.InverseTransformPoint(node.TransformPoint(node.rect.center));
            Assert.AreEqual(0, centered.x, .01);
            Assert.AreEqual(0, centered.y, .01);
            Assert.AreEqual(scale * 100, node.GetChild(0).TransformVector(Vector3.right * 100).magnitude, .01);
        }

        [Test]
        public void AttachDirectlyToAnImageAndRemoveWithoutLosingItsLayout()
        {
            var node = (RectTransform)new GameObject("Background", typeof(RectTransform), typeof(Image)).transform;
            node.SetParent(frame, false);
            node.anchorMin = new Vector2(.2f, .3f);
            node.anchorMax = new Vector2(.7f, .8f);
            node.anchoredPosition = new Vector2(37, -21);
            node.sizeDelta = new Vector2(127, 88);
            node.localScale = new Vector3(.5f, .8f, 1);
            new GameObject("Caption", typeof(RectTransform)).transform.SetParent(node, false);
            var fit = node.gameObject.AddComponent<UIFullScreenFit>();
            Assert.AreEqual(UIFullScreenFit.Mode.Cover, fit.FitMode);
            Verify(node, 1);
            fit.Configure(UIFullScreenFit.Mode.Width, new Vector2(1920, 1080));
            Verify(node, .75f);
            fit.Configure(UIFullScreenFit.Mode.Height, fit.ReferenceSize);
            frame.sizeDelta = new Vector2(1280, 540);
            Verify(node, .5f);
            UObject.DestroyImmediate(fit);
            Assert.AreEqual(new Vector2(.2f,.3f), node.anchorMin);
            Assert.AreEqual(new Vector2(.7f,.8f), node.anchorMax);
            Assert.AreEqual(new Vector2(37,-21), node.anchoredPosition);
            Assert.AreEqual(new Vector2(127,88), node.sizeDelta);
            Assert.AreEqual(new Vector3(.5f,.8f,1), node.localScale);
        }

        [TestCase("height", 1f, 1f)]
        [TestCase("width", .75f, 1.25f)]
        [TestCase("cover", 1f, 1.25f)]
        public void PreviewAndRuntimeFollowParentResizeAndPoolReuse(string key, float narrow, float wide)
        {
            var doc = Read("\"screenFit\":\"" + key + "\",\"referenceSize\":[1920,1080]");
            var copy = JsonWindowLayout.Parse(doc.ToJson());
            var views = copy.BuildPreview(frame);
            var root = copy.Build("window_mod_fit");
            root.transform.SetParent(frame, false);
            root.SetActive(true);
            var live = (RectTransform)root.transform.GetChild(0);
            Verify(views[1], narrow);
            Verify(live, narrow);
            frame.sizeDelta = new Vector2(2400, 1080);
            Verify(views[1], wide);
            Verify(live, wide);
            root.SetActive(false);
            frame.sizeDelta = new Vector2(720, 540);
            root.SetActive(true);
            Verify(live, narrow * .5f);
            var fit = live.GetComponent<UIFullScreenFit>();
            fit.Configure(UIFullScreenFit.Mode.None, fit.ReferenceSize);
            Assert.AreEqual(new Vector2(220,160), live.sizeDelta);
            Assert.AreEqual(new Vector2(11,8), live.anchoredPosition);
            Assert.AreEqual(Vector3.one, live.localScale);
        }

        [Test]
        public void DelayedLayoutSafeAreaAndKeyboardDoNotChangeExportedDesign()
        {
            frame.sizeDelta = Vector2.zero;
            var layout = Read("\"screenFit\":\"width\"");
            var view = layout.BuildPreview(frame)[1];
            frame.sizeDelta = new Vector2(1920, 1080);
            Verify(view, 1);
            var fit = view.GetComponent<UIFullScreenFit>();
            var safe = new Rect(.125f, 0, .75f, 1);
            fit.SetViewport(safe, 0);
            Verify(view, .75f);
            fit.SetViewport(safe, 120);
            Assert.AreEqual(120, frame.InverseTransformPoint(view.TransformPoint(view.rect.center)).y, .01);
            var node = new JsonWindowLayout.Node();
            node.CaptureTransform(view);
            CollectionAssert.AreEqual(new[] { 220f,160f }, node.size);
            CollectionAssert.AreEqual(new[] { 11f,8f,0f }, node.pos);
            CollectionAssert.AreEqual(new[] { 1920f,1080f }, node.referenceSize);
            Assert.AreEqual("width", node.screenFit);
            fit.SetViewport(safe, 0);
            Verify(view, .75f);
        }

        [Test]
        public void LayeredPatchCanDisableFitAndKeepsOriginalAnchors()
        {
            var layout = Read("\"screenFit\":\"cover\"");
            var root = layout.Build("window_mod_fit");
            root.transform.SetParent(frame, false);
            JsonWindowLayout.Parse("{\"version\":1,\"mode\":\"patch\",\"nodes\":[{\"path\":\"Backdrop\",\"screenFit\":\"none\"}]}").ApplyPatch(root);
            root.SetActive(true);
            var backdrop = (RectTransform)root.transform.GetChild(0);
            Assert.AreEqual(new Vector2(220,160), backdrop.sizeDelta);
            Assert.AreEqual(new Vector2(11,8), backdrop.anchoredPosition);
            Assert.AreEqual(Vector3.one, backdrop.localScale);
        }

        [Test]
        public void OriginalWindowStoresOnlyFitAndResetClearsPatch()
        {
            var window = new UiOriginalWindow("window_start_project");
            window.Document.Edit(0, n => { n.screenFit = "width"; n.referenceSize = new[] { 1920f,1080f }; });
            var patch = JsonWindowLayout.Parse(window.Export().ToJson());
            Assert.AreEqual(1, patch.nodes.Length);
            Assert.IsNull(patch.nodes[0].scale);
            Assert.IsNull(patch.nodes[0].size);
            var reopened = new UiOriginalWindow(window.Name, patch);
            var root = reopened.BuildPreview(frame)[0];
            Assert.AreEqual(.75f, root.localScale.x, .001f);
            Assert.AreEqual(patch.ToJson(), reopened.Export().ToJson());
            reopened.Reset(0);
            Assert.IsEmpty(reopened.Export().nodes);
        }

        [TestCase("\"screenFit\":\"unexpected\"")]
        [TestCase("\"referenceSize\":[1920,1080]")]
        [TestCase("\"screenFit\":\"width\",\"referenceSize\":[0,10]")]
        [TestCase("\"screenFit\":\"height\",\"referenceSize\":[1080]")]
        [TestCase("\"screenFit\":\"height\",\"screenFit\":\"width\"")]
        public void RejectsInvalidSettings(string settings) =>
            Assert.Throws<InvalidDataException>(() => Read(settings));
    }
}
