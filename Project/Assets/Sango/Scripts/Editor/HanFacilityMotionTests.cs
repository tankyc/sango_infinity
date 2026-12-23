using NUnit.Framework;
using Sango.EditorTools;
using UnityEditor;
using UnityEngine;

namespace Sango.Tests.EditMode
{
    public class HanFacilityMotionTests
    {
        static Transform Body(string id)
        {
            var root = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Mods/Content/Assets/Model/Prefab/" + id + ".prefab");
            Assert.IsNotNull(root, id);
            var body = root.transform.Find("default");
            Assert.IsNotNull(body, id);
            return body;
        }

        [TestCase("farm_3", "Waterwheel")]
        [TestCase("forge_3", "Flywheel")]
        [TestCase("lianlulou", "Ballista0 Ballista1 Ballista2 Ballista3")]
        [TestCase("taigutai", "MalletL MalletR")]
        [TestCase("junyuetai", "Bells0 Bells1")]
        [TestCase("toushitai", "Turntable Turntable/Arm Turntable/Arm/Weight Turntable/Arm/Payload")]
        public void BakedPartsReconstructOriginalMesh(string id, string paths)
        {
            var body = Body(id);
            var expected = paths.Split(' ');
            var filters = body.GetComponentsInChildren<MeshFilter>(true);
            Assert.AreEqual(expected.Length + 1, filters.Length, id);
            foreach (string path in expected)
            {
                var part = body.Find(path);
                Assert.IsNotNull(part, path);
                Assert.IsTrue(part.gameObject.activeSelf, path);
                Assert.IsNotNull(part.GetComponent<MeshFilter>(), path);
            }

            // 在 default 的局部空间重组。遗漏子件、原位重影和枢轴偏移分别会改变面数或包围盒。
            var bounds = body.GetComponent<MeshFilter>().sharedMesh.bounds;
            var material = body.GetComponent<MeshRenderer>().sharedMaterial;
            int indexCount = 0;
            foreach (var filter in filters)
            {
                var mesh = filter.sharedMesh;
                Assert.IsTrue(mesh && EditorUtility.IsPersistent(mesh), filter.name);
                Assert.AreSame(material, filter.GetComponent<MeshRenderer>().sharedMaterial, filter.name);
                Assert.Greater(mesh.vertexCount, 0, filter.name);
                indexCount += mesh.triangles.Length;
                var toBody = body.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                foreach (var vertex in mesh.vertices)
                    bounds.Encapsulate(toBody.MultiplyPoint3x4(vertex));
            }
            var original = HanFacilityBaker.Build(id);
            try
            {
                Assert.AreEqual(original.triangles.Length, indexCount, id);
                Assert.Less(Vector3.Distance(original.bounds.min, bounds.min), .001f, id);
                Assert.Less(Vector3.Distance(original.bounds.max, bounds.max), .001f, id);
            }
            finally { UnityEngine.Object.DestroyImmediate(original); }
        }

        [Test]
        public void SlingUsesCentralAxleAndOpposingPayloadAndCounterweight()
        {
            var body = Body("toushitai");
            // 烘焙后地图 +X 为前方。短臂配重在轴前，石弹在轴后，两者都应跟随投石臂。
            void CheckPivot(string path, Vector3 expected)
            {
                var part = body.Find(path);
                Assert.IsNotNull(part, path);
                Assert.Less(Vector3.Distance(expected, body.InverseTransformPoint(part.position)), .001f, path);
                Assert.Less(Quaternion.Angle(Quaternion.identity, part.localRotation), .001f, path);
            }
            CheckPivot("Turntable", Vector3.zero);
            CheckPivot("Turntable/Arm", new Vector3(0, 8.27f, 0));
            CheckPivot("Turntable/Arm/Weight", new Vector3(3.82f, 10.35f, 0));
            CheckPivot("Turntable/Arm/Payload", new Vector3(-6.38f, 6.25f, 0));
        }
    }
}
