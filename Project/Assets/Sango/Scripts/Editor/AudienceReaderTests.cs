using System.Collections.Generic;
using NUnit.Framework;
using Sango.Core;
using Sango.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using IO = System.IO;

namespace Sango.Tests.EditMode
{
    public sealed class AudienceReaderTests
    {
        [Test]
        public void RichTextCostsNoColumnsAndEachPageCanBeReplayedAlone()
        {
            var row = new string('军', 18);
            var pages = AudienceTranscript.Split("<color=#FFFF99>" + row + row + row + "完</color>", true);
            CollectionAssert.AreEqual(new[] {
                $"<color=#FFFF99>{row}\n{row}\n{row}</color>", "<color=#FFFF99>完</color>"
            }, pages);
            CollectionAssert.AreEqual(new[] { "一\n二\n三", "四" }, AudienceTranscript.Split("一\r\n二\n三\n四", true));
            Assert.AreEqual(1, AudienceTranscript.Split(new string('中', 66), false).Count);
            Assert.AreEqual(2, AudienceTranscript.Split(new string('A', 109), true).Count);
            Assert.AreEqual(row + "！\n后", AudienceTranscript.Split(row + "！后", true)[0]);
            Assert.AreEqual(row.Substring(1) + "\n「主」", AudienceTranscript.Split(row.Substring(1) + "「主」", true)[0]);
        }

        [Test]
        public void LogKeepsLastTwoHundredPagesAndManualHasSpectatorTimeout()
        {
            var log = new AudienceTranscript();
            for (int i = 0; i < 403; ++i)
                log.Record(new AudienceTranscript.Page(i, "主君", i.ToString()));
            Assert.AreEqual(200, log.Count);
            Assert.AreEqual(203, log[0].Face);
            Assert.AreEqual("402", log[199].Text);
            log.Clear();
            Assert.Zero(log.Count);
            Assert.True(float.IsPositiveInfinity(AudienceTranscript.Timeout(100, false)));
            Assert.AreEqual(20, AudienceTranscript.Timeout(100, true));
            Assert.AreEqual(3.5f, AudienceTranscript.Timeout(7, false));
        }

        [TestCase(60, 44, 13)]
        [TestCase(9, 38, 18)]
        [TestCase(1044, 47, 21)]
        [TestCase(45, 47, 20)]
        [TestCase(213, 52, 24)] // this PNG matches FACE 2020
        public void OnlyVerifiedPortraitUsesFaceOrigin(int id, int x, int y)
        {
            if (string.IsNullOrEmpty(Sango.Path.ContentRootPath)) Sango.Path.Init();
            var file = IO.Path.Combine(Sango.Path.ModRootPath, "5rbp3ts6", "Assets", "Face", $"{id}_1.png");
            if (!IO.File.Exists(file)) Assert.Ignore("Optional face mod is not installed.");
            byte[] png = IO.File.ReadAllBytes(file);
            using var stream = new IO.MemoryStream(png);
            Assert.True(AudiencePortrait.TryRead(id, stream, out var uv));
            Assert.AreEqual(new Rect(x / 240f, (60 - y) / 240f, 160 / 240f, 180 / 240f), uv);
            stream.Position = 0;
            png[0] ^= 1;
            Assert.False(AudiencePortrait.TryRead(id, stream, out _));
        }

