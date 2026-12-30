using System.Linq;
using NUnit.Framework;
using Sango.Core;
using Sango.Core.San11;
using Sango.UI;
using UnityEngine;
using UnityEngine.UI;
using Obj = UnityEngine.Object;

namespace Sango.Tests.EditMode
{
    public sealed class SkillCutInTests
    {
        [OneTimeSetUp]
        public void SetUp()
        {
            if (string.IsNullOrEmpty(Sango.Path.ContentRootPath)) Sango.Path.Init();
        }

        [TestCase(9,0,131)]
        [TestCase(1009,0,151)]
        [TestCase(17,0,147)]
        [TestCase(538,1,171)]
        [TestCase(1538,1,171)]
        [TestCase(665,1,186)]
        [TestCase(127,0,189)]
        [TestCase(31,0,190)]
        [TestCase(2103,1,191)]
        [TestCase(2100,1,192)]
        [TestCase(130,1,192)]
        [TestCase(2399,0,189)]
        [TestCase(2400,1,170)]
        [TestCase(-1,0,170)]
        public void PortraitUsesFaceClass(int face, int sex, int file)
        {
            Assert.AreEqual(file,CriticalPortrait.File(face,sex));
        }

        [Test]
        public void DedicatedAndSharedFacesCoverAllPictures()
        {
            var files = Enumerable.Range(0,2400).Select(i => CriticalPortrait.File(i,0)).ToArray();
            CollectionAssert.AreEquivalent(Enumerable.Range(131,62),files.Distinct());
            Assert.AreEqual(334,files.Count(f => f==190));
            Assert.AreEqual(35,files.Count(f => f==191));
            Assert.AreEqual(68,files.Count(f => f==192));
        }

        [TestCase(131,96,2555)]
        [TestCase(192,96,2555)]
        [TestCase(121,122,2373)]
        [TestCase(122,104,2456)]
        [TestCase(123,144,12441)]
        [TestCase(126,118,5070)]
        [TestCase(127,120,2264)]
        public void SampledCutInUsesThePicturePage(int file, int duration, int quads)
        {
            var hud = new GameObject("Cut-in test",typeof(Canvas));
            try
            {
                using var fx = CameraParticles.CutIn(new EffectLibrary(),file,hud.GetComponent<Canvas>());
                var size = new Vector2(1280,720);
                Assert.AreEqual(duration,fx.Duration);
                int count = 0;
                bool picture = false, tail = false;
                for (int i=0; i<duration; ++i)
                {
                    fx.Build(i,size);
                    count += fx.Mesh.vertexCount/4;
                    if (i >= (file is 126 or 127 ? 60 : 90) && fx.Mesh.vertexCount > 0) tail = true;
                    if (file==126 && i==31)
                    {
                        // At Z=-27 the third quad is inserted after the head
                        // (4420A0), putting the alpha-blended ink after both lights.
                        var modes = fx.Mesh.uv2;
                        CollectionAssert.AreEqual(new[]{1f,1f,0f},new[]{modes[8].x,modes[12].x,modes[16].x});
                    }
                    foreach (var v in fx.Mesh.vertices)
                        if (!float.IsFinite(v.x) || !float.IsFinite(v.y)) Assert.Fail("Non-finite projection");
                    var uv = fx.Mesh.uv;
                    for (int j=0; j<uv.Length; j+=4)
                    {
                        if (uv[j].x<=.5f) continue;
                        picture = true;
                        Assert.Less(uv[j].x,uv[j+2].x);
                        Assert.Greater(uv[j].y,uv[j+2].y,"WFTX rows run from top to bottom");
                        if (file<131 && (uv[j+2].x>.75f || uv[j].y>.5f)) Assert.Fail("Caption crossed its WFTX region");
                    }
                }
                Assert.IsTrue(picture);
                Assert.IsTrue(tail,"The effect must outlive the command wait");
                Assert.AreEqual(quads,count);
                fx.Build(duration,size);
                Assert.Zero(fx.Mesh.vertexCount);
            }
            finally { Obj.DestroyImmediate(hud); }
        }

        [TestCase(131,49)]
        [TestCase(121,26)]
        [TestCase(122,26)]
        [TestCase(123,26)]
        [TestCase(126,45)]
        [TestCase(127,45)]
        [TestCase(79,31)]
        public void WideScreenPreservesCameraScaleAndCoversTheCorners(int file, int tick)
        {
            var hud = new GameObject("Cut-in camera",typeof(Canvas));
            try
            {
                var canvas = hud.GetComponent<Canvas>();
                var bank = new EffectLibrary();
                using var fx = file == 79 ? CameraParticles.SchemeCritical(bank,canvas) :
                    CameraParticles.CutIn(bank,file,canvas);
                fx.Build(tick,new Vector2(1920,1080));
                var normal = fx.Mesh.vertices;
                fx.Build(tick,new Vector2(2560,1080));
                CollectionAssert.AreEqual(normal,fx.Mesh.vertices);
                var colors = fx.Mesh.colors32;
                var modes = fx.Mesh.uv2;
                int mask = System.Array.FindIndex(colors,c=>c.r==29 && c.g==29 && c.b==27);
                Assert.GreaterOrEqual(mask,0);
                Assert.Zero(modes[mask].x);
                Assert.Less(normal[mask].x,-1280);
                Assert.Less(normal[mask].y,-540);
                Assert.Greater(normal[mask+2].x,1280);
                Assert.Greater(normal[mask+2].y,540);
                if (file==79)
                {
                    Assert.True(modes.Any(m=>m.y<.8f));
                    Assert.True(modes.Any(m=>m.y>1.2f));
                }
            }
            finally { Obj.DestroyImmediate(hud); }
        }

