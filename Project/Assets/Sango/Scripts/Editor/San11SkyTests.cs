using System;
using System.IO;
using NUnit.Framework;
using Sango.Core.San11;
using Sango.EditorTools;
using Sango.Render;
using UnityEditor;
using UnityEngine;
using IO = System.IO;

namespace Sango.Tests.EditMode
{
    public class San11SkyTests
    {
        string root;
        string MapFile => root + "/Map/DefaultMap.bin";
        byte[] SkyFile => File.ReadAllBytes(root + "/Map/DefaultMap.sky");

        [OneTimeSetUp]
        public void Init()
        {
            if (string.IsNullOrEmpty(Sango.Path.ContentRootPath)) Sango.Path.Init();
            root = Sango.Path.ContentRootPath;
        }

        [Test]
        public void AllCellsAndDirectionsMatchMountedSource()
        {
            using var archive = new San11Archive(root + "/Assets/san11pkres.bin");
            byte[] bytes = SkyFile;
            CollectionAssert.AreEqual(San11SkyExporter.Extract(archive), bytes);
            var sky = new San11Sky(bytes);
            var hex = archive.Read(4791, "SHEX0008");
            var dist = archive.Read(4795, "DIST0002");
            var counts = new int[16];
            for (int x = 0; x < 200; x++)
            for (int y = 0; y < 200; y++)
            {
                int actual = sky.RegionAt(new Vector3(570 + 20 * y + 10 * (x % 2), 0, 570 + 20 * x));
                if (actual != (hex.Byte(17 + (200 * x + y) * 11) & 15)) Assert.Fail($"格 {x},{y}");
                counts[actual]++;
            }
            CollectionAssert.AreEqual(new[] { 3234,2266,2185,4054,2142,1114,1409,1397,
                                               417,129,2017,2690,3153,3527,7392,2874 }, counts);
            int[] source = { 0, 3, 2, 1 };
            for (int region = 0; region < 16; region++)
            for (int i = 0; i < 4; i++)
                Assert.AreEqual(dist.Byte(40 + 4 * region + source[i]), sky.Layer(region, i));
        }

        [Test]
        public void SeasonalPngsMatchEverySourcePixel()
        {
            using var archive = new San11Archive(root + "/Assets/san11pkres.bin");
            var image = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                int[] keys = { 4794, 4796, 4797, 4798 };
                string[] folders = { "Autumn", "Spring", "Summer", "Winter" };
                for (int s = 0; s < 4; ++s)
                {
                    var wft = archive.Read(keys[s], "WFTX0010");
                    Assert.AreEqual(8, wft.Int(12));
                    for (int i = 0; i < 8; ++i)
                    {
                        var src = wft.Pixels(out int width, out int height, i);
                        string file = $"{root}/Assets/Map/Default/Sky/{folders[s]}/{keys[s]}山_{i}.png";
                        Assert.IsTrue(image.LoadImage(File.ReadAllBytes(file)), file);
                        Assert.AreEqual(width, image.width);
                        Assert.AreEqual(height, image.height);
                        var dst = image.GetPixels32();
                        for (int y = 0; y < height; y++)
                        for (int x = 0; x < width; x++)
                        {
                            var a = src[y * width + x];
                            var b = dst[(height - 1 - y) * width + x];
                            if (a.r != b.r || a.g != b.g || a.b != b.b || a.a != b.a)
                                Assert.Fail($"{file} ({x},{y})");
                        }
                    }
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(image); }
        }

        [Test]
        public void StaggeredEdgesTruncateAndTransitionLocksItsTarget()
        {
            var sky = new San11Sky(SkyFile);
            Assert.AreEqual(-1, sky.RegionAt(new Vector3(560, 0, 544.9f)));
            Assert.AreEqual(3, sky.RegionAt(new Vector3(560, 0, 545)));
            Assert.AreEqual(4, sky.RegionAt(new Vector3(1840, 0, 560)));
            Assert.AreEqual(3, sky.RegionAt(new Vector3(1849.99f, 0, 580)));
            Assert.AreEqual(4, sky.RegionAt(new Vector3(1850, 0, 580)));
            Assert.AreEqual(15, sky.RegionAt(new Vector3(4569, 0, 4559)));
            Assert.AreEqual(-1, sky.RegionAt(new Vector3(4570, 0, 4559)));
            Assert.AreEqual(-1, sky.RegionAt(new Vector3(2560, 0, 4560)));

            var next = new Vector3(2560, 0, 2560);
            sky.Advance(new Vector3(1560, 0, 2560), .5f);
            Assert.AreEqual(0, sky.Current);
            Assert.AreEqual(1, sky.Target);
            Assert.AreEqual(127f / 255, sky.Blend);
            sky.Advance(Vector3.zero, 1);
            Assert.AreEqual(127f / 255, sky.Blend);
            sky.Advance(next, .25f);
            Assert.AreEqual(1, sky.Target);
            sky.Advance(next, .25f);
            Assert.AreEqual(1, sky.Current);
            Assert.AreEqual(San11Sky.NoTarget, sky.Target);
            sky.Advance(next, 0);
            Assert.AreEqual(12, sky.Target);
        }

