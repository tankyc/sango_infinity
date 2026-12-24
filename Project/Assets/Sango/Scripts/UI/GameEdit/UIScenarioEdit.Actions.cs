using System;
using System.Collections.Generic;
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
        bool dirty;
        RectTransform overlay;
        CanvasGroup editorControls;

        void ShowPage(int index)
        {
            if (!desk) return;
            table.gameObject.SetActive(index > 0);
            for (int i=0; i<sections.Length; ++i)
                sections[i].Paint(i==index ? Selected : Panel, i==index ? Jade : Muted);
            createButton.gameObject.SetActive(index != 4);
            deleteButton.gameObject.SetActive(index != 4);
            importButton.gameObject.SetActive(index == 4);
            hint.text = index > 0 ? "双击属性编辑 · 点击表头排序 · 多选可批量修改" : "点击下方数量，进入对应列表";
            UpdateState();
        }

        void UpdateState()
        {
            if (!stateLabel) return;
            stateLabel.text = dirty ? "待保存" : "已载入";
            stateLabel.color = dirty ? Gold : Muted;
            if (dirty) ResetSaveFeedback();
        }

        void Changed()
        {
            dirty = true;
            UpdateState();
            if (currentTab == 0 && infoScenario != null) PreviewInfo();
        }

        void ObjectChanged()
        {
            Changed();
            RefreshCurrentPage();
        }

        static string DisplayName(string name) => Core.Telemetry.BugReporter.StripRichText(name);

        void PreviewInfo()
        {
            var info = infoScenario.Info;
            day.label.text = info.day + " 日";
            previewName.text = DisplayName(info.name);
            era.text = $"{info.year} 年  {info.month} 月  {info.day} 日";
            fileLabel.text = string.IsNullOrEmpty(infoScenario.FilePath) ? "新剧本" : System.IO.Path.GetFileName(infoScenario.FilePath);
        }

        void UpdateOverview()
        {
            if (!desk) return;
            PreviewInfo();
            counts[0].text = ScenarioEditChecks.Count(infoScenario.personSet).ToString();
            counts[1].text = ScenarioEditChecks.Count(infoScenario.forceSet).ToString();
            counts[2].text = ScenarioEditChecks.Count(infoScenario.corpsSet).ToString();
            counts[3].text = ScenarioEditChecks.Count(infoScenario.citySet).ToString();
        }

        void CreateBlank()
        {
            try
            {
                GameSystem.GetSystem<ScenarioEdit>().NewScenario();
                OnScenarioLoaded();
            }
            catch (Exception e) { Notice("无法新建剧本，" + e.Message); }
        }

        internal void RequestBack()
        {
            if (overlay) Dismiss();
            else if (contentObject.activeSelf) OnBackToMenu();
            else OnBack();
        }

        void GuardExit(Action leavePage)
        {
            if (overlay) { Dismiss(); return; }
            if (currentTab == 0 && infoScenario != null)
            {
                if (infoNameInput.isFocused) OnInfoNameEndEdit(infoNameInput.text);
                if (descriptionInput.isFocused) OnDescriptionEndEdit(descriptionInput.text);
            }
            if (!dirty) { leavePage(); return; }
            var panel = Dialog("离开剧本", 222);
            Caption(panel,"有尚未保存的修改。离开前要保存吗？",19,Paper).rectTransform.Place(new Box(24,70,570,54));
            Choice(panel,"继续编辑",Dismiss,24,148,178);
            Choice(panel,"放弃修改",()=>{ Dismiss(); leavePage(); },221,148,178).Paint(Control,Danger);
            Choice(panel,"保存并离开",()=>{ Dismiss(); if (SaveDocument(false)) leavePage(); },418,148,178).Paint(Jade,Ink);
        }

        void Dismiss()
        {
            if (!overlay) return;
            overlay.gameObject.SetActive(false);
            Destroy(overlay.gameObject);
            overlay = null;
            if (editorControls) editorControls.blocksRaycasts = true;
        }

        RectTransform Dialog(string title, float height)
        {
            Dismiss();
            if (!editorControls) editorControls = document.gameObject.AddComponent<CanvasGroup>();
            editorControls.blocksRaycasts = false;
            overlay = Surface(desk,"对话框",new Color(.015f,.04f,.07f,.84f),hit:true).rectTransform;
            overlay.Stretch();
            var panel = Surface(overlay,"内容",Panel,12,true,true).rectTransform;
            panel.pivot = panel.anchorMin = panel.anchorMax = new Vector2(.5f,.5f);
            panel.sizeDelta = new Vector2(620,height);
            Caption(panel,title,23,Gold).rectTransform.Place(new Box(24,12,504,44));
            var close = new ActionButton(panel,"",StudioIcon.Close,Dismiss);
            close.Rect.name = "关闭弹窗";
            close.Set(new Box(555,12,44,44));
            return panel;
        }

        static ActionButton Choice(Transform parent, string text, Action click, float x, float y, float w)
        {
            var action = new ActionButton(parent,text,StudioIcon.None,()=>click(),17);
            action.Set(new Box(x,y,w,49));
            return action;
        }

        void Notice(string text)
        {
            var panel = Dialog("提示",238);
            Caption(panel,text,18,Paper).rectTransform.Place(new Box(24,60,570,95));
            Choice(panel,"知道了",Dismiss,416,168,180).Paint(Jade,Ink);
        }

        void ChooseDay()
        {
            var panel = Dialog("开局日",150);
            for (int i=0;i<3;++i)
            {
                int value = i*10+1;
                var option = Choice(panel,value+" 日",()=>
                {
                    Dismiss();
                    if (infoScenario.Info.day == value) return;
                    infoScenario.Info.day = value;
                    Changed();
                },24+194*i,75,184);
                if (infoScenario.Info.day == value) option.Paint(Selected,Jade);
            }
        }

        // One fixed page of buttons, even for a library with thousands of officers.
        void Choose<T>(string title, List<T> items, Func<T,string> describe, Action<T> choose)
        {
            int capacity = Mathf.Clamp(items.Count,1,7);
            float foot = 142+capacity*55;
            var panel = Dialog(title,foot+74);
            var query = InputBox(panel,"输入名称或编号");
            ((RectTransform)query.transform).Place(new Box(24,66,572,46));
            var matches = new List<int>(items.Count);
            var names = items.ConvertAll(x=>describe(x));
            var rows = new ActionButton[capacity];
            int offset = 0;
            for (int i=0;i<capacity;++i)
            {
                int slot = i;
                rows[i] = Choice(panel,"",()=>
                {
                    var selected = items[matches[offset+slot]];
                    Dismiss();
                    choose(selected);
                },24,124+i*55,572);
                rows[i].label.alignment = TextAnchor.MiddleLeft;
                rows[i].label.rectTransform.Stretch(14,0);
            }
            var count = Caption(panel,"",16,Muted,TextAnchor.MiddleCenter);
            count.rectTransform.Place(new Box(170,foot,280,49));
            ActionButton prev = null, next = null;
            prev = Choice(panel,"上一页",()=>{offset-=capacity; Draw();},24,foot,135);
            next = Choice(panel,"下一页",()=>{offset+=capacity; Draw();},461,foot,135);
            void Draw()
            {
                for (int i=0;i<capacity;++i)
                {
                    bool visible = i+offset<matches.Count;
                    rows[i].Rect.gameObject.SetActive(visible);
                    if (visible) rows[i].label.text = names[matches[i+offset]];
                }
                prev.button.interactable = offset>0;
                next.button.interactable = offset+capacity<matches.Count;
                count.text = matches.Count == 0 ? "没有匹配项" : $"{offset/capacity+1} / {(matches.Count+capacity-1)/capacity} 页   共 {matches.Count} 项";
            }
            void Search(string value)
            {
                offset = 0;
                matches.Clear();
                string term = value.Trim();
                for (int i=0;i<names.Count;++i)
                    if (names[i].IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0) matches.Add(i);
                Draw();
            }
            query.onValueChanged.AddListener(Search);
            Search("");
        }

        void RunChecks()
        {
            if (infoScenario == null) return;
            var issues = ScenarioEditChecks.Inspect(infoScenario,mapNames);
            if (issues.Count == 0) { Notice("开局日期、地图及对象引用检查通过。"); return; }
            Choose("剧本检查 · 点击问题定位",issues,item=>Sections[item.Page]+"   "+item.Message,item=>
            {
                SetTab(item.Page);
                if (item.Page == 0) return;
                OnFilterClear();
                int row = displayRows.IndexOf(item.Row);
                if (row < 0) return;
                objectList.SetMultiSelect(new List<int>{row});
                objectList.SelectIndex(row);
            });
        }

        static string Identify(SangoObject row) => $"#{row.Id}    {row.Name}";

        void CreateForce(ScenarioEdit edit)
        {
            var citizens = edit.GetFreePersons();
            var cities = edit.GetFreeCities();
            if (citizens.Count == 0) { Notice("请先添加一位没有势力的武将。"); return; }
            if (cities.Count == 0) { Notice("需要一座没有势力的城市，可在城市页导入。"); return; }
            Choose("新建势力 · 选择君主",citizens,Identify,governor=>
                Choose(governor.Name+" · 选择都城",cities,Identify,capital=>
                {
                    Force force = edit.CreateForce(governor,capital);
                    if (force == null) { Notice("创建失败，请检查君主和都城的归属。"); return; }
                    force.OnScenarioPrepare(edit.Scenario);
                    selectedForces.Clear();
                    selectedForces.Add(force);
                    RefreshPage(force);
                }));
        }

        void CreateCorps(ScenarioEdit edit)
        {
            var forces = new List<Force>();
            edit.Scenario.forceSet.ForEach((Force f)=>forces.Add(f));
            if (forces.Count == 0) { Notice("请先创建势力。"); return; }
            Choose("新建军团 · 选择势力",forces,Identify,force=>
            {
                var persons = new List<Person>();
                edit.Scenario.personSet.ForEach((Person p)=>
                {
                    if (p.BelongForce == force && p != force.mGovernor && !p.IsCommander) persons.Add(p);
                });
                if (persons.Count == 0) { Notice("没有可担任军团长的本势力武将。"); return; }
                Choose(force.Name+" · 选择军团长",persons,Identify,person=>
                {
                    Corps corps = edit.CreateCorps(force,person);
                    if (corps == null) { Notice("创建失败，请检查军团长和势力的归属。"); return; }
                    selectedCorpsList.Clear();
                    selectedCorpsList.Add(corps);
                    RefreshPage(corps);
                });
            });
        }

        protected override void OnDestroy()
        {
            SetLandscape(false);
            base.OnDestroy();
        }
    }
}
