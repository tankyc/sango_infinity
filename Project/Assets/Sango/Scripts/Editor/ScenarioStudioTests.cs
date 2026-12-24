using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Sango.Core;
using Sango.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Sango.Tests.EditMode
{
    public sealed class ScenarioStudioTests
    {
        static IEnumerator Click(Component parent, string name)
        {
            // Newly added controls join the GraphicRaycaster after the next canvas build.
            yield return null;
            Canvas.ForceUpdateCanvases();
            var button = parent.GetComponentsInChildren<Button>().First(b=>b.name==name);
            var rect = (RectTransform)button.transform;
            var canvas = button.GetComponentInParent<Canvas>().rootCanvas;
            var camera = canvas.renderMode==RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            var pos = RectTransformUtility.WorldToScreenPoint(camera,rect.TransformPoint(rect.rect.center));
            var pointer = new PointerEventData(EventSystem.current) { position=pos, button=PointerEventData.InputButton.Left };
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(pointer,hits);
            Assert.IsNotEmpty(hits,name);
            Assert.AreSame(button.gameObject,ExecuteEvents.GetEventHandler<IPointerClickHandler>(hits[0].gameObject),
                name+" 命中 "+string.Join(", ",hits.Select(h=>h.gameObject.name)));
            ExecuteEvents.Execute(button.gameObject,pointer,ExecuteEvents.pointerClickHandler);
        }

        [UnityTest]
        public IEnumerator TemplatePreviewListsDiscardAndBlankCalendar()
        {
            yield return new EnterPlayMode();
            if (!UnityEngine.Object.FindObjectOfType<GameStart>()) yield return SceneManager.LoadSceneAsync("Game");
            for (int i=0;i<220 && Window.Instance.GetWindow("window_start")?.ugui_instance==null;++i) yield return null;
            var editor = GameSystem.GetSystem<ScenarioEdit>();
            var ui = Window.Instance.Open<UIScenarioEdit>("window_scenario_edit");
            try
            {
                Assert.IsTrue(ui.menuObject.GetComponentsInChildren<Text>().Any(label =>
                    label.text.StartsWith("无限三国志")));
                yield return Click(ui,"从模板创建");
                var picker = (UIScenarioSelect)Window.Instance.GetWindow("window_scenario_select").ugui_instance;
                yield return Click(picker,"地图预览");
                yield return Click(picker,"返回剧本库");
                yield return Click(picker,"创建副本");
                Assert.IsNotNull(editor.Scenario);
                Assert.IsNull(editor.Scenario.FilePath);
                yield return Click(ui,"武将");
                Assert.IsNotEmpty(ui.objectList.Objects);
                yield return Click(ui,"剧本工坊");
                yield return Click(ui,"放弃修改");
                Assert.IsTrue(ui.menuObject.activeSelf);
                yield return Click(ui,"新建空白剧本");
                yield return null;
                Assert.IsTrue(ui.contentObject.activeInHierarchy);
                Assert.IsFalse(editor.Scenario.IsAlive);
                Assert.AreEqual(0,editor.Scenario.Info.turnCount);
                Assert.AreEqual("DefaultMap",editor.Scenario.Info.mapType);
                Assert.Greater(editor.Scenario.personSet.Count,10);
                yield return Click(ui,"检查");
                yield return Click(ui,"关闭弹窗");
                yield return Click(ui,"剧本工坊");
                yield return Click(ui,"放弃修改");
                Assert.IsNull(editor.Scenario);
            }
            finally
            {
                Window.Instance.Close("window_scenario_select");
                Window.Instance.Close("window_scenario_edit");
                editor.CloseScenario();
            }
            yield return new ExitPlayMode();
        }
    }
}
