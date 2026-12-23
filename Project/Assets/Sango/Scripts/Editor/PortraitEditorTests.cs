using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using Sango.Core;
using Sango.Loader;
using Sango.UI;
using UnityEngine;
using UnityEngine.UI;
using IOPath = System.IO.Path;

namespace Sango.Tests.EditMode
{
    public sealed class PortraitEditorTests
    {
        private string tempRoot;
        private string prevCustomEditRoot;
        private PropertyInfo customEditRootProp;

        [SetUp]
        public void SetUp()
        {
            tempRoot = IOPath.Combine(IOPath.GetTempPath(), "SangoPortraitTests_" + Guid.NewGuid().ToString("N")).Replace("\\", "/");
            System.IO.Directory.CreateDirectory(tempRoot);

            customEditRootProp = typeof(Path).GetProperty(nameof(Path.CustomEditRootPath), BindingFlags.Public | BindingFlags.Static);
            prevCustomEditRoot = Path.CustomEditRootPath;
            customEditRootProp.GetSetMethod(true).Invoke(null, new object[] { tempRoot });
        }

        [TearDown]
        public void TearDown()
        {
            if (customEditRootProp != null)
                customEditRootProp.GetSetMethod(true).Invoke(null, new object[] { prevCustomEditRoot });

            if (!string.IsNullOrEmpty(tempRoot) && System.IO.Directory.Exists(tempRoot))
            {
                try { System.IO.Directory.Delete(tempRoot, true); } catch { }
            }
        }

        [Test]
        public void CropUVRectStaysWithinBoundsAndRespectsAspectRatio()
        {
            var cases = new[]
            {
                (sw: 1920, sh: 1080, dw: 240, dh: 240),
                (sw: 1080, sh: 1920, dw: 240, dh: 240),
                (sw: 800, sh: 800, dw: 64, dh: 80),
                (sw: 1600, sh: 900, dw: 64, dh: 80),
                (sw: 500, sh: 1200, dw: 512, dh: 512),
            };

            foreach (var c in cases)
            {
                foreach (float zoom in new[] { 0.5f, 1.0f, 2.5f, 10.0f })
                {
                    var crop = new PortraitCropParams { centerX = -3f, centerY = 9f, zoom = zoom, flipX = false };
                    Rect uv = PortraitImageProcessor.ComputeCropUVRect(c.sw, c.sh, c.dw, c.dh, ref crop);

                    Assert.GreaterOrEqual(uv.xMin, -1e-4f);
                    Assert.GreaterOrEqual(uv.yMin, -1e-4f);
                    Assert.LessOrEqual(uv.xMax, 1f + 1e-4f);
                    Assert.LessOrEqual(uv.yMax, 1f + 1e-4f);
                    Assert.GreaterOrEqual(crop.zoom, PortraitImageProcessor.MinZoom);
                    Assert.LessOrEqual(crop.zoom, PortraitImageProcessor.MaxZoom);

                    float cropPixelAspect = (uv.width * c.sw) / (uv.height * c.sh);
                    float dstAspect = (float)c.dw / c.dh;
                    Assert.AreEqual(dstAspect, cropPixelAspect, 0.01f);
                }
            }

            Rect normal = new Rect(0.2f, 0.1f, 0.5f, 0.6f);
            Rect flipped = PortraitImageProcessor.ToPreviewUVRect(normal, true);
            Assert.AreEqual(0.7f, flipped.x, 1e-5f);
            Assert.AreEqual(-0.5f, flipped.width, 1e-5f);
            Assert.AreEqual(normal.y, flipped.y, 1e-5f);
            Assert.AreEqual(normal.height, flipped.height, 1e-5f);
        }

