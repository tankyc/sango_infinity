using System.Collections.Generic;
using Sango.Core;
using Sango.Tools;
using UnityEngine;
using UnityEngine.UI;
using static Sango.Tools.StudioUI;
using Box = UnityEngine.Rect;

namespace Sango.UI
{
    public partial class UIScenarioSelect
    {
        LibraryView library;

        internal void OpenLibrary(bool template)
        {
            library = new LibraryView(this,template);
            library.Filter();
        }

        void CloseLibrary()
        {
            library?.Close();
            library = null;
        }

        // Only used when the scenario workshop opens the picker. Normal gameplay keeps
        // its existing map, city markers, zoom controls, selection and keyboard navigation.
        sealed class LibraryView
        {
            const int Size = 7;
            readonly UIScenarioSelect owner;
            readonly bool template;
            readonly RectTransform root;
            readonly InputField query;
            readonly ActionButton[] rows = new ActionButton[Size], tabs = new ActionButton[3];
            readonly ActionButton prev, next, select, remove, map;
            readonly Text page, title, date, detail, filename;
            readonly List<int> matches = new List<int>();
            int offset, current = -1, category = 1;

            internal LibraryView(UIScenarioSelect owner, bool template)
            {
                this.owner = owner;
                this.template = template;
                root = Surface(owner.transform,"剧本库",Ink,hit:true).rectTransform;
                root.Stretch();
                root.gameObject.AddComponent<StudioConsoleGuard>();
                var safe = Node(root,"安全区");
                EditorMobileLayout.Install(safe,new Vector2(1040,658));
                var frame = Node(safe,"列表");
                frame.anchorMin = frame.anchorMax = frame.pivot = new Vector2(.5f,.5f);
                frame.sizeDelta = new Vector2(1000,624);
                new ActionButton(frame,"返回",StudioIcon.Back,owner.OnReturn,18).Set(new Box(0,0,110,50));
                Caption(frame,template ? "选择剧本原型" : "自建剧本",29,Gold,script:true)
                    .rectTransform.Place(new Box(132,0,320,50));
                if (template)
                {
                    string[] labels = { "玩家剧本", "普通剧本", "自建剧本" };
                    for (int i=0;i<3;++i)
                    {
                        int type = i;
                        tabs[i] = new ActionButton(frame,labels[i],StudioIcon.None,()=>Switch(type),17);
                        tabs[i].Set(new Box(557+i*151,0,141,50));
                    }
                }
                else Caption(frame,"仅显示可在本机修改的自建剧本",16,Muted,TextAnchor.MiddleRight)
                    .rectTransform.Place(new Box(510,0,490,50));
                query = UIScenarioEdit.InputBox(frame,"搜索名称、编号或模组");
                ((RectTransform)query.transform).Place(new Box(0,78,482,48));
                query.onValueChanged.AddListener(_=>Filter());
                for (int i=0;i<Size;++i)
                {
                    int index = i;
                    rows[i] = new ActionButton(frame,"条目 "+i,StudioIcon.Book,()=>Pick(index),17);
                    rows[i].Set(new Box(0,140+i*61,482,52));
                    rows[i].glyph.rectTransform.Place(new Box(17,15,21,21));
                    rows[i].label.rectTransform.Place(new Box(54,0,410,52));
                }
                prev = new ActionButton(frame,"上一页",StudioIcon.None,()=>{offset-=Size; Draw();},16);
                next = new ActionButton(frame,"下一页",StudioIcon.None,()=>{offset+=Size; Draw();},16);
                prev.Set(new Box(0,575,124,48));
                next.Set(new Box(358,575,124,48));
                page = Caption(frame,"",16,Muted,TextAnchor.MiddleCenter);
                page.rectTransform.Place(new Box(126,575,230,48));
                var card = Surface(frame,"详情",Panel,10,true).rectTransform;
                card.Place(new Box(506,78,494,472));
                title = Caption(card,"",28,Paper,script:true);
                title.rectTransform.Place(new Box(24,16,446,66));
                date = Caption(card,"",17,Gold);
                date.rectTransform.Place(new Box(24,84,446,54));
                Surface(card,"分隔",StudioUI.Line).rectTransform.Place(new Box(24,145,446,1));
                detail = Caption(card,"",17,Muted,TextAnchor.UpperLeft);
                detail.rectTransform.Place(new Box(24,164,446,242));
                filename = Caption(card,"",15,Jade);
                filename.rectTransform.Place(new Box(24,414,446,42));
                map = new ActionButton(frame,"地图预览",StudioIcon.Map,Preview,16);
                map.Set(new Box(506,566,154,57));
                if (!template)
                {
                    remove = new ActionButton(frame,"删除",StudioIcon.None,()=>owner.RequestDeleteAt(current),16);
                    remove.Rect.name = "DeleteScenario";
                    remove.Set(new Box(671,566,118,57));
                    remove.Paint(Control,Danger);
                }
                select = new ActionButton(frame,template ? "创建副本" : "打开编辑",StudioIcon.Arrow,Open,18);
                select.Set(new Box(template ? 672 : 800,566,template ? 328 : 200,57));
            }

