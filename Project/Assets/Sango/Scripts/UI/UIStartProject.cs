using Sango.Manager;
using UnityEngine;
using UnityEngine.UI;

using Sango.Core;
using System.Collections;
using System;

namespace Sango.UI
{
    /// <summary>
    /// 标题页的项目子界面
    /// </summary>
    public class UIStartProject : UGUIWindow
    {
        protected override void Awake()
        {
            base.Awake();
            EnsurePortraitEditorButton();
            EnsureEditorButton("eventEditor", "事件编辑器", OnEventEditor);
            EnsureEditorButton("effectEditor", "特效编辑器", () => EffectEditor.Show());
            EnsureEditorButton("unitEditor", "兵模编辑器", () => BattleWorkshop.Show(false));
            EnsureEditorButton("tacticEditor", "战法编辑器", () => BattleWorkshop.Show(true));
            EnsureEditorButton("troopPractice", "部队演练", TroopPractice.Show);
            try { UiDesigner.Install((RectTransform)transform); }
            catch (Exception e) { Debug.LogWarning("界面工坊入口加载失败 " + e.Message); }
        }

        private void EnsurePortraitEditorButton()
        {
            EnsureEditorButton("portraitEditor", "肖像编辑", OnPortraitEditor);
        }

        private void EnsureEditorButton(string objectName, string title, UnityEngine.Events.UnityAction open)
        {
            Transform layout = transform.Find("layout_1");
            if (layout == null || layout.Find(objectName) != null)
                return;

            Transform template = layout.Find("addPerson") ?? layout.Find("editPerson");
            if (template == null)
                return;

            GameObject go = Instantiate(template.gameObject, layout, false);
            go.name = objectName;
            go.SetActive(true);
            Text txt = go.GetComponentInChildren<Text>(true);
            if (txt != null)
                txt.text = title;
            Button btn = go.GetComponent<Button>();
            if (btn != null)
            {
                btn.interactable = true;
                btn.onClick = new Button.ButtonClickedEvent();
                btn.onClick.AddListener(open);
            }
        }

        public void OnPortraitEditor()
        {
            GameMedia.Instance.PlayButtonSfx();
            UIPortraitEditor.Open();
        }

        public void OnEventEditor()
        {
            if (Application.isPlaying) GameMedia.Instance.PlayButtonSfx();
            UIEventEditor.Show();
        }

        public void OnAddPerson()
        {
            Window.Instance.Open("window_create_person_menu");
        }
        public void OnEditPerson()
        {

        }
        public void OnMapEditor()
        {
            GameMedia.Instance.PlayButtonSfx();
            Game.Instance.EnterMapEditor();
        }

        public void OnScenarioEditor()
        {
            GameMedia.Instance.PlayButtonSfx();
            ScenarioEdit.GetSystem<ScenarioEdit>().Push();
        }

        public void OnScenarioEditorWeb()
        {
            GameMedia.Instance.PlayButtonSfx();
            Application.OpenURL("http://139.155.98.66/scenario/");
        }

        public void OnWorkshop()
        {
            GameMedia.Instance.PlayButtonSfx();
            Application.OpenURL("http://139.155.98.66/browse");
        }

        public void OnPersonlib()
        {
            GameMedia.Instance.PlayButtonSfx();
            Application.OpenURL("http://139.155.98.66/personlib/");
        }
    }
}
