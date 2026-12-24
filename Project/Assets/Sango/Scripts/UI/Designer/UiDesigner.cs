using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Node = Sango.UI.JsonWindowLayout.Node;

using Studio = Sango.Tools;

namespace Sango.UI
{
    /// <summary>从项目子界面打开，关闭时销毁整个编辑器。编辑器及预览不进入游戏窗口栈。</summary>
    public sealed partial class UiDesigner : MonoBehaviour
    {
        static UiDesigner instance;
        UiDesignStore store;
        bool live, reloaded, titleButton;
        string windowName, windowLabel;
        RectTransform modal, center, left, right;
        Transform content;
        Text status, fileTitle, problem;
        Button undo, redo, copySelection, deleteSelection;
        Text previewCaption, saveCaption;
        UiDesignDocument doc;
        public UiDesignDocument Document => doc;

        public static UiDesigner Show(UiDesignStore storage = null)
        {
            if (instance) return instance;
            var root = Rect(null, "UiDesigner");
            try
            {
                var canvas = root.gameObject.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 32000;
                var scaler = root.gameObject.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1600, 900);
                scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
                root.gameObject.AddComponent<GraphicRaycaster>();
                instance = root.gameObject.AddComponent<UiDesigner>();
                instance.store = storage ?? new UiDesignStore();
                instance.live = storage == null && Application.isPlaying;
                instance.Build();
                return instance;
            }
            catch
            {
                DeleteObject(root.gameObject);
                instance = null;
                throw;
            }
        }

        void Build()
        {
            font = Resources.Load<Font>("siyuancn") ?? Resources.Load<Font>("kaiti");
            Tint(Fill(transform, "Background"), Ink, true);
            content = transform;
            if (Application.isMobilePlatform)
            {
                var frame = Fill(transform, "SafeFrame");
                EditorMobileLayout.Install(frame, new Vector2(1600, 900));
                content = frame;
            }
            var bar = Tint(Fill(content, "Header"), Header);
            bar.anchorMin = Vector2.up;
            bar.offsetMin = new Vector2(0, -68);
            Studio.StudioButtonSkin.Brand(Label(bar, "界面工坊", 20, 0, 148, 68, 25, Gold), Studio.StudioIcon.Sliders);
            fileTitle = Label(bar, "", 184, 0, 346, 68, 18);
            var buttons = At(bar, "Actions", -800, 14, 800, 40);
            buttons.anchorMin = buttons.anchorMax = Vector2.one;
            Btn(buttons, "Lua 脚本", -252, 0, 110, 40, EditScript, Deep, Jade);
            Btn(buttons, "原版窗口", -130, 0, 116, 40, () => ConfirmDiscard(BrowseOriginals), Deep, Jade);
            Btn(buttons, "新建", 0, 0, 82, 40, () => ConfirmDiscard(New));
            Btn(buttons, "打开", 90, 0, 82, 40, () => ConfirmDiscard(Open));
            undo = Btn(buttons, "撤销", 196, 0, 82, 40, () => History(false));
            redo = Btn(buttons, "重做", 286, 0, 82, 40, () => History(true));
            previewCaption = Btn(buttons, "交互预览", 392, 0, 112, 40, Preview, Deep, Jade).GetComponentInChildren<Text>();
            saveCaption = Btn(buttons, "保存为模组", 512, 0, 144, 40, Save, Jade, Ink).GetComponentInChildren<Text>();
            Btn(buttons, "退出", 680, 0, 100, 40, () => ConfirmDiscard(Exit));

            left = Tint(Fill(content, "Library", 0, 70, 0, 38), Slate);
            left.anchorMax = Vector2.up;
            left.offsetMax = new Vector2(310, -70);
            right = Tint(Fill(content, "Inspector", 0, 70, 0, 38), Slate);
            right.anchorMin = Vector2.right;
            right.offsetMin = new Vector2(-348, 38);
            center = Fill(content, "Canvas", 312, 70, 350, 38);
            var foot = Tint(Fill(content, "Status"), Header);
            foot.anchorMax = Vector2.right;
            foot.offsetMax = new Vector2(0, 36);
            status = Write(Fill(foot, "Message", 18, 0, 18, 0), "", 16, Muted);
            BuildBoard();
            BuildLibrary();
            BuildInspector();
            LoadDesign(Sample("Report"), "许昌军报", true);
        }

