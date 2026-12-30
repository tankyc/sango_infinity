using NUnit.Framework;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Sango.Core;
using Sango.Render;
using Sango.UI;
using UnityEditor;
using UnityEngine;

namespace Sango.Tests.EditMode
{
    public sealed class MapHeadbarManagerTests
    {
        MapHeadbarManager manager;
        Camera camera;
        Transform anchor;
        float previousRatio;

        readonly Dictionary<object, PoolNode<GameObject, PoolManager.GameObjectPoolObject>> pools = new();
        readonly List<GameObject> initialCopies = new();
        HashSet<int> previousPoolObjects;

        static HashSet<int> LiveHeadbarPoolObjects()
        {
            var ids = new HashSet<int>();
            foreach (var node in Resources.FindObjectsOfTypeAll<NodeInfo>())
            {
                if (!node || !node.gameObject.scene.IsValid() || !(node.key is string key)) continue;
                if (key == "opening-city-bar" || key == GameRenderHelper.BuildingHeadbarRes ||
                    key == GameRenderHelper.AnimationTextInfoRes)
                    ids.Add(node.gameObject.GetInstanceID());
            }
            return ids;
        }

        void AddToTestPool(string key, GameObject template)
        {
            previousPoolObjects ??= LiveHeadbarPoolObjects();
            Assert.IsTrue(PoolManager.Add(key, template));
            // Add 会立即克隆。未借出的副本尚未挂到 poolNode，销毁测试根节点不会带走它们。
            // 只记录本用例私有字典中新建的副本，不根据全场景搜索结果执行清理。
            initialCopies.AddRange(pools[key].instance_list);
        }

        [SetUp]
        public void SetUp()
        {
            previousRatio = MapHeadbarManager.minScreenHeightRatio;
            MapHeadbarManager.minScreenHeightRatio = .05f;
            manager = new GameObject("Headbar test").AddComponent<MapHeadbarManager>();
            camera = manager.gameObject.AddComponent<Camera>();
            camera.enabled = false;
            camera.fieldOfView = 30;
            anchor = new GameObject("Unit").transform;
            anchor.position = Vector3.forward * 200;
        }

        [TearDown]
        public void TearDown()
        {
            MapHeadbarManager.minScreenHeightRatio = previousRatio;
            UnityEngine.Object.DestroyImmediate(anchor.gameObject);
            UnityEngine.Object.DestroyImmediate(manager.gameObject);
            if (previousPoolObjects == null) return;
            foreach (var copy in initialCopies)
                if (copy) UnityEngine.Object.DestroyImmediate(copy);
            initialCopies.Clear();
            pools.Clear();
            var extra = LiveHeadbarPoolObjects();
            extra.ExceptWith(previousPoolObjects);
            previousPoolObjects = null;
            Assert.IsEmpty(extra, "用例结束后仍有新增的头顶栏或飘字池实例");
        }

        RectTransform AddBar()
        {
            var bar = new GameObject("Bar", typeof(RectTransform), typeof(Canvas), typeof(BillboardUI));
            bar.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            var rect = (RectTransform)bar.transform;
            rect.SetParent(anchor, false);
            rect.sizeDelta = new Vector2(120, 50);
            var b = bar.GetComponent<BillboardUI>();
            b.offsetFactor = Vector3.up * 10;
            b.scaleFactor = new Vector2(.2f, .4f);
            manager.Register(bar);
            Assert.IsFalse(b.enabled);
            return rect;
        }

        [TestCase(2)]
        [TestCase(3)]
        public void SquareCityLabelClearsTheHallAndResetsWhenPooled(int radius)
        {
            var rect=AddBar();
            manager.Register(rect.gameObject,radius);
            foreach(float pitch in new[] { 35f,60f,84f })
            {
                camera.transform.rotation=Quaternion.Euler(pitch,-22,0);
                camera.transform.position=anchor.position-camera.transform.forward*320;
                manager.Refresh(camera,.5f);
                var point=camera.WorldToViewportPoint(rect.position);
                Assert.AreEqual(.5f,point.x,.001f);
                Assert.That(point.y,Is.InRange(.70f,.901f));
            }
            manager.Register(rect.gameObject);
            manager.Refresh(camera,.5f);
            Assert.AreEqual(Vector3.up*5f,rect.localPosition);
        }

        sealed class OpeningTroop : Troop
        {
            internal System.Action load;
            public override void Init(Scenario scenario) => load();
        }


        [Test]
        public void LateralPanAndNewArrivalsLeaveExistingBarsUntouched()
        {
            var bars = new RectTransform[100];
            for (int i = 0; i < bars.Length; ++i) bars[i] = AddBar();
            manager.Refresh(camera, 0);
            camera.transform.position = Vector3.right * 50;
            var arriving = AddBar();
            foreach (var rect in bars) rect.hasChanged = false;
            manager.Refresh(camera, 0);
            Assert.AreEqual(Vector3.up * 10, arriving.localPosition);
            Assert.AreEqual(.2f, arriving.localScale.y, .0001f);
            foreach (var rect in bars) Assert.IsFalse(rect.hasChanged);
        }

        [Test]
        public void MovingAndTurningUnitKeepsOffsetAndCameraFacing()
        {
            var bar = AddBar();
            manager.Refresh(camera, .5f);
            anchor.position += Vector3.right * 30;
            anchor.rotation = Quaternion.Euler(0, 90, 0);
            camera.transform.rotation = Quaternion.Euler(30, 15, 0);
            manager.Refresh(camera, .5f);
            Assert.IsTrue(bar.rotation == camera.transform.rotation);
            Assert.AreEqual(anchor.TransformPoint(Vector3.up * 5), bar.position);
            Assert.AreEqual(.3f, bar.localScale.y, .0001f);
        }

        [Test]
        public void MinimumHeightTracksDepthParentScaleOrthographicZoomAndSetting()
        {
            var bar = AddBar();
            manager.Refresh(camera, 0);
            Assert.AreEqual(.2f, bar.localScale.y, .0001f);
            anchor.position = Vector3.forward * 1200;
            manager.Refresh(camera, 0);
            float farScale = .05f * 2f * 1200 / (camera.projectionMatrix.m11 * 50);
            Assert.AreEqual(farScale, bar.localScale.y, .0001f);
            anchor.localScale = Vector3.one * 2;
            manager.Refresh(camera, 0);
            Assert.AreEqual(farScale / 2, bar.localScale.y, .0001f);

            camera.orthographic = true;
            camera.orthographicSize = 400;
            manager.Refresh(camera, 0);
            Assert.AreEqual(.4f, bar.localScale.y, .0001f);
            camera.orthographicSize = 600;
            manager.Refresh(camera, 0);
            Assert.AreEqual(.6f, bar.localScale.y, .0001f);
            MapHeadbarManager.minScreenHeightRatio = 0;
            manager.Refresh(camera, 0);
            Assert.AreEqual(.2f, bar.localScale.y, .0001f);
        }

        [Test]
        public void HiddenBarsDeferChangesUntilVisibleAgain()
        {
            var bar = AddBar();
            manager.Refresh(camera, 0);
            bar.gameObject.SetActive(false);
            bar.hasChanged = false;
            camera.transform.rotation = Quaternion.Euler(30, 15, 0);
            manager.Refresh(camera, 1);
            Assert.IsFalse(bar.hasChanged);
            bar.gameObject.SetActive(true);
            manager.Refresh(camera, 1);
            Assert.IsTrue(bar.rotation == camera.transform.rotation);
            Assert.AreEqual(Vector3.zero, bar.localPosition);
            Assert.AreEqual(.4f, bar.localScale.y, .0001f);
        }
    }
}
