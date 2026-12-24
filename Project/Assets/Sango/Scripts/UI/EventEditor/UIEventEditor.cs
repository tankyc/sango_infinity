using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Sango.Core;
using Sango.Core.Event;
using UnityEngine;
using UnityEngine.UI;

using Studio = Sango.Tools;

namespace Sango.UI
{
    /// <summary>项目页的全屏编辑器。列表、表单和选择器逐层返回，共享一份未提交草稿。</summary>
    public sealed partial class UIEventEditor : MonoBehaviour
    {
        static UIEventEditor instance;
        EventDatabase database;
        EventEditorDocument document;
        JObject Data => document.Data;
        readonly string[] sections = { "基础", "触发", "角色", "条件", "演出", "结果" };
        int section, libraryPage;
        float libraryOffset;
        string search = "", source = "", notice;
        bool dirty;
        Rect safeArea;
        Vector2Int resolution;
        RectTransform frame, modal, content;
        Font font;
        float height;

        sealed class Page
        {
            public string title;
            public Action draw;
            public float offset;
        }

        readonly Stack<Page> pages = new Stack<Page>();
        Page page;

        public static UIEventEditor Show()
        {
            if (instance) return instance;
            var root = Rect(null, "EventEditor");
            try
            {
                var canvas = root.gameObject.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 32000;
                var scaler = root.gameObject.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = Design;
                scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
                root.gameObject.AddComponent<GraphicRaycaster>();
                instance = root.gameObject.AddComponent<UIEventEditor>();
                instance.font = Resources.Load<Font>("siyuancn") ?? Resources.Load<Font>("kaiti");
                Paint(Fill(root, "Ink"), Ink);
                instance.frame = Rect(root, "SafeArea");
                instance.Fit();
                instance.database = ScenarioEventManager.Instance?.Database ?? new EventDatabase();
                instance.Library();
                instance.Run(() =>
                {
                    if (Application.isPlaying) instance.database.Reload();
                });
                return instance;
            }
            catch
            {
                Dispose(root);
                instance = null;
                throw;
            }
        }

        static Vector2 Design => Application.isMobilePlatform ? new Vector2(720,620) : new Vector2(1180,950);

        void Fit()
        {
            resolution = new Vector2Int(Screen.width, Screen.height);
            safeArea = Screen.safeArea;
            if (resolution.x <= 0 || resolution.y <= 0) return;
            var safe = safeArea.width > 0 ? safeArea : new Rect(0, 0, resolution.x, resolution.y);
            float scale = Mathf.Min(resolution.x / Design.x, resolution.y / Design.y);
            float span = Application.isMobilePlatform ? 1230 : 1520;
            float margin = Mathf.Max(0, (safe.width - span * scale) * .5f);
            frame.anchorMin = new Vector2((safe.xMin + margin) / resolution.x, safe.yMin / resolution.y);
            frame.anchorMax = new Vector2((safe.xMax - margin) / resolution.x, safe.yMax / resolution.y);
            frame.sizeDelta = Vector2.zero;
            if (modal && modal.Find("Safe") is RectTransform area)
            {
                area.anchorMin = frame.anchorMin;
                area.anchorMax = frame.anchorMax;
            }
        }

        void Update()
        {
            if (resolution.x != Screen.width || resolution.y != Screen.height || safeArea != Screen.safeArea) Fit();
            if (Input.GetKeyDown(KeyCode.Escape)) Run(Back);
        }

        void OnDestroy()
        {
            ReleaseCropSource();
            ReleasePicture();
            if (instance == this) instance = null;
        }

        void Run(Action action)
        {
            if (content) page.offset = Mathf.Max(0, content.anchoredPosition.y);
            try
            {
                action();
                if (this && gameObject.activeSelf && !modal) Render();
            }
            catch (Exception e)
            {
                if (this) Dialog(e.Message, null, "知道了");
            }
        }

        void Push(string title, Action draw)
        {
            pages.Push(page);
            page = new Page { title = title, draw = draw };
        }

        void Back()
        {
            if (modal) { Dismiss(); return; }
            if (pages.Count > 0) { page = pages.Pop(); return; }
            if (document != null)
            {
                if (dirty) Dialog("放弃本次未保存的修改？", Library, "放弃修改", true);
                else Library();
                return;
            }
            instance = null;
            Dispose((RectTransform)transform);
        }

        void Library()
        {
            pages.Clear();
            document = null;
            dirty = false;
            page = new Page { title = "事件编辑器", draw = Browse, offset = libraryOffset };
        }

        void Edit(EventEditorDocument draft)
        {
            if (document == null) libraryOffset = page.offset;
            document = draft;
            notice = null;
            dirty = draft.Source == "副本";
            section = 0;
            pages.Clear();
            page = new Page { draw = Form };
        }

