using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Sango.Core;
using Sango.Render;
using Sango.UI;
using UnityEngine;
using UnityEngine.UI;

namespace Sango.Tests.EditMode
{
    public sealed class TroopSpeechTests
    {
        TroopSpeechBook book;

        [SetUp]
        public void Load()
        {
            if (string.IsNullOrEmpty(Path.ContentRootPath)) Path.Init();
            book = TroopSpeechBook.Load();
        }

        [Test]
        public void OfficersAndRivalsMatchLibrary()
        {
            var library = JObject.Parse(File.ReadAllText(Path.ContentRootPath + "/Data/PersonLibrary.json"))["PersonLibrary"];
            Assert.That(book.officers.Count, Is.GreaterThanOrEqualTo(31));
            foreach (var pair in book.officers)
            {
                Assert.AreEqual((string)library[pair.Key.ToString()]["Name"], pair.Value.name);
                foreach (TroopRemark cue in Enum.GetValues(typeof(TroopRemark)))
                    Assert.IsFalse(string.IsNullOrWhiteSpace(book.Select(cue, new Person { Id = pair.Key, Name = pair.Value.name })));
                if (pair.Value.versus == null) continue;
                foreach (var enemy in pair.Value.versus)
                    Assert.AreEqual((string)library[enemy.Key.ToString()]["Name"], enemy.Value.name);
            }
        }

        [Test]
        public void MatchupPrecedesOfficerAndRenamedOfficersFallBack()
        {
            var zhang = new Person { Id = 433, Name = "张飞", mPersonality = new Personality { kind = 4 } };
            var lu = new Person { Id = 661, Name = "吕布" };
            var pair = book.officers[433].versus[661];
            CollectionAssert.Contains(pair.tacticMiss, book.Select(TroopRemark.TacticMiss, zhang, lu));
            CollectionAssert.Contains(book.officers[433].rout, book.Select(TroopRemark.Rout, zhang, lu));
            lu.Name = "新武将";
            CollectionAssert.Contains(book.officers[433].tacticMiss, book.Select(TroopRemark.TacticMiss, zhang, lu));
            zhang.Name = "自创主将";
            CollectionAssert.Contains(book.personalities[4].tacticMiss, book.Select(TroopRemark.TacticMiss, zhang, lu));
            Assert.IsNull(book.Select(TroopRemark.Rout, null));
        }

        [Test]
        public void EveryTemperamentRotatesLinesAndUnknownsHaveFallbacks()
        {
            var person = new Person { Name = "某将" };
            foreach (TroopRemark cue in Enum.GetValues(typeof(TroopRemark)))
            {
                for (int kind = 1; kind <= 4; ++kind)
                {
                    person.mPersonality = new Personality { kind = kind };
                    string first = book.Select(cue, person);
                    CollectionAssert.Contains(book.personalities[kind].Get(cue), first);
                    Assert.AreNotEqual(first, book.Select(cue, person));
                }
                person.mPersonality = null;
                CollectionAssert.Contains(book.personalities[2].Get(cue), book.Select(cue, person));
                person.mPersonality = new Personality { kind = 8, seikaku = 0 };
                CollectionAssert.Contains(book.personalities[1].Get(cue), book.Select(cue, person));
                Assert.IsNotEmpty(new TroopSpeechBook().Select(cue, person));
            }
        }

        [TestCase(1920, 1080, 0)]
        [TestCase(960, 540, 12)]
        public void BubbleStaysOnScreenAndDoesNotInterceptInput(int w, int h, int extra)
        {
            var go = new GameObject("HUD", typeof(RectTransform));
            var tex = new Texture2D(64, 80);
            try
            {
                var root = (RectTransform)go.transform;
                root.pivot = Vector2.zero;
                root.sizeDelta = new Vector2(w, h);
                var bubble = new TroopSpeechBubble(root);
                const string line = "来势虽猛，可惜这一招早已被我看穿了！";
                bubble.Set(TroopRemark.TacticMiss, "诸葛亮", line, tex, Resources.Load<Font>("kaiti"), extra);
                var panel = (RectTransform)root.GetChild(0);
                Assert.False(panel.GetComponent<CanvasGroup>().blocksRaycasts);
                Assert.False(panel.GetComponentsInChildren<Graphic>().Any(g => g.raycastTarget));
                var portrait = panel.GetComponentInChildren<RawImage>().rectTransform;
                Assert.AreEqual(.8f, portrait.rect.width / portrait.rect.height, .001f);
                foreach (float x in new[] { 0, w / 2f, w })
                foreach (float y in new[] { 0, h / 2f, h })
                {
                    bubble.Place(new Vector2(x, y), 1f);
                    var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(root, panel);
                    Assert.GreaterOrEqual(bounds.min.x, 0);
                    Assert.GreaterOrEqual(bounds.min.y, 0);
                    Assert.LessOrEqual(bounds.max.x, w);
                    Assert.LessOrEqual(bounds.max.y, h);
                    bool below = panel.localPosition.y < y;
                    Assert.AreEqual(below, panel.Find("Pointer").localPosition.y > 0);
                    if (y == 0) Assert.False(below);
                    if (y == h) Assert.True(below);
                }
                var label = panel.Find("Line").GetComponent<Text>();
                var generator = new TextGenerator();
                generator.Populate(label.text, label.GetGenerationSettings(label.rectTransform.rect.size));
                Assert.AreEqual(line.Length, generator.characterCountVisible);
                bubble.Hide();
                Assert.False(panel.gameObject.activeSelf);
                bubble.Set(TroopRemark.Rout, "刘备", "快走！", null, null, 0);
                Assert.AreEqual(1, root.childCount);
                Assert.False(panel.Find("Portrait").gameObject.activeSelf);
                Assert.AreEqual("快走！", label.text);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tex);
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