        void Status(string message, bool error = false)
        {
            status.text = message;
            status.color = error ? Danger : Muted;
        }

        void UpdateTitle()
        {
            fileTitle.text = windowName + (doc.Dirty ? "  *" : "") + "     /     " + doc.Count + " 个节点";
            previewCaption.text = original == null ? "交互预览" : "对照预览";
            saveCaption.text = original == null ? "保存为模组" : "保存补丁";
            undo.interactable = doc.CanUndo;
            redo.interactable = doc.CanRedo;
        }

        static JsonWindowLayout Sample(string key) =>
            JsonWindowLayout.Parse(Resources.Load<TextAsset>("JsonUI/" + key).text);

        void LoadDesign(JsonWindowLayout layout, string label, bool showButton, string name = null)
        {
            var next = new UiDesignDocument(layout);
            Render(next);
            original = null;
            doc = next;
            windowLabel = label;
            titleButton = showButton;
            windowName = name ?? doc.Nodes[0].name;
            selection.Clear();
            treeContent.anchoredPosition = Vector2.zero;
            if (name == null) store.BeginNew();
            Dismiss();
            Fit();
            Select(doc.Count > 1 ? 1 : 0);
            Status(Application.isMobilePlatform ? "点按或拖入元件    /    拖动四角调整大小    /    双指缩放和平移    /    从层级开启多选" :
                "点击或拖入元件    /    Ctrl 多选    /    拖角缩放    /    滚轮缩放画布    /    中键平移    /    Ctrl + S 保存");
        }

        void New()
        {
            var layout = new JsonWindowLayout { version = 1, mode = "create", nodes = new[]
            {
                new Node { name = "window_mod_custom", kind = "image", min = new float[2], max = new[] { 1f,1f },
                    size = new float[2], color = "#0D1724BD", raycast = true, order = 341 },
                new Node { name = "Window", kind = "ui.window", parent = 0,
                    size = new[] { 960f,600f }, text = "自定义窗口" },
                new Node { name = "Back", kind = "ui.confirm", parent = 1, pos = new[] { 0f,-210f },
                    size = new[] { 130f,44f }, text = "返回", click = "close" }
            }};
            LoadDesign(layout, "自定义窗口", true);
        }

        RectTransform Dialog(string title, float w, float h)
        {
            Dismiss();
            modal = Tint(Fill(content, "Modal"), new Color(0, .02f, .04f, .75f), true);
            var box = Tint(Mid(modal, "Dialog", w, h), Slate, true);
            Tint(At(box, "Top", 0, 0, w, 3), Jade);
            Label(box, title, 26, 12, w - 148, 52, 23, Gold);
            Btn(box, "取消", w - 112, 20, 88, 36, Dismiss);
            problem = Label(box, "", 24, h - 68, w - 196, 58, 15, Danger);
            return box;
        }

        void Dismiss()
        {
            if (modal) DeleteObject(modal.gameObject);
            modal = null;
            problem = null;
            UiDesignAssets.Release();
        }

        void ConfirmDiscard(Action next)
        {
            if (!doc.Dirty) { next(); return; }
            var p = Dialog("放弃未保存的更改？", 560, 206);
            Label(p, "继续后，当前画布上的修改将丢失。", 26, 67, 500, 54);
            Btn(p, "放弃并继续", 384, 140, 152, 42, () => { Dismiss(); next(); }, Tile, Danger);
        }

        void Open()
        {
            var box = Dialog("打开窗口   /   其他模组仅另存为副本", 820, 638);
            var list = Scroll(Fill(box, "Windows", 24, 84, 24, 72), out _);
            int y = 0;
            void Row(string caption, Action open)
            {
                Btn(list, caption, 0, y, 772, 44, open);
                y += 50;
            }
            Row("示例    /    许昌军报", () => LoadDesign(Sample("Report"), "许昌军报", true));
            Row("示例    /    研习与军议", () => LoadDesign(Sample("Council"), "研习与军议", true));
            foreach (var entry in store.ListWindows())
                Row(entry.Source + "    /    " + entry.Name, () =>
                    LoadDesign(store.Open(entry), entry.Label ?? entry.Name, entry.TitleButton,
                        entry.IsMine ? entry.Name : entry.Name + "_copy"));
            list.sizeDelta = new Vector2(0, y);
        }

