using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Sango.Core;
using Sango.Core.Debate;
using Sango.Core.Duel;
using Sango.Core.San11;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Sango.Tests.EditMode
{
    public class San11StageTests
    {
        ScenarioAddon library;

        [OneTimeSetUp]
        public void Load()
        {
            if (string.IsNullOrEmpty(Sango.Path.ContentRootPath)) Sango.Path.Init();
            library = new ScenarioAddon();
            library.Load(Sango.Path.ContentRootPath + "/Data/PersonLibrary.json");
        }

        static string RequireStage(bool duel)
        {
            string path = Sango.Path.FindFileExact("Assets/san11pkres.bin");
            Assert.IsNotEmpty(path, "Missing Assets/san11pkres.bin");
            Assert.IsTrue(System.IO.File.Exists(path), path);
            return path;
        }

        [Test]
        public void LibraryUsesOriginalIdPlusOneAndIndependentParts()
        {
            for (int id = 1; id <= 832; id++)
            {
                var entry = library.PersonLibrary.Get(id);
                Assert.AreEqual(id, entry.Id);
                Assert.AreEqual(8, entry.san11Model.parts.Length);
                Assert.GreaterOrEqual(new Look(entry, true, 0).Parts.Count, 10, $"Id {id}");
            }
            var mixed = library.PersonLibrary.Get(122);
            CollectionAssert.AreEqual(new[] { 11, 0, 121, 121, 112, 111, -1, -1 }, mixed.san11Model.parts);
            var person = Person.FormLib2(library.PersonLibrary.Get(396));
            person.Name = "改名测试";
            var look = new Look(person, true, 0);
            Assert.AreEqual(1083, look.Face);
            Assert.AreEqual(857, look.Parts[4]);
            Assert.AreNotSame(person.san11Model.parts, library.PersonLibrary.Get(396).san11Model.parts);
            Assert.AreEqual(3, library.PersonLibrary.Get(290).san11Model.skeleton);
        }

        [Test]
        public void ExistingSaveUsesLibraryIdAfterRename()
        {
            var edit = GameCustomEdit.Instance;
            var old = edit.CoreScenarioAddon;
            var property = typeof(GameCustomEdit).GetProperty(nameof(GameCustomEdit.CoreScenarioAddon));
            try
            {
                property.SetValue(edit, library);
                Person a = Person.FormLib(library.PersonLibrary.Get(396));
                Person b = Person.FormLib(library.PersonLibrary.Get(99));
                a.Name = b.Name = "同名武将";
                a.headIconID = b.headIconID = 99;
                Assert.IsNull(a.san11Model);
                Assert.AreEqual(1083, new Look(a, true, 0).Face);
                Assert.AreEqual(1085, new Look(b, true, 1).Face);
                a.EquippedWeaponId = 38;
                b.EquippedWeaponId = 37;
                Assert.AreEqual(1, new Look(a, true, 0).Weapon);
                Assert.AreEqual(2, new Look(b, true, 1).Weapon);
            }
            finally { property.SetValue(edit, old); }
        }

        [Test]
        public void MobileContentExtractsArchiveAndReleasesZip()
        {
            string dir = "Temp/San11-" + Guid.NewGuid().ToString("N");
            System.IO.Directory.CreateDirectory(dir);
            try
            {
                string path = dir + "/Content.zip";
                using (var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create))
                using (var output = zip.CreateEntry("Content/Assets/san11pkres.bin").Open())
                    output.WriteByte(42);
                float progress = 0;
                Sango.Platform.ExtractContentAndModZipFile(value => progress = value, dir);
                Assert.AreEqual(1f, progress);
                Assert.AreEqual(42, System.IO.File.ReadAllBytes(dir + "/Content/Assets/san11pkres.bin")[0]);
                Assert.IsFalse(System.IO.File.Exists(path));
            }
            finally { System.IO.Directory.Delete(dir, true); }
        }

        [Test]
        public void InvalidIndexIsRejectedAndFileReleased()
        {
            string path = System.IO.Path.GetTempFileName();
            try
            {
                using (var writer = new BinaryWriter(System.IO.File.Create(path)))
                {
                    writer.Write(0x4B4E494C); writer.Write(1); writer.Write(1); writer.Write(0);
                    writer.Write(24); writer.Write(1);
                }
                Assert.Throws<InvalidDataException>(() => new San11Archive(path));
            }
            finally { System.IO.File.Delete(path); }
        }

        [Test]
        public void MatchWindowsPauseWorldButKeepTheOverlayAndRestoreOnlyOnce()
        {
            var root = new GameObject("Camera test") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                var world = root.AddComponent<Camera>();
                var hud = new GameObject("HUD", typeof(Camera)).GetComponent<Camera>();
                hud.transform.SetParent(root.transform);
                var overlay = hud.GetUniversalAdditionalCameraData();
                overlay.renderType = CameraRenderType.Overlay;
                var map = world.GetUniversalAdditionalCameraData();
                map.cameraStack.Add(hud);
                var duel = root.AddComponent<MatchCameraScope>();
                var debate = hud.gameObject.AddComponent<MatchCameraScope>();
                duel.Acquire(world,hud);
                duel.Acquire(world,hud);
                Assert.IsFalse(world.enabled);
                var proxy = root.transform.Find("Match UI Base").GetComponent<Camera>();
                Assert.IsTrue(proxy.enabled && hud.enabled);
                Assert.AreEqual(0,proxy.cullingMask);
                Assert.Contains(hud,proxy.GetUniversalAdditionalCameraData().cameraStack);
                debate.Acquire(world,hud);
                duel.Release();
                Assert.IsFalse(world.enabled);
                debate.Release();
                Assert.IsTrue(world.enabled);
                Assert.IsTrue(proxy == null);
                Assert.AreEqual(CameraRenderType.Overlay, overlay.renderType);
                Assert.Contains(hud,map.cameraStack);
                world.enabled = false;
                duel.Acquire(world,hud);
                duel.Release();
                Assert.IsFalse(world.enabled);
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        [TestCase(true, 396, 99)]
        [TestCase(false, 290, 246)]
        [TestCase(true, 433, 425)]
        [TestCase(false, 1, 122)]
        public void RealArchiveRendersTwoMovingActors(bool duel, int a, int b)
        {
            string archive = RequireStage(duel);
            using var renderer = new San11Renderer(duel, 768);
            for (int side = 0; side < 2; side++)
            {
                int id = side == 0 ? a : b;
                var person = Person.FormLib2(library.PersonLibrary.Get(id));
                if (a == 433) person.EquippedWeaponId = side == 0 ? 38 : 36;
                var look = new Look(person, duel, side);
                var actor = Task.Run(() => new San11Actor(archive, look, duel, side, CancellationToken.None))
                    .GetAwaiter().GetResult();
                if (id == 396 || id == 99)
                    Assert.AreEqual(id == 396 ? 2947 : 3814, actor.Parts.Take(5).Sum(p => p.Triangles.Count / 3));
                if (duel) Assert.AreEqual(1497, actor.Mount.Triangles.Count / 3);
                renderer.Set(side, actor);
            }
            renderer.Draw(0);
            var idle = Capture(renderer.Target, $"San11-{a}");
            renderer.OutlinesEnabled = false;
            renderer.Draw(0);
            var bare = Capture(renderer.Target, $"San11-outline-off-{a}");
            renderer.OutlinesEnabled = true;
            // The same pose should gain a dark silhouette on both sides, while
            // most opaque texels keep their original shading.
            int width = renderer.Target.width;
            for (int side = 0; side < 2; side++)
            {
                int edge = 0, solid = 0, unchanged = 0;
                for (int row = 0; row < idle.Length; row += width)
                for (int x = side * width / 2; x < (side + 1) * width / 2; x++)
                {
                    Color32 p = idle[row + x], original = bare[row + x];
                    if (original.a == 0 && p.a > 20 && p.r < 5 && p.g < 5 && p.b < 5) edge++;
                    if (original.a != 255) continue;
                    solid++;
                    if (p.r == original.r && p.g == original.g && p.b == original.b) unchanged++;
                }
                Assert.Greater(edge, 50, $"Missing outline on side {side}");
                Assert.Greater(unchanged, solid * .8f, $"Outline covers the model on side {side}");
            }
            Light key = renderer.StageLight;
            Assert.AreEqual(LightType.Directional, key.type);
            Assert.AreEqual(0,key.cullingMask);
            Assert.AreEqual(duel ? "San11 Duel Light" : "San11 Debate Light",key.name);
            key.enabled = false;
            renderer.Draw(0);
            var unlit = Capture(renderer.Target, $"San11-{a}-ambient");
            Assert.Greater(idle.Where((p,i) => p.r > unlit[i].r + 3).Count(), 100);
            key.enabled = true;
            renderer.Play(0, Cue.Attack, 1);
            renderer.Play(1, Cue.Hit, 1);
            renderer.Draw(0.5f);
            var hit = Capture(renderer.Target, $"San11-{a}-hit");
            Assert.Greater(idle.Where((color, i) => color.a > 200 && i % 768 < 384).Count(), 2500);
            Assert.Greater(idle.Where((color, i) => color.a > 200 && i % 768 >= 384).Count(), 2500);
            Assert.Greater(idle.Where((color, i) => color.a != hit[i].a).Count(), 1000);
        }

        static Color32[] Capture(RenderTexture target, string name)
        {
            var old = RenderTexture.active;
            var tex = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
            try
            {
                RenderTexture.active = target;
                tex.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                System.IO.File.WriteAllBytes("Temp/" + name + ".png", tex.EncodeToPNG());
                return tex.GetPixels32();
            }
            finally
            {
                RenderTexture.active = old;
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        [UnityTest]
        public IEnumerator SwitchAndCloseRestoreBothCards()
        {
            RequireStage(true);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Mods/Content/Assets/UI/Prefab/window_duel.prefab");
            var root = UnityEngine.Object.Instantiate(prefab.transform.Find("CardArea").gameObject);
            try
            {
                var a = (RectTransform)root.transform.Find("CardLeft");
                var b = (RectTransform)root.transform.Find("CardRight");
                using (var stage = San11Stage.Open(a, b, true))
                {
                    Assert.NotNull(stage);
                    stage.SetPerson(0, library.PersonLibrary.Get(396));
                    stage.SetPerson(1, library.PersonLibrary.Get(99));
                    stage.SetPerson(0, library.PersonLibrary.Get(433));
                    double timeout = EditorApplication.timeSinceStartup + 10;
                    while (!stage.Ready)
                    {
                        Assert.Less(EditorApplication.timeSinceStartup, timeout);
                        yield return null;
                    }
                    stage.Tick(0.1f);
                    Assert.IsTrue(root.transform.Find("San11 stage").GetComponent<RawImage>().enabled);
                    stage.SetPerson(0, library.PersonLibrary.Get(122));
                    Assert.IsFalse(a.gameObject.activeSelf || b.gameObject.activeSelf);
                }
                Assert.IsTrue(a.gameObject.activeSelf && b.gameObject.activeSelf);
                Assert.IsTrue(a.GetComponent<Image>().enabled && b.GetComponent<Image>().enabled);
                Assert.IsNull(root.transform.Find("San11 stage"));
                yield return null;
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        [Test]
        public void AllOriginalPartAndFaceCombinationsDecode()
        {
            string archive = RequireStage(true);
            var seen = new System.Collections.Generic.HashSet<int>();
            using var source = new San11Archive(archive);
            for (int id = 1; id <= 832; id++)
            {
                var look = new Look(library.PersonLibrary.Get(id), true, 0);
                if (seen.Add(look.Face))
                    new FaceMotion(source.Read(look.Face, "TOD20053"), source.Read(841, "PAC02_00M400"));
                for (int j = 0; j < look.Parts.Count; j += 2)
                {
                    int mesh = look.Parts[j], tex = look.Parts[j + 1];
                    if (seen.Add(mesh * 10000 + tex))
                        new San11Part(source.Read(mesh, "WKMD0010"), source.Read(tex, "WFTX0010"), 57);
                }
            }
        }

        [UnityTest]
        public IEnumerator DuelPrefabShowsStage() => RenderWindow(true);

        [Test]
        public void HorsesRunAbreastAfterTheApproach()
        {
            Vector3 Heading(int side,bool charge,Cue cue) =>
                San11Renderer.DuelRotation(side,charge,cue,.4f) * Vector3.forward;
            Assert.Greater(Vector3.Dot(Heading(0,true,Cue.Charge),Vector3.right),.999f);
            Assert.Greater(Vector3.Dot(Heading(1,true,Cue.Charge),Vector3.left),.999f);
            foreach (var cue in new[] { Cue.Idle, Cue.Charge, Cue.StrikeA, Cue.Hit, Cue.Block, Cue.Peerless })
                for (int side=0;side<2;side++)
                    Assert.Greater(Vector3.Dot(Heading(side,false,cue),Vector3.left),.999f,$"{side} {cue}");
        }

        [TestCase(0, 19560)]
        [TestCase(1, 20000)]
        [TestCase(2, 20000)]
        public void DuelCameraAndSceneryLoopIndependently(int field, int span)
        {
            string archive = RequireStage(true);
            Camera lens;
            Light key;
            using (var renderer = new San11Renderer(true,768))
            {
                var scene = new San11Scenery(archive,true,CancellationToken.None,field);
                renderer.Install(scene);
                lens = renderer.StageCamera;
                key = renderer.StageLight;
                Assert.IsTrue(lens && !lens.orthographic && !lens.enabled);
                Assert.AreSame(renderer.Target,lens.targetTexture);
                Assert.AreEqual(0,lens.cullingMask);
                Assert.AreEqual(span,renderer.GroundSpan);
                renderer.Draw(0);
                Vector3 initial = lens.transform.position;
                // Exclude all character and effect animation from the pixel comparison.
                var start = Capture(renderer.Target,"San11-track-start" + field);
                renderer.Draw(.5f);
                var moving = Capture(renderer.Target,"San11-track-moving" + field);
                Assert.AreEqual(initial,lens.transform.position);
                Assert.Greater(start.Where((p,i) => p.r != moving[i].r).Count(), start.Length / 5);
                float halfPeriod = span * .5f / San11Renderer.RideSpeed;
                renderer.Draw(halfPeriod - .5f - .01f);
                Assert.Greater(renderer.GroundOffset,0);
                var before = Capture(renderer.Target,"San11-track-before" + field);
                renderer.Draw(.02f);
                Assert.Less(renderer.GroundOffset,0);
                var after = Capture(renderer.Target,"San11-track-after" + field);
                Assert.Less(before.Where((p,i) => Mathf.Abs(p.r - after[i].r) > 60).Count(), start.Length / 5);
                renderer.Draw(halfPeriod - .01f);
                Assert.AreEqual(0,renderer.GroundOffset,.01f);
                var loop = Capture(renderer.Target,"San11-track-loop" + field);
                Assert.Less(start.Where((p,i) => Mathf.Abs(p.r - loop[i].r) > 4).Count(), start.Length / 100);

                renderer.Play(0,Cue.Charge,3);
                renderer.Draw(.5f);
                Assert.Greater(lens.transform.position.z,8000);
                Assert.AreEqual(0,renderer.GroundOffset,.01f);
                renderer.Draw(1.85f);
                Assert.AreEqual(San11Renderer.RideSpeed * (2.35f-San11Camera.ChargeEnd),renderer.GroundOffset,.02f);
                for (int side=0; side<2; side++)
                {
                    renderer.Play(side,Cue.StrikeA,.72f);
                    renderer.Draw(.6f);
                    Assert.AreEqual(initial,lens.transform.position);
                    Assert.AreEqual(scene.Camera.Eye,lens.transform.position);
                    Assert.Greater(Vector3.Dot(lens.transform.forward,
                        (scene.Camera.Target - scene.Camera.Eye).normalized),.9999f);
                    renderer.Play(1-side,Cue.StrikeB,.72f);
                    renderer.Draw(.5f);
                    Assert.AreEqual(0,scene.Camera.Slot);
                    renderer.Arrange(2 + side);
                    renderer.Draw(1);
                    Assert.AreEqual(side == 0 ? 5 : 8,scene.Camera.Slot);
                    Assert.Greater(Vector3.Distance(initial,lens.transform.position),100);
                    renderer.Depart();
                    renderer.Draw(1);
                    renderer.Draw(1);
                    Assert.AreEqual(initial,lens.transform.position);
                }
                float end = renderer.GroundOffset;
                renderer.Play(0,Cue.Win,1);
                renderer.Draw(.5f);
                Assert.AreEqual(end,renderer.GroundOffset);
                Assert.Less(lens.transform.forward.y,0);
            }
            Assert.IsTrue(lens == null);
            Assert.IsTrue(key == null);
        }

        [Test]
        public void DuelChargeAndNonlethalReactionsKeepRidersMounted()
        {
            string archive = RequireStage(true);
            using var renderer = new San11Renderer(true,768);
            var scene = new San11Scenery(archive,true,CancellationToken.None);
            renderer.Install(scene);
            var riders = new San11Actor[2];
            for (int side = 0; side < 2; side++)
            {
                var look = new Look(library.PersonLibrary.Get(side==0 ? 396 : 99),true,side);
                riders[side] = new San11Actor(archive,look,true,side,CancellationToken.None);
                renderer.Set(side,riders[side]);
                renderer.Play(side,Cue.Charge,3);
            }
            float previous = float.MaxValue;
            for (int frame=0; frame<126; frame++)
            {
                renderer.Draw(frame==0 ? 0 : 1f/60);
                foreach (var rider in riders)
                    Assert.Less(Mathf.Abs(rider.Horse.World[1].m23),20,$"saddle frame {frame}");
                float separation = 3150*(1-frame/126f)/(scene.Camera.Eye.z+75);
                Assert.Less(separation,previous,$"approach frame {frame}");
                previous = separation;
            }
            renderer.Draw(.11f);
            Capture(renderer.Target,"San11-clash");
            renderer.Draw(1);
            foreach (var cue in new[]{Cue.HeavyHit,Cue.HiddenHit,Cue.FeintHit})
            {
                for (int side=0;side<2;side++) renderer.Play(side,cue,.47f);
                for (int i=0;i<28;i++)
                {
                    renderer.Draw(1f/60);
                    foreach (var rider in riders)
                    {
                        var hip = rider.Body.World[1];
                        Assert.That(hip.m13,Is.GreaterThan(0f),cue.ToString());
                        Assert.That(Mathf.Abs(hip.m23),Is.LessThan(150f),cue.ToString());
                    }
                }
            }
        }

        [TestCase(0,60)]
        [TestCase(1,30)]
        public void KnockdownsKeepGaitAndUseFullMotion(int side, int fps)
        {
            string archive = RequireStage(true);
            using var renderer = new San11Renderer(true,512);
            renderer.Install(new San11Scenery(archive,true,CancellationToken.None));
            var look = new Look(library.PersonLibrary.Get(side==0 ? 396 : 99),true,side);
            var rider = new San11Actor(archive,look,true,side,CancellationToken.None);
            renderer.Set(side,rider);
            Assert.AreEqual(Cue.HeavyKnockdown,San11DuelMotion.KnockdownFor(Cue.WeakPoint));
            Assert.AreEqual(Cue.HeavyKnockdown,San11DuelMotion.KnockdownFor(Cue.Peerless));
            Assert.AreEqual(Cue.HiddenKnockdown,San11DuelMotion.KnockdownFor(Cue.Feint));
            float clock = 0;
            foreach (var (attack,command) in new[] { (Cue.StrikeA,36), (Cue.Special,37), (Cue.Hidden,38) })
            {
                var fall = San11DuelMotion.KnockdownFor(attack);
                var clip = rider.Bank[command];
                float seconds = renderer.KnockdownDuration(side,fall);
                Assert.AreSame(clip,rider.Clips[(int)fall]);
                Assert.AreEqual((clip.Frames-1)/60f,seconds,.0001f);
                renderer.Play(side,Cue.StrikeB,.72f);
                renderer.Draw(.19f);
                clock += .19f;
                var head = rider.Body.World[13];
                var saddle = rider.Horse.World[1];
                renderer.Play(side,fall,seconds);
                renderer.Draw(0);
                Assert.Less(Vector3.Distance(head.GetColumn(3),rider.Body.World[13].GetColumn(3)),.01f);
                Assert.Less(Vector3.Distance(saddle.GetColumn(3),rider.Horse.World[1].GetColumn(3)),.01f);
                int step = 60/fps;
                var expected = rider.Body.CapturePose();
                var expectedHorse = rider.Horse.CapturePose();
                var previous = rider.Body.CapturePose()[1].Position;
                for (int frame=step; frame<=clip.Frames-1; frame+=step)
                {
                    renderer.Draw(1f/fps);
                    clock += 1f/fps;
                    var hip = rider.Body.CapturePose()[1].Position;
                    Assert.Less(Vector3.Distance(previous,hip),25*step,$"command {command}, frame {frame}");
                    previous = hip;
                    if (frame < 6) continue;
                    clip.Apply(expected,frame,1);
                    Assert.Less(Vector3.Distance(expected[1].Position,hip),.05f);
                    rider.Run.Apply(expectedHorse,(clock*60+side/3f*rider.Run.Frames)%rider.Run.Frames,1);
                    Assert.Less(Vector3.Distance(expectedHorse[1].Position,rider.Horse.CapturePose()[1].Position),.02f);
                }
            }
            renderer.Play(side,Cue.Lose,1);
            renderer.Draw(.1f);
            Assert.Less(rider.Body.World[1].m23,-1000,"Closing remounted the fallen rider");
        }

        // Check the submitted quads against the world-space draw records from
        // 4FC650 -> 413D20. A visible effect can still use the wrong lane or yaw.
        static void AssertParticleCenters(params Vector3[] expected)
        {
            var missing = expected.ToList();
            foreach (var mesh in Resources.FindObjectsOfTypeAll<Mesh>())
            {
                if (mesh.name != "KSEF particles") continue;
                var vertices = mesh.vertices;
                for (int i=0; i+3<vertices.Length; i+=4)
                {
                    var center = (vertices[i]+vertices[i+2])*.5f;
                    for (int j=missing.Count-1; j>=0; j--)
                        if ((missing[j]-center).sqrMagnitude < .0001f) missing.RemoveAt(j);
                    if (missing.Count == 0) return;
                }
            }
            Assert.IsEmpty(missing, "Missing KSEF particle centers");
        }

        [TestCase(0,60)]
        [TestCase(1,30)]
        public void DeadlyMovePairsSlashAndImpactFromEitherSide(int attacker, int fps)
        {
            string archive = RequireStage(true);
            using var renderer = new San11Renderer(true,768);
            renderer.Install(new San11Scenery(archive,true,CancellationToken.None));
            for (int side=0; side<2; side++)
            {
                var look = new Look(library.PersonLibrary.Get(side==0 ? 396 : 99),true,side);
                renderer.Set(side,new San11Actor(archive,look,true,side,CancellationToken.None));
            }
            float duration = renderer.SpecialDuration(attacker,Cue.Special);
            renderer.Play(attacker,Cue.Special,duration);
            renderer.Blackout(duration);
            renderer.Draw(.025f);
            // Tick 1. Both horses face -X, so the leading bands start ahead
            // of the riders. The light motes are not simple lane translations.
            AssertParticleCenters(new Vector3(-345.027f,200.006f,-200.272f),
                new Vector3(-345.027f,200.006f,49.728f),
                new Vector3(-230.876f,121.451f,-137.734f),
                new Vector3(-230.876f,121.451f,28.938f));
            renderer.Draw(.155f);
            Assert.IsTrue(renderer.HasEffect(213));
            Assert.IsFalse(renderer.HasEffect(214));
            renderer.Draw(.42f);
            AssertParticleCenters(new Vector3(-230.658f,208.529f,-191.796f),
                new Vector3(-230.658f,208.529f,58.204f));
            Assert.IsTrue(renderer.HasEffect(214) && renderer.HasEffect(215));
            Assert.IsFalse(renderer.HasEffect(205));
            Capture(renderer.Target,$"San11-deadly-direct-{attacker}");
            // Sample inside the impact tick even with 30/60 Hz rounding.
            renderer.Draw(.904f);
            Assert.IsTrue(renderer.HasEffect(205));
            Assert.IsTrue(renderer.HasEffect(195));
            for (int frame=1; frame<=fps; frame++)
            {
                renderer.Draw(1f/fps);
                if (frame == fps*2/3)
                {
                    Assert.IsFalse(renderer.HasEffect(202) || renderer.HasEffect(186));
                    Assert.IsFalse(renderer.HasEffect(215));
                    Capture(renderer.Target,$"San11-deadly-swing-{attacker}");
                }
                if (frame == fps*4/5)
                {
                    Assert.IsTrue(renderer.HasEffect(202) && renderer.HasEffect(186));
                    AssertParticleCenters(
                        attacker==0 ? new Vector3(-49.836f,208.289f,-41.920f) : new Vector3(-50.187f,208.289f,-166.432f),
                        attacker==0 ? new Vector3(-52.241f,210.085f,-26.160f) : new Vector3(-52.241f,210.085f,-192.395f));
                    Assert.IsTrue(renderer.Dark);
                    Capture(renderer.Target,$"San11-deadly-impact-{attacker}");
                }
            }
            Assert.IsFalse(renderer.Dark);
            renderer.Draw(3);
            foreach (int id in new[] {195,205,213,214,215,202,186}) Assert.IsFalse(renderer.HasEffect(id));
            renderer.SpecialMenu(true);
            renderer.Draw(3.4f);
            Assert.IsTrue(renderer.Dark && renderer.HasEffect(205) && renderer.HasEffect(215));
            renderer.SpecialMenu(false);
            Assert.IsFalse(renderer.Dark || renderer.HasEffect(205) || renderer.HasEffect(215));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void StageEffectsRenderFromMountedPackAndRejectChangedEntries(bool duel)
        {
            string archive = RequireStage(duel);
            using var source = new San11Archive(archive);
            var bank = new San11Effects(source,duel,CancellationToken.None);
            using var fx = new San11DuelEffects(bank);
            using var renderer = new San11Renderer(duel,512);
            var camera = new San11Camera(source,duel);
            var vp = camera.Sample(0,2,renderer.StageCamera);
            var ids = duel ? new[] {186,192,193,194,195,196,200,202,203,204,205,213,214,215,217} : new[] {220,226,232,238,240,241};
            var material = new Material(Resources.Load<Shader>("San11Performance"));
            try
            {
                using var cmd = new UnityEngine.Rendering.CommandBuffer();
                using var bursts = new San11Bursts(bank,material);
                foreach (int id in ids)
                {
                    Assert.IsTrue(fx.Append(id,.1f,Vector3.zero,Quaternion.identity,Quaternion.identity,out var done),$"effect {id}");
                    Assert.IsFalse(done);
                    Assert.IsTrue(fx.Append(id,3,Vector3.zero,Quaternion.identity,Quaternion.identity,out done));
                    Assert.IsTrue(done);
                    cmd.Clear();
                    cmd.SetRenderTarget(renderer.Target);
                    cmd.ClearRenderTarget(true,true,Color.black);
                    bursts.Spawn(id,camera.Target,Quaternion.identity,id is 205 or 214 ? .55f : .1f);
                    bursts.Draw(cmd,vp,camera,0);
                    Graphics.ExecuteCommandBuffer(cmd);
                    var pixels = Capture(renderer.Target,"San11-fx" + id);
                    Assert.Greater(pixels.Count(p=>p.r+p.g+p.b>30),50,$"invisible effect {id}");
                    bursts.Advance(3);
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(material); }
            foreach (int id in ids)
            {
                var entry = bank.Entries[id];
                bank.Entries[id] = (entry.length,entry.tag ^ 1u);
            }
            using var mod = new San11DuelEffects(bank);
            foreach (int id in ids)
            {
                Assert.IsFalse(mod.Append(id,.1f,Vector3.zero,Quaternion.identity,Quaternion.identity,out _));
                Assert.IsFalse(mod.Append(id,.1f,Vector3.zero,Quaternion.identity,Quaternion.identity,out _,1));
            }
        }

        [Test]
        public void HoofContactsTrackTheGroundAtDifferentFrameRates()
        {
            string archive = RequireStage(true);
            using var source = new San11Archive(archive);
            var bank = new San11Effects(source,true,CancellationToken.None);
            using var renderer = new San11Renderer(true,768);
            var camera = new San11Camera(source,true);
            var vp = camera.Sample(0,2,renderer.StageCamera);
            var material = new Material(Resources.Load<Shader>("San11Performance"));
            using var cmd = new UnityEngine.Rendering.CommandBuffer();
            try
            {
                Color32[] Render(San11Bursts bursts,string name)
                {
                    cmd.Clear();
                    cmd.SetRenderTarget(renderer.Target);
                    cmd.ClearRenderTarget(true,true,Color.black);
                    bursts.Draw(cmd,vp,camera,0);
                    Graphics.ExecuteCommandBuffer(cmd);
                    return Capture(renderer.Target,"San11-hooves-" + name);
                }
                var origin = camera.Target + Vector3.left * 350;
                var facing = Quaternion.Euler(0,-90,0);
                Vector3 travel = Vector3.right * (San11Renderer.RideSpeed/60);
                const float end = 60.5f;
                using var reference = new San11Bursts(bank,material);
                foreach (int tick in new[] {4,9,20,28,35,40,51,59})
                {
                    int frame = tick % 31;
                    var offset = new Vector3(frame == 4 || frame == 20 ? 20 : -20,0,frame < 20 ? 0 : -150);
                    reference.Spawn(192,origin + facing*offset + travel*(end-tick),facing,(end-tick)/60);
                }
                var expected = Render(reference,"reference");
                Assert.Greater(expected.Count(p=>p.r>10),100);
                foreach (int fps in new[] {15,30,60,120})
                {
                    using var bursts = new San11Bursts(bank,material,192);
                    for (float t=0;t<end;t+=60f/fps)
                    {
                        float next = Mathf.Min(t+60f/fps,end);
                        bursts.Advance((next-t)/60,travel.x*(next-t));
                        bursts.Hooves(t,next,0,31,origin,facing,travel);
                        bursts.Hooves(next,next,0,31,origin,facing,travel);
                    }
                    var actual = Render(bursts,fps.ToString());
                    Assert.Less(actual.Where((p,i)=>Mathf.Abs(p.r-expected[i].r)>4).Count(),25,$"{fps} fps");
                    bursts.Spawn(204,camera.Target,Quaternion.identity,.1f);
                    for (int rider=0;rider<6;rider++)
                        bursts.Hooves(0,end,0,31,origin,facing,travel);
                    bursts.ClearDust();
                    Assert.Greater(Render(bursts,"clash"+fps).Count(p=>p.b>10),100);
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(material); }
        }

        [TestCase(0,false,false)]
        [TestCase(1,true,false)]
        [TestCase(0,true,true)]
        [TestCase(1,false,true)]
        public void DebatePlatformEffectsFollowBothLevelsAndRespectTheResult(int loser,bool angry,bool pursue)
        {
            string archive = RequireStage(false);
            using var stage = new San11Renderer(false,1024);
            var scene = new San11Scenery(archive,false,CancellationToken.None);
            stage.Install(scene);
            for (int side=0;side<2;side++)
            {
                var look = new Look(library.PersonLibrary.Get(side==0 ? 290 : 246),false,side);
                stage.Set(side,new San11Actor(archive,look,false,side,CancellationToken.None));
            }
            string name = $"San11-platform-{loser}-{(pursue ? "push" : "fall")}-";
            int winner = 1-loser;
            stage.Level(loser,0);
            stage.Level(winner,750,angry);
            stage.Draw(.15f);
            int moving = angry ? 240 : 226, burst = angry ? 241 : 232;
            Assert.IsTrue(stage.HasEffect(moving));
            Capture(stage.Target,name+"descent");
            stage.Draw(.30f);
            Assert.AreEqual(-200,scene.Camera.Height[winner],.01f);
            Assert.AreEqual(-300,scene.Camera.Height[loser],.01f);
            Assert.IsTrue(stage.HasEffect(moving));
            Capture(stage.Target,name+"ledge");
            stage.Play(winner,Cue.Win,1.4f);
            stage.Play(loser,pursue ? Cue.PushFall : Cue.Fall,1.4f);
            stage.Draw(.2f);
            Assert.IsFalse(stage.HasEffect(burst));
            stage.Draw(.35f);
            Assert.IsFalse(stage.HasEffect(moving));
            Assert.AreEqual(pursue,stage.HasEffect(238));
            Assert.AreEqual(pursue,stage.HasEffect(220));
            Assert.AreEqual(!pursue,stage.HasEffect(burst));
            if (pursue)
            {
                Capture(stage.Target,name+"lightning");
                stage.Draw(.7f);
            }
            Assert.IsTrue(stage.HasEffect(burst));
            Assert.IsFalse(stage.HasEffect(angry ? 232 : 241));
            Assert.AreEqual(0,scene.Camera.Time);
            Capture(stage.Target,name+"impact");
            stage.Draw(.55f);
            Capture(stage.Target,name+"debris");
            stage.Draw(.55f);
            Assert.IsFalse(stage.HasEffect(burst));
            Capture(stage.Target,name+"broken");
            stage.Draw(.6f);
            stage.Draw(.2f);
            Assert.AreEqual(.2f,scene.Camera.Time,.01f);
            Assert.AreEqual(77+winner,scene.Camera.Slot);
            stage.Draw(1);
            Assert.AreEqual(-1,scene.Camera.Slot);
        }

        [Test]
        public void DebateInstantWinDoesNotReplayLightningAndMercyKeepsThePillar()
        {
            string archive = RequireStage(false);
            foreach (bool mercy in new[] {true,false})
            {
                using var stage = new San11Renderer(false,768);
                var scene = new San11Scenery(archive,false,CancellationToken.None);
                stage.Install(scene);
                if (!mercy)
                {
                    stage.Play(0,Cue.Ftk,1.5f);
                    stage.Draw(.2f);
                    Assert.IsTrue(stage.HasEffect(238));
                    stage.Draw(2);
                    Assert.IsFalse(stage.HasEffect(238));
                }
                stage.Play(0,Cue.Win,1.4f);
                stage.Play(1,mercy ? Cue.Lose : Cue.Fall,1.4f);
                stage.Draw(.2f);
                Assert.IsFalse(stage.HasEffect(238) || stage.HasEffect(220));
                Assert.AreEqual(!mercy,stage.HasEffect(232));
                var pillar = scene.Layers.First(l=>l.id==1736).pose;
                stage.Draw(3.5f);
                Assert.AreEqual(mercy,pillar.World[4].m13 > -1000);
            }
        }

        [Test]
        public void DebateOwnsCameraAndKeepsVictoryShotAfterPlatformDrop()
        {
            string archive = RequireStage(false);
            using var duel = new San11Renderer(true,768);
            var duelLens = duel.StageCamera;
            var scene = new San11Scenery(archive,false,CancellationToken.None);
            Camera lens;
            using (var debate = new San11Renderer(false,768))
            {
                debate.Install(scene);
                lens = debate.StageCamera;
                Assert.AreNotSame(duelLens,lens);
                Assert.AreNotSame(duel.Target,lens.targetTexture);
                Assert.AreSame(debate.Target,lens.targetTexture);
                Assert.AreEqual("San11 Debate Camera",lens.name);
                Assert.IsFalse(lens.enabled || lens.orthographic);
                Assert.AreEqual(0,lens.cullingMask);
                debate.Aspect = 4f/3;
                debate.Opening();
                debate.Draw(.1f);
                Assert.AreEqual(42,scene.Camera.Slot);
                var start = lens.transform.position;
                debate.Draw(1.5f);
                Assert.Greater(start.z - lens.transform.position.z,1000);
                Assert.AreEqual(4f/3,lens.aspect,.001f);
                for (int side = 0; side < 2; ++side)
                {
                    debate.Play(side,Cue.Speak,1);
                    debate.Draw(.3f);
                    Assert.AreEqual(new Vector3(side==0 ? 80 : -80,100,250),lens.transform.position);
                    debate.Play(side,Cue.Attack,1);
                    debate.Draw(.1f);
                    Assert.AreEqual(43+side,scene.Camera.Slot);
                    float y = lens.transform.position.y;
                    debate.Draw(.5f);
                    Assert.Less(lens.transform.position.y,y);
                }
                debate.Level(1,200);
                debate.Draw(.3f);
                Assert.AreEqual(new Vector3(0,-80,2700),lens.transform.position);
                debate.Play(0,Cue.Win,1.4f);
                debate.Draw(.65f);
                debate.Draw(.2f);
                Assert.AreEqual(75,scene.Camera.Slot);
                Assert.AreEqual(.2f,scene.Camera.Time,.001f);
                Assert.AreEqual(scene.Camera.Eye,lens.transform.position);
                debate.Draw(.85f);
                Assert.AreEqual(new Vector3(80,100,250),lens.transform.position);
                Assert.AreEqual(Vector3.zero,duelLens.transform.position);
            }
            Assert.IsTrue(lens == null);
            Assert.IsTrue(duelLens && duelLens.targetTexture == duel.Target);
        }

        [TestCase(true,0)]
        [TestCase(true,1)]
        [TestCase(true,2)]
        [TestCase(false,3)]
        public void RealScenesPlayCameraAndEffectBanks(bool duel, int field)
        {
            string archive = RequireStage(duel);
            var scene = new San11Scenery(archive,duel,CancellationToken.None,field);
            Assert.AreEqual(duel ? new[]{4,3,5}[field] : 9,scene.Layers.Select(l=>l.id).Distinct().Count());
            Assert.AreEqual(duel ? 33 : 24,scene.Effects.Definitions.Count);
            Assert.AreEqual(duel ? (field == 0 ? 217 : 192) : 0,scene.HoofEffect);
            Assert.IsTrue(scene.Effects.Definitions.All(p => p.Value.Count > 0));
            if (duel) Assert.IsTrue(scene.Effects.Definitions[197].Any(l => l.Type==6));
            var camera = scene.Camera;
            using var renderer = new San11Renderer(duel,1024);
            var lens = renderer.StageCamera;
            for (int i=duel ? 0 : 42; i<(duel ? 42 : 117); ++i)
            {
                camera.Cut(i);
                for (int frame=0; frame<=600; frame+=10)
                {
                    var matrix = camera.Sample(frame==0 ? 0 : 1f/6,16f/9,lens);
                    Assert.AreEqual(camera.Eye,lens.transform.position);
                    Assert.AreEqual(camera.Fov,lens.fieldOfView,.001f);
                    Assert.IsFalse(float.IsNaN(matrix.m00), $"camera {i} frame {frame}");
                    Assert.That(camera.Fov, Is.InRange(1f,170f));
                }
            }
            camera.Reset();
            renderer.Install(scene);
            for (int side=0;side<2;side++)
            {
                int id = duel ? (side==0 ? 396 : 99) : (side==0 ? 290 : 246);
                var look = new Look(library.PersonLibrary.Get(id),duel,side);
                renderer.Set(side,new San11Actor(archive,look,duel,side,CancellationToken.None));
            }
            renderer.Draw(0);
            var idle = Capture(renderer.Target,"San11-field"+field);
            if (duel)
            {
                (int left,int right) DustPixels(string shot)
                {
                    Assert.IsTrue(renderer.HasDust);
                    var riding = Capture(renderer.Target,"San11-"+shot+field);
                    // Clear only the dust, then draw the identical pose and camera again.
                    renderer.Blackout(1);
                    renderer.Blackout(0);
                    renderer.Draw(0);
                    Assert.IsFalse(renderer.HasDust);
                    var clean = Capture(renderer.Target,"San11-"+shot+"-clean"+field);
                    int left = 0, right = 0, width = renderer.Target.width;
                    // Only compare ground pixels. Alpha-tested foliage and rider
                    // edges in the upper half can vary between MSAA resolves.
                    for (int i=0;i<clean.Length/2;i++)
                    {
                        if (Mathf.Abs(riding[i].r-clean[i].r)<=8) continue;
                        if (i%width < width/2) left++;
                        else right++;
                    }
                    return (left,right);
                }
                renderer.Draw(.65f);
                var riding = DustPixels("riding");
                Assert.Greater(riding.left+riding.right,100);
                renderer.Play(0,Cue.Charge,3);
                renderer.Draw(.65f);
                Capture(renderer.Target,"San11-charge"+field);
                renderer.Draw(1.25f);
                var charging = DustPixels("approach");
                Assert.Greater(charging.left,50);
                Assert.Greater(charging.right,50);
                renderer.Draw(1.15f);
                Assert.IsTrue(renderer.HasDust);
                renderer.Play(0,Cue.Draw,1);
                renderer.Play(1,Cue.Draw,1);
                renderer.Draw(1.1f);
                Assert.IsFalse(renderer.HasDust,"Settled dust must expire without new hoof contacts");
                renderer.Play(0,Cue.Enter,.1f);
            }
            else
            {
                renderer.Opening();
                renderer.Draw(1.3f);
                Capture(renderer.Target,"San11-clouds");
                renderer.Draw(2);
                renderer.Play(0,Cue.Speak,1.4f);
                renderer.Draw(.55f);
                Assert.AreEqual(new Vector3(80,100,250),camera.Eye);
                Capture(renderer.Target,"San11-speaker");
                renderer.Draw(1);
            }
            renderer.Play(0,duel ? Cue.Attack : Cue.Shout,1);
            renderer.Play(1,Cue.Hit,1);
            for (int frame=0; frame<6; frame++) renderer.Draw(.03f);
            var hit = Capture(renderer.Target,"San11-impact"+field);
            Assert.Greater(hit.Where((p,i)=>p.r != idle[i].r).Count(), 5000);
            if (!duel)
            {
                renderer.Level(1,200);
                renderer.Draw(.45f);
                Assert.AreEqual(-300,camera.Height[1],.01f);
                renderer.Draw(.95f);
                Capture(renderer.Target,"San11-fall");
                renderer.Draw(1);
                Assert.AreEqual(-600,camera.Height[1]);
            }
            else
            {
                for (int frame=0;frame<8;frame++) renderer.Draw(.03f);
                Capture(renderer.Target,"San11-trail"+field);
            }
            for (Cue cue = Cue.Idle; cue < Cue.Count; cue++)
            {
                renderer.Play(0,cue,.8f);
                renderer.Draw(.3f);
            }
        }

        [UnityTest]
        public IEnumerator DebatePrefabShowsStage() => RenderWindow(false);

        [UnityTest]
        public IEnumerator TabletDebatePrefabShowsStage() => RenderWindow(false, 1024);

        [UnityTest]
        public IEnumerator TabletDuelPrefabShowsStage() => RenderWindow(true, 1024);

        [UnityTest]
        public IEnumerator TabletShowsSixSelectableRiderPanels() => RenderWindow(true, 1024, sixRiders:true);

        [UnityTest] public IEnumerator LeftWinsOnOpeningPass() => RenderWindow(true, ftkWinner:0);
        [UnityTest] public IEnumerator RightWinsOnOpeningPass() => RenderWindow(true, 1024, ftkWinner:1);

        // Redirect the resolver only for the synchronous Bind call. Never move installed content.
        void WithContent(bool duel, bool modOnly, System.Action bind)
        {
            var root = typeof(Sango.Path).GetProperty(nameof(Sango.Path.ContentRootPath));
            var custom = typeof(Sango.Path).GetProperty(nameof(Sango.Path.CustomEditRootPath));
            var old = Sango.Path.ContentRootPath;
            var oldCustom = Sango.Path.CustomEditRootPath;
            var paths = (System.Collections.Generic.List<string>)typeof(Sango.Path)
                .GetField("searchPaths", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                .GetValue(null);
            var saved = paths.ToArray();
            try
            {
                paths.Clear();
                root.SetValue(null, "Temp/San11-empty-" + Guid.NewGuid().ToString("N"));
                custom.SetValue(null, Sango.Path.ContentRootPath + "/CustomEdit");
                if (modOnly)
                {
                    Sango.Path.AddSearchPath(old);
                    Sango.Path.AddSearchPath(Sango.Path.ModRootPath + "/5rbp3ts6");
                }
                Assert.AreEqual(modOnly, Sango.Path.FindFileExact("Assets/san11pkres.bin") != null);
                bind();
            }
            finally
            {
                root.SetValue(null, old);
                custom.SetValue(null, oldCustom);
                paths.Clear();
                paths.AddRange(saved);
            }
        }

        static void CheckLayers(Transform window, bool duel, bool legacy)
        {
            foreach (string node in new[] { "bg", "scene", "CardArea/CardLeft", "CardArea/CardRight" })
                Assert.AreEqual(legacy, window.Find(node).gameObject.activeSelf, node);
            var area = window.Find("CardArea");
            Assert.AreEqual(legacy || !duel, area.Find("CardCenter").gameObject.activeSelf);
            if (legacy)
            {
                Assert.IsNull(window.Find("San11 duel loading"));
                Assert.IsNull(window.Find("San11 scenery"));
                Assert.IsNull(area.Find("San11 stage"));
                Assert.IsNull(area.Find("San11 status"));
                Assert.NotNull(area.Find("CardLeft/face/ani_info"));
                if (!duel) Assert.NotNull(area.Find("CardRight/Dialogue"));
            }
            else
            {
                Assert.IsNull(area.Find("ani_info"));
                Assert.IsFalse(area.Find("CardLeft/face/ani_info").gameObject.activeInHierarchy);
                Assert.IsFalse(area.Find("CardRight/face/ani_info").gameObject.activeInHierarchy);
                if (!duel) Assert.NotNull(area.Find("Dialogue"));
            }
        }

        [UnityTest] public IEnumerator MissingPackKeepsDuelCards() => RenderWindow(true, legacy:true);
        [UnityTest] public IEnumerator MissingPackKeepsDebateCards() => RenderWindow(false, legacy:true);

        [UnityTest]
        public IEnumerator BrokenModOverridesBaseAndRestoresWindow()
        {
            string mod = "Temp/San11-mod-" + Guid.NewGuid().ToString("N");
            string asset = mod + "/Assets/san11pkres.bin";
            string original = Sango.Path.FindFileExact("Assets/san11pkres.bin");
            Assert.IsNotEmpty(original);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Mods/Content/Assets/UI/Prefab/window_debate.prefab");
            var root = UnityEngine.Object.Instantiate(prefab);
            San11Stage stage = null;
            try
            {
                System.IO.Directory.CreateDirectory(mod + "/Assets");
                System.IO.File.WriteAllBytes(asset, new byte[4]);
                Sango.Path.AddSearchPath(mod);
                try
                {
                    Assert.AreEqual(asset, Sango.Path.FindFileExact("Assets/san11pkres.bin"));
                    var area = root.transform.Find("CardArea");
                    stage = San11Stage.Open((RectTransform)area.Find("CardLeft"), (RectTransform)area.Find("CardRight"), false);
                }
                finally { Sango.Path.RemoveSearchPath(mod); }
                Assert.NotNull(stage);
                double timeout = EditorApplication.timeSinceStartup + 5;
                while (!stage.IsDisposed)
                {
                    Assert.Less(EditorApplication.timeSinceStartup, timeout);
                    yield return null;
                }
                CheckLayers(root.transform, false, true);
                Assert.AreEqual(original, Sango.Path.FindFileExact("Assets/san11pkres.bin"));
                var duelPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Mods/Content/Assets/UI/Prefab/window_duel.prefab");
                var duelWindow = UnityEngine.Object.Instantiate(duelPrefab);
                try
                {
                    var legacy = duelWindow.GetComponent<CardDuelView>() ?? duelWindow.AddComponent<CardDuelView>();
                    legacy.Rebind();
                    var game = new DuelTestInstance("甲",90,"乙",80);
                    game.Init();
                    San11DuelView OpenBrokenDuel()
                    {
                        Sango.Path.AddSearchPath(mod);
                        try
                        {
                            Assert.AreEqual(asset, Sango.Path.FindFileExact("Assets/san11pkres.bin"));
                            var window = (San11DuelView)DuelIntegration.SelectView(legacy);
                            window.DuelOpening(game.Duel);
                            return window;
                        }
                        finally { Sango.Path.RemoveSearchPath(mod); }
                    }
                    OpenBrokenDuel();
                    Assert.NotNull(duelWindow.transform.Find("San11 duel loading"));
                    legacy.OnClose();
                    CheckLayers(duelWindow.transform, true, true);

                    // Reopen on the same corrupt mod. A load failure must uncover the
                    // cards and unblock the pending opening lines without user input.
                    var active = OpenBrokenDuel();
                    timeout = EditorApplication.timeSinceStartup + 5;
                    while (duelWindow.transform.Find("San11 duel loading"))
                    {
                        Assert.Less(EditorApplication.timeSinceStartup, timeout);
                        active.AdvanceStage(.016f);
                        yield return null;
                    }
                    Assert.IsFalse(active.DuelIsAnimating(game.Duel));
                    CheckLayers(duelWindow.transform, true, true);
                    legacy.OnClose();
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(duelWindow);
                    DuelRandom.UseProjectRandom();
                }
            }
            finally
            {
                stage?.Dispose();
                UnityEngine.Object.DestroyImmediate(root);
                if (System.IO.Directory.Exists(mod)) System.IO.Directory.Delete(mod,true);
            }
        }

        IEnumerator RenderWindow(bool duel, int width = 1366, bool legacy = false, bool sixRiders = false, int ftkWinner = -1)
        {
            bool fullTeams = width == 1366 || sixRiders;
            if (!legacy) RequireStage(duel);
            var scene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
            var target = RenderTexture.GetTemporary(width, 768, 24);
            string window = duel ? "window_duel" : "window_debate";
            UGUIWindow view = null;
            var paths = (System.Collections.Generic.List<string>)typeof(Sango.Path)
                .GetField("searchPaths", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                .GetValue(null);
            var saved = paths.ToArray();
            string facePack = Sango.Path.ModRootPath + "/5rbp3ts6";
            if (duel && Directory.Exists(facePack)) Sango.Path.AddSearchPath(facePack);
            try
            {
                var camera = new GameObject("Test camera", typeof(Camera)).GetComponent<Camera>();
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(camera.gameObject, scene);
                camera.scene = scene;
                camera.enabled = false;
                camera.orthographic = true;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.targetTexture = target;
                var canvas = new GameObject("Test canvas", typeof(Canvas)).GetComponent<Canvas>();
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(canvas.gameObject, scene);
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Mods/Content/Assets/UI/Prefab/" + window + ".prefab");
                var root = UnityEngine.Object.Instantiate(prefab, canvas.transform, false);
                root.SetActive(true);
                Core.Duel.Duel battle = null;
                DebateTestInstance debateGame = null;
                System.Action bind;
                Person Actor(int id)
                {
                    var person = Person.FormLib2(library.PersonLibrary.Get(id));
                    person.Id = id;
                    person.strength.UpdateNoAge();
                    person.intelligence.UpdateNoAge();
                    if (id == 99) person.EquippedWeaponId = 37;
                    person.state = (int)PersonStateType.Normal;
                    return person;
                }
                if (duel)
                {
                    var game = new DuelTestInstance(Actor(396), Actor(99), charaCount:fullTeams ? 3 : 2);
                    if (fullTeams)
                    {
                        game.Param.person[0][2] = Actor(246);
                        game.Param.person[1][2] = Actor(290);
                    }
                    game.Param.person[1][1] = Actor(122);
                    game.Param.person[0][1] = Actor(433);
                    game.Param.control[1] = (int)DuelControl.DuelControl_Manual;
                    if (ftkWinner >= 0)
                    {
                        game.Param.ftkTeam = ftkWinner;
                        game.Param.ftkType = (int)DuelFtkType.DuelFtkType_Normal;
                    }
                    var card = root.GetComponent<CardDuelView>() ?? root.AddComponent<CardDuelView>();
                    view = card;
                    card.Rebind();
                    card.GetType().GetMethod("BindButtons",System.Reflection.BindingFlags.NonPublic |
                        System.Reflection.BindingFlags.Instance).Invoke(card,null);
                    bind = () =>
                    {
                        var active = DuelIntegration.SelectView(card);
                        Assert.AreEqual(active is San11DuelView, root.transform.Find("San11 duel loading") != null);
                        view = active;
                        var system = new DuelViewSystem { Window = active };
                        battle = new Core.Duel.Duel(system,game.Param) { View=true };
                        system.CurrentDuel = battle;
                        battle.Init();
                        if (ftkWinner >= 0 && active is San11DuelView)
                        {
                            // DuelManager first binds from DuelOpening, with the loading cover already visible.
                            for (int i=0; i<10 && battle.Phase != (int)DuelPhase.DuelPhase_FTK; i++)
                                Assert.IsFalse(battle.OnPhase(0));
                            Assert.IsTrue(active.DuelIsMessageBoxVisible(battle));
                        }
                        else active.Bind(battle);
                        if (active is not San11DuelView) active.DuelStop(battle);
                    };
                }
                else
                {
                    var game = debateGame = new DebateTestInstance(Actor(290), Actor(246), challengedControl: true);
                    game.Init();
                    var card = root.GetComponent<CardDebateView>() ?? root.AddComponent<CardDebateView>();
                    view = card;
                    card.Rebind();
                    bind = () => { card.Bind(game.Debate); card.DebateSelectCard(game.Debate, 1); };
                }
                if (legacy || width == 1024) WithContent(duel, !legacy, bind);
                else bind();
                CheckLayers(root.transform, duel, legacy);
                var stage = (San11Stage)view.GetType().GetField("stage",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(view);
                if (legacy)
                {
                    Assert.IsNull(stage);
                    Canvas.ForceUpdateCanvases();
                    camera.Render();
                    Capture(target,"San11-legacy-" + window);
                    if (duel)
                    {
                        var card = (CardDuelView)view;
                        battle.GetTeam(1).chara[1].state = (int)DuelCharaState.DuelCharaState_Waiting;
                        card.OnPlayClick();
                        card.rightSide.switchButtons[0].onClick.Invoke();
                        Assert.AreEqual(1,battle.GetCurrentChara(1));
                        card.OnPlayClick();
                        Assert.IsTrue(card.DuelIsPlayButtonPushed(battle));
                        CheckLayers(root.transform, true, true);
                    }
                    yield break;
                }
                Assert.NotNull(stage);
                var area = root.transform.Find("CardArea");
                var loading = root.transform.Find("San11 duel loading");
                if (duel)
                {
                    Assert.NotNull(loading);
                    Assert.IsTrue(loading.Find("bg").GetComponent<Image>().raycastTarget);
                    Assert.AreEqual(root.transform.childCount - 1, loading.GetSiblingIndex());
                    Canvas.ForceUpdateCanvases();
                    camera.Render();
                    Capture(target,"San11-loading-" + width);
                }
                double timeout = EditorApplication.timeSinceStartup + 10;
                while (!stage.Ready)
                {
                    Assert.IsFalse(stage.IsDisposed);
                    Assert.Less(EditorApplication.timeSinceStartup, timeout);
                    if (duel)
                    {
                        ((San11DuelView)view).AdvanceStage(.016f);
                        Assert.IsTrue(loading.gameObject.activeInHierarchy);
                    }
                    yield return null;
                }
                if (duel)
                {
                    Assert.IsTrue(loading.gameObject.activeInHierarchy);
                    ((San11DuelView)view).AdvanceStage(1.3f);
                    Assert.IsNull(root.transform.Find("San11 duel loading"));
                    if (ftkWinner >= 0) Assert.AreEqual(35,stage.CameraSlot, "First uncovered frame should show the challenger");
                }
                else stage.Tick(1.3f);
                CheckLayers(root.transform, duel, false);
                Assert.IsFalse(area.Find("San11 stage").GetComponent<RawImage>().raycastTarget);
                var scenery = root.transform.Find("San11 scenery").GetComponent<RawImage>();
                Assert.IsTrue(scenery.raycastTarget);
                Assert.Less(scenery.transform.GetSiblingIndex(),area.GetSiblingIndex());
                Assert.IsInstanceOf<RenderTexture>(scenery.texture);
                Canvas.ForceUpdateCanvases();
                int rendered = 0;
                void Count(UnityEngine.Rendering.ScriptableRenderContext context,Camera cam)
                {
                    if (cam.targetTexture == scenery.texture) rendered++;
                }
                UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering += Count;
                try
                {
                    for (int frame=0;frame<4;frame++) stage.Tick(1f/120);
                    Assert.AreEqual(4,rendered);
                    Assert.AreEqual(width,scenery.texture.width);
                    Assert.AreEqual(768,scenery.texture.height);
                    var original = scenery.texture;
                    var areaRect = (RectTransform)scenery.transform.parent;
                    var scale = areaRect.localScale;
                    areaRect.localScale = scale*.75f;
                    stage.Tick(1f/90);
                    Assert.AreSame(original,scenery.texture);
                    Assert.That(scenery.texture.width,Is.EqualTo(width*.75f).Within(1));
                    Assert.AreEqual(576,scenery.texture.height);
                    areaRect.localScale = scale;
                    stage.Tick(1f/90);
                    Assert.AreEqual(width,scenery.texture.width);
                }
                finally { UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering -= Count; }
                Assert.IsNull(area.Find("San11 status"));
                camera.Render();
                Capture(target, "San11-" + window + (width == 1366 ? "" : "-" + width));
                if (duel)
                {
                    var card = (San11DuelView)view;
                    if (File.Exists(facePack + "/Assets/Face/9_2.png"))
                    {
                        var head = card.leftCharaSlots[0].GetComponentsInChildren<RawImage>(true).First(i=>i.name=="head");
                        Assert.AreSame(GameRenderHelper.LoadHeadIcon(battle.GetCurrentPerson(0).headIconID),head.texture);
                        Assert.IsNotInstanceOf<RenderTexture>(head.texture);
                        Assert.Greater(head.texture.width, 60);
                    }
                    void Shot(string name)
                    {
                        Canvas.ForceUpdateCanvases();
                        camera.Render();
                        Capture(target,"San11-" + name + "-" + width);
                    }
                    if (ftkWinner >= 0)
                    {
                        bool closed = false;
                        int passFrames = 0;
                        float dt = width == 1366 ? 1f / 60 : 1f / 30;
                        for (int tick = 0; tick < 180 && !closed; tick++)
                        {
                            closed = battle.OnPhase(0);
                            Assert.AreNotEqual((int)DuelPhase.DuelPhase_TurnStart, battle.Phase);
                            card.AdvanceStage(stage.CameraSlot == 37 ? dt : .2f);
                            Assert.IsFalse(card.btnPlay.gameObject.activeInHierarchy);
                            if (stage.CameraSlot == 37)
                            {
                                passFrames++;
                                if (passFrames == Mathf.RoundToInt((San11Camera.ContactTime + .1f) / dt)) Shot("ftk-contact");
                                Assert.AreEqual(0, battle.BlowCounter, "Result shot must start on the frame HP is applied");
                            }
                            else if (passFrames > 0)
                                Assert.AreEqual(35 + ftkWinner, stage.CameraSlot, "Unexpected shot between charge and victory");
                        }
                        Assert.IsTrue(closed);
                        Assert.That(passFrames * dt, Is.EqualTo(San11Camera.ChargeEnd).Within(dt + .0001f));
                        Assert.AreEqual(1, battle.BlowCounter);
                        Assert.AreEqual(0, battle.GetCurrentHp(1 - ftkWinner));
                        Assert.AreNotEqual(0, battle.Flags & DuelStatusMask.Ftk);
                        Assert.AreEqual(ftkWinner,battle.WinnerTeam);
                        Assert.AreEqual(ftkWinner,battle.DuelParam.winnerTeam);
                        Assert.AreEqual(35 + ftkWinner, stage.CameraSlot);
                        Shot("ftk-result");
                        for (int i=0; i<8; i++) card.AdvanceStage(1.2f);
                        Assert.AreEqual(CardDuelView.DuelButtonAction.Leave,card.GetButtonAction());
                        card.btnPlay.onClick.Invoke();
                        Assert.IsTrue(card.DuelIsLeavePushed(battle));
                        yield break;
                    }
                    card.DuelOpening(battle);
                    card.AdvanceStage(.5f);
                    Assert.AreEqual(35,stage.CameraSlot);
                    Shot("intro0");
                    card.AdvanceStage(1.2f);
                    card.AdvanceStage(.6f);
                    Assert.AreEqual(36,stage.CameraSlot);
                    Shot("intro1");
                    card.AdvanceStage(2);
                    Assert.IsFalse(card.DuelIsMessageBoxVisible(battle));
                    card.DuelFtkJudge(battle,-1,-1);
                    card.AdvanceStage(.7f);
                    Assert.AreEqual(37,stage.CameraSlot);
                    Assert.IsFalse(card.btnPlay.gameObject.activeInHierarchy);
                    Shot("charge");
                    card.AdvanceStage(1.5f);
                    Shot("clash");
                    card.AdvanceStage(.9f);
                    Assert.AreEqual(0,stage.CameraSlot);
                    Assert.IsTrue(card.btnPlay.gameObject.activeInHierarchy);
                    card.DuelSpecialBegin(battle,1,0,(int)DuelSpecial.DuelSpecial_Peerless);
                    card.AdvanceStage(.05f);
                    card.AdvanceStage(.55f);
                    Assert.IsTrue(stage.Dark);
                    Shot("black");
                    card.AdvanceStage(stage.SpecialDuration(1,Cue.Peerless));
                    Assert.IsFalse(stage.Dark);
                    Assert.IsFalse(card.DuelIsMessageBoxVisible(battle));
                    battle.SetSpirit(1,0,300);
                    card.rightSide.btnSpecial.onClick.Invoke();
                    card.AdvanceStage(.15f);
                    Assert.IsTrue(stage.HasEffect(213));
                    Assert.IsFalse(stage.Dark || stage.HasEffect(214));
                    Shot("special-start");
                    card.AdvanceStage(.16f);
                    // Tick 18 of 213. The interpolated motes use distinct lane origins.
                    AssertParticleCenters(new Vector3(-105.200f,96.064f,-105.659f),
                        new Vector3(-105.200f,96.064f,61.013f));
                    Shot("special-gather");
                    card.AdvanceStage(.27f);
                    Assert.IsTrue(stage.HasEffect(214) && stage.HasEffect(215));
                    Assert.IsFalse(stage.Dark);
                    Shot("special-flash");
                    card.AdvanceStage(.5f);
                    Assert.IsTrue(stage.Dark && stage.HasEffect(205));
                    Shot("special-black");
                    // Keep choosing long enough to wrap the short-lived burst ring.
                    for (int i=0; i<15; i++) card.AdvanceStage(1);
                    Assert.IsTrue(stage.HasEffect(205) && stage.HasEffect(215));
                    Shot("special-menu");
                    card.OnSpecialCancelClick();
                    card.AdvanceStage(.05f);
                    Assert.IsFalse(stage.Dark || stage.HasEffect(205) || stage.HasEffect(215));
                    card.rightSide.btnSpecial.onClick.Invoke();
                    card.AdvanceStage(.1f);
                    card.OnSpecialCancelClick();
                    card.AdvanceStage(.85f);
                    Assert.IsFalse(stage.Dark || stage.HasEffect(213) || stage.HasEffect(214) ||
                        stage.HasEffect(205) || stage.HasEffect(215));
                    card.rightSide.btnSpecial.onClick.Invoke();
                    card.AdvanceStage(1.3f);
                    int deadly = (int)DuelSpecial.DuelSpecial_DeadlyMove;
                    card.rightSide.specialCells[Array.IndexOf(card.specialCellTypes,deadly)].onClick.Invoke();
                    Assert.AreEqual(deadly,card.DuelGetSpecial(battle,1));
                    card.DuelSpecialBegin(battle,1,0,deadly);
                    card.AdvanceStage(.25f);
                    Shot("special-lift");
                    card.AdvanceStage(.35f);
                    Assert.IsTrue(stage.Dark && stage.HasEffect(205) && stage.HasEffect(195));
                    Assert.IsFalse(stage.HasEffect(213) || stage.HasEffect(215));
                    Shot("raise");
                    card.AdvanceStage(1.55f);
                    Assert.IsTrue(card.DuelIsAnimating(battle));
                    card.AdvanceStage(.06f);
                    Assert.IsFalse(card.DuelIsAnimating(battle));
                    Assert.IsTrue(stage.Dark && stage.HasEffect(202) && stage.HasEffect(186));
                    if (sixRiders) battle.SetHp(0,0,10);
                    var hit = new Core.Duel.Duel.HPAnim { atkTeam=1,atkChara=0,defTeam=0,defChara=0,
                        damage=10,specialType=(int)DuelSpecial.DuelSpecial_DeadlyMove,
                        actionResult=(int)DuelActionResult.DuelActionResult_Hit };
                    card.DuelHpAnim(battle,new[]{hit},1);
                    Assert.IsFalse(stage.HasEffect(185));
                    card.AdvanceStage(.14f);
                    Assert.IsTrue(stage.Dark);
                    Shot("cut");
                    card.AdvanceStage(.17f);
                    Assert.IsFalse(stage.Dark);
                    Shot("reaction");
                    card.AdvanceStage(1);
                    if (sixRiders)
                    {
                        Assert.AreEqual(0,battle.GetCurrentHp(0));
                        Assert.IsTrue(card.DuelIsAnimating(battle),"A lethal special must finish command 37");
                        Assert.IsFalse(card.btnPlay.gameObject.activeInHierarchy);
                        card.AdvanceStage(1);
                        Assert.IsFalse(card.DuelIsAnimating(battle));
                    }
                    battle.SetHp(0,0,Core.Duel.Duel.MaxHP);
                    for (int type = 0; type < (int)DuelSpecial.DuelSpecial_Max; ++type)
                    {
                        card.DuelSpecialBegin(battle,0,0,type);
                        card.AdvanceStage(.1f);
                        Assert.IsFalse(card.btnPlay.gameObject.activeInHierarchy);
                        Assert.IsFalse(card.rightSide.root.activeInHierarchy);
                        Assert.AreEqual(type != 3 && type != 7, stage.Dark);
                        card.AdvanceStage(5);
                        Assert.IsTrue(card.btnPlay.gameObject.activeInHierarchy);
                        Assert.IsTrue(card.rightSide.root.activeInHierarchy);
                        Assert.IsFalse(stage.Dark);
                        Assert.IsFalse(card.DuelIsAnimating(battle));
                        Assert.IsFalse(root.transform.Find("San11 duel HUD/Transition").GetComponent<Image>().enabled);
                    }
                    card.DuelStop(battle);
                    var swap = card.rightSide.switchButtons[0];
                    Assert.IsFalse(card.CanSwitchTo(1,0));
                    battle.GetTeam(1).chara[1].state = (int)DuelCharaState.DuelCharaState_Waiting;
                    battle.SetHp(1,1,63);
                    if (fullTeams)
                    {
                        battle.GetTeam(1).chara[2].state = (int)DuelCharaState.DuelCharaState_Waiting;
                        battle.GetTeam(0).chara[1].state = (int)DuelCharaState.DuelCharaState_Waiting;
                        battle.GetTeam(0).chara[2].state = (int)DuelCharaState.DuelCharaState_Waiting;
                        battle.SetHp(0,2,71);
                    }
                    card.DuelPlay(battle);
                    Assert.AreEqual(CardDuelView.DuelButtonAction.Replace,card.GetButtonAction());
                    card.OnPlayClick();
                    Assert.IsTrue(card.DuelIsStopButtonPushed(battle));
                    Assert.IsFalse(swap.gameObject.activeSelf);
                    swap.onClick.Invoke();
                    Assert.AreEqual(0,battle.GetCurrentChara(1));
                    for (int index=1;index>=0;index--)
                    {
                        card.DuelStop(battle);
                        card.AdvanceStage(1.1f);
                        Assert.AreEqual(fullTeams ? 8 : 5,stage.CameraSlot);
                        Assert.IsFalse(swap.gameObject.activeSelf);
                        var plate = root.transform.Find("San11 duel HUD/Rider 1-1").GetComponent<Button>();
                        timeout = EditorApplication.timeSinceStartup + 10;
                        while (!plate.gameObject.activeInHierarchy ||
                            fullTeams && root.transform.Find("San11 duel HUD").GetComponentsInChildren<Button>().Length < 6)
                        {
                            Assert.Less(EditorApplication.timeSinceStartup, timeout);
                            yield return null;
                            card.AdvanceStage(.05f);
                        }
                        Assert.IsTrue(plate.interactable);
                        Assert.IsFalse(card.rightCharaSlots[1].gameObject.activeSelf);
                        var panel = plate.transform.GetChild(0);
                        StringAssert.StartsWith("person_right_lit_",panel.name);
                        Assert.AreEqual(battle.GetPerson(1,index).Name,panel.Find("name").GetComponent<Text>().text);
                        StringAssert.StartsWith("武力 ",panel.Find("Strength").GetComponent<Text>().text);
                        Assert.IsNull(panel.Find("Life"));
                        Assert.IsNull(plate.transform.Find("Underline"));
                        Assert.AreEqual(0f, plate.image.color.a);
                        Assert.IsFalse(panel.Find("hp/txt").gameObject.activeSelf);
                        Assert.AreEqual((index == 1 ? 63 : 100) / (float)Core.Duel.Duel.MaxHP,
                            panel.Find("hp/fill").GetComponent<Image>().fillAmount,.001f);
                        foreach (string child in new[] {"NamePlate","headbg","name","Strength","hp"})
                        {
                            var expected = (RectTransform)card.rightCharaSlots[1].Find(child);
                            var actual = (RectTransform)panel.Find(child);
                            Assert.AreEqual(expected.anchoredPosition,actual.anchoredPosition,child);
                            Assert.AreEqual(expected.sizeDelta,actual.sizeDelta,child);
                            Assert.AreEqual(expected.pivot,actual.pivot,child);
                        }
                        Assert.IsTrue(panel.Find("headbg/head").gameObject.activeInHierarchy);
                        Assert.IsTrue(panel.Find("hp").gameObject.activeInHierarchy);
                        var highlight = plate.transform.Find("Selected");
                        var current = root.transform.Find("San11 duel HUD/Rider 1-0");
                        Assert.IsFalse(highlight.gameObject.activeSelf);
                        Assert.IsTrue(current.Find("Selected").gameObject.activeInHierarchy);
                        plate.onClick.Invoke();
                        Assert.IsTrue(highlight.Find("Pointer").gameObject.activeInHierarchy);
                        Assert.IsFalse(current.Find("Selected").gameObject.activeSelf);
                        Assert.IsFalse(highlight.GetComponentsInChildren<Image>().Any(i=>i.raycastTarget));
                        current.GetComponent<Button>().onClick.Invoke();
                        Assert.IsFalse(highlight.gameObject.activeSelf);
                        Assert.IsTrue(current.Find("Selected").gameObject.activeSelf);
                        plate.onClick.Invoke();
                        Assert.AreEqual(1-index,battle.GetCurrentChara(1));
                        if (index == 1) Shot(sixRiders ? "six" : "select");
                        var panels = root.transform.Find("San11 duel HUD").GetComponentsInChildren<Button>()
                            .Select(b => RectTransformUtility.CalculateRelativeRectTransformBounds(root.transform,b.transform)).ToArray();
                        for (int i = 0; i < panels.Length; i++)
                            for (int j = 0; j < i; j++)
                                Assert.IsFalse(panels[i].Intersects(panels[j]), $"Riders {i}/{j} overlap");
                        if (sixRiders) yield break;
                        card.btnPlay.onClick.Invoke();
                        Assert.IsTrue(card.DuelIsPlayButtonPushed(battle));
                        card.DuelPlay(battle);
                        Assert.IsTrue(stage.Switching);
                        card.AdvanceStage(2.1f);
                        Assert.IsFalse(stage.Switching);
                        battle.UpdateSwitching();
                        Assert.AreEqual(-1,card.DuelGetSwitchingChara(battle,1));
                        Assert.IsFalse(battle.SwitchAnim());
                        Assert.AreEqual(index,battle.GetCurrentChara(1));
                        Assert.IsTrue(stage.Switching);
                        Assert.IsFalse(card.btnPlay.interactable);
                        card.OnPlayClick();
                        Assert.IsFalse(card.DuelIsPlayButtonPushed(battle));
                        timeout = EditorApplication.timeSinceStartup + 10;
                        while (stage.CameraSlot != 36)
                        {
                            Assert.Less(EditorApplication.timeSinceStartup, timeout);
                            Assert.IsTrue(stage.Switching);
                            yield return null;
                        }
                        card.AdvanceStage(.6f);
                        CheckLayers(root.transform, true, false);
                        Assert.IsTrue(card.DuelIsAnimating(battle));
                        if (index==1)
                        {
                            Canvas.ForceUpdateCanvases();
                            camera.Render();
                            Capture(target,"San11-switch-" + width);
                        }
                        card.AdvanceStage(1);
                        Assert.AreEqual(0,stage.CameraSlot);
                        Assert.IsFalse(stage.Switching);
                        Assert.IsTrue(card.btnPlay.interactable);
                        if (index == 1) card.OnPlayClick();
                    }
                    Assert.IsFalse(swap.gameObject.activeSelf);
                    // Exercise the other lane through the engine's automatic switch path.
                    battle.GetTeam(0).chara[1].state = (int)DuelCharaState.DuelCharaState_Waiting;
                    var queued = (int[])typeof(Core.Duel.Duel).GetField("switchingChara",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(battle);
                    queued[0] = 1;
                    Assert.IsFalse(battle.SwitchAnim());
                    Assert.AreEqual(1,battle.GetCurrentChara(0));
                    timeout = EditorApplication.timeSinceStartup + 10;
                    while (stage.CameraSlot != 36)
                    {
                        Assert.Less(EditorApplication.timeSinceStartup, timeout);
                        Assert.IsTrue(stage.Switching);
                        yield return null;
                    }
                    card.AdvanceStage(.6f);
                    Canvas.ForceUpdateCanvases();
                    camera.Render();
                    Capture(target,"San11-auto-" + width);
                    card.AdvanceStage(1);
                    Assert.IsFalse(stage.Switching);
                    Assert.IsTrue(battle.SwitchAnim());
                    typeof(Core.Duel.Duel).GetField("winnerTeam",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(battle,width == 1366 ? 1 : 0);
                    card.DuelClosing(battle);
                    card.AdvanceStage(.55f);
                    Shot("end");
                    for (int i=0; i<8; ++i) card.AdvanceStage(1.2f);
                    Assert.IsFalse(card.DuelIsMessageBoxVisible(battle));
                    Assert.AreEqual(CardDuelView.DuelButtonAction.Leave,card.GetButtonAction());
                    Shot("leave");
                    // Exercise the same ordering as DuelManager. No explicit Bind or
                    // Dialogue callback and no manual reset of animation timers.
                    root.GetComponent<CardDuelView>().OnClose();
                    Assert.IsFalse(card.enabled);
                    Assert.IsTrue(root.GetComponent<CardDuelView>().enabled);
                    Assert.AreSame(card, DuelIntegration.SelectView(root.GetComponent<CardDuelView>()));
                    Assert.IsFalse(card.btnPlay.gameObject.activeInHierarchy);
                    Assert.NotNull(root.transform.Find("San11 duel loading"));
                    var next = new DuelTestInstance(Actor(396),Actor(99),maxBlowCounter:3);
                    if (width == 1366) next.Param.control[1] = (int)DuelControl.DuelControl_Manual;
                    var system = new DuelViewSystem { Window = card };
                    battle = new Core.Duel.Duel(system,next.Param) { View=true };
                    system.CurrentDuel = battle;
                    battle.Init();
                    bool finished = false;
                    timeout = EditorApplication.timeSinceStartup + 30;
                    // Async decoding runs in real time. Only spend simulated combat
                    // ticks once the pooled window has rendered the second match.
                    var nextLoading = root.transform.Find("San11 duel loading");
                    for (int tick = 0; tick < 600;)
                    {
                        if (!finished) finished = battle.OnPhase(0);
                        card.AdvanceStage(.2f);
                        Assert.Less(EditorApplication.timeSinceStartup,timeout);
                        if (nextLoading)
                        {
                            Assert.IsFalse(card.btnPlay.gameObject.activeInHierarchy);
                            yield return null;
                            continue;
                        }
                        tick++;
                        if (card.btnPlay.gameObject.activeInHierarchy && card.btnPlay.interactable &&
                            (card.GetButtonAction() == CardDuelView.DuelButtonAction.Decide ||
                             card.GetButtonAction() == CardDuelView.DuelButtonAction.Leave))
                        {
                            bool decide = card.GetButtonAction() == CardDuelView.DuelButtonAction.Decide;
                            if (decide) Assert.IsTrue(battle.IsManual());
                            card.btnPlay.onClick.Invoke();
                            if (decide)
                            {
                                Assert.IsFalse(card.btnPlay.interactable);
                                card.OnPlayClick();
                                Assert.IsTrue(card.DuelIsPlayButtonPushed(battle));
                            }
                        }
                        if (finished && card.DuelIsLeavePushed(battle)) break;
                        if (tick % 4 == 0) yield return null;
                    }
                    Assert.IsTrue(finished && card.DuelIsLeavePushed(battle),
                        $"Stopped in {battle.Phase}/{battle.Step} {battle.State}, {card.GetButtonAction()} " +
                        $"enabled={card.btnPlay.isActiveAndEnabled}/{card.btnPlay.interactable}, play={card.DuelIsPlayButtonPushed(battle)} " +
                        $"busy={card.DuelIsAnimating(battle)} speech={card.DuelIsMessageBoxVisible(battle)}");
                    Assert.IsNotNull(root.transform.Find("San11 duel HUD"));
                    Assert.IsNull(root.transform.Find("San11 duel loading"));
                }
                else
                {
                    // Exercise the real window's outcome mapping, including mercy.
                    bool mercy = width == 1024;
                    debateGame.Param.outcome = new DebateOutcomeOverride { winnerTeam=0,winType=mercy ? 2 : 1 };
                    debateGame.Debate.ApplyOutcomeOverride();
                    debateGame.Debate.GetCharacter(1).hp = 0;
                    ((CardDebateView)view).DebateClosing(debateGame.Debate);
                    stage.Tick(.25f);
                    camera.Render();
                    Capture(target,$"San11-debate-sinking-{width}");
                    stage.Tick(.75f);
                    camera.Render();
                    Capture(target,$"San11-debate-strike-{width}");
                    stage.Tick(.75f);
                    camera.Render();
                    Capture(target,$"San11-debate-collapse-{width}");
                    stage.Tick(.95f);
                    if (mercy) Assert.AreEqual(-1,stage.CameraSlot);
                    else Assert.AreEqual(75,stage.CameraSlot);
                }
                WithContent(duel, false, bind);
                CheckLayers(root.transform, duel, true);
                if (duel)
                {
                    var viewer = new DuelTestInstance(Actor(396), Actor(99));
                    viewer.Param.control[0] = viewer.Param.control[1] = (int)DuelControl.DuelControl_Auto;
                    viewer.Init();
                    var duelView = (CardDuelView)view;
                    duelView.Bind(viewer.Duel);
                    duelView.resultLines = false;
                    duelView.DuelClosing(viewer.Duel);
                    Assert.IsTrue(duelView.btnPlay.gameObject.activeSelf);
                    Assert.IsFalse(duelView.DuelIsLeavePushed(viewer.Duel));
                    // The prefab's listener is RuntimeOnly. Enable it on the preview instance.
                    var click = duelView.btnPlay.onClick;
                    for (int i=0; i<click.GetPersistentEventCount(); i++)
                        click.SetPersistentListenerState(i,UnityEngine.Events.UnityEventCallState.EditorAndRuntime);
                    click.Invoke();
                    Assert.IsTrue(duelView.DuelIsLeavePushed(viewer.Duel));
                }
                view.OnClose();
                CheckLayers(root.transform, duel, true);
                Assert.IsNull(area.Find("San11 stage"));
            }
            finally
            {
                paths.Clear();
                paths.AddRange(saved);
                if (view) view.OnClose();
                UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene);
                RenderTexture.ReleaseTemporary(target);
                DuelRandom.UseProjectRandom();
                DebateRandom.UseProjectRandom();
            }
        }

        [Test]
        public void DuelStanceAndHpQueueGoThroughWindow()
        {
            var game = new DuelTestInstance("甲", 90, "乙", 60);
            game.Param.control[0] = (int)DuelControl.DuelControl_Manual;
            game.Init();
            var root = new GameObject("Duel input", typeof(RectTransform));
            try
            {
                var view = root.AddComponent<CardDuelView>();
                view.Rebind();
                view.Bind(game.Duel);
                view.OnStanceClick(view.leftSide, 2);
                Assert.AreEqual(2, view.DuelGetStance(game.Duel, 0));
                game.Duel.SetSpirit(0,0,300);
                view.OnLeftSpecialClick();
                Assert.IsFalse(view.DuelIsSpecialButtonPushed(game.Duel,1));
                Assert.IsTrue(view.DuelIsSpecialButtonPushed(game.Duel,0));
                view.OnSpecialCancelClick();
                Assert.IsTrue(view.DuelIsSpecialCancelButtonPushed(game.Duel));
                Assert.IsFalse(view.DuelIsSpecialCancelButtonPushed(game.Duel));
                view.OnLeftSpecialClick();
                int cell = Array.FindIndex(view.specialCellTypes, s => view.IsSpecialSelectable(0,s));
                Assert.GreaterOrEqual(cell,0);
                view.OnSpecialCellClick(view.leftSide,cell);
                Assert.IsTrue(view.DuelIsSpecialButtonPushed(game.Duel,0));
                Assert.IsTrue(view.DuelIsSpecialCancelButtonPushed(game.Duel));
                Assert.AreEqual(-1,view.DuelGetSpecial(game.Duel,1));
                Assert.AreEqual(view.specialCellTypes[cell],view.DuelGetSpecial(game.Duel,0));
                Assert.AreEqual(-1,view.DuelGetSpecial(game.Duel,0));
                int hp = game.Duel.GetHp(1, 0);
                var queue = new[] { new Core.Duel.Duel.HPAnim { atkTeam = 0, atkChara = 0, defTeam = 1, defChara = 0, damage = 7 } };
                view.DuelHpAnim(game.Duel, queue, 1);
                Assert.AreEqual(hp - 7, game.Duel.GetHp(1, 0));
                Assert.AreEqual(0, queue[0].damage);
                view.OnClose();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                DuelRandom.UseProjectRandom();
            }
        }

        [Test]
        public void DebateSelectionIsDeliveredOnce()
        {
            var game = new DebateTestInstance("甲", 90, "乙", 60);
            game.Param.characters[1].control = true;
            game.Init();
            game.Debate.GetCharacter(1).card[0] = (int)DebateCard.DebateCard_Story1;
            var root = new GameObject("Debate input", typeof(RectTransform));
            try
            {
                var view = root.AddComponent<CardDebateView>();
                view.Rebind();
                view.cardConfirmDuration = 0;
                view.Bind(game.Debate);
                Assert.AreEqual(-1, view.DebateSelectCard(game.Debate, 1));
                view.OnHandClick(0);
                view.OnHandClick(1);
                Assert.AreEqual(0, view.DebateSelectCard(game.Debate, 1));
                Assert.AreEqual(-1, view.DebateSelectCard(game.Debate, 1));
                view.OnClose();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                DebateRandom.UseProjectRandom();
            }
        }

        [Test]
        public void WeaponStripSamplesOriginalIntervalsAtMobileFrameRate()
        {
            string archive = RequireStage(true);
            using var file = new San11Archive(archive);
            var defs = new San11Effects(file,true,CancellationToken.None);
            Assert.AreEqual(2,defs.Definitions[197].Count);
            foreach (var layer in defs.Definitions[197])
            {
                var trail = new San11Trail(0,layer);
                try
                {
                    for (int i=0; i<=30; ++i)
                    {
                        trail.Track(Matrix4x4.Translate(Vector3.right*i),true);
                        trail.Update(1f/30);
                    }
                    Assert.AreEqual(72,trail.Mesh.vertexCount);
                    var vertices=trail.Mesh.vertices;
                    Assert.AreEqual(30,vertices[0].x);
                    Assert.AreEqual(layer.Height,vertices[1].y);
                    Assert.Less(vertices[70].x,16);
                    Assert.Less(trail.Mesh.colors32[70].a,64);
                    Assert.IsFalse(trail.Update(1));
                }
                finally { San11Renderer.Free(trail.Mesh); }
            }
        }

        [Test]
        public void DebateSelectsMotionsByPlatformAndAnger()
        {
            Assert.AreEqual(0,DebateMotion.Select(Cue.Idle,0,false));
            Assert.AreEqual(2,DebateMotion.Select(Cue.Idle,-1,false));
            Assert.AreEqual(1,DebateMotion.Select(Cue.Idle,1,false));
            Assert.AreEqual(3,DebateMotion.Select(Cue.Idle,0,true));
            Assert.AreEqual(11,DebateMotion.Select(Cue.Topic,0,true));
            for (Cue cue=Cue.Idle;cue<Cue.Count;cue++)
                for (int relation=-1;relation<=1;relation++)
                    foreach (bool anger in new[] {true,false})
                        Assert.That(DebateMotion.Select(cue,relation,anger), Is.InRange(0,79));
        }

        [Test]
        public void TwoManualHandsAdvanceThroughResults()
        {
            var root = new GameObject("Two hands",typeof(RectTransform));
            try
            {
                var view=root.AddComponent<CardDebateView>();
                view.Rebind();
                var game = new DebateTestInstance("甲",78,"乙",75,23);
                game.Param.characters[0].control=game.Param.characters[1].control=true;
                var debate=new Core.Debate.Debate(new DebateViewSystem { Window=view },game.Param) { View=true };
                Assert.IsTrue(debate.Init());
                bool running=true;
                int played=0;
                // Feed the first available card into the same window that receives each phase.
                // An unconsumed click or a held result would leave the loop at its bound.
                for (int i=0;running && i<4000;i++)
                {
                    view.AdvancePresentation(.25f);
                    view.OnHandClick(0);
                    view.OnMercyClick();
                    running=debate.Update(0);
                    for (int side=0;side<2;side++)
                        if (debate.GetPlayedCard(side)>=0) played |= 1<<side;
                }
                Assert.AreEqual(3,played);
                Assert.IsFalse(running,$"phase {debate.Phase}, step {debate.Step}");
                Assert.IsTrue(game.Param.finished);
                Assert.AreEqual(debate.CurrentWinner,game.Param.winner);
                view.OnClose();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                DebateRandom.UseProjectRandom();
            }
        }

        sealed class DebateViewSystem : DebateTestSystem
        {
            public IDebateView Window;
            public override IDebateView GetEngine() => Window;
        }

        [Test]
        public void FirstExchangeDrivesLiveViewThroughClosing()
        {
            var root = new GameObject("First exchange",typeof(RectTransform));
            try
            {
                var view=root.AddComponent<CardDuelView>();
                view.Rebind();
                view.openingLines=view.resultLines=false;
                var game = new DuelTestInstance("甲",90,"乙",50,23);
                game.Param.ftkTeam=1;
                game.Param.ftkType=(int)DuelFtkType.DuelFtkType_Normal;
                var system = new DuelViewSystem { Window=view };
                var duel = new Core.Duel.Duel(system,game.Param) { View=true };
                system.CurrentDuel = duel;
                duel.Init();
                bool finished=false, judged=false;
                for (int i=0;!finished && i<100;i++)
                {
                    view.DuelResetAnim(duel);
                    finished=duel.OnPhase(0);
                    judged |= duel.Phase==(int)DuelPhase.DuelPhase_FTK;
                }
                Assert.IsTrue(judged);
                Assert.IsTrue(finished);
                Assert.AreEqual(1,game.Param.winnerTeam);
                Assert.AreEqual(0,duel.GetCurrentHp(0));
                Assert.IsTrue(view.DuelIsLeavePushed(duel));
                view.OnClose();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                DuelRandom.UseProjectRandom();
            }
        }

        sealed class DuelViewSystem : DuelTestSystem
        {
            public IDuelView Window;
            public override IDuelView GetEngine() => Window;
        }

        [Test]
        public void ScriptedWinnerMatchesClosingAndResult()
        {
            try
            {
                var duel = new DuelTestInstance("甲", 90, "乙", 50, 23) { Verbose=false };
                duel.Param.outcome = new DuelOutcomeOverride { winnerTeam=1 };
                duel.Run();
                Assert.AreEqual(1,duel.Duel.WinnerTeam);
                Assert.AreEqual(1,duel.Param.winnerTeam);
                var debate = new DebateTestInstance("甲", 90, "乙", 50, 23) { Verbose=false };
                debate.Param.outcome = new DebateOutcomeOverride { winnerTeam=1, winType=2 };
                debate.Run();
                Assert.AreEqual(1,debate.Debate.CurrentWinner);
                Assert.AreEqual(1,debate.Param.winner);
                Assert.AreEqual(2,debate.Param.winType);
            }
            finally
            {
                DuelRandom.UseProjectRandom();
                DebateRandom.UseProjectRandom();
            }
        }

        [Test]
        public void BothEnginesReturnResultsWithoutAView()
        {
            try
            {
                var duel = new DuelTestInstance("甲", 90, "乙", 50, 23) { Verbose = false };
                duel.Run();
                Assert.That(duel.Param.winnerTeam, Is.InRange(0, 1));
                Assert.AreEqual(1 - duel.Param.winnerTeam, duel.Param.loserTeam);
                var debate = new DebateTestInstance("甲", 90, "乙", 50, 23) { Verbose = false };
                debate.Run();
                Assert.IsTrue(debate.Param.finished);
                Assert.That(debate.Param.winner, Is.InRange(0, 1));
            }
            finally
            {
                DuelRandom.UseProjectRandom();
                DebateRandom.UseProjectRandom();
            }
        }
    }
}
