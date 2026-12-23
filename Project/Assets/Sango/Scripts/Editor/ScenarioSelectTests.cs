using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Sango.Core;
using Sango.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using IO = System.IO;
using UObject = UnityEngine.Object;

namespace Sango.Tests.EditMode
{
    public sealed class ScenarioSelectTests
    {
        static readonly PropertyInfo CustomRoot = typeof(Sango.Path).GetProperty(nameof(Sango.Path.CustomEditRootPath));
        static readonly PropertyInfo SaveRoot = typeof(Sango.Path).GetProperty(nameof(Sango.Path.SaveRootPath));

        string root, oldRoot, oldSave;
        List<ShortScenario> oldSummaries;
        List<Scenario> oldScenarios;
        UIScenarioSelect window;
        ScenarioEdit editor;

        [SetUp]
        public void SetUp()
        {
            root = IO.Path.Combine(IO.Path.GetTempPath(), "ScenarioSelect-" + Guid.NewGuid().ToString("N"));
            oldRoot = Sango.Path.CustomEditRootPath;
            oldSave = Sango.Path.SaveRootPath;
            oldSummaries = ShortScenario.all_scenario_info_list;
            oldScenarios = Scenario.all_scenario_list;
            CustomRoot.SetValue(null, root);
            SaveRoot.SetValue(null, null);
            ShortScenario.all_scenario_info_list = new List<ShortScenario>();
            Scenario.all_scenario_list = new List<Scenario>();
            editor = new ScenarioEdit();
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Mods/Content/Assets/UI/Prefab/window_scenario_select.prefab");
            window = UObject.Instantiate(prefab).GetComponent<UIScenarioSelect>();
        }

        [TearDown]
        public void TearDown()
        {
            if (window) UObject.DestroyImmediate(window.gameObject);
            CustomRoot.SetValue(null, oldRoot);
            SaveRoot.SetValue(null, oldSave);
            ShortScenario.all_scenario_info_list = oldSummaries;
            Scenario.all_scenario_list = oldScenarios;
            if (IO.Directory.Exists(root)) IO.Directory.Delete(root, true);
        }

        ShortScenario Add(string file, int type = 2)
        {
            string path = IO.Path.Combine(root, file).Replace('\\', '/');
            IO.Directory.CreateDirectory(IO.Path.GetDirectoryName(path));
            IO.File.WriteAllText(path, "{}");
            var item = ShortScenario.FromInfo(new ScenarioInfo { name = "同名剧本", id = 3, type = type }, path);
            item.loadOK = true; // 预览缺少地图的剧本，不读取真实游戏数据。
            ShortScenario.all_scenario_info_list.Add(item);
            return item;
        }

        UIScenarioItem[] Rows => window.GetComponentsInChildren<UIScenarioItem>();

        static Button DeleteButton(UIScenarioItem row) =>
            row.button.image.transform.Find("DeleteScenario")?.GetComponent<Button>();

        // 暂停对话队列的推进，只捕获实际点击产生的请求。EditMode 无需启动游戏窗口系统。
        static GameDialog.DialogData CaptureDialog(Action click)
        {
            var dialog = GameDialog.Instance;
            Assert.IsFalse(dialog.HasCurrent);
            int before = dialog.dialogDatas.Count;
            var advancing = typeof(GameDialog).GetField("advancing", BindingFlags.NonPublic | BindingFlags.Instance);
            object previous = advancing.GetValue(dialog);
            try
            {
                advancing.SetValue(dialog, true);
                click();
                Assert.AreEqual(before + 1, dialog.dialogDatas.Count);
                return dialog.dialogDatas[before];
            }
            finally
            {
                advancing.SetValue(dialog, previous);
                dialog.dialogDatas.RemoveRange(before, dialog.dialogDatas.Count - before);
            }
        }

