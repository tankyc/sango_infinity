using NUnit.Framework;
using Sango.Core;
using Sango.Core.San11;
using Sango.Render;
using UnityEngine;
using UnityEngine.TestTools;
using UObject = UnityEngine.Object;

namespace Sango.Tests.EditMode
{
    public class SeasonTransitionTests
    {
        static void LastSummerTurn(Scenario scenario)
        {
            // Supply an in-memory checkpoint, leaving Scenario.json and saves intact.
            scenario.Info.month = 6;
            scenario.Info.day = 21;
            scenario.PauseTrunCount = scenario.Info.turnCount;
            Newtonsoft.Json.JsonConvert.PopulateObject(
                "{\"turnProgress\":{\"remaining\":[],\"started\":true,\"ended\":true}}",scenario);
        }

        [UnityTest]
        public System.Collections.IEnumerator MapEntryThenSummerToAutumn()
        {
            yield return new EnterPlayMode();
            if (!UObject.FindObjectOfType<GameStart>())
                yield return UnityEngine.SceneManagement.SceneManager.LoadSceneAsync("Game");
            for (int i=0; i<180 && Window.Instance.GetWindow("window_start")?.ugui_instance==null; ++i)
                yield return null;
            var game = Game.Instance;
            var scenario = new Scenario(Sango.Path.FindFile("Scenario/Scenario.json"));
            GameEvent.OnWorldLoadStart += LastSummerTurn;
            try { Scenario.StartScenario(scenario); }
            finally { GameEvent.OnWorldLoadStart -= LastSummerTurn; }
            var map = MapRender.Instance;
            int turn = scenario.Info.turnCount;
            Assert.IsTrue(SeasonTransition.Blocking);
            Assert.AreEqual(0,game.UIRoot.GetComponent<CanvasGroup>().alpha);
            Assert.AreEqual((int)SeasonType.Spring,map.curSeason);
            float deadline = Time.realtimeSinceStartup+15;
            while (SeasonTransition.Blocking && Time.realtimeSinceStartup<deadline)
                yield return null;
            Assert.IsFalse(game.UIRoot.TryGetComponent(out CanvasGroup group) && group.alpha==0);
            Assert.AreEqual(turn,scenario.Info.turnCount);
            Assert.AreEqual((int)SeasonType.Summer,map.curSeason);
            yield return new WaitForSecondsRealtime(1);
            ScreenCapture.CaptureScreenshot("Temp/Season-Map-Summer.png");
            yield return null;
            scenario.PauseTrunCount = turn+1;
            deadline = Time.realtimeSinceStartup+15;
            while (!SeasonTransition.Blocking && Time.realtimeSinceStartup<deadline)
                yield return null;
            Assert.IsTrue(SeasonTransition.Blocking);
            Assert.AreEqual(turn,scenario.Info.turnCount);
            Assert.AreEqual(0,game.UIRoot.GetComponent<CanvasGroup>().alpha);
            while (map.curSeason==(int)SeasonType.Summer && Time.realtimeSinceStartup<deadline)
                yield return null;
            ScreenCapture.CaptureScreenshot("Temp/Season-Map-Cloud.png");
            Assert.AreEqual((int)SeasonType.Autumn,map.curSeason);
            Assert.AreEqual(turn+1,scenario.Info.turnCount);
            Assert.AreEqual(7,scenario.Info.month);
            Assert.AreEqual(1,scenario.Info.day);
            while (SeasonTransition.Blocking && Time.realtimeSinceStartup<deadline)
                yield return null;
            Assert.IsFalse(game.UIRoot.TryGetComponent(out group) && group.alpha==0);
            yield return new WaitForSecondsRealtime(1);
            ScreenCapture.CaptureScreenshot("Temp/Season-Map-Autumn.png");
            yield return null;
            Assert.AreEqual(turn+1,scenario.Info.turnCount);
            Assert.IsTrue(SeasonTransition.Begin(scenario,SeasonType.Winter,
                () => Assert.Fail("Cancelled transition committed")));
            ScenarioLifecycle.BeginShutdown();
            Assert.IsFalse(SeasonTransition.Blocking);
            Assert.IsNull(Scenario.Cur);
            Assert.IsFalse(game.UIRoot.TryGetComponent(out group) && group.alpha==0);
            yield return new ExitPlayMode();
        }