        [Test]
        public void RenderCropProducesExactTargetDimensionsAndFlipX()
        {
            // 构造四象限彩色纹理（左上红、右上绿、左下蓝、右下黄）
            Texture2D src = new Texture2D(100, 100, TextureFormat.RGBA32, false);
            for (int y = 0; y < 100; y++)
            {
                for (int x = 0; x < 100; x++)
                {
                    Color col;
                    if (y >= 50)
                        col = x < 50 ? Color.red : Color.green;
                    else
                        col = x < 50 ? Color.blue : Color.yellow;
                    src.SetPixel(x, y, col);
                }
            }
            src.Apply(false, false);

            Texture2D half = null;
            Texture2D avatar = null;
            Texture2D crit = null;
            Texture2D flippedHalf = null;

            try
            {
                half = PortraitImageProcessor.RenderCropToTexture2D(src, PortraitImageProcessor.HalfBodyWidth, PortraitImageProcessor.HalfBodyHeight, PortraitCropParams.DefaultHalfBody());
                Assert.AreEqual(240, half.width);
                Assert.AreEqual(240, half.height);
                Assert.Greater(half.GetPixel(20, 220).r, 0.8f);
                Assert.Greater(half.GetPixel(220, 220).g, 0.8f);
                Assert.Greater(half.GetPixel(20, 20).b, 0.8f);

                avatar = PortraitImageProcessor.RenderCropToTexture2D(src, PortraitImageProcessor.AvatarWidth, PortraitImageProcessor.AvatarHeight, PortraitCropParams.DefaultAvatar());
                Assert.AreEqual(64, avatar.width);
                Assert.AreEqual(80, avatar.height);

                crit = PortraitImageProcessor.RenderCropToTexture2D(src, PortraitImageProcessor.CriticalWidth, PortraitImageProcessor.CriticalHeight, PortraitCropParams.DefaultCritical());
                Assert.AreEqual(512, crit.width);
                Assert.AreEqual(512, crit.height);

                var flipCrop = PortraitCropParams.DefaultHalfBody();
                flipCrop.flipX = true;
                flippedHalf = PortraitImageProcessor.RenderCropToTexture2D(src, 240, 240, flipCrop);
                // 翻转后左上角应为绿色
                Assert.Greater(flippedHalf.GetPixel(20, 220).g, 0.8f);
                Assert.Less(flippedHalf.GetPixel(20, 220).r, 0.2f);
            }
            finally
            {
                PortraitImageProcessor.DestroyTemp(src);
                PortraitImageProcessor.DestroyTemp(half);
                PortraitImageProcessor.DestroyTemp(avatar);
                PortraitImageProcessor.DestroyTemp(crit);
                PortraitImageProcessor.DestroyTemp(flippedHalf);
            }
        }

        [Test]
        public void UpsertAndRemoveFaceConfigMaintainsCompactRanges()
        {
            var data = new GameCustomEdit.HeadEditData();

            GameCustomEdit.UpsertFaceConfigId(data, 50000, GameCustomEdit.HeadSexType.Male);
            GameCustomEdit.UpsertFaceConfigId(data, 50001, GameCustomEdit.HeadSexType.Male);
            GameCustomEdit.UpsertFaceConfigId(data, 50002, GameCustomEdit.HeadSexType.Male);
            Assert.AreEqual(1, data.HeadIdRanges.Count);
            Assert.AreEqual(50000, data.HeadIdRanges[0].startId);
            Assert.AreEqual(50002, data.HeadIdRanges[0].endId);

            // 中间 50001 切换为女性 -> 男性拆成两段 + 新增女性一段
            GameCustomEdit.UpsertFaceConfigId(data, 50001, GameCustomEdit.HeadSexType.Female);
            Assert.AreEqual(3, data.HeadIdRanges.Count);
            Assert.IsTrue(data.HeadIdRanges.Exists(r => r.sexType == GameCustomEdit.HeadSexType.Male && r.startId == 50000 && r.endId == 50000));
            Assert.IsTrue(data.HeadIdRanges.Exists(r => r.sexType == GameCustomEdit.HeadSexType.Male && r.startId == 50002 && r.endId == 50002));
            Assert.IsTrue(data.HeadIdRanges.Exists(r => r.sexType == GameCustomEdit.HeadSexType.Female && r.startId == 50001 && r.endId == 50001));

            // 50001 改回男性 -> 三段合并回一段
            GameCustomEdit.UpsertFaceConfigId(data, 50001, GameCustomEdit.HeadSexType.Male);
            Assert.AreEqual(1, data.HeadIdRanges.Count);
            Assert.AreEqual(50000, data.HeadIdRanges[0].startId);
            Assert.AreEqual(50002, data.HeadIdRanges[0].endId);

            // 删除中间 ID 拆分两段
            Assert.IsTrue(GameCustomEdit.RemoveFaceConfigId(data, 50001));
            Assert.AreEqual(2, data.HeadIdRanges.Count);

            // 删除其余 ID 清空
            Assert.IsTrue(GameCustomEdit.RemoveFaceConfigId(data, 50000));
            Assert.IsTrue(GameCustomEdit.RemoveFaceConfigId(data, 50002));
            Assert.AreEqual(0, data.HeadIdRanges.Count);
            Assert.IsFalse(GameCustomEdit.RemoveFaceConfigId(data, 50002));
        }

