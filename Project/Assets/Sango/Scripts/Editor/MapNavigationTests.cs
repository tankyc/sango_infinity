using NUnit.Framework;
using Sango.Core;
using Sango.Render;
using Sango.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Sango.Tests.EditMode
{
    public class MapNavigationTests
    {
        [Test]
        public void GameWindowUsesEditableRadarPrefab()
        {
            const string folder = "Assets/Mods/Content/Assets/UI/Prefab/";
            var window = AssetDatabase.LoadAssetAtPath<GameObject>(folder + "window_game.prefab");
            var radar = window.GetComponentInChildren<UIMiniMap>(true);
            Assert.IsNotNull(radar);
            Assert.AreEqual(folder + "Common/map.prefab",
                AssetDatabase.GetAssetPath(PrefabUtility.GetCorrespondingObjectFromSource(radar)));
            var bindings = new SerializedObject(radar);
            foreach (string field in new[] { "viewport", "crop", "terrain", "fogOverlay", "compass",
                "scaleText", "drawLine", "mapBounds", "troopObj", "cityObj", "miniCityObj" })
            {
                var reference = bindings.FindProperty(field).objectReferenceValue;
                Assert.IsNotNull(reference, field);
                var node = reference is GameObject go ? go.transform : ((Component)reference).transform;
                Assert.IsTrue(node.IsChildOf(radar.transform), field);
            }
            foreach (string field in new[] { "plus", "minus" })
            {
                var button = (Button)bindings.FindProperty(field).objectReferenceValue;
                Assert.IsNotNull(button);
                Assert.AreEqual(radar, button.onClick.GetPersistentTarget(0));
                Assert.AreEqual(field == "plus" ? nameof(UIMiniMap.ZoomIn) : nameof(UIMiniMap.ZoomOut),
                    button.onClick.GetPersistentMethodName(0));
            }
        }

        [Test]
        public void RadarHitAreaFollowsEditedDiameter()
        {
            var go = new GameObject("Radar", typeof(RectTransform), typeof(MiniMapDisc));
            try
            {
                var disc = go.GetComponent<MiniMapDisc>();
                disc.rectTransform.sizeDelta = new Vector2(320, 320);
                Assert.IsTrue(disc.IsRaycastLocationValid(new Vector2(150, 0), null));
                Assert.IsFalse(disc.IsRaycastLocationValid(new Vector2(150, 150), null));
                disc.rectTransform.sizeDelta = new Vector2(240, 240);
                Assert.IsFalse(disc.IsRaycastLocationValid(new Vector2(150, 0), null));
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [TestCase(720, 30, 0)]
        [TestCase(1080, 60, 90)]
        [TestCase(1440, 120, 45)]
        public void PinchIsIndependentOfPixelsAndSampling(int pixels, int frames, int angle)
        {
            var gesture = new MapGestureController();
            Vector2 axis = Quaternion.Euler(0, 0, angle) * Vector2.right;
            Vector2 a = axis * (.15f * pixels);
            gesture.Begin(-a,a);
            float sum = 0;
            for (int i = 1; i <= frames; i++)
            {
                Vector2 p = a * (1 + .5f * i / frames);
                Assert.AreEqual(Vector2.zero, gesture.Step(-p,p,pixels,out float delta));
                sum += delta;
            }
            Assert.That(Mathf.Exp(sum), Is.EqualTo(1.5f).Within(.001f));
        }

        [Test]
        public void GestureLocksUntilRelease()
        {
            var g = new MapGestureController();
            g.Begin(Vector2.zero, new Vector2(200,0));
            g.Step(new Vector2(12,0),new Vector2(212,0),1000,out _);
            g.Step(new Vector2(10,0),new Vector2(260,0),1000,out float zoom);
            Assert.AreEqual(MapGestureController.Mode.Yaw,g.Current);
            Assert.AreEqual(0,zoom);
        }

        [TestCase(0,200)]
        [TestCase(45,140)]
        [TestCase(90,100)]
        [TestCase(180,70)]
        [TestCase(-90,50)]
        public void ProjectionRoundTrip(float yaw, float range)
        {
            Vector3 center = new Vector3(807,0,1701);
            var p = new MiniMapProjection(new Vector2(256,128),20,center,yaw,268,range,0);
            Assert.That(p.Project(center).magnitude, Is.LessThan(.001f));
            Vector3 point = new Vector3(820,0,1710);
            Assert.IsTrue(p.TryWorld(p.Project(point),134,out Vector3 hit));
            Assert.That(Vector3.Distance(point,hit),Is.LessThan(.001f));
            Assert.IsFalse(p.TryWorld(new Vector2(100,100),134,out _));
        }

        [Test]
        public void MapMarginsCannotBeClicked()
        {
            var p = new MiniMapProjection(new Vector2(256,256),20,new Vector3(600,0,600),-90,268,200,28);
            Assert.IsFalse(p.TryWorld(new Vector2(-12,0),134,out _));
            Assert.IsTrue(p.TryWorld(Vector2.zero,134,out _));
        }

        [Test]
        public void InactiveModelRootStillAllowsNewUnitsToMove()
        {
            var go = new GameObject("NewUnit");
            try
            {
                go.SetActive(false);
                var model = go.AddComponent<MapObject>();
                model.position = new Vector3(25,0,100);
                Assert.AreEqual(go.transform.position, model.position);
                Assert.AreSame(go.transform, model.GetTransform());
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void SkyMaterialRefreshUsesCurrentClipDistanceImmediately()
        {
            var map = new MapRender();
            var go = new GameObject("SkyCameraTest");
            map.mapData = new MapData(map);
            map.mapCamera = new MapCamera(map) { camera = go.AddComponent<Camera>() };
            var sky = new MapSkyBox(map);
            Material material = null;
            try
            {
                var root = sky.Create();
                material = root.GetComponentInChildren<MeshRenderer>().sharedMaterial;
                map.mapCamera.camera.farClipPlane = 7600;
                sky.Update();
                // 换区发生在当帧视距同步之后，不等下一次 Update 就必须能正确绘制。
                sky.UpdateRender();
                Assert.That(material.GetFloat("_DepthFadeEnd"), Is.EqualTo(7600).Within(.1f));
                Assert.That(material.GetFloat("_DepthFadeBegin"), Is.EqualTo(7600 * .26f).Within(.1f));
            }
            finally
            {
                if (sky.skyTrans != null)
                {
                    foreach (var filter in sky.skyTrans.GetComponentsInChildren<MeshFilter>(true))
                        UnityEngine.Object.DestroyImmediate(filter.sharedMesh);
                    UnityEngine.Object.DestroyImmediate(sky.skyTrans.gameObject);
                }
                if (material != null) UnityEngine.Object.DestroyImmediate(material);
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void RestoringStrategicViewPreservesPitchAndCanReturnToTactics()
        {
            var map = new MapRender();
            var go = new GameObject("CameraTest");
            float width = Shader.GetGlobalFloat("_MapWidth"), height = Shader.GetGlobalFloat("_MapHeight");
            try
            {
                map.mapData = new MapData(map) { quadSize = 80 };
                map.mapData.Create(64,64);
                var camera = go.AddComponent<Camera>();
                camera.fieldOfView = 30;
                camera.aspect = 16f/9;
                map.mapCamera = new MapCamera(map) { camera = camera };
                var controller = map.mapTopView = new MapTopView(map);
                var sky = map.mapSkyBox = new MapSkyBox(map);
                sky.skyTrans = new GameObject("Sky").transform;
                sky.skyTrans.SetParent(go.transform, false);
                controller.Restore(400,38);
                controller.Restore(3000,38);
                sky.Update();
                Assert.IsFalse(sky.skyTrans.gameObject.activeSelf);
                Assert.IsTrue(map.IsTopView);
                Assert.AreEqual(90,map.mapCamera.lookRotate.x);
                float level = controller.ZoomLevel;
                controller.Restore(400,38);
                sky.Update();
                Assert.IsTrue(sky.skyTrans.gameObject.activeSelf);
                Assert.IsFalse(map.IsTopView);
                sky.SetVisible(false);
                controller.Restore(0,38,level);
                Assert.That(map.mapCamera.distance, Is.EqualTo(3000).Within(.01f));
                controller.Cancel();
                sky.Update();
                Assert.IsFalse(sky.skyTrans.gameObject.activeSelf);
                Assert.AreEqual(38,map.mapCamera.lookRotate.x);
                Assert.IsFalse(map.IsTopView);
            }
            finally
            {
                map.mapTopView?.Cancel();
                Shader.SetGlobalFloat("_MapWidth",width);
                Shader.SetGlobalFloat("_MapHeight",height);
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void ViewDistanceIsContinuous()
        {
            var c = new MapCamera(null);
            float edge = c.limitDistance.y;
            Assert.Less(c.CalcFarClipPlane(edge+.01f)-c.CalcFarClipPlane(edge), .1f);
            Assert.Greater(c.CalcFarClipPlane(18000),18000);
        }

        [TestCase(-90, 1.77778f, 9554.05f)]
        [TestCase(-45, 1.77778f, 13511.67f)]
        [TestCase(0, .5625f, 16984.98f)]
        public void MapFitsAtAnyRotation(float yaw, float aspect, float expected)
        {
            Assert.That(MapTopView.Fit(5120,5120,yaw,30,aspect),Is.EqualTo(expected).Within(1));
        }
    }
}
