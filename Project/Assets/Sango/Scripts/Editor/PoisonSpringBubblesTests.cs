using System.Collections.Generic;
using NUnit.Framework;
using Sango.Core;
using Sango.Render;
using UnityEditor;
using UnityEngine;

namespace Sango.Tests.EditMode
{
    public class PoisonSpringBubblesTests
    {
        [Test]
        public void SpringsShareStaticMeshesAndReleaseThemOnMapChange()
        {
            Shader shader = Resources.Load<Shader>("PoisonSpringBubbles");
            Assert.IsNotNull(shader);
            Assert.IsFalse(ShaderUtil.ShaderHasError(shader));
            var effects = new PoisonSpringBubbles();
            var cells = new List<Cell>();
            for (ushort x = 0; x < 16; ++x)
                for (ushort y = 0; y < 16; ++y)
                    cells.Add(new Cell(x, y) { Position = new Vector3(y * 20, 12, x * 20) });
            cells.Add(new Cell(48, 1) { Position = new Vector3(20, 50, 960) });
            try
            {
                effects.Rebuild(cells, 20, null);
                Assert.AreEqual(2, effects.Chunks.Count);
                var first = effects.Chunks[0];
                var second = effects.Chunks[1];
                Assert.AreEqual(cells.Count * 16, first.mesh.vertexCount + second.mesh.vertexCount);
                Assert.IsFalse(first.mesh.isReadable);
                Assert.IsFalse(first.area.Overlaps(second.area));
                var distant = first.mesh.vertexCount == 16 ? first : second;
                Assert.IsTrue(distant.area.Overlaps(new Tools.Rect(958, 18, 4, 4)));
                Assert.IsTrue(distant.mesh.bounds.Contains(new Vector3(20, 52, 960)));
                effects.Rebuild(null, 20, null);
                Assert.IsEmpty(effects.Chunks);
                Assert.IsNull(Shader.GetGlobalTexture("_PoisonSpringMask"));
                Assert.AreEqual(Vector4.zero, Shader.GetGlobalVector("_PoisonSpringUV"));
                Assert.IsTrue(first.mesh == null && second.mesh == null);
            }
            finally { effects.Clear(); }
        }

        [Test]
        public void WaterMaskAlignsOddAndEvenColumnsAndLeavesOtherWaterClear()
        {
            foreach (string shaderName in new[] { "Sango/water_urp", "Sango/terrain_cell_water", "Sango/TerrainSangoWater" })
                Assert.IsFalse(ShaderUtil.ShaderHasError(Shader.Find(shaderName)), shaderName);
            if (!SystemInfo.supportsAsyncGPUReadback) Assert.Ignore("需要 GPU 纹理回读");
            var effects = new PoisonSpringBubbles();
            try
            {
                effects.Rebuild(new List<Cell> { new Cell(4, 6), new Cell(5, 7) }, 20, null);
                var mask = (Texture2D)Shader.GetGlobalTexture("_PoisonSpringMask");
                Assert.AreEqual(TextureFormat.R8, mask.format);
                Assert.IsFalse(mask.isReadable);
                var uv = Shader.GetGlobalVector("_PoisonSpringUV");
                var request = UnityEngine.Rendering.AsyncGPUReadback.Request(mask, 0);
                request.WaitForCompletion();
                Assert.IsFalse(request.hasError);
                var pixels = request.GetData<byte>();
                int Sample(float z, float x) => pixels[Mathf.FloorToInt((x * uv.y + uv.w) * mask.height) * mask.width
                    + Mathf.FloorToInt((z * uv.x + uv.z) * mask.width)];
                Assert.AreEqual(255, Sample(90, 130));
                Assert.AreEqual(255, Sample(110, 165));
                Assert.Zero(Sample(110, 145));
                Assert.Zero(Sample(90, 150));
            }
            finally { effects.Clear(); }
        }
    }
}
