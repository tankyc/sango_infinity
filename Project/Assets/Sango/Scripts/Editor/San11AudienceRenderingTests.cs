using System.Threading;
using NUnit.Framework;
using Sango.Core;
using Sango.Core.San11;
using UnityEngine;

namespace Sango.Tests.EditMode
{
    public sealed class San11AudienceRenderingTests
    {
        ScenarioAddon library;
        string resources;

        [OneTimeSetUp]
        public void Load()
        {
            if (string.IsNullOrEmpty(Sango.Path.ContentRootPath)) Sango.Path.Init();
            library = new ScenarioAddon();
            library.Load(Sango.Path.ContentRootPath + "/Data/PersonLibrary.json");
            resources = Sango.Path.FindFileExact("Assets/san11pkres.bin");
            Assert.IsNotEmpty(resources);
        }

        [Test]
        public void AudienceUsesTheFanOnlyOnBodyThreeAndRobesOnlyForGenericEmperors()
        {
            San11Actor Create(int id) => new San11Actor(resources,
                new Look(library.PersonLibrary.Get(id), false, 0, audience: true), false, 0,
                CancellationToken.None, audience: true);
            var strategist = Create(290);
            Assert.AreEqual(strategist.BodyPartCount + 1, strategist.Parts.Count);
            Assert.Greater(strategist.Parts[strategist.BodyPartCount].Triangles.Count, 0);
            Assert.That(strategist.FacePart, Is.InRange(0, strategist.BodyPartCount - 1));
            var envoy = Create(396);
            Assert.AreEqual(envoy.BodyPartCount, envoy.Parts.Count);
            Assert.AreEqual(-1, Look.AudienceRobe(new[] { -1, 73, 128 }, true, 0));
            Assert.AreEqual(-1, Look.AudienceRobe(new[] { 74, 127 }, false, 0));
            Assert.AreEqual(66, Look.AudienceRobe(new[] { 73, 74 }, true, 0));
            Assert.AreEqual(67, Look.AudienceRobe(new[] { 127, 128 }, true, 1));
        }

        [Test]
        public void OnlyIdleUsesTheRegistrationPhase()
        {
            Assert.AreEqual(1, San11Renderer.Registration(2));
            Assert.AreEqual(2, San11Renderer.Registration(1));
            Assert.AreEqual(0, San11Renderer.AudienceFrame(51, 0, 90, 0));
            Assert.AreEqual(20, San11Renderer.AudienceFrame(51, 0, 90, 2));
            Assert.AreEqual(5, San11Renderer.AudienceFrame(51, 1.25f, 90, 2));
            Assert.AreEqual(0, San11Renderer.AudienceFrame(91, 0, 90, 2));
            Assert.AreEqual(89, San11Renderer.AudienceFrame(91, 2, 90, 2));
        }

        [TestCase(false, 242, 203, -1355)]
        [TestCase(true, 243, 253, -1505)]
        public void BraziersUseOriginalLayersAndMatchingSamplingData(bool council, int effect, int x, int z)
        {
            var fire = new San11AudienceFire(resources, CancellationToken.None, council);
            Assert.AreEqual(effect, fire.Id);
            var layers = fire.Bank.Definitions[effect];
            Assert.AreEqual(18, layers.Count);
            Assert.AreEqual(new Vector3(-x, 132, z), layers[4].Particles[0].Origin);
            Assert.AreEqual(new Vector3( x, 132, z), layers[13].Particles[0].Origin);
            Assert.That(layers[0].Particles[0].Life, Is.InRange(1f, 1.2f));
            Assert.AreEqual(1f, San11Effects.Variation(1.1f, .1f, 0), 1e-6f);
            Assert.AreEqual(1.2f, San11Effects.Variation(1.1f, .1f, 1), 1e-6f);
            var recording = Resources.Load<TextAsset>("San11Duel/Duel" + effect);
            Assert.IsTrue(recording);
            var header = recording.GetData<uint>();
            Assert.AreEqual(effect, header[1]);
            Assert.AreEqual(fire.Bank.Entries[effect].length, header[2]);
            Assert.AreEqual(60, header[5]);
            Assert.AreEqual(fire.Bank.Entries[effect].tag, header[6]);
            using var samples = new San11DuelEffects(fire.Bank);
            Assert.IsTrue(samples.Append(effect, 599f / 60, Vector3.zero,
                Quaternion.identity, Quaternion.identity, out bool finished));
            Assert.IsFalse(finished);
        }

        [Test]
        public void AudienceReadsTheIndependentWkmdColorStreamInBgraOrder()
        {
            using var archive = new San11Archive(resources);
            var part = new San11Part(archive.Read(982, "WKMD0010"), archive.Read(1898, "WFTX0010"),
                57, vertexColors: true);
            Assert.AreEqual(part.Positions.Count, part.Colors.Count);
            Assert.Contains(new Color32(191,191,191,255), part.Colors);
            Assert.Contains(new Color32(27,11,7,255), part.Colors);
        }