            void Switch(int type)
            {
                if (category == type) return;
                category = type;
                owner.firstToggle.SetIsOnWithoutNotify(type==1);
                owner.customToggle.SetIsOnWithoutNotify(type==2);
                owner.ShowScenarioByType(type);
                Filter();
            }

            internal void Filter()
            {
                if (!root.gameObject.activeSelf) return;
                matches.Clear();
                string term = query.text.Trim();
                for (int i=0;i<owner.show_scenario_list.Count;++i)
                {
                    var doc = owner.show_scenario_list[i];
                    if (doc.IsOpen311 || doc.Info.isSave) continue;
                    if (term.Length == 0 || ($"{doc.Info.id} {doc.Info.name} {doc.ModName}").IndexOf(term,
                        System.StringComparison.OrdinalIgnoreCase)>=0) matches.Add(i);
                }
                offset = 0;
                Draw();
            }

            void Draw()
            {
                if (template)
                    for (int i=0;i<tabs.Length;++i)
                        tabs[i].Paint(i==category ? Selected : Control,i==category ? Jade : Muted);
                prev.button.interactable = offset > 0;
                next.button.interactable = offset+Size < matches.Count;
                page.text = matches.Count == 0 ? "暂无匹配项" : $"{offset/Size+1} / {(matches.Count+Size-1)/Size} 页    共 {matches.Count} 项";
                for (int i=0;i<Size;++i)
                {
                    bool visible = offset+i<matches.Count;
                    rows[i].Rect.gameObject.SetActive(visible);
                    if (!visible) continue;
                    var info = owner.show_scenario_list[matches[offset+i]].Info;
                    rows[i].label.text = $"#{info.id}    "+Core.Telemetry.BugReporter.StripRichText(info.name);
                }
                Pick(0);
            }

            void Pick(int slot)
            {
                bool hasItem = matches.Count>0;
                current = hasItem ? matches[offset+slot] : -1;
                for (int i=0;i<Size;++i) rows[i].Paint(i==slot ? Selected : Control,i==slot ? Jade : Paper);
                if (remove != null) remove.Rect.gameObject.SetActive(hasItem);
                map.button.interactable = hasItem;
                select.Paint(Jade,Ink,hasItem);
                if (!hasItem)
                {
                    title.text = "没有可用剧本";
                    date.text = filename.text = "";
                    detail.text = query.text.Length>0 ? "请更换搜索词。" :
                        template ? "请切换剧本分类，原版 S11 文件不能直接编辑。" : "返回工坊，从模板创建或新建空白剧本。保存后会在这里显示。";
                    return;
                }
                var doc = owner.show_scenario_list[current];
                var info = doc.Info;
                title.text = Core.Telemetry.BugReporter.StripRichText(info.name);
                date.text = $"{info.year} 年 {info.month} 月 {info.day} 日     /     {info.mapType}";
                detail.text = Core.Telemetry.BugReporter.StripRichText(LimitDescription(info.description));
                filename.text = System.IO.Path.GetFileName(doc.FilePath)+"    "+Core.Telemetry.BugReporter.StripRichText(doc.ModName);
            }

            void Preview()
            {
                var document = owner.show_scenario_list[current];
                owner.studioListing = false;
                owner.ShowScenarioByType(owner.visibleType);
                owner.OnSelectScenario(owner.show_scenario_list.IndexOf(document));
                root.gameObject.SetActive(false);
                var back = new ActionButton(owner.transform,"返回剧本库",StudioIcon.Back,()=>
                {
                    owner.studioListing = true;
                    category = owner.visibleType;
                    owner.ShowScenarioByType(category);
                    root.gameObject.SetActive(true);
                    root.SetAsLastSibling();
                    Filter();
                },16);
                back.Set(new Box(18,12,156,46));
                back.button.onClick.AddListener(()=>Destroy(back.Rect.gameObject));
                previewBack = back.Rect;
            }

            RectTransform previewBack;
            void Open()
            {
                owner.curSelectIndex = current;
                owner.OnNext();
            }

            internal void Close()
            {
                if (previewBack) Destroy(previewBack.gameObject);
                root.gameObject.SetActive(false);
                Destroy(root.gameObject);
            }
        }
    }
}
