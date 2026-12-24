using System;
using System.Collections;
using NUnit.Framework;
using Sango.Core;
using Sango.Tools;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using IO = System.IO;
using Clock = System.Diagnostics.Stopwatch;

namespace Sango.Tests.EditMode
{
    // Timings are observations, not portable assertions. Only data integrity, history
    // ownership and the validity of the workload are asserted across machines.
    public sealed class MapEditorPerformanceTests
    {
        const int Warmup = 24, Samples = 120;
        const int StrokeLength = 12;
        const int MaxSteps = 40;
        const long Budget = 32L * 1024 * 1024;
        static readonly string LogPath = IO.Path.GetFullPath("Logs/MapEditorPerformance.log");

        static void LogResult(string message)
        {
            TestContext.WriteLine(message);
            IO.File.AppendAllText(LogPath, message + Environment.NewLine);
        }

        static double Ms(long ticks) => ticks * 1000d / Clock.Frequency;

        static void Report(string name, long[] ticks, long bytes = -1)
        {
            Array.Sort(ticks);
            int n = ticks.Length;
            double P(double fraction) => Ms(ticks[(int)Math.Ceiling(n * fraction) - 1]);
            LogResult($"PERF {name} n={n} ms p50={P(.5):F3} p95={P(.95):F3} p99={P(.99):F3} max={P(1):F3}" +
                (bytes < 0 ? "" : $" managedBytes/sample={bytes / n}"));
        }

        static void Memory(string phase)
        {
            // Compare live managed objects at the same GC boundary between measurement
            // phases. This is a test-only collection, never part of the measured frames.
            long retained = GC.GetTotalMemory(true);
            const double mb = 1024d * 1024;
            LogResult($"MEM {phase} UnityAllocatedMiB={Profiler.GetTotalAllocatedMemoryLong()/mb:F2} " +
                $"managedAfterGCMiB={retained/mb:F2}");
        }

        static IEnumerator Measure(MapEditor editor, string name, BrushBase brush)
        {
            var cpu = new long[Samples];
            var frames = new long[Samples];
            long bytes = 0;
            var map = editor.mapData;
            var center = new Vector3(map.world_height * .5f, 0, map.world_width * .5f);
            var camera = Camera.main;
            long initial = GC.GetAllocatedBytesForCurrentThread();
            var probe = new byte[8192];
            bool validCounter = GC.GetAllocatedBytesForCurrentThread() - initial >= probe.Length;
            GC.KeepAlive(probe);
            int renders = 0, passes = editor.map.mapModels.EditorCullPasses;
            int collections = GC.CollectionCount(0);
            void Count(ScriptableRenderContext _, Camera cam) { if (cam == camera) renders++; }
            RenderPipelineManager.endCameraRendering += Count;
            try
            {
                for (int i = -Warmup; i < Samples; i++)
                {
                    int step = i + Warmup;
                    int stroke = step / StrokeLength, index = step % StrokeLength;
                    var pos = center + new Vector3((index - 6) * 12, 0, (stroke - 6) * 30);
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    long start = Clock.GetTimestamp();
                    if (brush != null)
                    {
                        if (index == 0) brush.OnDragStart(pos);
                        else brush.OnDrag(pos);
                        if (index == StrokeLength - 1) brush.OnDragEnd(pos);
                    }
                    long end = Clock.GetTimestamp();
                    if (i >= 0)
                    {
                        cpu[i] = end - start;
                        bytes += GC.GetAllocatedBytesForCurrentThread() - before;
                    }
                    if (i == 0)
                    {
                        renders = 0;
                        passes = editor.map.mapModels.EditorCullPasses;
                        collections = GC.CollectionCount(0);
                    }
                    int frame = Time.frameCount;
                    do
                    {
                        yield return null;
                        if (Ms(Clock.GetTimestamp() - start) > 5000)
                            Assert.Fail("No player frame within five seconds");
                    } while (Time.frameCount == frame);
                    if (i >= 0) frames[i] = Clock.GetTimestamp() - start;
                }
            }
            finally { RenderPipelineManager.endCameraRendering -= Count; }
            int gc = GC.CollectionCount(0) - collections;
            int culls = editor.map.mapModels.EditorCullPasses - passes;
            int slow = 0;
            foreach (long ticks in frames) if (Ms(ticks) > 1000d / 30) slow++;
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
                Assert.Positive(renders, "性能样本必须包含游戏相机渲染");
            if (brush != null) Report(name + ".sample", cpu, validCounter ? bytes : -1);
            Report(name + ".loop", frames);
            LogResult($"VIEW {name} gameCameraRenders={renders} culls={culls} gc={gc} over33ms={slow} steps={editor.undoRedoManager.Count} historyBytes={editor.undoRedoManager.HistoryBytes}");
        }

