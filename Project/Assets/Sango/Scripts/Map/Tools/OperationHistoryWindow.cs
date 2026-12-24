using Sango.Tools.UndoRedo;
using UnityEngine;

namespace Sango.Tools
{
    /// <summary>直接查看命令时间线，分页使手机也能选到每一步，窗口隐藏时不维护列表。</summary>
    public class OperationHistoryWindow
    {
        readonly UndoRedoManager history;
        readonly MapEditor editor;
        public EditorWindow window;
        const int PageSize = 6;
        int page;
        string summary;
        bool followCursor = true;

        public OperationHistoryWindow(MapEditor editor)
        {
            this.editor = editor;
            history = editor.undoRedoManager;
            var rect = new UnityEngine.Rect(Mathf.Clamp(850, 0, Mathf.Max(0, Screen.width - 280)),
                Mathf.Clamp(100, 0, Mathf.Max(0, Screen.height - 376)), 280, 376);
            window = EditorWindow.AddWindow(2, rect, DrawWindow, "操作历史");
            window.visible = false;
            history.HistoryChanged += UpdateHistoryList;
        }

        public void ToggleWindow()
        {
            window.visible = !window.visible;
            if (window.visible) UpdateHistoryList();
        }

        public void UpdateHistoryList()
        {
            followCursor = true;
            summary = null;
        }

        void DrawWindow(int windowID, EditorWindow target)
        {
            if (followCursor)
            {
                page = history.AppliedCount / PageSize;
                followCursor = false;
            }
            if (summary == null)
                summary = $"步骤 {history.AppliedCount} / {history.Count}    笔画约 {history.HistoryBytes / 1048576f:0.0} MiB";
            GUILayout.Label(summary);

            Color background = GUI.backgroundColor;
            Color color = GUI.color;
            int first = page * PageSize;
            int last = Mathf.Min(first + PageSize - 1, history.Count);
            int selected = -1;
            for (int i = first; i <= last; ++i)
            {
                GUI.color = i > history.AppliedCount ? color * new Color(1, 1, 1, .6f) : color;
                string label = i == 0 ? "本段起点" : history[i - 1].Description;
                if (GUILayout.Toggle(i == history.AppliedCount, label, GUI.skin.button, GUILayout.Height(38))
                    && i != history.AppliedCount) selected = i;
            }
            GUI.backgroundColor = background;
            GUI.color = color;
            GUILayout.FlexibleSpace();

            var enabled = GUI.enabled;
            GUILayout.BeginHorizontal();
            GUI.enabled = enabled && page > 0;
            if (GUILayout.Button("前一页", GUILayout.Height(38))) page--;
            GUI.enabled = enabled && last < history.Count;
            if (GUILayout.Button("后一页", GUILayout.Height(38))) page++;
            GUI.enabled = enabled;
            GUILayout.EndHorizontal();

            if (selected < 0 || editor.IsPainting) return;
            editor.mapLabel_brush.CancelSelection();
            history.MoveTo(selected);
        }
    }
}
