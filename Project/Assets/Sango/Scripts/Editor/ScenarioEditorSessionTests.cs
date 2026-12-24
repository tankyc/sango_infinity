using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Sango.Core;
using Sango.UI;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using IO = System.IO;
using UObject = UnityEngine.Object;

namespace Sango.Tests.EditMode
{
    public sealed class ScenarioEditorSessionTests
    {
        [UnityTest]
        public IEnumerator SaveThenManageAndConfirmDeletionWithActualWindows()
        {
            yield return new EnterPlayMode();
            string root = IO.Path.Combine(IO.Path.GetTempPath(), "EditorSession-" + Guid.NewGuid().ToString("N"));
            var stage = new GameObject("Test", typeof(RectTransform), typeof(Canvas));
            var oldRoot = Game.Instance.UIRoot;
            var systems = GameSystemManager.Instance.systemMap;
            systems.TryGetValue(nameof(ScenarioEdit), out var previous);
            var oldCustom = Path.CustomEditRootPath;
            var custom = typeof(Path).GetProperty(nameof(Path.CustomEditRootPath));
            var oldList = Scenario.all_scenario_list;
            var oldShort = ShortScenario.all_scenario_info_list;
            try
            {
                custom.SetValue(null, root);
                Game.Instance.UIRoot = (RectTransform)stage.transform;
                Scenario.all_scenario_list = new List<Scenario>();
                ShortScenario.all_scenario_info_list = new List<ShortScenario>();
                var editor = new ScenarioEdit();
                systems[nameof(ScenarioEdit)] = editor;
                var scenario = new Scenario { Info = new ScenarioInfo
                    { name = "原型", id = 8, type = 1, year = 208, month = 4, day = 11, mapType = "DefaultMap" } };
                typeof(ScenarioEdit).GetProperty(nameof(ScenarioEdit.Scenario)).SetValue(editor, scenario);
                string mapDir = IO.Path.Combine(root,"Map");
                IO.Directory.CreateDirectory(mapDir);
                IO.File.WriteAllBytes(IO.Path.Combine(mapDir,"WorkshopTestMap.bin"), Array.Empty<byte>());
                var ui = Window.Instance.Open<UIScenarioEdit>("window_scenario_edit");
                ui.OnScenarioLoaded();
                Assert.AreEqual(1,ui.mapTypeDropdownField.dropdown.options.Count(o=>o.text=="WorkshopTestMap"));
                Assert.AreEqual("DefaultMap",scenario.Info.mapType);
                ui.infoNameInput.text = "草稿";
                ui.infoNameInput.onEndEdit.Invoke(ui.infoNameInput.text);
                ui.OnBackToMenu();
                Assert.IsTrue(ui.contentObject.activeSelf);
                ui.GetComponentsInChildren<Button>().First(b=>b.name=="继续编辑").onClick.Invoke();
                Assert.AreEqual("草稿", scenario.Info.name);
                ui.GetComponentsInChildren<Button>().First(b=>b.name=="开局日").onClick.Invoke();
                ui.GetComponentsInChildren<Button>().First(b=>b.name=="21 日").onClick.Invoke();
                Assert.AreEqual(21, scenario.Info.day);
                ui.GetComponentsInChildren<Button>().First(b=>b.name=="开局日").onClick.Invoke();
                ui.GetComponentsInChildren<Button>().First(b=>b.name=="11 日").onClick.Invoke();
                ui.infoNameInput.text = "赤壁之战";
                ui.infoNameInput.onEndEdit.Invoke(ui.infoNameInput.text);
                ui.saveButton.onClick.Invoke();
                Assert.AreEqual("已保存", ui.saveButton.GetComponentInChildren<Text>(true).text);
                var file = scenario.FilePath;
                Assert.IsTrue(IO.File.Exists(file));
                Assert.AreEqual(11, new Scenario(file).Info.day, "打开信息页不能改写开局日");
                ui.descriptionInput.text = "重新编辑的简介";
                ui.descriptionInput.onEndEdit.Invoke(ui.descriptionInput.text);
                ui.saveButton.onClick.Invoke();
                Assert.AreEqual(1, ShortScenario.all_scenario_info_list.Count);
                Assert.AreEqual("重新编辑的简介", ShortScenario.all_scenario_info_list[0].Info.description);
                ui.OnBackToMenu();
                ui.loadButton.onClick.Invoke();
                var picker = (UIScenarioSelect)Window.Instance.GetWindow("window_scenario_select").ugui_instance;
                Assert.IsTrue(picker.IsOpen);
                Canvas.ForceUpdateCanvases();
                var delete = Array.Find(picker.GetComponentsInChildren<Button>(), b => b.name == "DeleteScenario");
                Assert.IsTrue(delete && delete.IsInteractable(), "未找到可用的删除按钮");
                delete.onClick.Invoke();
                var dialog = (UIDialog)Window.Instance.GetWindow("window_dialog").ugui_instance;
                Assert.IsTrue(dialog.IsOpen);
                StringAssert.Contains("赤壁之战", dialog.content.text);
                dialog.OnCancel();
                Assert.IsTrue(IO.File.Exists(file));
                Assert.IsTrue(picker.IsOpen && delete.isActiveAndEnabled);
                delete.onClick.Invoke();
                dialog.OnSure();
                Assert.IsFalse(IO.File.Exists(file));
                Assert.IsEmpty(ShortScenario.all_scenario_info_list);
                Assert.IsTrue(picker.infoText.enabled && !delete.isActiveAndEnabled);
                picker.OnReturn();
                Assert.IsTrue(ui.menuObject.activeInHierarchy);
                Assert.IsNull(picker.OnNextAction);
                ui.newButton.onClick.Invoke();
                Assert.IsTrue(picker.IsOpen);
                StringAssert.Contains("创建副本", picker.transform.Find("menu_frame/bc/title").GetComponent<Text>().text);
                Assert.IsFalse(delete.isActiveAndEnabled);
                picker.OnReturn();
                Window.Instance.Close("window_scenario_edit");
            }
            finally
            {
                custom.SetValue(null, oldCustom);
                if (previous == null) systems.Remove(nameof(ScenarioEdit));
                else systems[nameof(ScenarioEdit)] = previous;
                Scenario.all_scenario_list = oldList;
                ShortScenario.all_scenario_info_list = oldShort;
                Game.Instance.UIRoot = oldRoot;
                UObject.Destroy(stage);
                if (IO.Directory.Exists(root)) IO.Directory.Delete(root, true);
            }
            yield return new ExitPlayMode();
        }
    }
}