        [Test]
        public void SaveAndDeleteCustomPortraitPersistsFilesAndFaceConfig()
        {
            var edit = GameCustomEdit.Instance;
            byte[] dummyPng = CreateTinyPng(Color.cyan);

            int firstId = edit.AllocateNextCustomFaceId(tempRoot);
            Assert.GreaterOrEqual(firstId, GameCustomEdit.CustomFaceStartId);

            edit.SaveCustomPortrait(firstId, GameCustomEdit.HeadSexType.Female, dummyPng, dummyPng, dummyPng, tempRoot);

            Assert.IsTrue(System.IO.File.Exists(edit.GetCustomFaceHalfBodyPath(firstId, tempRoot)));
            Assert.IsTrue(System.IO.File.Exists(edit.GetCustomFaceAvatarPath(firstId, tempRoot)));
            Assert.IsTrue(System.IO.File.Exists(edit.GetCustomCriticalImagePath(firstId, tempRoot)));
            Assert.IsTrue(System.IO.File.Exists(edit.GetCustomFaceConfigPath(tempRoot)));

            var entries = edit.GetCustomFaceEntries(tempRoot);
            Assert.AreEqual(1, entries.Count);
            Assert.AreEqual(firstId, entries[0].headId);
            Assert.AreEqual(GameCustomEdit.HeadSexType.Female, entries[0].sexType);

            int secondId = edit.AllocateNextCustomFaceId(tempRoot);
            Assert.AreEqual(firstId + 1, secondId);

            Assert.IsTrue(edit.DeleteCustomPortrait(firstId, tempRoot));
            Assert.IsFalse(System.IO.File.Exists(edit.GetCustomFaceHalfBodyPath(firstId, tempRoot)));
            Assert.IsFalse(System.IO.File.Exists(edit.GetCustomFaceAvatarPath(firstId, tempRoot)));
            Assert.IsFalse(System.IO.File.Exists(edit.GetCustomCriticalImagePath(firstId, tempRoot)));
            Assert.AreEqual(0, edit.GetCustomFaceEntries(tempRoot).Count);
        }

        [Test]
        public void CustomEditPathResolutionAndAssetStoreInvalidation()
        {
            string faceDir = tempRoot + "/Assets/Face";
            string critDir = tempRoot + "/Assets/CriticalImage";
            System.IO.Directory.CreateDirectory(faceDir);
            System.IO.Directory.CreateDirectory(critDir);

            string faceFile = faceDir + "/50123_1.png";
            string critFile = critDir + "/50123.png";
            System.IO.File.WriteAllBytes(faceFile, CreateTinyPng(Color.magenta));
            System.IO.File.WriteAllBytes(critFile, CreateTinyPng(Color.yellow));

            string foundFace = Path.FindFile("Assets/Face/50123_1.png");
            string foundCrit = Path.FindFile("Assets/CriticalImage/50123.png");
            Assert.AreEqual(faceFile, foundFace);
            Assert.AreEqual(critFile, foundCrit);

            Texture2D fakeTex = new Texture2D(4, 4);
            try
            {
                AssetStore.Instance.StoreAsset(faceFile, fakeTex);
                Assert.IsNotNull(AssetStore.Instance.GetAsset(faceFile));
                int removed = AssetStore.Instance.RemoveAssetsMatching(k => k == faceFile);
                Assert.AreEqual(1, removed);
                Assert.IsNull(AssetStore.Instance.GetAsset(faceFile));
            }
            finally
            {
                PortraitImageProcessor.DestroyTemp(fakeTex);
            }
        }

        [Test]
        public void PortraitEditorWindowCanBuildAndSwitchTabsInHeadlessMode()
        {
            var canvasGo = new GameObject("TestCanvas", typeof(RectTransform), typeof(Canvas));
            try
            {
                var editor = UIPortraitEditor.Create((RectTransform)canvasGo.transform);
                Assert.IsNotNull(editor);
                Assert.AreEqual(UIPortraitEditor.EditTab.HalfBody, editor.CurrentTab);

                editor.SwitchTab(UIPortraitEditor.EditTab.Avatar);
                Assert.AreEqual(UIPortraitEditor.EditTab.Avatar, editor.CurrentTab);

                editor.SwitchTab(UIPortraitEditor.EditTab.Critical);
                Assert.AreEqual(UIPortraitEditor.EditTab.Critical, editor.CurrentTab);

                Assert.IsTrue(editor.SyncCriticalFromHalfBody);
                editor.Close();
                Assert.IsFalse(editor.IsOpen);

                PortraitImageProcessor.DestroyTemp(editor.gameObject);
            }
            finally
            {
                PortraitImageProcessor.DestroyTemp(canvasGo);
            }
        }

        [Test]
        public void RenderCropFromLargeTextureIsFastAndAccurate()
        {
            const int size = 1024;
            Texture2D src = new Texture2D(size, size, TextureFormat.RGBA32, false);
            Color32[] pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                bool top = y >= size / 2;
                int row = y * size;
                for (int x = 0; x < size; x++)
                {
                    bool right = x >= size / 2;
                    Color32 col;
                    if (top)
                        col = right ? new Color32(0, 255, 0, 255) : new Color32(255, 0, 0, 255);
                    else
                        col = right ? new Color32(255, 255, 0, 255) : new Color32(0, 0, 255, 255);
                    pixels[row + x] = col;
                }
            }
            src.SetPixels32(pixels);
            src.Apply(false, false);

