using NUnit.Framework;
using Sango.EditorTools;
using UnityEditor;
using UnityEngine;
using Surface = Sango.EditorTools.HanCityAtlas.Surface;

namespace Sango.Tests.EditMode
{
    public class HanCityLayoutTests
    {
        // 正门朝 +X。只采样墙内 30 × 36 的区域，门楼和城墙不计入坊舍密度。
        const int Samples = 2, Width = 30 * Samples, Depth = 36 * Samples;
        const string Folder = "Assets/Mods/Content/Assets/Model/Mesh/city/han_";

        [TestCase("Hebei")]
        [TestCase("Central")]
        [TestCase("Liang")]
        [TestCase("Jiangdong")]
        [TestCase("Shu")]
        [TestCase("Nanzhong")]
        [TestCase("Capital")]
        public void InteriorRoofsLeaveOpenGroundAndVaryBySize(string region)
        {
            float previous = 0;
            foreach (string size in new[] { "_Small", "", "_Large" })
            foreach (string condition in new[] { "", "_Damaged", "_Ruined" })
            {
                string path = Folder + region + size + condition + ".asset";
                var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                Assert.IsNotNull(mesh, path);
                var b = mesh.bounds;
                Assert.LessOrEqual(Mathf.Abs(b.center.x) + b.extents.x, 20.001f, path);
                Assert.LessOrEqual(Mathf.Abs(b.center.z) + b.extents.z, 22.501f, path);

                var points = mesh.vertices;
                CheckHallRidge(points, path);
                var uv = mesh.uv;
                var roofs = RoofMask(points, mesh.triangles, uv);
                int occupied = 0, unmatched = 0;
                for (int x = 0; x < Width; x++)
                for (int z = 0; z < Depth; z++)
                {
                    if (!roofs[x,z]) continue;
                    occupied++;
                    if (!roofs[x,Depth-1-z]) unmatched++;
                }
                float coverage = (float)occupied / roofs.Length;
                Assert.That(coverage, Is.InRange(.03f, .48f), path);
                // 残屋可能只剩主殿。只用完好城池判断两翼布局和三档递增关系。
                if (condition != "") continue;
                // 防止重新套用统一瓦房时，仅靠挪动房屋就通过密度和非对称检查。
                Assert.IsTrue(System.Array.Exists(uv, p => InRange(p, Surface.Awning, Surface.Awning)), path + " 缺少市棚");
                if (size != "_Small" && region != "Capital")
                    Assert.IsTrue(System.Array.Exists(uv, p => InRange(p, Surface.Canvas, Surface.Canvas)), path + " 缺少军帐");
                Assert.Greater(coverage, Mathf.Max(.09f, previous), path);
                Assert.Greater(unmatched, occupied * .1f, path + " 的街坊过于镜像");
                previous = coverage;
            }
        }

        static void CheckHallRidge(Vector3[] points, string path)
        {
            // 主院内最高的是正脊两端的脊饰。分侧取顶点中心，既检查位置也检查朝向。
            const float hallX = -4.35f;
            bool InHall(Vector3 v) => Mathf.Abs(v.x-hallX) < 5 && Mathf.Abs(v.z) < 5;
            float peak = 0;
            foreach (var v in points)
                if (InHall(v)) peak = Mathf.Max(peak, v.y);

            Vector3 left = default, right = default;
            int leftCount = 0, rightCount = 0;
            foreach (var v in points)
            {
                if (!InHall(v) || v.y < peak-.001f) continue;
                if (v.z < 0) { left += v; leftCount++; }
                else { right += v; rightCount++; }
            }
            Assert.Greater(leftCount, 0, path);
            Assert.Greater(rightCount, 0, path);
            left /= leftCount;
            right /= rightCount;
            Assert.AreEqual(hallX, left.x, .005f, path);
            Assert.AreEqual(hallX, right.x, .005f, path);
            Assert.AreEqual(0f, (left.z+right.z)*.5f, .005f, path);
        }

        static bool InRange(Vector2 point, Surface first, Surface last)
        {
            var low = HanCityAtlas.UV(first, 0, 0);
            var high = HanCityAtlas.UV(last, 1, 1);
            return point.x >= low.x && point.x <= high.x && point.y >= low.y && point.y <= high.y;
        }

        static bool[,] RoofMask(Vector3[] p, int[] t, Vector2[] uv)
        {
            var mask = new bool[Width,Depth];
            // 瓦面、茅草、木板和织物各在不同图集区域。只计朝上的坡面。
            Vector2 Project(Vector3 v) => new Vector2(v.x * Samples + Width / 2, v.z * Samples + Depth / 2);
            float Side(Vector2 a, Vector2 b, Vector2 v) =>
                (b.y-a.y)*(v.x-a.x) - (b.x-a.x)*(v.y-a.y);

            for (int i = 0; i < t.Length; i += 3)
            {
                int a = t[i], b = t[i+1], c = t[i+2];
                if (!InRange(uv[a], Surface.Ink, Surface.Thatch) && !InRange(uv[a], Surface.Timber, Surface.Timber)
                    && !InRange(uv[a], Surface.Canvas, Surface.Canvas) && !InRange(uv[a], Surface.Awning, Surface.Awning)
                    && !InRange(uv[a], Surface.Planks, Surface.Planks))
                    continue;
                var n = Vector3.Cross(p[b]-p[a], p[c]-p[a]);
                if (n.y <= 0 || Mathf.Abs(n.x) + Mathf.Abs(n.z) < .0001f) continue;
                // 采样单元中心。主殿重檐的投影互相覆盖时只计一次。
                Vector2 u = Project(p[a]), v = Project(p[b]), w = Project(p[c]);
                var low = Vector2.Max(Vector2.zero, Vector2.Min(u, Vector2.Min(v,w)));
                var high = Vector2.Min(new Vector2(Width,Depth), Vector2.Max(u, Vector2.Max(v,w)));
                for (int x = (int)low.x; x < high.x; x++)
                for (int z = (int)low.y; z < high.y; z++)
                {
                    var center = new Vector2(x+.5f, z+.5f);
                    if (Side(u,v,center) >= 0 && Side(v,w,center) >= 0 && Side(w,u,center) >= 0)
                        mask[x,z] = true;
                }
            }
            return mask;
        }
    }
}