        [Test]
        public void CalendarMatchesOriginalEffectOrder()
        {
            for (int month=1; month<=12; ++month)
            {
                Assert.AreEqual((month-1)/3,SeasonParticles.EffectId(GameDefine.SeasonInMonth[month-1]));
                Assert.IsFalse(SeasonTransition.CrossesSeason(month,1));
                Assert.IsFalse(SeasonTransition.CrossesSeason(month,11));
                Assert.AreEqual(month%3==0,SeasonTransition.CrossesSeason(month,21));
            }
        }

        // Exercise the normal turn-end path without a camera (including rollover).
        [TestCase(2,3,251,SeasonType.Spring,0)]
        [TestCase(3,4,251,SeasonType.Summer,1)]
        [TestCase(6,7,251,SeasonType.Autumn,1)]
        [TestCase(9,10,251,SeasonType.Winter,1)]
        [TestCase(12,1,252,SeasonType.Spring,1)]
        public void TurnEndCommitsOnce(int from,int to,int year,SeasonType target,int changes)
        {
            var map = MapRender.Instance;
            int old = map.curSeason;
            var previousMap = map.onSeasonChange;
            var previousDay = GameEvent.OnDayUpdate;
            var previousSeason = GameEvent.OnSeasonUpdate;
            int days = 0, seasons = 0;
            var scenario = new Scenario {
                Info = new ScenarioInfo { year=251, month=from, day=21, turnCount=7 },
                Variables = new ScenarioVariables(), CommonData = new ScenarioCommonData(),
                HasTurnStarted = true, HasTurnEnded = true, IsAlive = true
            };
            void Day(Scenario value) { if (value==scenario) ++days; }
            void Season(Scenario value)
            {
                if (value!=scenario) return;
                Assert.AreEqual(1,days);
                Assert.AreEqual((int)target,map.curSeason);
                ++seasons;
            }
            try
            {
                map.onSeasonChange = null;
                map.ChangeSeason((int)scenario.CurSeason);
                GameEvent.OnDayUpdate = Day;
                GameEvent.OnSeasonUpdate = Season;
                scenario.Run();
                Assert.AreEqual(1,days);
                Assert.AreEqual(changes,seasons);
                Assert.AreEqual(8,scenario.Info.turnCount);
                Assert.AreEqual(1,scenario.Info.day);
                Assert.AreEqual(to,scenario.Info.month);
                Assert.AreEqual(year,scenario.Info.year);
                Assert.AreEqual(target,scenario.CurSeason);
                Assert.IsFalse(scenario.HasTurnStarted || scenario.HasTurnEnded);
            }
            finally
            {
                GameEvent.OnDayUpdate = previousDay;
                GameEvent.OnSeasonUpdate = previousSeason;
                map.ChangeSeason(old);
                map.onSeasonChange = previousMap;
            }
        }

        [TestCase(30)]
        [TestCase(60)]
        [TestCase(120)]
        public void OnlyOneCommitAtCoverAndReleaseAfter800ms(int fps)
        {
            var clock = new SeasonClock();
            int commits = 0;
            for (int i=1; i<=fps*10; ++i)
            {
                if (clock.Advance(1f/fps,false)) ++commits;
                Assert.AreEqual(i>=fps ? 1 : 0,commits);
                Assert.AreEqual(i*5 < fps*9,clock.Blocking);
            }
        }

        [Test]
        public void HitchAndSkipCannotBypassOrRepeatCommit()
        {
            foreach (bool skip in new[]{false,true})
            {
                var clock = new SeasonClock();
                Assert.IsTrue(clock.Advance(skip ? .1f : 3f,skip));
                Assert.AreEqual(60,clock.Frame);
                Assert.IsTrue(clock.Blocking);
                Assert.IsFalse(clock.Advance(.1f,true));
                Assert.AreEqual(108,clock.Frame);
                Assert.IsFalse(clock.Blocking);
                Assert.IsFalse(clock.Advance(5,true));
            }
        }

        [Test]
        public void PreviouslyHiddenCanvasStaysHidden()
        {
            var go = new GameObject("Season HUD",typeof(Canvas));
            try
            {
                var canvas = go.GetComponent<Canvas>();
                var state = new SeasonCanvasVisibility();
                foreach (bool enabled in new[]{false,true})
                {
                    canvas.enabled = enabled;
                    state.SetHidden(go.transform,true);
                    Assert.IsFalse(canvas.enabled);
                    state.SetHidden(go.transform,false);
                    Assert.AreEqual(enabled,canvas.enabled);
                }
            }
            finally { UObject.DestroyImmediate(go); }
        }