            Texture2D half = null;
            Texture2D avatar = null;
            Texture2D crit = null;
            try
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                half = PortraitImageProcessor.RenderCropToTexture2D(src, PortraitImageProcessor.HalfBodyWidth, PortraitImageProcessor.HalfBodyHeight, PortraitCropParams.DefaultHalfBody());
                avatar = PortraitImageProcessor.RenderCropToTexture2D(src, PortraitImageProcessor.AvatarWidth, PortraitImageProcessor.AvatarHeight, PortraitCropParams.DefaultAvatar());
                crit = PortraitImageProcessor.RenderCropToTexture2D(src, PortraitImageProcessor.CriticalWidth, PortraitImageProcessor.CriticalHeight, PortraitCropParams.DefaultCritical());
                sw.Stop();

                Assert.AreEqual(240, half.width);
                Assert.AreEqual(240, half.height);
                Assert.AreEqual(64, avatar.width);
                Assert.AreEqual(80, avatar.height);
                Assert.AreEqual(512, crit.width);
                Assert.AreEqual(512, crit.height);

                Assert.Greater(crit.GetPixel(40, 470).r, 0.8f);
                Assert.Greater(crit.GetPixel(470, 470).g, 0.8f);
                Assert.Greater(crit.GetPixel(40, 40).b, 0.8f);
                Assert.Greater(crit.GetPixel(470, 40).r, 0.8f);
                Assert.Greater(crit.GetPixel(470, 40).g, 0.8f);

                Assert.Less(sw.ElapsedMilliseconds, 2000L, $"Large portrait crop export too slow: {sw.ElapsedMilliseconds}ms");
            }
            finally
            {
                PortraitImageProcessor.DestroyTemp(src);
                PortraitImageProcessor.DestroyTemp(half);
                PortraitImageProcessor.DestroyTemp(avatar);
                PortraitImageProcessor.DestroyTemp(crit);
            }
        }

        [Test]
        public void DeleteCustomPortraitRemovesAllImageExtensionsAndOrphanFiles()
        {
            var edit = GameCustomEdit.Instance;
            string faceDir = tempRoot + "/Assets/Face";
            string critDir = tempRoot + "/Assets/CriticalImage";
            System.IO.Directory.CreateDirectory(faceDir);
            System.IO.Directory.CreateDirectory(critDir);

            const int orphanId = 50555;
            byte[] dummy = CreateTinyPng(Color.red);

            string f1Png = $"{faceDir}/{orphanId}_1.png";
            string f1Jpg = $"{faceDir}/{orphanId}_1.jpg";
            string f2Jpeg = $"{faceDir}/{orphanId}_2.jpeg";
            string critJpg = $"{critDir}/{orphanId}.jpg";

            System.IO.File.WriteAllBytes(f1Png, dummy);
            System.IO.File.WriteAllBytes(f1Jpg, dummy);
            System.IO.File.WriteAllBytes(f2Jpeg, dummy);
            System.IO.File.WriteAllBytes(critJpg, dummy);

            Assert.IsTrue(edit.IsCustomFace(orphanId, tempRoot));
            var entries = edit.GetCustomFaceEntries(tempRoot);
            Assert.IsTrue(entries.Exists(e => e.headId == orphanId && e.sexType == GameCustomEdit.HeadSexType.Custom));

            Assert.IsTrue(edit.DeleteCustomPortrait(orphanId, tempRoot));
            Assert.IsFalse(System.IO.File.Exists(f1Png));
            Assert.IsFalse(System.IO.File.Exists(f1Jpg));
            Assert.IsFalse(System.IO.File.Exists(f2Jpeg));
            Assert.IsFalse(System.IO.File.Exists(critJpg));
            Assert.IsFalse(edit.IsCustomFace(orphanId, tempRoot));
            Assert.IsFalse(edit.GetCustomFaceEntries(tempRoot).Exists(e => e.headId == orphanId));
        }

        private static byte[] CreateTinyPng(Color color)
        {
            Texture2D tex = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            try
            {
                Color[] pixels = new Color[16];
                for (int i = 0; i < pixels.Length; i++) pixels[i] = color;
                tex.SetPixels(pixels);
                tex.Apply(false, false);
                return ImageConversion.EncodeToPNG(tex);
            }
            finally
            {
                PortraitImageProcessor.DestroyTemp(tex);
            }
        }
    }
}