        [Test]
        public void PortraitAndSchemeFramesRenderOnTheNestedCanvas()
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("Requires graphics device");
            var camera = new GameObject("Cut-in camera",typeof(Camera)).GetComponent<Camera>();
            var hud = new GameObject("HUD",typeof(Canvas)).GetComponent<Canvas>();
            var window = new GameObject("Cut-in window",typeof(Canvas)).GetComponent<Canvas>();
            var previous = RenderTexture.active;
            var target = RenderTexture.GetTemporary(640,360,24,RenderTextureFormat.ARGB32);
            var tex = new Texture2D(640,360,TextureFormat.RGBA32,false);
            try
            {
                camera.enabled = false;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.black;
                camera.cullingMask = 1<<LayerMask.NameToLayer("UI");
                camera.orthographic = true;
                camera.nearClipPlane = -10;
                camera.farClipPlane = 10;
                camera.targetTexture = target;
                hud.renderMode = RenderMode.ScreenSpaceCamera;
                hud.worldCamera = camera;
                hud.planeDistance = 1;
                var rect = (RectTransform)window.transform;
                rect.SetParent(hud.transform,false);
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = rect.offsetMax = Vector2.zero;
                window.overrideSorting = true;
                window.sortingLayerName = "Pop";
                window.sortingOrder = 500;
                var bank = new EffectLibrary();
                Color32[] Capture(int file, int tick)
                {
                    using var fx = file == 79 ? CameraParticles.SchemeCritical(bank,hud) :
                        CameraParticles.CutIn(bank,file,window);
                    Canvas.ForceUpdateCanvases();
                    fx.Draw(tick);
                    Canvas.ForceUpdateCanvases();
                    camera.Render();
                    RenderTexture.active = target;
                    tex.ReadPixels(new Rect(0,0,640,360),0,0);
                    if (camera.backgroundColor == Color.black)
                        System.IO.File.WriteAllBytes($"Temp/CutIn-{file}-{tick}.png",tex.EncodeToPNG());
                    var pixels = tex.GetPixels32();
                    Assert.Greater(pixels.Count(p=>p.r+p.g+p.b>24),100,file.ToString());
                    return pixels;
                }
                // Same 115 particle data, different 32nd page.
                Assert.IsFalse(Capture(131,49).SequenceEqual(Capture(147,49)));
                var flame = Capture(122,26);
                Assert.IsFalse(Capture(121,26).SequenceEqual(flame));
                Assert.IsFalse(Capture(123,26).SequenceEqual(flame));
                Assert.IsFalse(Capture(126,29).SequenceEqual(Capture(127,29)));
                Assert.IsFalse(Capture(126,45).SequenceEqual(Capture(127,45)));
                var critical = Capture(79,31);
                Assert.Greater(critical.Count(p=>p.r+p.g+p.b>180),1000);

                // Match window_game's order. The cut-in should dim a light map
                // without tinting or covering the HUD, even under the Pop window.
                camera.backgroundColor = Color.white;
                var overlay = new GameObject("Game window",typeof(Canvas)).GetComponent<Canvas>();
                var layerRect = (RectTransform)overlay.transform;
                layerRect.SetParent(hud.transform,false);
                layerRect.anchorMin = Vector2.zero;
                layerRect.anchorMax = Vector2.one;
                layerRect.offsetMin = layerRect.offsetMax = Vector2.zero;
                overlay.gameObject.layer = LayerMask.NameToLayer("UI");
                overlay.overrideSorting = true;
                overlay.sortingLayerName = "Normal";
                overlay.sortingOrder = -50;
                var marker = new GameObject("HUD marker",typeof(Image)).GetComponent<Image>();
                marker.gameObject.layer = overlay.gameObject.layer;
                marker.transform.SetParent(overlay.transform,false);
                marker.rectTransform.sizeDelta = new Vector2(48,48);
                marker.color = Color.green;
                var composite = Capture(131,49);
                var center = composite[180*640+320];
                Assert.Greater(center.g,245);
                Assert.Less(center.r+center.b,10);
                Assert.That((int)composite[0].r,Is.InRange(60,160));
            }
            finally
            {
                RenderTexture.active = previous;
                camera.targetTexture = null;
                Obj.DestroyImmediate(hud.gameObject);
                Obj.DestroyImmediate(camera.gameObject);
                Obj.DestroyImmediate(tex);
                RenderTexture.ReleaseTemporary(target);
            }
        }