        void Render()
        {
            for (int i = frame.childCount - 1; i >= 0; i--) Dispose((RectTransform)frame.GetChild(i));
            bool form = document != null && pages.Count == 0;
            var header = Band(frame, "Header", 0, 84);
            Paint(header, Slate);
            Button(Cell(header, 0, .16f), pages.Count > 0 ? "返回" : form ? "列表" : "退出", Back);
            string title = form ? (dirty ? "＊" : "") + (Str(Data, "Name", "新建事件")) : page.title;
            Studio.StudioButtonSkin.Brand(Label(Cell(header, .18f, form ? .66f : .72f), title, 30, Gold), Studio.StudioIcon.Book);
            if (form)
            {
                Button(Cell(header, .67f, .83f), "预览", Preview);
                Button(Cell(header, .83f, 1), "保存", Save, Jade, Ink);
            }
            else if (pages.Count == 0)
                Button(Cell(header, .73f, 1), "新建事件", () => Edit(EventEditorDocument.New(EventEditorDocument.NextId(database))), Jade, Ink);

            if (form)
            {
                var tabs = Band(frame, "Sections", 84, 78);
                for (int i = 0; i < sections.Length; i++)
                {
                    int n = i;
                    Button(Cell(tabs, i / 6f, (i + 1) / 6f), sections[i], () => { section = n; page.offset = 0; },
                        i == section ? Deep : Slate, i == section ? Jade : Muted);
                }
            }

            var view = Fill(frame, "Scroll", 6, form ? 166 : 90, 12, 6);
            Paint(view, Ink);
            view.gameObject.AddComponent<RectMask2D>();
            var scroll = view.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = view;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 56;
            content = Band(view, "Content", 0, 0);
            scroll.content = content;
            height = 0;
            pictureVisible = false;
            page.draw();
            if (!pictureVisible) ReleasePicture();
            content.sizeDelta = new Vector2(0, height + 10);
            content.anchoredPosition = new Vector2(0, Mathf.Clamp(page.offset, 0, Mathf.Max(0, height + 10 - view.rect.height)));
            var track = Fill(frame, "Track", 0, form ? 170 : 94, 4, 10);
            track.anchorMin = Vector2.right;
            track.offsetMin = new Vector2(-9, 10);
            var thumb = Fill(track, "Position");
            Paint(thumb, Deep).raycastTarget = false;
            void Position(Vector2 value)
            {
                float fraction = Mathf.Clamp01(view.rect.height / scroll.content.rect.height);
                thumb.gameObject.SetActive(fraction < 1);
                float bottom = Mathf.Clamp01(value.y) * (1 - fraction);
                thumb.anchorMin = new Vector2(0, bottom);
                thumb.anchorMax = new Vector2(1, bottom + fraction);
            }
            Position(scroll.normalizedPosition);
            scroll.onValueChanged.AddListener(Position);
        }

        void Browse()
        {
            var filtered = database.allEvents.Where(x => (source.Length == 0 || x.SourceTag == source)
                && Matches($"{x.Id} {x.Name} {x.Description} {x.Chain?.Name} {TriggerName(x.Trigger.Kind)}", search))
                .OrderByDescending(x => x.SourceTag == "自建").ToList();
            var tools = Row(80);
            Button(Cell(tools, 0, .56f), search.Length == 0 ? "搜索名称或编号" : "搜索　" + Short(search, 16), () =>
                InputBox("搜索事件", search, value =>
                {
                    search = value.Trim();
                    libraryPage = 0;
                    page.offset = 0;
                }), Slate, Muted);
            if (search.Length > 0) Button(Cell(tools, .56f, .71f), "清空", () => { search = ""; libraryPage = 0; page.offset = 0; });
            Button(Cell(tools, search.Length > 0 ? .71f : .56f, 1), (source.Length == 0 ? "全部来源" : source) + "　" + filtered.Count,
                () => Pick("按来源筛选", new[] { "", "自建", "内置", "Mod" }, k => k == "" ? "全部来源" : k, k =>
            {
                source = k;
                libraryPage = 0;
                page.offset = 0;
            }, source), Deep, Jade);
            if (notice != null) Hint(notice, Jade);
            if (filtered.Count == 0) Hint("没有匹配的事件。可切换来源、清空搜索或新建事件。");
            libraryPage = Pages(filtered.Count, libraryPage, p => libraryPage = p);
            foreach (var entry in filtered.Skip(libraryPage * PerPage).Take(PerPage))
            {
                var row = Row(85);
                var card = Cell(row, 0, 1);
                Button(card, "", () =>
                {
                    var draft = EventEditorDocument.Open(entry);
                    if (entry.SourceTag == "Mod") draft = draft.Copy(EventEditorDocument.NextId(database));
                    Edit(draft);
                });
                Label(Cell(card, .018f, .16f), entry.Id.ToString(), 23, Gold);
                Label(Cell(card, .16f, .61f), Short(entry.Name, 25), 26, entry.Enabled ? Bright : Muted);
                Label(Cell(card, .61f, .80f), entry.Enabled ? TriggerName(entry.Trigger.Kind) : "已停用", 21, entry.Enabled ? Muted : Red, TextAnchor.MiddleRight);
                Label(Cell(card, .81f, .985f), entry.SourceTag == "Mod" ? "模组副本" : entry.SourceTag, 21,
                    entry.SourceTag == "自建" ? Jade : Gold, TextAnchor.MiddleCenter);
            }
        }

        void Form()
        {
            switch (section)
            {
                case 0: Basics(); break;
                case 1: Trigger(); break;
                case 2: Slots(); break;
                case 3: Conditions(Data, "Conditions"); break;
                case 4: Stages(); break;
                case 5: Results(); break;
            }
        }

        void Save()
        {
            EventEditorValidator.Validate(Data, database);
            if (document.Override)
                Dialog("将保存为同编号的自建事件，优先于内置版本。删除自建版即可恢复原版。", () => Commit(false), "保存覆盖版");
            else Commit(false);
        }

        void Commit(bool delete)
        {
            int id = document.Id;
            if (delete) document.Delete(Sango.Path.CustomEditRootPath, database);
            else document.Save(Sango.Path.CustomEditRootPath, database);
            libraryOffset = 0;
            Library();
            search = source = "";
            libraryPage = 0;
            notice = delete ? $"已删除自建事件 #{id}" : $"已保存 #{id}　常规剧情需在剧本参数中启用剧本事件";
            database.Reload();
            if (!delete && database.Get(id)?.SourceTag != "自建") notice = $"#{id} 已写入，但未生效，请检查模组或事件文件";
        }
    }
}
