using System;
using System.Collections.Generic;
using Sango.Core.San11;
using Sango.Render;
using UnityEngine;
using Box = UnityEngine.Rect;
using Site = Sango.Render.MapEffectConfig.Site;

namespace Sango.Tools
{
    internal sealed class MapEffectBrush : BrushBase
    {
        internal enum Mode { Select, Place, Move, Copy }
        static readonly int[] Ids = { 8, 9, 16, 17, 18, 19, 20, 23 };
        static readonly string[] Names = { "浪花 8", "浪花 9", "瀑布 16", "瀑布 17",
            "急流 18", "瀑布 19", "瀑布 20", "毒泉 23" };
        static readonly string[] Modes = { "选择", "放置", "移动", "复制" };
        static readonly string[] Hints = { "点按地图上的特效标记", "点按地图放置特效",
            "点按新位置移动特效", "点按新位置复制特效" };
        readonly List<int> works = new List<int>();
        int kind = 8, workIndex;
        Mode mode;
        MapEffectDocument doc;
        string error;
        internal string Hint => Hints[(int)mode];
        internal MapEffectBrush(MapEditor editor) : base(editor) { }

        public override void OnEnter()
        {
            mode = Mode.Select;
            error = null;
            try { doc = MapEffectDocument.Open(editor.map); }
            catch (Exception e)
            {
                doc = null;
                error = "无法编辑这份特效配置，请检查 .effects.json。 " + e.Message;
                return;
            }
            if (doc.Config.sites.Length == 0) mode = Mode.Place;
            works.Clear();
            try
            {
                foreach (int key in new EffectLibrary().SavedKeys())
                    if (MapEffectConfig.UserSite(key)) works.Add(key);
            }
            catch (Exception e) { editor.autoSave.ShowSaveNotification("无法读取自建作品 " + e.Message); }
            workIndex = 0;
            if (MapEffectConfig.UserSite(kind) && !works.Contains(kind)) kind = 8;
            editor.undoRedoManager.HistoryChanged += OnHistoryChanged;
        }

        public override void Clear()
        {
            editor.undoRedoManager.HistoryChanged -= OnHistoryChanged;
            mode = Mode.Select;
        }

        internal void ResetDocument()
        {
            doc = null;
            kind = 8;
            works.Clear();
        }

        void OnHistoryChanged()
        {
            if (doc.Current == null && mode != Mode.Place) mode = doc.Config.sites.Length == 0 ? Mode.Place : Mode.Select;
        }

        Vector3 Anchor(int index) => editor.map.mapModels.effects?.Anchor(index) ??
            doc.Config.sites[index].Position;

        static Vector3 ScreenPoint(Camera camera, Vector3 position) => camera.WorldToScreenPoint(position);

        internal int Pick(Camera camera, Vector2 point, float radius)
        {
            float best = radius * radius;
            int selected = -1;
            if (!camera || doc == null) return selected;
            for (int i = 0; i < doc.Config.sites.Length; ++i)
            {
                Vector3 screen = ScreenPoint(camera, Anchor(i));
                if (screen.z <= 0) continue;
                float d = ((Vector2)screen - point).sqrMagnitude;
                if (d > best) continue;
                best = d;
                selected = i;
            }
            return selected;
        }

        internal void DrawOverlay(Camera camera, MapWorkspaceLayout layout)
        {
            if (doc == null || !camera) return;
            // One inexpensive marker per on-screen site, including disabled and culled
            // sites. This keeps a point selectable even beyond the particle draw distance.
            for (int i = 0; i < doc.Config.sites.Length; ++i)
            {
                if (i == doc.Selected) continue;
                var p = ScreenPoint(camera, Anchor(i));
                if (p.z <= 0) continue;
                var local = new Vector2(p.x, Screen.height - p.y) / layout.Scale;
                if (!layout.Bounds.Contains(local)) continue;
                var site = doc.Config.sites[i];
                var tint = site.enabled && doc.CanDisplay(site.id) ? MapEditorTheme.Jade : MapEditorTheme.Muted;
                MapEditor.Fill(new Box(local.x - 5, local.y - 5, 10, 10), MapEditorTheme.Ink);
                MapEditor.Fill(new Box(local.x - 3, local.y - 3, 6, 6), tint);
            }
            if (doc.Current == null) return;
            Vector3 focus = ScreenPoint(camera, Anchor(doc.Selected));
            if (focus.z <= 0) return;
            float x = focus.x / layout.Scale, y = (Screen.height - focus.y) / layout.Scale;
            MapEditor.Fill(new Box(x - 15, y - 2, 30, 4), MapEditorTheme.Ink);
            MapEditor.Fill(new Box(x - 2, y - 15, 4, 30), MapEditorTheme.Ink);
            MapEditor.Fill(new Box(x - 14, y - 1, 28, 2), MapEditorTheme.Gold);
            MapEditor.Fill(new Box(x - 1, y - 14, 2, 28), MapEditorTheme.Gold);
        }