        [Test]
        public void DeleteOnlyAppearsInEditorLoadAndPooledRowRestoresNormalAppearance()
        {
            Add("Scenario/Own.json");
            Add("Other/Mod.json");
            Add("Other/Default.json", 1);
            var hint = window.transform.Find("menu_frame/bc/title").GetComponent<Text>();
            string playHint = hint.text;
            window.Open(ShortScenario.all_scenario_info_list, 2, editor);
            StringAssert.Contains("删除", hint.text);
            Assert.AreEqual(1, Rows.Length);
            var row = Rows[0];
            var remove = DeleteButton(row);
            Assert.AreEqual("删除", remove.GetComponentInChildren<Text>().text);
            Assert.IsTrue(remove.IsInteractable());
            Assert.LessOrEqual(row.name.rectTransform.offsetMax.x, ((RectTransform)remove.transform).offsetMin.x);
            Assert.AreSame(remove.gameObject, ExecuteEvents.GetEventHandler<IPointerClickHandler>(remove.gameObject));
            Assert.IsFalse(window.firstToggle.interactable);
            window.OnToggleScenarioType(true);
            Assert.AreSame(row, Rows[0]);
            window.OnNextAction = _ => Assert.Fail("残留的确认回调");
            window.OnReturnAction = () => Assert.Fail("残留的返回回调");
            window.Close();
            Assert.IsNull(window.OnNextAction);
            Assert.IsNull(window.OnReturnAction);
            Assert.IsFalse(remove.gameObject.activeSelf);

            window.Open();
            Assert.AreEqual(playHint, hint.text);
            Assert.AreEqual(1, Rows.Length);
            Assert.AreSame(row, Rows[0]);
            Assert.AreEqual(window.uIScenarioItem.name.rectTransform.offsetMin, row.name.rectTransform.offsetMin);
            Assert.AreEqual(window.uIScenarioItem.name.rectTransform.offsetMax, row.name.rectTransform.offsetMax);
            Assert.IsTrue(window.firstToggle.interactable);
            Assert.IsFalse(remove.gameObject.activeSelf);
            window.OnToggleScenarioTypeCustom(true);
            Assert.AreEqual(2, Rows.Length);
            foreach (var current in Rows)
                Assert.AreEqual(1, current.GetComponentsInChildren<Button>().Length);
            window.Open(ShortScenario.all_scenario_info_list, 2);
            foreach (var current in Rows)
                Assert.AreEqual(1, current.GetComponentsInChildren<Button>().Length);
        }

        [Test]
        public void DeleteHoverSkipsPreviewAndMovingToLabelPreviewsCurrentItem()
        {
            Add("Scenario/Own.json");
            window.Open(ShortScenario.all_scenario_info_list, 2, editor);
            var row = Rows[0];
            var pointer = new PointerEventData(null)
            {
                pointerCurrentRaycast = new RaycastResult { gameObject = DeleteButton(row).gameObject }
            };
            row.OnPointerEnter(pointer);
            row.OnPointerMove(pointer);
            Assert.AreEqual(-1, window.curSelectIndex);
            Assert.IsEmpty(window.scenarioDescText.text);
            pointer.pointerCurrentRaycast = new RaycastResult { gameObject = row.name.gameObject };
            row.OnPointerMove(pointer);
            Assert.AreEqual(0, window.curSelectIndex);
            StringAssert.Contains("无法预览", window.scenarioDescText.text);
            window.Close();
            row.OnPointerEnter(pointer);
            Assert.AreEqual(-1, window.curSelectIndex);
            Assert.IsEmpty(window.scenarioDescText.text);
        }

