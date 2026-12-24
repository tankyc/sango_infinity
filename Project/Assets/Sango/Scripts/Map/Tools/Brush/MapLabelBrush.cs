using Sango.Render;
using Sango.Tools.UndoRedo;
using UnityEngine;

namespace Sango.Tools
{
    public sealed class MapLabelBrush : BrushBase
    {
        static readonly string[] Names = { "蓝", "红", "绿", "黄" };
        static readonly Color32[] Colors =
        {
            new Color32(0, 122, 255, 255), new Color32(255, 0, 0, 255),
            new Color32(0, 255, 0, 255), new Color32(255, 255, 0, 255)
        };
        int color, size = 24;
        bool snap = true, placing;
        string text = "标记";
        MapLabel selected, preview;

        public MapLabelBrush(MapEditor editor) : base(editor) { }

        public override void OnGUI()
        {
            MapEditor.DrawSection("标记内容");
            string lastText = text;
            int lastColor = color, lastSize = size;
            text = GUILayout.TextField(text, 80);
            color = GUILayout.SelectionGrid(color, Names, 4);
            GUILayout.Label($"字号   {size}");
            size = Mathf.RoundToInt(GUILayout.HorizontalSlider(size, 12, 48));
            snap = GUILayout.Toggle(snap, "贴合格子中心");
            if (preview && (text != lastText || color != lastColor || size != lastSize))
                preview.UpdateLabel(text, Colors[color], size);
            if (selected && selected.isAdded)
            {
                GUILayout.Label("已选中  " + selected.labelText + "    点按目的地移动");
                if (GUILayout.Button("删除选中标记")) DeleteSelection();
            }
            else if (GUILayout.Button(placing ? "停止放置" : "放置新标记"))
            {
                if (placing) Clear();
                else BeginPlacement();
            }
            GUILayout.Label(placing ? "点按地图放置，开启连续放置可重复使用。" : "点按已有标记选择，点按其他位置移动。");
        }

        void BeginPlacement()
        {
            if (string.IsNullOrWhiteSpace(text)) { editor.autoSave.ShowSaveNotification("请输入标记文字"); return; }
            Clear();
            placing = true;
            if (!MapEditor.TouchMode)
            {
                preview = new GameObject("Label preview").AddComponent<MapLabel>();
                preview.Initialize(editor.map, text, Vector3.zero, Colors[color], size);
                preview.visible = true;
            }
        }

        public override void Clear()
        {
            placing = false;
            selected = null;
            if (preview) preview.Destroy();
            preview = null;
        }

        internal void CancelSelection() => selected = null;

        Vector3 Target(Vector3 point)
        {
            if (snap)
            {
                var coord = editor.map.PositionToCoords(point);
                point = editor.map.CoordsToPosition(coord.x, coord.y);
            }
            point.y += 5;
            return point;
        }

        public override void Update()
        {
            if (Input.GetMouseButtonDown(1)) { Clear(); return; }
            if (Input.GetKeyDown(KeyCode.Space) && GUIUtility.keyboardControl == 0) BeginPlacement();
            if (selected && !selected.isAdded) selected = null;
            if (selected && GUIUtility.keyboardControl == 0 && Input.GetKeyDown(KeyCode.Delete)) { DeleteSelection(); return; }
            if (!editor.TryGetTerrainPoint(out var point)) return;
            if (preview) preview.position = Target(point);
            if (editor.PointerPressed) Modify(point, editor);
        }

        public override void Modify(Vector3 point, MapEditor editor)
        {
            if (placing)
            {
                if (string.IsNullOrWhiteSpace(text)) return;
                var label = editor.map.mapLabelSet.AddLabel(text, Target(point), Colors[color], size);
                editor.undoRedoManager.AddCommand(new LabelEdit(editor.map, label, LabelEdit.Kind.Create));
                if (!editor.AlternateHeld) Clear();
                return;
            }
            if (selected)
            {
                var destination = Target(point);
                if (destination != selected.position)
                    editor.undoRedoManager.AddCommand(new LabelEdit(editor.map, selected, LabelEdit.Kind.Move, destination), true);
                selected = null;
                return;
            }
            selected = editor.map.mapLabelSet.FindLabelAtPosition(point, MapEditor.TouchMode ? 18f : 10f);
            if (selected) editor.autoSave.ShowSaveNotification("已选中 " + selected.labelText + "，点按目标移动");
        }

        void DeleteSelection()
        {
            editor.undoRedoManager.AddCommand(new LabelEdit(editor.map, selected, LabelEdit.Kind.Delete), true);
            selected = null;
        }

        // Keep one identity across create/move/delete. Only the command that detached it
        // owns the hidden object, so trimming older commands cannot destroy a live label.
        internal sealed class LabelEdit : IUndoableCommand
        {
            internal enum Kind { Create, Move, Delete }
            readonly MapRender map;
            readonly MapLabel label;
            readonly Kind kind;
            readonly Vector3 before, after;
            int index;
            bool detached;

            internal LabelEdit(MapRender map, MapLabel label, Kind kind, Vector3 after = default)
            {
                this.map = map;
                this.label = label;
                this.kind = kind;
                before = label.position;
                this.after = after;
            }

            public string Description => kind == Kind.Create ? "创建标记" : kind == Kind.Move ? "移动标记" : "删除标记";
            public void Execute() => Apply(true);
            public void Undo() => Apply(false);
            public void Redo() => Apply(true);

            void Apply(bool forward)
            {
                if (kind == Kind.Move) { label.position = forward ? after : before; return; }
                var labels = map.mapLabelSet.labels;
                if ((kind == Kind.Create) == forward)
                {
                    labels.Insert(Mathf.Min(index, labels.Count), label);
                    map.AddStatic(label);
                    detached = false;
                }
                else
                {
                    index = labels.IndexOf(label);
                    labels.RemoveAt(index);
                    map.Remove(label);
                    label.visible = false;
                    detached = true;
                }
            }

            public void Destroy()
            {
                if (detached && label) label.Destroy();
            }
        }
    }
}