        [Test]
        public void InvalidTablesAreRejected()
        {
            Assert.Throws<InvalidDataException>(() => new San11Sky(new byte[104]));
            var bytes = SkyFile;
            bytes[40] = 8;
            Assert.Throws<InvalidDataException>(() => new San11Sky(bytes));
            bytes = SkyFile;
            bytes[104] = 16;
            Assert.Throws<InvalidDataException>(() => new San11Sky(bytes));
        }

        static MapRender SkyMap(string path, int edge)
        {
            var map = new MapRender { FileName = path, WorkContent = "Default", mapWidth = edge, mapHeight = edge };
            map.mapData = new MapData(map);
            map.mapGrid = new MapGrid(map) { gridSize = 20 };
            return map;
        }

        [Test]
        public void TwoSuccessiveExportsPreserveSourceCellsStaggerAndTruncatedEdges()
        {
            string dir = IO.Path.Combine(IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            IO.Directory.CreateDirectory(dir);
            try
            {
                byte[] original = SkyFile;
                var source = new San11Sky(original);
                var map = SkyMap(MapFile, 1024);
                foreach (int factor in new[] { 2, 4 })
                {
                    string bin = IO.Path.Combine(dir, $"山.河{factor}.bin");
                    string path = IO.Path.ChangeExtension(bin, ".sky");
                    Assert.IsTrue(San11Sky.WriteScaled(map, 2, path));
                    CollectionAssert.AreEqual(original, IO.File.ReadAllBytes(path));
                    map = SkyMap(bin, 1024 * factor);
                    Assert.AreEqual(path, San11Sky.Locate(map.FileName));
                    var scaled = San11Sky.Read(path, map);
                    for (int x = 0; x < 200; ++x)
                    for (int y = 0; y < 200; ++y)
                    {
                        var focus = new Vector3(570 + 20 * y + 10 * (x & 1), 0, 570 + 20 * x);
                        if (scaled.RegionAt(focus * factor) != source.RegionAt(focus))
                            Assert.Fail($"{factor} 倍地图远景区域与原图不一致，格 {x},{y}");
                    }
                    foreach (var edge in new[] {
                        new Vector3(560, 0, 544.9f), new Vector3(560, 0, 545),
                        new Vector3(1849.99f, 0, 580), new Vector3(1850, 0, 580),
                        new Vector3(4569, 0, 4559), new Vector3(4570, 0, 4559),
                        new Vector3(2560, 0, 4560) })
                        Assert.AreEqual(source.RegionAt(edge), scaled.RegionAt(edge * factor));
                }
            }
            finally
            {
                foreach (string file in IO.Directory.GetFiles(dir)) IO.File.Delete(file);
                IO.Directory.Delete(dir);
            }
        }

        [Test]
        public void MissingOrInvalidSiblingDoesNotBorrowDefaultOrReplaceOutput()
        {
            string dir = IO.Path.Combine(IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            IO.Directory.CreateDirectory(dir);
            string sibling = IO.Path.Combine(dir, "DefaultMap.sky");
            string output = IO.Path.Combine(dir, "new.sky");
            try
            {
                var map = SkyMap(IO.Path.Combine(dir, "DefaultMap.bin"), 1024);
                IO.File.WriteAllText(output, "existing");
                Assert.IsNull(San11Sky.Locate(map.FileName));
                Assert.IsFalse(San11Sky.WriteScaled(map, 2, output));
                IO.File.WriteAllBytes(sibling, new byte[San11Sky.DistanceBytes]);
                Assert.Throws<InvalidDataException>(() => San11Sky.WriteScaled(map, 2, output));
                var bytes = SkyFile;
                bytes[San11Sky.DistanceBytes] = 16;
                IO.File.WriteAllBytes(sibling, bytes);
                Assert.Throws<InvalidDataException>(() => San11Sky.WriteScaled(map, 2, output));
                IO.File.WriteAllBytes(sibling, SkyFile);
                map.mapHeight = 512;
                Assert.Throws<InvalidDataException>(() => San11Sky.WriteScaled(map, 2, output));
                map.mapHeight = 1024;
                map.mapGrid.gridSize = 40;
                Assert.Throws<InvalidDataException>(() => San11Sky.WriteScaled(map, 2, output));
                Assert.AreEqual("existing", IO.File.ReadAllText(output));
            }
            finally
            {
                IO.File.Delete(sibling);
                IO.File.Delete(output);
                IO.Directory.Delete(dir);
            }
        }

        [Test]
        public void DefaultMapBindsFourSectorsAndReloadRestoresLegacySky()
        {
            // 从默认地图实际的天空段开始，避免启动整个剧本。
            var bytes = File.ReadAllBytes(MapFile);
            byte[] first = System.Text.Encoding.UTF8.GetBytes("4794山_0");
            int start = bytes.AsSpan().IndexOf(first);
            Assert.Greater(start, 29);
            using var reader = new BinaryReader(new MemoryStream(bytes));
            long offset = start - 29; // blend * 2 + count + Rect + 1 字节字符串长度
            reader.BaseStream.Position = offset;
            var map = SkyMap(MapFile, 1024);
            var sky = new MapSkyBox(map);
            var rootTransform = sky.Create();
            var faces = rootTransform.GetComponentsInChildren<MeshRenderer>();
            var mat = faces[0].sharedMaterial;
            var block = new MaterialPropertyBlock();
            try
            {
                Assert.AreEqual(4, faces.Length);
                Assert.IsFalse(ShaderUtil.ShaderHasError(mat.shader));
                sky.OnLoad(10, reader);
                Assert.AreEqual(9, sky.allAreas.Count);
                Assert.AreEqual(560f, reader.ReadSingle());
                var focus = new Vector3(1560, 0, 2560);
                sky.UpdateDistantView(focus, .5f);
                Assert.AreEqual(127f / 255, mat.GetFloat("_SkyBlend"));
                int[] current = { 3, 0, 0, 0 }, target = { 4, 7, 0, 3 };
                for (int season = 0; season < 4; ++season)
                {
                    sky.OnSeasonChange(season);
                    for (int i = 0; i < 4; i++)
                    {
                        faces[i].GetPropertyBlock(block);
                        Texture Layer(int k) => sky.allAreas.Find(a => a.seasonTextureNames[0] == $"4794山_{k}").GetTexture(season);
                        Assert.AreSame(Layer(current[i]), block.GetTexture("_MainTex"));
                        Assert.AreSame(Layer(target[i]), block.GetTexture("_NextTex"));
                    }
                }
                sky.UpdateDistantView(focus, .5f);
                Assert.AreEqual(0f, mat.GetFloat("_SkyBlend"));
                faces[0].GetPropertyBlock(block);
                Assert.AreSame(sky.allAreas[4].GetTexture(3), block.GetTexture("_MainTex"));

                // Re-read the exported sky block at double size, first with the matching
                // DIST0002 table and then without it to exercise the rectangle fallback.
                var originalBounds = sky.allAreas[4].bounds;
                using var scaledStream = new MemoryStream();
                using var writer = new BinaryWriter(scaledStream);
                sky.OnSaveScale(writer, 2);
                writer.Flush();
                Assert.AreEqual(originalBounds, sky.allAreas[4].bounds);
                scaledStream.Position = 0;
                using var scaledReader = new BinaryReader(scaledStream);
                map.mapWidth = map.mapHeight = 2048;
                sky.OnLoad(10, scaledReader);
                Assert.AreEqual(scaledStream.Length, scaledStream.Position);
                Assert.AreEqual(originalBounds.position * 2, sky.allAreas[4].bounds.position);
                Assert.AreEqual(originalBounds.size * 2, sky.allAreas[4].bounds.size);
                Assert.AreEqual(sky.sky_blend_start, sky.blendStart);
                Assert.AreEqual(sky.sky_blend_end, sky.blendEnd);
                sky.UpdateDistantView(focus * 2, .5f);
                Assert.AreEqual(127f / 255, mat.GetFloat("_SkyBlend"));
                faces[0].GetPropertyBlock(block);
                Assert.AreSame(sky.allAreas[4].GetTexture(0), block.GetTexture("_NextTex"));

                map.FileName = null;
                scaledStream.Position = 0;
                sky.OnLoad(10, scaledReader);
                rootTransform.position = new Vector3(5120, 0, 5120);
                sky.Update();
                Assert.AreSame(sky.allAreas[4].GetTexture(0), mat.mainTexture);

                reader.BaseStream.Position = offset;
                map.mapWidth = map.mapHeight = 1024;
                rootTransform.position = Vector3.zero;
                sky.OnLoad(10, reader);
                sky.Update();
                foreach (var face in faces) Assert.IsFalse(face.HasPropertyBlock());
                Assert.AreSame(sky.allAreas[0].GetTexture(0), mat.mainTexture);
            }
            finally
            {
                foreach (var filter in rootTransform.GetComponentsInChildren<MeshFilter>())
                    UnityEngine.Object.DestroyImmediate(filter.sharedMesh);
                UnityEngine.Object.DestroyImmediate(rootTransform.gameObject);
                UnityEngine.Object.DestroyImmediate(mat);
            }
        }
    }
}