        [TestCase(SeasonType.Spring,498)]
        [TestCase(SeasonType.Summer,529)]
        [TestCase(SeasonType.Autumn,528)]
        [TestCase(SeasonType.Winter,513)]
        public void LiveArchiveAndDelayedParticles(SeasonType season,int length)
        {
            if (string.IsNullOrEmpty(Sango.Path.ContentRootPath)) Sango.Path.Init();
            var go = new GameObject("Season HUD",typeof(Canvas));
            try
            {
                using var fx = new SeasonParticles(new EffectLibrary(),season,go.GetComponent<Canvas>());
                Assert.AreEqual(60+length,fx.Duration);
                var size = new Vector2(1920,1080);
                foreach (int frame in new[]{59,61,108,150,240,fx.Duration-1})
                {
                    fx.Build(frame,size);
                    Assert.Greater(fx.Mesh.vertexCount,0);
                    foreach (var p in fx.Mesh.vertices)
                        if (!float.IsFinite(p.x) || !float.IsFinite(p.y)) Assert.Fail("Invalid projection");
                }
                fx.Build(fx.Duration,size);
                Assert.AreEqual(0,fx.Mesh.vertexCount);
            }
            finally { UObject.DestroyImmediate(go); }
        }

        [TestCase(640,360)]
        [TestCase(840,360)]
        [TestCase(480,360)]
        public void CameraSeesCloudCoverageAndFourSeasonTails(int width,int height)
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("Requires graphics device");
            if (string.IsNullOrEmpty(Sango.Path.ContentRootPath)) Sango.Path.Init();
            var cameraGo = new GameObject("Season test camera",typeof(Camera));
            var hud = new GameObject("Season test HUD",typeof(Canvas));
            var camera = cameraGo.GetComponent<Camera>();
            var target = RenderTexture.GetTemporary(width,height,24,RenderTextureFormat.ARGB32);
            var tex = new Texture2D(width,height,TextureFormat.RGBA32,false);
            var previous = RenderTexture.active;
            try
            {
                camera.enabled = false;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.cullingMask = 1<<LayerMask.NameToLayer("UI");
                camera.targetTexture = target;
                var canvas = hud.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                camera.orthographic = true;
                camera.nearClipPlane = -10;
                camera.farClipPlane = 10;
                canvas.planeDistance = 1;
                var visibility = hud.AddComponent<CanvasGroup>();
                var bank = new EffectLibrary();
                foreach (var season in new[]{SeasonType.Spring,SeasonType.Summer,SeasonType.Autumn,SeasonType.Winter})
                {
                    using var fx = new SeasonParticles(bank,season,canvas);
                    Canvas.ForceUpdateCanvases();
                    Color32[] Capture(int frame,Color background)
                    {
                        camera.backgroundColor = background;
                        fx.Draw(frame);
                        Canvas.ForceUpdateCanvases();
                        camera.Render();
                        RenderTexture.active = target;
                        tex.ReadPixels(new Rect(0,0,width,height),0,0);
                        if (width==640 && background==Color.black)
                            System.IO.File.WriteAllBytes($"Temp/Season-{season}-{frame}.png",tex.EncodeToPNG());
                        return tex.GetPixels32();
                    }
                    if (season==SeasonType.Spring)
                    {
                        visibility.alpha = 0;
                        Capture(12,Color.black);
                        var dark = Capture(60,Color.black);
                        var light = Capture(60,Color.white);
                        int largest = 0;
                        for (int i=0; i<dark.Length; ++i)
                            largest = Mathf.Max(largest,light[i].r-dark[i].r);
                        Assert.Less(largest,8,"Exposed pixels during the map change");
                        Assert.Greater(dark[dark.Length/2].r,80);
                        Capture(90,Color.black);
                        visibility.alpha = 1;
                    }
                    var tail = Capture(210,Color.black);
                    int visible = 0;
                    foreach (var pixel in tail)
                        if (pixel.r+pixel.g+pixel.b>12) ++visible;
                    Assert.Greater(visible,100,season.ToString());
                }
            }
            finally
            {
                RenderTexture.active = previous;
                camera.targetTexture = null;
                UObject.DestroyImmediate(hud);
                UObject.DestroyImmediate(cameraGo);
                UObject.DestroyImmediate(tex);
                RenderTexture.ReleaseTemporary(target);
            }
        }
    }
}