        [Test]
        public void ConfirmationTargetsOriginalFileAndRefreshesEvenAfterSnapshotChanges()
        {
            var first = Add("Scenario/First.json");
            var second = Add("Scenario/Second.json");
            var snapshot = new List<ShortScenario>(ShortScenario.all_scenario_info_list);
            window.Open(snapshot, 2, editor);
            var old = CaptureDialog(DeleteButton(Rows[0]).onClick.Invoke);
            window.Close();
            window.Open(snapshot, 2, editor);
            old.sureAction();
            Assert.IsTrue(IO.File.Exists(first.FilePath));
            var prompt = CaptureDialog(DeleteButton(Rows[1]).onClick.Invoke);
            Assert.AreEqual(GameDialog.DialogStyle.Normal, prompt.style);
            StringAssert.Contains("Second.json", prompt.content);
            StringAssert.Contains("ScenarioTrash", prompt.content);
            Assert.IsTrue(IO.File.Exists(second.FilePath));
            prompt.sureAction();
            Assert.AreEqual(1, Rows.Length);
            Assert.IsFalse(IO.File.Exists(second.FilePath));
            Assert.IsTrue(IO.File.Exists(first.FilePath));
            Assert.AreEqual(1, IO.Directory.GetFiles(root, "Second.json", IO.SearchOption.AllDirectories).Length);
            Assert.IsFalse(window.infoText.enabled);

            window.scenarioInfoText.text = "旧标题";
            window.scenarioDescText.text = "旧说明";
            window.mapBoundsImg.texture = Texture2D.whiteTexture;
            window.scenarioPosterImg.texture = Texture2D.whiteTexture;
            var last = CaptureDialog(DeleteButton(Rows[0]).onClick.Invoke);
            last.sureAction();
            Assert.IsEmpty(Rows);
            Assert.AreEqual(-1, window.curSelectIndex);
            Assert.IsEmpty(window.scenarioInfoText.text);
            Assert.IsEmpty(window.scenarioDescText.text);
            Assert.IsNull(window.mapBoundsImg.texture);
            Assert.IsNull(window.scenarioPosterImg.texture);
            Assert.IsFalse(window.sureButton.activeSelf);
            Assert.IsTrue(window.infoText.enabled);
            StringAssert.Contains("暂无自建剧本", window.infoText.text);
        }

        [Test]
        public void ReplacedScenarioRejectsOriginalConfirmationAndShowsFailure()
        {
            var item = Add("Scenario/Own.json");
            window.Open(ShortScenario.all_scenario_info_list, 2, editor);
            var pending = CaptureDialog(DeleteButton(Rows[0]).onClick.Invoke);
            ShortScenario.all_scenario_info_list[0] = ShortScenario.FromInfo(item.Info, item.FilePath);
            var failure = CaptureDialog(pending.sureAction);
            StringAssert.Contains("删除剧本失败", failure.content);
            Assert.IsTrue(IO.File.Exists(item.FilePath));
        }

        [Test]
        public void AutomaticTestConfirmationCannotDeleteEvenAnAlreadyPendingScenario()
        {
            var item = Add("Scenario/Own.json");
            window.Open(ShortScenario.all_scenario_info_list, 2, editor);
            var remove = DeleteButton(Rows[0]);
            var pending = CaptureDialog(remove.onClick.Invoke);
            var enabled = typeof(ScenarioTestMode).GetProperty(nameof(ScenarioTestMode.Enabled));
            var current = typeof(Scenario).GetProperty(nameof(Scenario.Cur));
            bool wasEnabled = ScenarioTestMode.Enabled;
            bool automatic = ScenarioTestMode.AutoConfirmDialogs;
            var previous = Scenario.Cur;
            try
            {
                enabled.SetValue(null, true);
                current.SetValue(null, new Scenario());
                ScenarioTestMode.AutoConfirmDialogs = true;
                Assert.IsTrue(ScenarioTestMode.ShouldAutoConfirmDialog);
                pending.sureAction();
                remove.onClick.Invoke();
                Assert.IsTrue(IO.File.Exists(item.FilePath));
                Assert.AreEqual(1, Rows.Length);
            }
            finally
            {
                ScenarioTestMode.AutoConfirmDialogs = automatic;
                current.SetValue(null, previous);
                enabled.SetValue(null, wasEnabled);
            }
        }
    }
}
