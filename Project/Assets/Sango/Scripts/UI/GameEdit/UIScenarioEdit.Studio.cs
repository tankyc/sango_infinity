using System;
using Sango.Core;
using Sango.Tools;
using UnityEngine;
using UnityEngine.UI;
using static Sango.Tools.StudioUI;
using Box = UnityEngine.Rect;

namespace Sango.UI
{
    public partial class UIScenarioEdit
    {
        static readonly string[] Sections = { "概览", "武将", "势力", "军团", "城市" };
        static readonly StudioIcon[] Symbols = { StudioIcon.Book, StudioIcon.Diamond, StudioIcon.Flag, StudioIcon.Hex, StudioIcon.Tower };
        RectTransform safeFrame, desk, home, document, table, overview, facts, preview, story;
        RawImage backdrop, scenery;
        Text brand, headline, subhead, stateLabel, previewName, era, rowStatus, hint, fileLabel;
        ActionButton open, template, blank, leave, back, check, copy, save, day;
        readonly ActionButton[] sections = new ActionButton[5], stats = new ActionButton[4], tools = new ActionButton[7];
        readonly Text[] counts = new Text[4], prompts = new Text[8];
        readonly ActionButton[] numbers = new ActionButton[3];
        Vector2 previousSize;

        static RawImage Landscape(Transform parent)
        {
            var picture = Node(parent, "山河").gameObject.AddComponent<RawImage>();
            picture.raycastTarget = false;
            picture.rectTransform.Stretch();
            var ink = Surface(picture.transform, "墨色", Ink);
            ink.fade = true;
            ink.rectTransform.Stretch();
            return picture;
        }

        static void Crop(RawImage image)
        {
            if (!image.texture) return;
            var r = image.rectTransform.rect;
            if (r.height <= 0 || r.width <= 0) return;
            float scale = r.width * image.texture.height / (r.height * image.texture.width);
            float u = Mathf.Min(1,scale), v = Mathf.Min(1,1/scale);
            image.uvRect = new Box((1-u)*.82f, (1-v)*.44f, u, v);
        }

        void SetLandscape(bool visible)
        {
            if (!backdrop) return;
            if (visible)
            {
                backdrop.gameObject.SetActive(true);
                if (!backdrop.texture) backdrop.texture = scenery.texture = Resources.Load<Texture2D>("MapStudioLandscape");
                Crop(backdrop);
                Crop(scenery);
            }
            else if (backdrop.texture)
            {
                var texture = backdrop.texture;
                scenery.texture = backdrop.texture = null;
                Resources.UnloadAsset(texture);
            }
        }

        internal static InputField InputBox(Transform parent, string placeholder, bool multiline = false)
        {
            var frame = Surface(parent, placeholder, Ink, 6, true, true);
            var input = frame.gameObject.AddComponent<InputField>();
            var anchor = multiline ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft;
            var text = Caption(frame.transform, "", 18, Paper, anchor);
            text.rectTransform.Stretch(14, 9);
            var empty = Caption(frame.transform, placeholder, 16, Muted, anchor);
            empty.rectTransform.Stretch(14, 9);
            input.targetGraphic = frame;
            input.textComponent = text;
            input.placeholder = empty;
            input.lineType = multiline ? InputField.LineType.MultiLineNewline : InputField.LineType.SingleLine;
            input.customCaretColor = true;
            input.caretColor = Jade;
            input.selectionColor = Selected;
            NavigationOff(input);
            return input;
        }

        static void Dock(RectTransform r, Transform parent)
        {
            r.SetParent(parent, false);
            r.localScale = Vector3.one;
            r.anchorMin = r.anchorMax = r.pivot = Vector2.up;
        }