        static void Replay(MapEditor editor, string name)
        {
            var history = editor.undoRedoManager;
            int count = history.Count;
            Assert.AreEqual((Samples + Warmup) / StrokeLength, count);
            var undo = new long[count * 5];
            var redo = new long[count * 5];
            for (int run = 0; run < 5; run++)
            {
                for (int i = 0; i < count; i++)
                {
                    long start = Clock.GetTimestamp();
                    bool ok = history.Undo();
                    undo[run * count + i] = Clock.GetTimestamp() - start;
                    Assert.IsTrue(ok);
                }
                for (int i = 0; i < count; i++)
                {
                    long start = Clock.GetTimestamp();
                    bool ok = history.Redo();
                    redo[run * count + i] = Clock.GetTimestamp() - start;
                    Assert.IsTrue(ok);
                }
            }
            Report(name + ".undo", undo);
            Report(name + ".redo", redo);
            Assert.LessOrEqual(history.HistoryBytes, Budget);
            history.ClearHistory();
            Assert.Zero(history.HistoryBytes);
        }

        [UnityTest]
        public IEnumerator DefaultMapBrushAndHistory()
        {
            yield return new EnterPlayMode();
            yield return SceneManager.LoadSceneAsync("Game");
            for (int i = 0; i < 100 && Window.Instance.GetWindow("window_start")?.ugui_instance == null; i++)
                yield return null;
            string sample = IO.Path.Combine(Path.ContentRootPath, "Map", "DefaultMap.bin");
            if (!IO.File.Exists(sample))
            {
                yield return new ExitPlayMode();
                Assert.Ignore("Install the default map for the scene benchmark.");
            }
            Game.Instance.EnterMapEditor();
            yield return null;
            yield return null;
            var editor = MapEditor.Active;
            Assert.IsTrue(editor);
            string dir = IO.Path.Combine(IO.Path.GetTempPath(), "MapAudit-" + Guid.NewGuid().ToString("N"));
            try
            {
                IO.Directory.CreateDirectory(IO.Path.GetDirectoryName(LogPath));
                IO.File.WriteAllText(LogPath, DateTime.UtcNow.ToString("O") + Environment.NewLine);
                LogResult($"HOST {SystemInfo.processorType} {SystemInfo.graphicsDeviceName} {SystemInfo.graphicsDeviceType} screen={Screen.width}x{Screen.height}");
                Memory("beforeOpen");
                var timer = Clock.StartNew();
                editor.OpenDocument(sample, false);
                double load = timer.Elapsed.TotalMilliseconds;
                yield return null;
                LogResult($"MAP {editor.map.mapWidth}x{editor.map.mapHeight} objects={editor.map.mapModels.dynamicObjects.Count} loadMs={load:F1} firstLoopMs={timer.Elapsed.TotalMilliseconds:F1}");
                editor.undoRedoManager.MaxHistoryCount = MaxSteps;
                editor.undoRedoManager.MaxHistoryBytes = Budget;
                // Benchmark the shipping 60 fps pacing first. An uncapped pass
                // separates game-loop work from the frame limiter's waiting time.
                yield return Measure(editor, "idle60", null);
                Memory("warm");
                editor.SelectTool(MapEditor.Tool.Terrain);
                var terrain = editor.terrain_brush;
                terrain.size = 25;
                terrain.opacity = 2;
                yield return Measure(editor, "height25", terrain);
                Replay(editor, "height25");
                editor.SelectTool(MapEditor.Tool.Grid);
                var grid = editor.grid_brush;
                grid.brushType = GridBrush.BrushType.Area;
                grid.opacity = 38001;
                grid.size = 2;
                grid.OnBrushTypeChange();
                yield return Measure(editor, "grid2", grid);
                Replay(editor, "grid2");
                int oldRate = UnityEngine.Application.targetFrameRate;
                try
                {
                    UnityEngine.Application.targetFrameRate = -1;
                    editor.SelectTool(MapEditor.Tool.Pan);
                    yield return Measure(editor, "idleUncapped", null);
                    editor.SelectTool(MapEditor.Tool.Terrain);
                    yield return Measure(editor, "height25Uncapped", terrain);
                    Replay(editor, "height25Uncapped");
                    editor.SelectTool(MapEditor.Tool.Grid);
                    grid.opacity = 38002;
                    yield return Measure(editor, "grid2Uncapped", grid);
                    Replay(editor, "grid2Uncapped");
                }
                finally { UnityEngine.Application.targetFrameRate = oldRate; }
                editor.SelectTool(MapEditor.Tool.Pan);
                yield return null;
                string copy = IO.Path.Combine(dir, "copy.bin");
                timer.Restart();
                bool saved = editor.SaveDocument(copy, false);
                timer.Stop();
                Assert.IsTrue(saved);
                LogResult($"SAVE ms={timer.Elapsed.TotalMilliseconds:F1} bytes={new IO.FileInfo(copy).Length}");
                editor.SelectTool(MapEditor.Tool.Terrain);
                terrain.brushType = TerrainBrush.BrushType.BaseMap;
                terrain.size = 60;
                terrain.OnBrushTypeChange();
                yield return Measure(editor, "base60", terrain);
                Replay(editor, "base60");
                try
                {
                    UnityEngine.Application.targetFrameRate = -1;
                    yield return Measure(editor, "base60Uncapped", terrain);
                    Replay(editor, "base60Uncapped");
                }
                finally { UnityEngine.Application.targetFrameRate = oldRate; }
                Memory("afterEdit");
                for (int i = 0; i < 3; i++)
                {
                    editor.OpenDocument(copy, false);
                    int frame = Time.frameCount;
                    while (Time.frameCount - frame < 10) yield return null;
                    Assert.Zero(editor.undoRedoManager.HistoryBytes);
                    Memory("reopen" + (i + 1));
                }
                if (editor.map.mapWidth == 1024 && editor.map.mapHeight == 1024 && SystemInfo.maxTextureSize >= 2048)
                {
                    string large = IO.Path.Combine(dir, "large.bin");
                    timer.Restart();
                    Assert.IsTrue(editor.SaveDocument(large, true));
                    double exportMs = timer.Elapsed.TotalMilliseconds;
                    timer.Restart();
                    editor.OpenDocument(large, false);
                    LogResult($"LARGE {editor.map.mapWidth}x{editor.map.mapHeight} exportMs={exportMs:F1} loadMs={timer.Elapsed.TotalMilliseconds:F1}");
                    Assert.AreEqual(2048, editor.map.mapWidth);
                    Assert.AreEqual(2048, editor.map.mapHeight);
                    editor.SelectTool(MapEditor.Tool.Terrain);
                    terrain.size = 25;
                    try
                    {
                        UnityEngine.Application.targetFrameRate = -1;
                        yield return Measure(editor, "largeHeight25Uncapped", terrain);
                        Replay(editor, "largeHeight25Uncapped");
                    }
                    finally { UnityEngine.Application.targetFrameRate = oldRate; }
                    Memory("largeEdited");
                }
            }
            finally
            {
                if (editor) UnityEngine.Object.Destroy(editor.gameObject);
                if (IO.Directory.Exists(dir)) IO.Directory.Delete(dir, true);
            }
            for (int i = 0; i < 200 && MapEditor.IsEditOn; i++) yield return null;
            Memory("closed");
            Assert.IsFalse(MapEditor.IsEditOn);
            yield return new ExitPlayMode();
        }
    }
}