        [Test]
        public void MountedFacesAndReviewUseTheOriginalDialoguePrefab()
        {
            if (string.IsNullOrEmpty(Sango.Path.ContentRootPath)) Sango.Path.Init();
            string mod = Sango.Path.ModRootPath + "/5rbp3ts6";
            if (!IO.File.Exists(mod + "/Assets/Face/60_1.png")) Assert.Ignore("Optional face mod is not installed.");
            var people = new ScenarioAddon();
            people.Load(Sango.Path.ContentRootPath + "/Data/PersonLibrary.json");
            var scene = EditorSceneManager.NewPreviewScene();
            var target = RenderTexture.GetTemporary(1366, 768, 24);
            var prior = RenderTexture.active;
            var transcript = GameDialog.Instance.audienceTranscript;
            bool mounted = Sango.Path.AddSearchPath(mod);
            try
            {
                transcript.Clear();
                var camera = new GameObject("Portrait camera", typeof(Camera)).GetComponent<Camera>();
                SceneManager.MoveGameObjectToScene(camera.gameObject, scene);
                camera.scene = scene;
                camera.enabled = false;
                camera.orthographic = true;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color32(46, 31, 25, 255);
                camera.targetTexture = target;
                var canvas = new GameObject("Portrait canvas", typeof(Canvas)).GetComponent<Canvas>();
                SceneManager.MoveGameObjectToScene(canvas.gameObject, scene);
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/Mods/Content/Assets/UI/Prefab/window_dialog4.prefab");
                var dialog = UnityEngine.Object.Instantiate(prefab, canvas.transform, false).GetComponent<UIDialog>();
                var normalUV = dialog.headImg.uvRect;
                var normalSize = dialog.headImg.rectTransform.sizeDelta;
                dialog.Open(new GameDialog.DialogData
                {
                    seq = -1, audience = true,
                    talks = new List<GameDialog.TalkData>
                    {
                        new() { person = people.PersonLibrary.Get(344), text = "赵将军远道而来，所为何事？" },
                        new() { person = people.PersonLibrary.Get(396), text = "两军久战，百姓疲敝。\n我主愿与贵军休兵，望丞相允准。" }
                    }
                });

                void Capture(string name, RawImage image, int x, int y)
                {
                    Assert.IsInstanceOf<Texture2D>(image.texture);
                    Assert.AreEqual(new Rect(x / 240f, (60 - y) / 240f, 160 / 240f, 180 / 240f), image.uvRect);
                    Assert.AreEqual(new Vector2(160, 180), image.rectTransform.sizeDelta);
                    Canvas.ForceUpdateCanvases();
                    camera.Render();
                    var copy = new Texture2D(800, 276, TextureFormat.RGBA32, false);
                    try
                    {
                        RenderTexture.active = target;
                        copy.ReadPixels(new Rect(300, 16, 800, 276), 0, 0);
                        var folder = IO.Path.GetFullPath(IO.Path.Combine(Application.dataPath, "../../Temp"));
                        IO.Directory.CreateDirectory(folder);
                        IO.File.WriteAllBytes(IO.Path.Combine(folder, "San11-audience-portrait-" + name + ".png"), copy.EncodeToPNG());
                    }
                    finally { UnityEngine.Object.DestroyImmediate(copy); }
                }

                Capture("ruler", dialog.headImg, 44, 13);
                dialog.NextTalk();
                Capture("envoy", dialog.headImg, 38, 18);
                var history = dialog.panelRect.Find("AudienceControls/History").GetComponent<Button>();
                history.onClick.Invoke();
                history.onClick.Invoke();
                var oldHead = dialog.headImg.transform.parent.Find("HistoryHead").GetComponent<RawImage>();
                Capture("history", oldHead, 44, 13);
                dialog.OnCancel();
                Assert.AreEqual(people.PersonLibrary.Get(396).Name, dialog.nameText.text);
                Assert.False(oldHead.gameObject.activeSelf);
                dialog.OnSure();
                Assert.AreEqual(normalUV, dialog.headImg.uvRect);
                Assert.AreEqual(normalSize, dialog.headImg.rectTransform.sizeDelta);
            }
            finally
            {
                transcript.Clear();
                if (mounted) Sango.Path.RemoveSearchPath(mod);
                RenderTexture.active = prior;
                EditorSceneManager.ClosePreviewScene(scene);
                RenderTexture.ReleaseTemporary(target);
            }
        }

        [Test]
        public void NextTalkWorksWithoutPortraitOrPanel()
        {
            var root = new GameObject("Text only", typeof(RectTransform), typeof(Text), typeof(UIDialog));
            try
            {
                var dialog = root.GetComponent<UIDialog>();
                dialog.content = root.GetComponent<Text>();
                dialog.Open(new GameDialog.DialogData
                {
                    seq = -1, audience = true,
                    talks = new List<GameDialog.TalkData> { new() { text = "甲\n乙\n丙\n丁" }, new() { text = "戊" } }
                });
                dialog.NextTalk();
                Assert.AreEqual("丁", dialog.content.text);
                dialog.NextTalk();
                Assert.AreEqual("戊", dialog.content.text);
                dialog.OnSure();
            }
            finally
            {
                GameDialog.Instance.audienceTranscript.Clear();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void ReaderReusesTheLiveWindowWithoutReplayingActionsOrChangingOrdinaryTalks()
        {
            var root = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Mods/Content/Assets/UI/Prefab/window_dialog4.prefab"));
            var dialog = root.GetComponent<UIDialog>();
            var transcript = GameDialog.Instance.audienceTranscript;
            int shown = 0, ended = 0;
            var line = new GameDialog.TalkData { text = "甲\n乙\n丙\n丁", onShown = _ => ++shown };
            var data = new GameDialog.DialogData
            {
                seq = -1, audience = true, talks = new List<GameDialog.TalkData> { line },
                talkEndAction = () => ++ended
            };
            try
            {
                transcript.Clear();
                dialog.Open(data);
                Assert.AreEqual("甲\n乙\n丙", dialog.content.text);
                Assert.AreEqual(2, transcript.Count);
                dialog.OnSure();
                Assert.AreEqual("丁", dialog.content.text);
                var bar = dialog.panelRect.Find("AudienceControls");
                var history = bar.Find("History").GetComponent<Button>();
                history.onClick.Invoke();
                history.onClick.Invoke();
                Assert.AreEqual("甲\n乙\n丙", dialog.content.text);
                dialog.OnCancel();
                Assert.AreEqual("丁", dialog.content.text);
                Assert.Zero(ended);
                dialog.OnSure();
                Assert.AreEqual(1, shown);
                Assert.AreEqual(1, ended);
                Assert.False(bar.gameObject.activeSelf);
                data.audience = false;
                dialog.Open(data);
                Assert.AreEqual(line.text, dialog.content.text);
                Assert.False(bar.gameObject.activeSelf);
                dialog.OnSure();
                Assert.AreEqual(2, shown);
                Assert.AreEqual(2, ended);
                Assert.AreEqual(2, transcript.Count);
            }
            finally
            {
                transcript.Clear();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }
    }
}