        public override void Update()
        {
            if (doc == null || !editor.PointerPressed || MapEditor.TouchMode && editor.Dragged) return;
            if (mode == Mode.Select)
            {
                int index = Pick(editor.SceneCamera, editor.PointerPosition,
                    MapEditor.GuiScale * (MapEditor.TouchMode ? 28 : 16));
                if (index < 0)
                {
                    editor.autoSave.ShowSaveNotification("请点选特效标记，或切到「放置」");
                    return;
                }
                doc.Selected = index;
                return;
            }
            if (editor.TryGetTerrainPoint(out var point)) Place(point, mode, kind);
        }

        internal void Place(Vector3 point, Mode action, int id)
        {
            if (doc == null || action == Mode.Select) return;
            bool move = action == Mode.Move;
            bool copy = action == Mode.Copy;
            Site current = doc.Current;
            if ((move || copy) && current == null) return;
            if (!move && doc.Config.sites.Length >= 2048)
            {
                editor.autoSave.ShowSaveNotification("特效点位已达 2048 个");
                return;
            }
            Site site = move || copy ? current.Copy() : new Site { id = id };
            if (!doc.CanDisplay(site.id) && !move)
            {
                editor.autoSave.ShowSaveNotification("请先在特效属性中启用该类特效");
                return;
            }
            site.x = Mathf.Clamp(point.z, 0, editor.mapData.world_width - .01f);
            site.z = Mathf.Clamp(point.x, 0, editor.mapData.world_height - .01f);
            site.y = Mathf.Clamp(point.y, -100, 500);
            doc.Change(editor.undoRedoManager, move ? doc.Selected : doc.Config.sites.Length, site,
                move ? "移动特效" : copy ? "复制特效" : "放置特效");
            mode = !move && editor.AlternateHeld ? action : Mode.Select;
        }

        void Locate(int index)
        {
            doc.Selected = index;
            mode = Mode.Select;
            editor.SetCameraControlType(1);
            var camera = editor.map.mapCamera;
            camera.SetPoseRaw(Anchor(index), Mathf.Clamp(Mathf.Min(doc.Config.drawDistance * .6f, camera.distance), 25, 260), camera.lookRotate);
        }

        void Choose(int id)
        {
            kind = id;
            mode = Mode.Place;
        }

        void ShowGroup(int id)
        {
            if (doc.CanDisplay(id)) return;
            if (GUILayout.Button("启用地图特效及当前类别"))
                doc.EnableGroup(editor.undoRedoManager, id);
        }

        static string Label(int id)
        {
            int index = Array.IndexOf(Ids, id);
            return index >= 0 ? Names[index] : "自建 " + id;
        }