        [Test]
        public void ShadowAndPaintUseTheOriginalPixelOrder()
        {
            var fire = new San11AudienceFire(resources, CancellationToken.None);
            Assert.AreEqual(128 * 128, fire.FootShadow.Length);
            int alpha = 0;
            foreach (var pixel in fire.FootShadow) alpha = Mathf.Max(pixel.a, alpha);
            Assert.AreEqual(61, alpha);
            Assert.AreEqual(new Color32(174,174,169,255), fire.Paint[64 * 128]);
            Assert.AreEqual(new Color32(255,255,255,255), fire.Paint[64 * 128 + 127]);
        }

        [Test]
        public void CouncilUsesIndependentCameraAndRendersFireOverBlackout()
        {
            using var renderer = new San11Renderer(false, 512);
            renderer.Resize(512, 384);
            renderer.SetAudienceFire(new San11AudienceFire(resources, CancellationToken.None, true));
            Assert.AreEqual(San11Renderer.CouncilEye, renderer.StageCamera.transform.position);
            Assert.AreEqual(40, renderer.StageCamera.fieldOfView, .001);
            Assert.AreEqual(4f/3f, renderer.StageCamera.aspect, .001);
            renderer.DrawAudience(1, -1, null, null, 1);
            var prior = RenderTexture.active;
            var pixels = new Texture2D(512, 384, TextureFormat.RGBA32, false);
            try
            {
                RenderTexture.active = renderer.Target;
                pixels.ReadPixels(new Rect(0, 0, 512, 384), 0, 0);
                var data = pixels.GetPixels32();
                Assert.AreEqual(new Color32(0,0,0,255), data[0]);
                int lit = 0;
                foreach (var pixel in data)
                    if (pixel.r > 16) lit++;
                Assert.That(lit, Is.InRange(10, 10000));
            }
            finally
            {
                RenderTexture.active = prior;
                UnityEngine.Object.DestroyImmediate(pixels);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HallDrawsOfficersWithFanAndProjectedShadows(bool council)
        {
            using var renderer = new San11Renderer(false, 1024);
            renderer.Resize(1024, 768);
            var officers = council ? new[] { 344, 0, 0, 290, 255, 396, 99, 330, 321 }
                                   : new[] { 344, 255, 290 };
            var commands = new int[officers.Length];
            for (int i = 0; i < officers.Length; i++)
            {
                if (officers[i] == 0) continue;
                commands[i] = 51;
                var look = new Look(library.PersonLibrary.Get(officers[i]), false, 0, audience: true);
                var actor = new San11Actor(resources, look, false, 0, CancellationToken.None, audience: true);
                renderer.SetAudience(i, actor);
            }
            renderer.SetAudienceFire(new San11AudienceFire(resources, CancellationToken.None, council));
            renderer.DrawAudience(1, -1, commands, new float[commands.Length]);
            var prior = RenderTexture.active;
            var copy = new Texture2D(1024, 768, TextureFormat.RGBA32, false);
            try
            {
                RenderTexture.active = renderer.Target;
                copy.ReadPixels(new Rect(0, 0, 1024, 768), 0, 0);
                var pixels = copy.GetPixels32();
                using var archive = new San11Archive(resources);
                var hall = archive.Read(council ? 2 : 1, "WFTX0010").Pixels(out _, out _, -1);
                int opaque = 0, shadow = 0;
                Assert.AreEqual("Sango/San11AudienceSurface", renderer.AudienceMaterial.shader.name);
                for (int i = 0; i < pixels.Length; i++)
                {
                    var p = pixels[i];
                    if (p.a == 255) opaque++;
                    if (p.a > 15 && p.a < 125 && p.r == 0 && p.g == 0 && p.b == 0) shadow++;
                    int offset = (767 - i / 1024) * 1024 + i % 1024;
                    Color result = (Color)p + (Color)hall[offset] * (1 - p.a / 255f);
                    result.a = 1;
                    pixels[i] = result;
                }
                copy.SetPixels32(pixels);
                string dir = System.IO.Path.Combine(Application.dataPath, "..", "..", "Temp");
                System.IO.Directory.CreateDirectory(dir);
                var file = council ? "San11-Council.png" : "San11-Audience-Fan.png";
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, file), copy.EncodeToPNG());
                Assert.Greater(opaque, 2000);
                Assert.Greater(shadow, 200);
            }
            finally
            {
                RenderTexture.active = prior;
                UnityEngine.Object.DestroyImmediate(copy);
            }
        }
    }
}
