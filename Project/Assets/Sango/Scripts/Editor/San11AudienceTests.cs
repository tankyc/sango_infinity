using System.Collections;
using System.Collections.Generic;
using System.Threading;
using NUnit.Framework;
using Sango.Core;
using Sango.Core.San11;
using Sango.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Sango.Tests.EditMode
{
    public sealed class San11AudienceTests
    {
        ScenarioAddon library;

        [OneTimeSetUp]
        public void Load()
        {
            if (string.IsNullOrEmpty(Sango.Path.ContentRootPath)) Sango.Path.Init();
            library = new ScenarioAddon();
            library.Load(Sango.Path.ContentRootPath + "/Data/PersonLibrary.json");
        }

        Person Officer(int id) => library.PersonLibrary.Get(id);

        [Test]
        public void AudienceUsesTheTwoEmittersAndAllFourMotionBanks()
        {
            var archive = Sango.Path.FindFileExact("Assets/san11pkres.bin");
            Assert.IsNotEmpty(archive);
            var fire = new San11AudienceFire(archive, CancellationToken.None);
            var layers = fire.Bank.Definitions[242];
            Assert.AreEqual(18, layers.Count);
            CollectionAssert.AreEquivalent(new[] { 2, 11, 13 }, fire.Bank.Textures.Keys);
            Assert.AreEqual(new Vector3(-203, 132, -1355), layers[4].Particles[0].Origin);
            Assert.AreEqual(new Vector3(203, 132, -1355), layers[13].Particles[0].Origin);

            var matches = new bool[4];
            for (int i = 1; i <= 832; i++)
            {
                var look = new Look(Officer(i), false, 0);
                if (matches[look.Kind]) continue;
                matches[look.Kind] = true;
                var actor = new San11Actor(archive, look, false, 0, CancellationToken.None);
                Assert.AreEqual(new[] { 102, 96, 102, 152 }[look.Kind], actor.Bank[78].Frames);
                Assert.AreEqual(new[] { 182, 182, 182, 202 }[look.Kind], actor.Bank[79].Frames);
                CollectionAssert.AllItemsAreNotNull(actor.Bank);
            }
            CollectionAssert.AreEqual(new[] { true, true, true, true }, matches);
        }

        [Test]
        public void OnlyDisplayedLinesEnqueueGesturesAndBusyChannelsFinishFirst()
        {
            var archive = Sango.Path.FindFileExact("Assets/san11pkres.bin");
            Assert.IsNotEmpty(archive);
            var actor = new San11Actor(archive, new Look(Officer(396), false, 0),
                false, 0, CancellationToken.None);
            var actors = new[] { actor, actor, actor };
            var cues = new AudienceCues();
            var lines = new List<GameDialog.TalkData>
            {
                new GameDialog.TalkData { text = "问候", onShown = cues.Welcome },
                new GameDialog.TalkData { text = "提案", onShown = cues.Propose },
                new GameDialog.TalkData { text = "思量", onShown = cues.Consider }
            };
            var go = new GameObject("Dialog", typeof(RectTransform), typeof(Text), typeof(UIDialog));
            try
            {
                var dialog = go.GetComponent<UIDialog>();
                dialog.content = go.GetComponent<Text>();
                dialog.StartTalk(lines, null);
                cues.Advance(0, actors);
                Assert.AreEqual(AudienceCues.Ruler, cues.Speaker);
                CollectionAssert.AreEqual(new[] { 55, 51, 51 }, cues.Commands);
                cues.Advance(1.19f, actors);
                Assert.AreEqual(51, cues.Commands[2]);
                cues.Advance(.02f, actors);
                Assert.AreEqual(91, cues.Commands[2]);
                dialog.NextTalk();
                cues.Advance(.1f, actors);
                Assert.AreEqual(AudienceCues.Envoy, cues.Speaker);
                Assert.AreEqual(91, cues.Commands[2]);
                cues.Advance(3, actors);
                Assert.AreEqual(55, cues.Commands[2]);
                dialog.NextTalk();
                cues.Advance(0, actors);
                Assert.AreEqual(79, cues.Commands[0]);
                cues.Listen();
                Assert.AreEqual(-1, cues.Speaker);
                cues.Accept();
                cues.Advance(5, actors);
                Assert.AreEqual(129, cues.Commands[0]);
                cues.Farewell();
                cues.Advance(0, actors);
                Assert.AreEqual(91, cues.Commands[2]);
                cues.Challenge();
                cues.Refuse();
                cues.Advance(5, actors);
                CollectionAssert.AreEqual(new[] { 130, 51, 58 }, cues.Commands);
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        static Color32[] Capture(RenderTexture target, string name)
        {
            var prior = RenderTexture.active;
            var copy = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
            try
            {
                RenderTexture.active = target;
                copy.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                System.IO.Directory.CreateDirectory("../Temp");
                System.IO.File.WriteAllBytes("../Temp/San11-audience-" + name + ".png", copy.EncodeToPNG());
                return copy.GetPixels32();
            }
            finally
            {
                RenderTexture.active = prior;
                UnityEngine.Object.DestroyImmediate(copy);
            }
        }

        [UnityTest]
        public IEnumerator HallFitsWindowAndReleasesOnClose()
        {
            var scene = EditorSceneManager.NewPreviewScene();
            var target = RenderTexture.GetTemporary(1366, 768, 24);
            try
            {
                var camera = new GameObject("Camera", typeof(Camera)).GetComponent<Camera>();
                SceneManager.MoveGameObjectToScene(camera.gameObject, scene);
                camera.scene = scene;
                camera.enabled = false;
                camera.orthographic = true;
                camera.targetTexture = target;
                var canvas = new GameObject("Canvas", typeof(Canvas)).GetComponent<Canvas>();
                SceneManager.MoveGameObjectToScene(canvas.gameObject, scene);
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/Mods/Content/Assets/UI/Prefab/window_city_diplomacy_scene.prefab");
                var root = UnityEngine.Object.Instantiate(prefab, canvas.transform, false);
                var window = root.AddComponent<UGUIWindow>();
                window.Open();
                var view = root.AddComponent<San11Audience>();
                var archive = Sango.Path.FindFileExact("Assets/san11pkres.bin");
                Assert.IsNotEmpty(archive);
                var cues = new AudienceCues();
                view.Show(archive, Officer(99), Officer(San11Audience.CivilOfficer), Officer(396), new AudienceCues());
                window.Close();
                window.Open();
                view.Show(archive, Officer(344), Officer(255), Officer(396), cues);
                cues.Welcome();
                double timeout = EditorApplication.timeSinceStartup + 15;
                while (!view.Ready)
                {
                    Assert.Less(EditorApplication.timeSinceStartup, timeout);
                    yield return null;
                }
                var hall = root.transform.Find("Audience/Hall").GetComponent<RawImage>();
                Assert.IsFalse(hall.raycastTarget);
                Canvas.ForceUpdateCanvases();
                view.Tick(0);
                Assert.AreEqual(4f / 3, hall.rectTransform.rect.width / hall.rectTransform.rect.height, .001f);
                view.Tick(.49f);
                Assert.AreEqual(255, view.Blackout);
                view.Tick(.011f);
                Assert.AreEqual(250, view.Blackout);
                for (int i = 0; i < 50; i++)
                {
                    view.Tick(1f/60);
                    if (i % 8 == 0) yield return null;
                }
                Assert.AreEqual(0, view.Blackout);
                Canvas.ForceUpdateCanvases();
                view.Tick(0);
                camera.Render();
                Capture(target, "welcome");
                var before = Capture(view.Target, "cast");
                cues.Refuse();
                view.Tick(4);
                view.Tick(1.1f);
                camera.Render();
                Capture(target, "reply");
                var after = Capture(view.Target, "gesture");
                int Visible(int x, int y, int w, int h, bool changed)
                {
                    int hits = 0;
                    for (int row = y; row < y+h; row++)
                    for (int col = x; col < x+w; col++)
                    {
                        int n = (767-row)*1024 + col;
                        if (changed ? !before[n].Equals(after[n]) : before[n].a > 100) hits++;
                    }
                    return hits;
                }
                Assert.Greater(Visible(300, 210, 150, 260, false), 2000, "envoy");
                Assert.Greater(Visible(580, 220, 75, 130, false), 850, "adviser");
                Assert.Greater(Visible(690, 185, 85, 125, false), 850, "ruler");
                Assert.Greater(Visible(680, 175, 100, 130, true), 200, "reply");
                Assert.Greater(Visible(480, 230, 60, 75, true), 10, "left torch");
                Assert.Greater(Visible(780, 235, 60, 75, true), 10, "right torch");
                var dialogue = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/Mods/Content/Assets/UI/Prefab/window_dialog4.prefab"), canvas.transform, false).GetComponent<UIDialog>();
                dialogue.gameObject.SetActive(true);
                dialogue.StartTalk(new List<GameDialog.TalkData>
                {
                    new GameDialog.TalkData { person = Officer(344), text = "停战？恕难从命。", onShown = cues.Refuse }
                }, null);
                var original = dialogue.headImg.texture;
                view.Tick(0);
                if (!original || original == Sango.Loader.ObjectLoader.LoadObject<Texture>("Assets/empty.png"))
                    Assert.IsInstanceOf<RenderTexture>(dialogue.headImg.texture);
                else Assert.AreSame(original, dialogue.headImg.texture);
                Canvas.ForceUpdateCanvases();
                camera.Render();
                Capture(target, "dialogue");
                Assert.AreEqual(Officer(344).Name, dialogue.nameText.text);
                var installed = Texture2D.whiteTexture;
                dialogue.headImg.texture = installed;
                cues.Propose(dialogue.headImg);
                view.Tick(.1f);
                Assert.AreSame(installed, dialogue.headImg.texture);
                dialogue.headImg.texture = original;
                cues.Accept(dialogue.headImg);
                view.Tick(.1f);
                dialogue.gameObject.SetActive(false);
                var mod = Sango.Path.ModRootPath + "/5rbp3ts6";
                if (System.IO.File.Exists(mod + "/Assets/Face/9_1.png"))
                {
                    bool mounted = Sango.Path.AddSearchPath(mod);
                    try
                    {
                        cues.Reset();
                        dialogue.Open(new GameDialog.DialogData
                        {
                            seq = -1, audience = true,
                            talks = new List<GameDialog.TalkData>
                            {
                                new() { person = Officer(396), text = "两军久战，百姓疲敝。\n我主愿与贵军休兵，望丞相允准。", onShown = cues.Propose },
                                new() { person = Officer(344), text = "好。两军就此休兵。", onShown = cues.Accept }
                            }
                        });
                        foreach (string frameName in new[] { "offer", "accept" })
                        {
                            view.Tick(5);
                            view.Tick(1.1f);
                            Assert.IsInstanceOf<Texture2D>(dialogue.headImg.texture);
                            Assert.AreEqual(new Vector2(160, 180), dialogue.headImg.rectTransform.sizeDelta);
                            Canvas.ForceUpdateCanvases();
                            camera.Render();
                            Capture(target, frameName);
                            dialogue.NextTalk();
                        }
                        // The real portrait has replaced the temporary 3D close-up.
                        // Closing the scene must leave the newly mounted texture alone.
                        original = dialogue.headImg.texture;
                        Assert.IsInstanceOf<Texture2D>(original);
                        Assert.AreNotSame(Sango.Loader.ObjectLoader.LoadObject<Texture>("Assets/empty.png"), original);
                    }
                    finally
                    {
                        GameDialog.Instance.audienceTranscript.Clear();
                        if (mounted) Sango.Path.RemoveSearchPath(mod);
                    }
                }
                var surface = view.Target;
                window.Close();
                Assert.False(view.Ready);
                Assert.AreSame(original, dialogue.headImg.texture);
                Assert.IsFalse(surface);
                Assert.IsFalse(root.transform.Find("Audience"));
                window.Open();
                using var script = new AudienceScript(false);
                var mark = new Sango.Core.Event.EventStage { Params = new Newtonsoft.Json.Linq.JObject { ["Mark"] = 0 } };
                script.Execute(6, mark, Officer(344));
                view.ShowCast(archive, script.Cast, script.Cues, false);
                timeout = EditorApplication.timeSinceStartup + 15;
                while (!view.Ready)
                {
                    Assert.Less(EditorApplication.timeSinceStartup, timeout);
                    yield return null;
                }
                for (int i = 0; i < 87; ++i)
                {
                    view.Tick(1f/60);
                    if (i % 8 == 0) yield return null;
                }
                Assert.Zero(view.Blackout);
                var live = view.Target;
                mark.Params["Mark"] = 2;
                script.Execute(6, mark, Officer(396));
                script.Cues.Queue(1, 55);
                view.AppendActors(script);
                timeout = EditorApplication.timeSinceStartup + 15;
                while (script.Cues.Commands[1] != 55)
                {
                    Assert.Less(EditorApplication.timeSinceStartup, timeout);
                    view.Tick(.01f);
                    yield return null;
                }
                Assert.Zero(view.Blackout);
                Assert.AreSame(live, view.Target);
                window.Close();
                window.Open();
                view.Show(null, Officer(99), null, Officer(396), new AudienceCues());
                Assert.IsTrue(root.transform.Find("root/mask_1").GetComponent<RawImage>().texture);
                Assert.IsFalse(root.transform.Find("Audience"));
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
                RenderTexture.ReleaseTemporary(target);
            }
        }
    }
}