        [Test]
        public void PreparedCriticalMatchesDirectPlaybackAcrossReopen()
        {
            var hud = new GameObject("Critical replay", typeof(Canvas));
            try
            {
                var canvas = hud.GetComponent<Canvas>();
                using var effects = new Sango.Render.SchemeEffects();
                while (effects.PrepareStep()) { }
                using var direct = CameraParticles.SchemeCritical(new EffectLibrary(), canvas);
                foreach (int tick in new[] { 0, 31, 71 })
                {
                    using var prepared = effects.OpenCritical(canvas);
                    var size = new Vector2(1280,720);
                    direct.Build(tick,size);
                    prepared.Build(tick,size);
                    Assert.AreEqual(direct.Duration,prepared.Duration);
                    CollectionAssert.AreEqual(direct.Mesh.vertices,prepared.Mesh.vertices);
                    CollectionAssert.AreEqual(direct.Mesh.uv,prepared.Mesh.uv);
                    CollectionAssert.AreEqual(direct.Mesh.colors32,prepared.Mesh.colors32);
                }
            }
            finally { Obj.DestroyImmediate(hud); }
        }

        [Test]
        public void SchemeCriticalCoversTheScreenAtDifferentAspectRatios()
        {
            var hud = new GameObject("Scheme camera",typeof(Canvas));
            try
            {
                using var effects = new Sango.Render.SchemeEffects();
                using var fx = effects.OpenCritical(hud.GetComponent<Canvas>());
                Assert.NotNull(fx);
                Assert.AreEqual(72,fx.Duration);
                foreach (var size in new[] { new Vector2(1024,768),new Vector2(1280,720),new Vector2(2560,1080) })
                {
                    fx.Build(31,size);
                    var box = fx.Mesh.bounds;
                    Assert.Less(box.min.x,-size.x/2);
                    Assert.Greater(box.max.x,size.x/2);
                    Assert.Less(box.min.y,-size.y/2);
                    Assert.Greater(box.max.y,size.y/2);
                }
            }
            finally { Obj.DestroyImmediate(hud); }
        }

        [Test]
        public void ReopenReplacesTheEffectAndMissingLeaderClosesIt()
        {
            var go = new GameObject("Cut-in",typeof(Canvas),typeof(UISkillCrit));
            try
            {
                var window = go.GetComponent<UISkillCrit>();
                var troop = new Troop { Leader = new Person { headIconID=17 } };
                window.Open(troop);
                UISkillCrit.Sample(.8f);
                Assert.IsTrue(go.transform.Find("Cut-in 147"));
                Assert.AreEqual(96/60f,UISkillCrit.ParticleSeconds);
                window.Open(127);
                UISkillCrit.Sample(.4f);
                Assert.AreEqual(1,go.transform.childCount);
                Assert.IsTrue(go.transform.Find("Cut-in 127"));
                Assert.AreEqual(120/60f,UISkillCrit.ParticleSeconds);
                window.Open(new Troop());
                UISkillCrit.Sample(.5f);
                Assert.IsFalse(window.IsOpen);
                Assert.Zero(UISkillCrit.ParticleSeconds);
                Assert.Zero(go.transform.childCount);
            }
            finally { Obj.DestroyImmediate(go); }
        }

        [TestCase(121,116)]
        [TestCase(122,117)]
        [TestCase(123,118)]
        public void FireTrapOpensByFlatNumberAndReleasesItsCanvas(int file, int effect)
        {
            var bank = new EffectLibrary();
            var flat = bank.Index.flats[file];
            Assert.AreEqual(effect,flat.effect);
            Assert.Zero(flat.row);
            Assert.AreEqual(3,bank.Index.effects[effect].group);
            var go = new GameObject("Fire caption",typeof(Canvas),typeof(UISkillCrit));
            try
            {
                var window = go.GetComponent<UISkillCrit>();
                window.Open(file);
                UISkillCrit.Sample(.75f);
                Assert.IsTrue(window.IsOpen);
                Assert.IsTrue(go.transform.Find("Cut-in " + file));
                Assert.Greater(UISkillCrit.ParticleSeconds,0);
                window.Open(effect);
                Assert.IsFalse(window.IsOpen);
                Assert.Zero(UISkillCrit.ParticleSeconds);
                Assert.Zero(go.transform.childCount);
            }
            finally { Obj.DestroyImmediate(go); }
        }

        [Test]
        public void CustomTextureIsBorrowedAndNeverDestroyedByTheWindow()
        {
            var go = new GameObject("Cut-in",typeof(Canvas),typeof(UISkillCrit));
            try
            {
                var window = go.GetComponent<UISkillCrit>();
                var picture = new GameObject("Picture",typeof(RawImage)).GetComponent<RawImage>();
                picture.transform.SetParent(go.transform,false);
                window.critImage = picture;
                var leader = new Person { headIconID=17, image="default.png" };
                var custom = UISkillCrit.CustomImage(leader);
                Assert.IsTrue(custom);
                window.Open(new Troop { Leader=leader });
                Assert.AreSame(custom,picture.texture);
                Assert.AreEqual(1,go.transform.childCount);
                window.Close();
                Assert.IsNull(picture.texture);
                Assert.IsTrue(custom);
            }
            finally { Obj.DestroyImmediate(go); }
        }
    }
}