        void DrawPalette()
        {
            MapEditor.DrawSection("选择后点按地图放置");
            int index = Array.IndexOf(Ids, kind);
            int next = GUILayout.SelectionGrid(index, Names, 4,
                GUILayout.Height(MapEditor.TouchMode ? 94 : 80));
            if (next >= 0 && next != index) Choose(Ids[next]);
            if (works.Count != 0)
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("上一件")) workIndex = (workIndex + works.Count - 1) % works.Count;
                if (GUILayout.Toggle(kind == works[workIndex], Label(works[workIndex]), GUI.skin.button))
                    Choose(works[workIndex]);
                if (GUILayout.Button("下一件")) workIndex = (workIndex + 1) % works.Count;
                GUILayout.EndHorizontal();
            }
            else GUILayout.Label("可从「特效编辑器」保存自建作品后使用。");
            ShowGroup(kind);
        }

        void Replace(Site next, string label) =>
            doc.Change(editor.undoRedoManager, doc.Selected, next, label);

        void Adjust(string label, string value, string minus, string plus, int axis)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label + "  " + value, GUILayout.ExpandWidth(true));
            int direction = GUILayout.Button(minus, GUILayout.Width(76)) ? -1 : 0;
            if (GUILayout.Button(plus, GUILayout.Width(76))) direction = 1;
            GUILayout.EndHorizontal();
            if (direction == 0) return;
            var old = doc.Current;
            var site = old.Copy();
            if (axis == 0) site.yaw = Mathf.Repeat(old.yaw + direction * Mathf.PI / 12, 2 * Mathf.PI);
            if (axis == 1) site.scale = Mathf.Clamp(old.scale + direction * .1f, .1f, 4);
            if (axis == 2) site.y = Mathf.Clamp(old.y + direction, -100, 500);
            if (site.yaw != old.yaw || site.scale != old.scale || site.y != old.y)
                Replace(site, "调整特效" + label);
        }

        public override void OnGUI()
        {
            if (doc == null) { GUILayout.Label(error ?? "请先打开地图"); return; }
            var sites = doc.Config.sites;
            var selected = doc.Current;
            GUILayout.BeginHorizontal();
            for (int i = 0; i < Modes.Length; i++)
            {
                bool old = GUI.enabled;
                GUI.enabled = old && (i == 0 ? sites.Length != 0 : i == 1 || selected != null);
                if (GUILayout.Toggle((int)mode == i, Modes[i], GUI.skin.button)) mode = (Mode)i;
                GUI.enabled = old;
            }
            GUILayout.EndHorizontal();
            if (mode == Mode.Place || sites.Length == 0)
            {
                DrawPalette();
                if (sites.Length == 0) return;
            }
            MapEditor.DrawSection(selected == null ? $"地图上有 {sites.Length} 处特效" :
                $"{Label(selected.id)}    {doc.Selected + 1} / {sites.Length}");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("上一处")) Locate(doc.Selected <= 0 ? sites.Length - 1 : doc.Selected - 1);
            if (GUILayout.Button("定位") && doc.Current != null) Locate(doc.Selected);
            if (GUILayout.Button("下一处")) Locate((doc.Selected + 1) % sites.Length);
            GUILayout.EndHorizontal();
            if (selected == null) { GUILayout.Label(Hint); return; }
            ShowGroup(selected.id);
            if (MapEffectConfig.UserSite(selected.id) && !works.Contains(selected.id))
                GUILayout.Label("缺少此自建作品，点位保留。请复制对应的特效文件和图片。");
            else if (editor.SceneCamera && (editor.SceneCamera.transform.position - Anchor(doc.Selected)).sqrMagnitude
                     >= doc.Config.drawDistance * doc.Config.drawDistance)
                GUILayout.Label("超出特效显示距离，点「定位」拉近查看。");
            Adjust("朝向", Mathf.Repeat(selected.yaw * Mathf.Rad2Deg, 360).ToString("0") + "°", "−15°", "+15°", 0);
            Adjust("比例", selected.scale.ToString("0.00"), "−0.1", "+0.1", 1);
            if (selected.id != 8 && selected.id != 9 && selected.id != 18 && selected.id != 23)
                Adjust("高度", selected.y.ToString("0.0"), "−1", "+1", 2);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(selected.enabled ? "停用" : "启用"))
            {
                var next = selected.Copy();
                next.enabled = !selected.enabled;
                Replace(next, next.enabled ? "启用特效" : "停用特效");
            }
            if (GUILayout.Button("删除"))
            {
                Replace(null, "删除特效");
                mode = doc.Config.sites.Length == 0 ? Mode.Place : Mode.Select;
            }
            GUILayout.EndHorizontal();
        }
    }
}
