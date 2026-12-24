using System;
using IO = System.IO;
using UnityEngine;
using Box = UnityEngine.Rect;

namespace Sango.Tools
{
    public sealed class MapEditorAutoSave
    {
        readonly MapEditor editor;
        float elapsed, notifyUntil;
        string message;
        bool backupPending;
        public bool AutoSaveEnabled { get; private set; }
        public float AutoSaveInterval { get; private set; }
        public int AutoSaveLimit { get; private set; }
        public bool IsDirty { get; private set; }

        public MapEditorAutoSave(MapEditor editor)
        {
            this.editor = editor;
            AutoSaveEnabled = PlayerPrefs.GetInt("MapStudio.BackupEnabled", 1) != 0;
            AutoSaveInterval = 60 * Mathf.Clamp(PlayerPrefs.GetInt("MapStudio.BackupMinutes", 5), 1, 60);
            AutoSaveLimit = Mathf.Clamp(PlayerPrefs.GetInt("MapStudio.BackupLimit", MapEditor.TouchMode ? 5 : 20), 1, 20);
            editor.undoRedoManager.HistoryChanged += HistoryChanged;
        }

        internal void Configure(bool enabled, int minutes, int keep)
        {
            AutoSaveEnabled = enabled;
            AutoSaveInterval = Mathf.Clamp(minutes, 1, 60) * 60;
            AutoSaveLimit = Mathf.Clamp(keep, 1, 20);
            PlayerPrefs.SetInt("MapStudio.BackupEnabled", enabled ? 1 : 0);
            PlayerPrefs.SetInt("MapStudio.BackupMinutes", (int)(AutoSaveInterval / 60));
            PlayerPrefs.SetInt("MapStudio.BackupLimit", AutoSaveLimit);
        }

        void HistoryChanged()
        {
            // Clearing a saved document's history does not change its data.
            var manager = editor.undoRedoManager;
            if (manager.Count != 0 || manager.MaxHistoryCount == 0 || manager.MaxHistoryBytes == 0)
                MarkDirty();
        }

        public void MarkDirty()
        {
            IsDirty = backupPending = true;
        }

        public void ResetTimer()
        {
            IsDirty = backupPending = false;
            elapsed = 0;
        }

        public void Update()
        {
            if (!AutoSaveEnabled || !backupPending || !editor.IsMapReady) return;
            elapsed += Time.unscaledDeltaTime;
            if (elapsed >= AutoSaveInterval && !editor.IsPainting && !editor.windows.IsModalOpen)
                AutoSave();
        }

        public void QuickSave()
        {
            if (!editor.IsMapReady) return;
            string path = editor.lastSavedPath;
            if (!MapEditorStorage.CanQuickSave(path) || editor.WouldReplaceScenario(path))
                editor.SaveMapAsDialog();
            else
                editor.SaveDocument(path, false);
        }

        public void AutoSave()
        {
            elapsed = 0;
            if (!editor.IsMapReady) return;
            try
            {
                string stem = string.IsNullOrEmpty(editor.lastSavedPath) ? editor.map.WorkContent :
                    IO.Path.GetFileNameWithoutExtension(editor.lastSavedPath);
                string dir = MapEditorStorage.Folder("AutoSaveMap");
                string name = MapEditorStorage.Name(stem) + MapEditorStorage.Marker +
                    DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff", System.Globalization.CultureInfo.InvariantCulture);
                string path = IO.Path.Combine(dir, name + ".bin");
                MapEditorStorage.WriteBackup(editor.map, path, scenarioPath =>
                {
                    if (editor.scenario == null) return;
                    editor.CorrectCityPositions();
                    editor.scenario.Export(scenarioPath, true);
                });
                backupPending = false;
                try { MapEditorStorage.TrimBackups(dir, stem, AutoSaveLimit); }
                catch (Exception e)
                {
                    Log.Warning("清理过期备份失败 " + e.Message);
                    ShowSaveNotification("地图已备份，旧备份清理失败");
                    return;
                }
                ShowSaveNotification("已自动备份，可在「打开地图」中恢复");
            }
            catch (Exception e)
            {
                ShowSaveNotification("备份失败  " + e.Message);
                Log.Error(e.ToString());
            }
        }

        public void ShowSaveNotification(string text)
        {
            message = text;
            notifyUntil = Time.realtimeSinceStartup + 3.5f;
        }

        public void DrawSaveNotification()
        {
            if (string.IsNullOrEmpty(message) || Time.realtimeSinceStartup >= notifyUntil) return;
            var layout = new MapWorkspaceLayout(Screen.width, Screen.height, Screen.safeArea, Screen.dpi, MapEditor.TouchMode, false);
            var bounds = layout.Bounds;
            float width = Mathf.Min(520, bounds.width - 20);
            float bottom = layout.BottomTools ? layout.Tools.y : bounds.yMax;
            var area = new Box(bounds.center.x - width * .5f, bottom - 60, width, 52);
            MapEditor.DrawPanel(area);
            GUI.Label(new Box(area.x + 12, area.y, width - 24, 52), message);
        }
    }
}
