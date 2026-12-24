using System;
using IO = System.IO;
using Sango.Core;
using UnityEngine;

namespace Sango.Tools
{
    public partial class MapEditor
    {
        public void OpenMapDialog() => windows.ShowFiles(MapEditorWindows.Dialog.Open);
        public void OpenScenarioDialog(bool withMap) =>
            windows.ShowFiles(withMap ? MapEditorWindows.Dialog.FromScenario : MapEditorWindows.Dialog.Link);
        public void SaveMapAsDialog() => windows.ShowFiles(MapEditorWindows.Dialog.Save);
        public void SaveScaleMapDialog() => windows.ShowFiles(MapEditorWindows.Dialog.Export);

        internal void OpenDocument(string file, bool backup)
        {
            MapEditorStorage.ValidateMap(file);
            backup |= MapEditorStorage.IsBackupPath(file);
            PrepareMapChange();
            map.LoadMap(file);
            if (!IsMapReady) throw new IO.IOException("地图载入失败");
            lastSavedPath = backup ? "" : file;
            autoSave.ShowSaveNotification("已打开  " + IO.Path.GetFileName(file));
            bool restored = true;
            if (backup)
            {
                autoSave.MarkDirty();
                restored = RestoreBackupTextures(file);
            }
            string companion = IO.Path.ChangeExtension(file, backup ? ".json" : ".scenario.json");
            if ((backup || !MapEditorStorage.IsLocalMap(file)) && IO.File.Exists(companion)) LoadScenario(companion);
            if (!restored) autoSave.ShowSaveNotification("已恢复地图，部分备份底图损坏或无法读取");
        }

        bool RestoreBackupTextures(string file)
        {
            bool restored = true;
            for (int i = 0; i < 4; ++i)
            {
                string png = IO.Path.ChangeExtension(file, $".BaseMap{i}.png");
                if (!IO.File.Exists(png)) continue;
                // Import one season at a time. The canvas owns its GPU copy after the blit.
                Texture2D image = null;
                try
                {
                    MapEditorStorage.ValidateBackupImage(png);
                    image = new Texture2D(2, 2, TextureFormat.RGB24, false);
                    if (!image.LoadImage(IO.File.ReadAllBytes(png), true))
                        throw new IO.InvalidDataException("无法解码备份底图 " + IO.Path.GetFileName(png));
                    terrain_brush.RestoreCanvas(i, image);
                }
                catch (Exception e)
                {
                    // A broken attachment must not prevent loading the other seasons or the scenario.
                    restored = false;
                    Log.Warning("恢复底图失败 " + png + " " + e.Message);
                }
                finally
                {
                    if (image)
                    {
                        if (UnityEngine.Application.isPlaying) UnityEngine.Object.Destroy(image);
                        else UnityEngine.Object.DestroyImmediate(image);
                    }
                }
            }
            return restored;
        }

        internal bool WouldReplaceScenario(string path) => scenario != null && !MapEditorStorage.IsLocalMap(path)
            && MapEditorStorage.WouldReplaceScenario(path, scenario.FilePath);

        internal bool SaveDocument(string path, bool doubled, bool replaceScenario = false)
        {
            try
            {
                if (!IsMapReady) throw new InvalidOperationException("请先打开地图");
                FinishStroke();
                if (MapEditorStorage.IsBackupPath(path)) throw new IO.IOException("请选择备份目录以外的位置保存地图");
                if (!replaceScenario && WouldReplaceScenario(path))
                    throw new IO.IOException("存在同名关联剧本，请另存并确认覆盖");
                bool different = !MapEditorStorage.SamePath(map.FileName, path);
                if (doubled && !different)
                    throw new IO.IOException("放大导出请选择不同的文件名，避免覆盖当前地图");
                if (doubled && scenario != null && MapEditorStorage.SamePath(
                    scenario.FilePath, IO.Path.ChangeExtension(path, ".scenario.json")))
                    throw new IO.IOException("放大导出请选择不同的文件名，避免覆盖当前剧本");
                if (doubled)
                {
                    if (scenario == null && !MapEditorStorage.IsLocalMap(path) &&
                        IO.File.Exists(IO.Path.ChangeExtension(path, ".scenario.json")))
                        throw new IO.IOException("目标已有独立剧本，请更换导出文件名");
                    MapEditorStorage.ValidateSize(checked(map.mapWidth * 2), checked(map.mapHeight * 2));
                    Scenario scaled = scenario == null ? null : MapScenarioScale.Create(scenario, map.mapGrid, 2);
                    if (scaled != null) scaled.Info.mapType = IO.Path.GetFileNameWithoutExtension(path);
                    MapEditorStorage.Write(map, path, true, () =>
                    {
                        if (scaled != null) CustomScenarioFiles.Save(scaled,
                            MapEditorStorage.IsLocalMap(path) ? null : IO.Path.ChangeExtension(path, ".scenario.json"));
                    });
                }
                else
                {
                    MapEditorStorage.Write(map, path, beforeCommit: () =>
                    {
                        if (scenario != null) SaveRelatedScenario(path, different);
                    });
                    lastSavedPath = path;
                    map.FileName = path;
                    document = null;
                    autoSave.ResetTimer();
                }
                autoSave.ShowSaveNotification((doubled ? "已放大导出  " : "已保存  ") + IO.Path.GetFileName(path));
                return true;
            }
            catch (Exception e)
            {
                autoSave.ShowSaveNotification("地图保存失败  " + e.Message);
                Log.Error(e.ToString());
                return false;
            }
        }

        void SaveRelatedScenario(string path, bool different)
        {
            string previousKey = scenario.Info.mapType;
            string previousPath = scenario.FilePath;
            string previousName = scenario.Name;
            string previousOverrides = scenario.Info.overrides;
            long previousTime = scenario.Info.dateTime;
            bool saved = false;
            try
            {
                CorrectCityPositions();
                scenario.Info.mapType = IO.Path.GetFileNameWithoutExtension(path);
                // Save As must not repoint an existing scenario, especially a built-in one
                // or the JSON belonging to a recovered backup. Native exports travel as a pair.
                if (different || !MapEditorStorage.FileComparer.Equals(previousKey, scenario.Info.mapType))
                    scenario.FilePath = null;
                string companion = MapEditorStorage.IsLocalMap(path) ? null : IO.Path.ChangeExtension(path, ".scenario.json");
                CustomScenarioFiles.Save(scenario, companion);
                saved = true;
            }
            finally
            {
                if (!saved)
                {
                    scenario.Info.mapType = previousKey;
                    scenario.FilePath = previousPath;
                    scenario.Name = previousName;
                    scenario.Info.overrides = previousOverrides;
                    scenario.Info.dateTime = previousTime;
                }
            }
        }
    }
}