        void Save()
        {
            if (original != null) { SaveOriginal(); return; }
            var box = Dialog("保存到「我的界面设计」", 700, 372);
            Label(box, "窗口标识", 24, 82, 110, 42);
            var name = Field(box, "FileName", windowName, 142, 82, 534, 42);
            Label(box, "入口文字", 24, 138, 110, 42);
            var label = Field(box, "MenuLabel", windowLabel, 142, 138, 534, 42);
            bool menu = titleButton;
            Button choice = null;
            string ToggleLabel() => menu ? "标题页入口   已开启" : "标题页入口   已关闭";
            choice = Btn(box, ToggleLabel(), 142, 194, 234, 42, () =>
            {
                menu = !menu;
                choice.GetComponentInChildren<Text>().text = ToggleLabel();
            }, Deep, Jade);
            Label(box, "标识须以 window_mod_ 开头。修改标识将另存为新窗口。", 24, 250, 640, 40, 16, Muted);
            bool hasExit = false;
            for (int i = 0; i < views.Length; i++)
            {
                if (doc.Nodes[i].click != "close" || !views[i].gameObject.activeInHierarchy ||
                    !views[i].TryGetComponent<Button>(out var b) || !b.IsInteractable()) continue;
                hasExit = true;
                break;
            }
            if (!hasExit) problem.text = "未找到可用的关闭按钮。建议给按钮设置 close 并预览，避免打开后无法返回。";
            Btn(box, "保存", 526, 302, 150, 46, () =>
            {
                string id = name.text.Trim(), title = label.text.Trim();
                var path = store.SaveWindow(id, doc.Layout, menu, title);
                windowName = id;
                windowLabel = title;
                titleButton = menu;
                doc.MarkSaved();
                UpdateTitle();
                ShowTree(false);
                Dismiss();
                Status("已保存至 " + path);
                if (live)
                {
                    try { store.Reload(); reloaded = true; }
                    catch (Exception ex) { Status("已保存，重载失败  " + ex.Message, true); return; }
                    Status("已保存并重载 " + id + (menu ? "，退出工坊后可在标题页打开。" : "。") +
                        (store.IsEnabled ? "" : "重启后请在模组管理中启用「我的界面设计」。"));
                }
            }, Jade, Ink);
        }

        void Exit()
        {
            DeleteObject(gameObject);
            if (!reloaded) return;
            // 重载后先复原底层标题，再显示项目，避免旧项目实例遮挡新标题或丢失返回层级。
            bool inProject = Window.Instance.IsOpen("window_start_project");
            if (inProject) Window.Instance.Close("window_start_project");
            if (Window.Instance.IsOpen("window_start"))
            {
                Window.Instance.Close("window_start");
                var title = Window.Instance.Open<UIStart>("window_start");
                if (title) title.RestoringDesigner = true;
            }
            if (inProject) Window.Instance.Open("window_start_project");
        }

        void OnDestroy()
        {
            if (instance != this) return;
            instance = null;
            UiDesignAssets.Release();
        }

        static bool Ctrl => Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl) ||
            Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand);

        void Update()
        {
            if (!Input.anyKeyDown || dragging || ghost) return;
            var selected = EventSystem.current ? EventSystem.current.currentSelectedGameObject : null;
            if (selected && selected.TryGetComponent<InputField>(out var field) && field.isFocused) return;
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (modal) Dismiss();
                else ConfirmDiscard(Exit);
            }
            else if (!modal)
            {
                if (Ctrl && Input.GetKeyDown(KeyCode.S)) Safe(Save);
                else if (Ctrl && Input.GetKeyDown(KeyCode.Z)) Safe(() => History(false));
                else if (Ctrl && Input.GetKeyDown(KeyCode.Y)) Safe(() => History(true));
                else if (Ctrl && Input.GetKeyDown(KeyCode.D)) Safe(Duplicate);
                else if (Input.GetKeyDown(KeyCode.Delete)) Safe(Delete);
            }
        }
    }
}