        // Keep the prefab's item template and ScrollRect bindings, including touch scrolling.
        static void StyleDropdown(UIDropdownField field, Transform parent)
        {
            var d = field.dropdown;
            var r = (RectTransform)d.transform;
            Dock(r, parent);
            d.image.sprite = null;
            d.image.color = Control;
            d.gameObject.AddComponent<StudioButtonSkin>();
            var arrow = r.Find("Arrow");
            if (arrow)
            {
                arrow.gameObject.SetActive(false);
                var icon = Icon(r,StudioIcon.Arrow,Jade).rectTransform;
                icon.anchorMin = icon.anchorMax = new Vector2(1,.5f);
                icon.pivot = new Vector2(.5f,.5f);
                icon.anchoredPosition = new Vector2(-22,0);
                icon.sizeDelta = new Vector2(17,17);
                icon.localEulerAngles = new Vector3(0,0,-90);
            }
            NavigationOff(d);
            foreach (var outline in d.GetComponentsInChildren<TextOutline>(true)) outline.enabled = false;
            foreach (Text text in new[] { d.captionText, d.itemText })
            {
                text.rectTransform.localScale = Vector3.one;
                text.rectTransform.Stretch();
                text.rectTransform.offsetMin = new Vector2(text == d.captionText ? 14 : 30, 0);
                text.rectTransform.offsetMax = new Vector2(-28, 0);
                text.font = Resources.Load<Font>("siyuancn");
                text.fontSize = 17;
                text.color = Paper;
                text.alignment = TextAnchor.MiddleLeft;
                text.supportRichText = false;
                text.resizeTextForBestFit = true;
                text.resizeTextMinSize = 12;
                text.resizeTextMaxSize = 17;
            }
            var list = d.template.GetComponent<Image>();
            list.sprite = null;
            list.color = Ink;
            var item = d.itemText.GetComponentInParent<Toggle>(true);
            item.image.sprite = null;
            item.image.color = Control;
            item.graphic.color = Jade;
            NavigationOff(item);
            ((RectTransform)item.transform).SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 46);
            var scroller = d.template.GetComponent<ScrollRect>();
            scroller.content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 50);
            if (scroller.verticalScrollbar) StyleBar(scroller.verticalScrollbar);
            d.template.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 190);
        }

        void BuildStudio()
        {
            // The shipped content package also supplies the editable table and dropdown templates.
            foreach (Transform child in transform) child.gameObject.SetActive(false);
            Surface(transform, "底色", Ink, hit:true).rectTransform.Stretch();
            backdrop = Landscape(transform);
            safeFrame = Node(transform,"安全区");
            EditorMobileLayout.Install(safeFrame, new Vector2(980,660));
            gameObject.AddComponent<StudioConsoleGuard>();
            desk = Node(safeFrame,"剧本工坊");
            home = Node(desk,"首页");
            home.Stretch();
            menuObject = home.gameObject;
            brand = Caption(home,SeriesTitle+"    /    创作工坊",18,Gold);
            headline = Caption(home,"剧本编辑器",62,Paper,script:true);
            subhead = Caption(home,"编排武将与势力，书写新的天下格局。",17,Muted);
            open = new ActionButton(home,"打开自建剧本",StudioIcon.Folder,null,20);
            open.Paint(Jade,Ink);
            loadButton = open.button;
            template = new ActionButton(home,"从模板创建",StudioIcon.Book,null,19);
            newButton = template.button;
            blank = new ActionButton(home,"新建空白剧本",StudioIcon.Add,CreateBlank,19);
            leave = new ActionButton(home,"返回",StudioIcon.Back,OnBack,17);

            document = Node(desk,"编辑台");
            document.Stretch();
            contentObject = document.gameObject;
            Surface(document,"纸面", Ink, hit:true).rectTransform.Stretch();
            back = new ActionButton(document,"剧本工坊",StudioIcon.Back,OnBackToMenu,18);
            back.Paint(Control,Gold);
            scenarioNameText = Caption(document,"",23,Paper);
            stateLabel = Caption(document,"",15,Jade,TextAnchor.MiddleRight);
            check = new ActionButton(document,"检查",StudioIcon.Eye,RunChecks,17);
            copy = new ActionButton(document,"另存副本",StudioIcon.Book,()=>SaveDocument(true),17);
            save = new ActionButton(document,"保存",StudioIcon.Save,null,17);
            save.Paint(Jade,Ink);
            saveButton = save.button;
            hint = Caption(document,"",15,Muted,TextAnchor.MiddleRight);
            for (int i=0; i<sections.Length; ++i)
            {
                int index = i;
                sections[i] = new ActionButton(document,Sections[i],Symbols[i],()=>SetTab(index),17);
            }

            overview = Node(document,"剧本概览");
            infoTabPage = overview.gameObject;
            facts = Surface(overview,"开局设定",Panel,10,true).rectTransform;
            story = Surface(overview,"剧本简介",Panel,10,true).rectTransform;
            preview = Node(overview,"题图");
            scenery = Landscape(preview);
            previewName = Caption(preview,"",38,Paper,script:true);
            previewName.resizeTextForBestFit = scenarioNameText.resizeTextForBestFit = true;
            previewName.resizeTextMinSize = scenarioNameText.resizeTextMinSize = 14;
            previewName.resizeTextMaxSize = 38;
            scenarioNameText.resizeTextMaxSize = 23;
            era = Caption(preview,"",17,Gold);
            fileLabel = Caption(preview,"",14,Muted);
            for (int i=0; i<stats.Length; ++i)
            {
                int index = i+1;
                stats[i] = new ActionButton(overview,Sections[index],Symbols[index],()=>SetTab(index),16);
                stats[i].Paint(Control,Muted);
                counts[i] = Caption(stats[i].Rect,"",25,Gold,TextAnchor.MiddleCenter);
            }
            string[] names = { "剧本名称", "编号", "开局年份", "月份", "开局日", "剧本类型", "寿命模式", "关联地图" };
            for (int i=0; i<names.Length; ++i) prompts[i] = Caption(facts,names[i],16,Muted);
            infoNameInput = InputBox(facts,"填写剧本名称");
            for (int i=0; i<3; ++i) numbers[i] = new ActionButton(facts,names[i+1],StudioIcon.None,null,18);
            idButton = numbers[0].button;
            idText = numbers[0].label;
            yearButton = numbers[1].button;
            yearText = numbers[1].label;
            monthButton = numbers[2].button;
            monthText = numbers[2].label;
            day = new ActionButton(facts,"开局日",StudioIcon.None,ChooseDay,18);
            if (!lifeModeDropdownField) lifeModeDropdownField = Instantiate(typeDropdownField, typeDropdownField.transform.parent);
            StyleDropdown(typeDropdownField, facts);
            StyleDropdown(lifeModeDropdownField, facts);
            StyleDropdown(mapTypeDropdownField, facts);
            Caption(story,"剧本简介",18,Gold).rectTransform.Place(new Box(20,9,160,32));
            descriptionInput = InputBox(story,"写下时代背景与开局局势…",true);
            table = Node(document,"对象列表");
            // Older content bundles nest the filter strip inside object_display.
            foreach (Selectable old in new Selectable[] { filterInput,filterButton,filterClearButton,selectAllButton,unSelectAllButton })
            {
                if (!old || !old.transform.IsChildOf(objectList.transform)) continue;
                var strip = old.transform;
                while (strip.parent != objectList.transform) strip = strip.parent;
                strip.gameObject.SetActive(false);
            }
            Dock((RectTransform)objectList.transform,table);
            StyleTable();
            filterInput = InputBox(table,"按名称、编号或属性筛选");
            string[] actions = { "筛选", "清空", "全选", "取消选择", "新增", "删除", "导入城市" };
            for (int i=0;i<actions.Length;++i)
                tools[i] = new ActionButton(table,actions[i],i==4 ? StudioIcon.Add : StudioIcon.None,null,16);
            filterButton = tools[0].button;
            filterClearButton = tools[1].button;
            selectAllButton = tools[2].button;
            unSelectAllButton = tools[3].button;
            createButton = tools[4].button;
            deleteButton = tools[5].button;
            importButton = tools[6].button;
            tools[4].Paint(Selected,Jade);
            tools[5].Paint(Control,Danger);
            tools[6].Paint(Selected,Jade);
            rowStatus = Caption(table,"",15,Muted,TextAnchor.MiddleCenter);
            LayoutStudio();
        }

        void StyleTable()
        {
            var font = Resources.Load<Font>("siyuancn");
            foreach (var outline in objectList.GetComponentsInChildren<TextOutline>(true)) outline.enabled = false;
            foreach (var text in objectList.GetComponentsInChildren<Text>(true))
            {
                text.font = font;
                text.fontSize = 15;
                text.resizeTextMaxSize = 15;
                text.resizeTextMinSize = 11;
                text.resizeTextForBestFit = true;
            }
            foreach (var image in objectList.GetComponentsInChildren<Image>(true))
            {
                switch (image.name)
                {
                    case "t": case "l": case "r": case "d": case "line": case "line_1":
                        image.enabled = false;
                        break;
                    case "item_person_title_bg": case "bg":
                        image.sprite = null;
                        image.color = Panel;
                        break;
                }
            }
            int index = 0;
            foreach (var row in objectList.uIObjectListItems)
            {
                var bg = row.transform.Find("bg");
                if (bg && bg.TryGetComponent<Image>(out var image))
                    image.color = ++index%2 == 0 ? new Color32(29,47,59,255) : Panel;
            }
            foreach (var sort in objectList.GetComponentsInChildren<UISortButton>(true))
            {
                if (!sort.button || !sort.button.image) continue;
                sort.button.image.sprite = null;
                sort.button.image.color = Selected;
                foreach (var caption in sort.GetComponentsInChildren<Text>(true)) caption.color = Paper;
            }
            StyleBar(objectList.scrollbar);
            StyleBar(objectList.scrollbar_h);
        }

        static void StyleBar(Scrollbar bar)
        {
            bar.image.sprite = null;
            bar.image.color = Selected;
            if (bar.TryGetComponent<Image>(out var track) && track != bar.image)
            {
                track.sprite = null;
                track.color = Control;
            }
        }

        void LateUpdate()
        {
            if (safeFrame && previousSize != safeFrame.rect.size) LayoutStudio();
        }

        void LayoutStudio()
        {
            previousSize = safeFrame.rect.size;
            float scale = previousSize.y / (Application.isMobilePlatform ? 644 : 768);
            scale = Mathf.Max(.01f, Mathf.Min(scale,previousSize.x/980));
            float w = previousSize.x/scale, h = previousSize.y/scale;
            desk.localScale = new Vector3(scale,scale,1);
            desk.Place(new Box(0,0,w,h));
            float x = w*.082f, y = (h-474)*.46f;
            brand.rectTransform.Place(new Box(x,y,370,28));
            headline.rectTransform.Place(new Box(x-3,y+30,370,88));
            subhead.rectTransform.Place(new Box(x,y+120,390,32));
            open.Set(new Box(x,y+193,315,62));
            template.Set(new Box(x,y+267,315,60));
            blank.Set(new Box(x,y+339,315,60));
            leave.Set(new Box(x,y+427,115,47));
            back.Set(new Box(20,14,138,48));
            scenarioNameText.rectTransform.Place(new Box(180,12,w-670,52));
            stateLabel.rectTransform.Place(new Box(w-490,14,108,48));
            check.Set(new Box(w-362,14,95,48));
            copy.Set(new Box(w-257,14,125,48));
            save.Set(new Box(w-122,14,102,48));
            for (int i=0;i<sections.Length;++i) sections[i].Set(new Box(20+i*115,78,106,46));
            hint.rectTransform.Place(new Box(595,78,w-615,46));
            overview.Place(new Box(20,140,w-40,h-160));
            float left = (w-56)*.49f, right = w-56-left, rx = left+16, height = h-160;
            float top = height*.5f;
            preview.Place(new Box(0,0,left,top-103));
            era.rectTransform.Place(new Box(22,16,left-44,30));
            previewName.rectTransform.Place(new Box(21,49,left-42,58));
            fileLabel.rectTransform.Place(new Box(22,top-151,left-44,31));
            for (int i=0;i<4;++i)
            {
                float tile = (left+9)/4-9;
                var action = stats[i];
                action.Set(new Box(i*(tile+9),top-93,tile,80));
                action.glyph.rectTransform.Place(new Box(tile/2-29,10,19,19));
                action.label.rectTransform.Place(new Box(tile/2-4,7,42,24));
                counts[i].rectTransform.Place(new Box(0,32,tile,40));
            }
            story.Place(new Box(0,top,left,height-top));
            ((RectTransform)descriptionInput.transform).Place(new Box(16,48,left-32,height-top-64));
            facts.Place(new Box(rx,0,right,height));
            float cw = right-40, gap = (cw+14)/3, stride = (height-26)/5;
            void Field(int i, Transform field, float offset, int row, float width)
            {
                float topY = 13+row*stride;
                prompts[i].rectTransform.Place(new Box(20+offset,topY,width,28));
                ((RectTransform)field).Place(new Box(20+offset,topY+31,width,Mathf.Min(56,stride-43)));
            }
            Field(0,infoNameInput.transform,0,0,cw);
            Field(1,idButton.transform,0,1,gap-14);
            Field(5,typeDropdownField.dropdown.transform,gap,1,cw-gap);
            Field(2,yearButton.transform,0,2,gap-14);
            Field(3,monthButton.transform,gap,2,gap-14);
            Field(4,day.Rect,2*gap,2,gap-14);
            Field(6,lifeModeDropdownField.dropdown.transform,0,3,cw);
            Field(7,mapTypeDropdownField.dropdown.transform,0,4,cw);
            Crop(backdrop);
            Crop(scenery);

            table.Place(new Box(0,137,w,h-137));
            float s = (h-215)/559;
            var list = (RectTransform)objectList.transform;
            list.localScale = new Vector3(s,s,1);
            list.Place(new Box(11,0,(w-22)/s,559));
            float fy = h-137-62;
            float fw = Mathf.Min(490,w-774);
            ((RectTransform)filterInput.transform).Place(new Box(20,fy,fw,46));
            tools[0].Set(new Box(fw+28,fy,76,46));
            tools[1].Set(new Box(fw+112,fy,76,46));
            rowStatus.rectTransform.Place(new Box(fw+195,fy,w-fw-616,46));
            tools[2].Set(new Box(w-418,fy,82,46));
            tools[3].Set(new Box(w-328,fy,106,46));
            tools[4].Set(new Box(w-206,fy,91,46));
            tools[5].Set(new Box(w-107,fy,87,46));
            tools[6].Set(new Box(w-206,fy,186,46));
            if (boundTab > 0 && currentTab > 0) { boundTab = -1; SortAndBind(false); }
        }
    }
}
