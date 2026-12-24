using System.IO;
using NUnit.Framework;
using Sango.Core;
using Sango.UI;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Sango.Tests.EditMode
{
    public sealed class MobileEditorTests
    {
        GameObject host;
        [SetUp]
        public void SetUp() => host = new GameObject("MobileEditorTest", typeof(RectTransform));
        [TearDown]
        public void TearDown() => UnityEngine.Object.DestroyImmediate(host);

        [Test]
        public void AsymmetricSafeAreaPreservesMinimumDesignAndKeyboardStaysBelowCeiling()
        {
            var frame = (RectTransform)host.transform;
            var design = new Vector2(1920, 1080);
            EditorMobileLayout.Fit(frame, design, design, new Rect(120, 0, 1728, 1080), design);
            Assert.AreEqual(.9f, frame.localScale.x, .001f);
            Assert.AreEqual(1920, frame.sizeDelta.x, .01f);
            Assert.AreEqual(1200, frame.sizeDelta.y, .01f);
            Assert.AreEqual(984, frame.anchorMin.x * 1920, .01f);
            Assert.AreEqual(400, EditorMobileLayout.KeyboardLift(100, 180, 500, 1000));
            Assert.AreEqual(0, EditorMobileLayout.KeyboardLift(600, 680, 500, 1000));
            Assert.AreEqual(50, EditorMobileLayout.KeyboardLift(100, 950, 500, 1000));
            EditorMobileLayout.Fit(frame, design, design, default, design);
            Assert.AreEqual(Vector3.one, frame.localScale);
        }

        [Test]
        public void PinchUsesMidpointAndDoesNotSelectOrCommitOnLift()
        {
            var p = host.AddComponent<UiDesignPointer>();
            int clicks = 0, commits = 0, cancels = 0;
            float factor = 0;
            Vector2 delta = default;
            p.down = _ => ++clicks;
            p.end = _ => ++commits;
            p.cancel = () => ++cancels;
            p.pinch = (a, b, scale) => { factor = scale; delta = b - a; };
            var one = new PointerEventData(null) { pointerId = 4 };
            var two = new PointerEventData(null) { pointerId = 8, position = new Vector2(100, 0) };
            p.OnPointerDown(one);
            p.OnPointerDown(two);
            two.position *= 2;
            p.OnBeginDrag(two);
            p.OnDrag(two);
            p.OnPointerUp(one);
            p.OnPointerUp(two);
            Assert.AreEqual(2, factor);
            Assert.AreEqual(new Vector2(50, 0), delta);
            Assert.AreEqual(0, clicks);
            p.OnPointerDown(one);
            p.OnBeginDrag(one);
            p.OnPointerDown(two);
            p.OnPointerUp(two);
            p.OnPointerUp(one);
            p.OnEndDrag(one);
            Assert.AreEqual(1, cancels);
            Assert.AreEqual(0, commits);
            p.OnPointerDown(one);
            p.OnPointerUp(one);
            Assert.AreEqual(2, clicks);
            one.pointerId = -1;
            p.OnPointerDown(one);
            Assert.AreEqual(3, clicks);
        }

        [Test]
        public void ImportSkipsGatesReassignsIdsAndRejectsPartialFiles()
        {
            var edit = new ScenarioEdit();
            var target = new Scenario { CommonData = new ScenarioCommonData() };
            var previous = Scenario.Cur;
            target.CommonData.ItemTypes.Add(new ItemType { Id = 1 });
            typeof(ScenarioEdit).GetProperty("Scenario").SetValue(edit, target);
            target.CommonData.BuildingTypes.Add(new BuildingType { Id = 1, kind = (int)BuildingKindType.City });
            target.CommonData.BuildingTypes.Add(new BuildingType { Id = 2, kind = (int)BuildingKindType.Gate });
            var file = System.IO.Path.GetTempFileName();
            try
            {
                const string rows = "{\"99999999\":{\"BuildingType\":1,\"BelongForce\":8,\"itemStore\":[1,15000]},\"2\":{\"BuildingType\":2}}";
                File.WriteAllText(file, "{\"citySet\":" + rows + ",\"personSet\":[{}]}");
                Assert.AreEqual(1, edit.ImportCities(file));
                Assert.AreEqual(0, target.citySet.Get(1).BelongForceId);
                Assert.AreEqual(15000, target.citySet.Get(1).itemStore.Items[1]);
                Assert.AreSame(previous, Scenario.Cur);
                File.WriteAllText(file, rows);
                Assert.AreEqual(1, edit.ImportCities(file));
                int count = target.citySet.Count;
                File.WriteAllText(file, rows.Replace("[1,15000]", "[1]"));
                Assert.Catch(() => edit.ImportCities(file));
                Assert.AreEqual(count, target.citySet.Count);
                File.WriteAllText(file, "{\"citySet\":" + rows);
                Assert.Catch(() => edit.ImportCities(file));
                Assert.AreEqual(count, target.citySet.Count);
                File.WriteAllText(file, "{}");
                Assert.Throws<InvalidDataException>(() => edit.ImportCities(file));
            }
            finally { File.Delete(file); }
        }
    }
}
