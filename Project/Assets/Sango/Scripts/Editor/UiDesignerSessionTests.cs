using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Sango.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;
using IO = System.IO;
using UObject = UnityEngine.Object;

namespace Sango.Tests.EditMode
{
    public sealed class UiDesignerSessionTests
    {
        [UnityTest]
        public IEnumerator RuntimeSaveReturnsToProjectAndKeepsTitleFreeOfDesignerButtons()
        {
            yield return new EnterPlayMode();
            string path = IO.Path.Combine(IO.Path.GetTempPath(), "DesignerSession-" + Guid.NewGuid().ToString("N"));
            var store = new UiDesignStore(path);
            var workshop = UiDesigner.Show(store);
            // 等待首帧实际渲染，GraphicRaycaster 会跳过尚未获得深度的图形。
            yield return null;
            yield return null;
            var manager = Mod.ModManager.Instance;
            var oldMap = manager.mModMap;
            var oldEnabled = manager.mEnabledModList;
            var previous = Core.Game.Instance.UIRoot;
            var stage = new GameObject("Test", typeof(RectTransform), typeof(Canvas));
            bool hit = false, menu = false, opened = false, closed = false, untouched = false;
            string hitInfo = "";
            try
            {
                Core.Game.Instance.UIRoot = (RectTransform)stage.transform;
                manager.mModMap = new Dictionary<string, Mod.Mod>();
                manager.mEnabledModList = new List<Mod.Mod>();
                var original = Window.Instance.Open<UIStart>("window_start");
                Assert.IsTrue(original, "找不到原始标题页");
                var submenu = Window.Instance.Open<UIStartProject>("window_start_project");
                Assert.IsTrue(submenu.transform.Find("layout_1/UiDesignerLauncher"));
                var titleEdit = new UiOriginalWindow("window_start");
                for (int i = 0; i < titleEdit.Document.Count; i++)
                    if (titleEdit.Source(i).TryGetComponent<Text>(out var label) && label.text == "项目")
                    {
                        titleEdit.Document.Edit(i, n => n.text = "项目说明");
                        break;
                    }
                store.SavePatch("window_start", titleEdit.Export());
                // 使用隔离目录，同时触发与正式客户端相同的保存重载和标题页关开流程。
                typeof(UiDesigner).GetField("live", System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.NonPublic).SetValue(workshop, true);
                var ui = workshop.transform;
                Canvas.ForceUpdateCanvases();
                var btn = (RectTransform)ui.Find("Header/Actions/新建");
                var pointer = new PointerEventData(EventSystem.current)
                {
                    position = RectTransformUtility.WorldToScreenPoint(null, btn.TransformPoint(btn.rect.center))
                };
                var hits = new List<RaycastResult>();
                workshop.GetComponent<GraphicRaycaster>().Raycast(pointer, hits);
                hit = hits.Count > 0 && hits[0].gameObject == btn.gameObject;
                hitInfo = $"屏幕 {Screen.width}×{Screen.height}，按钮 {pointer.position}，深度 {btn.GetComponent<Image>().depth}，" +
                    $"命中 {hits.Count} 处 " + (hits.Count > 0 ? hits[0].gameObject.name : "");
                btn.GetComponent<Button>().onClick.Invoke();
                ui.Find("Header/Actions/保存为模组").GetComponent<Button>().onClick.Invoke();
                const string id = "window_mod_designer_probe";
                ui.Find("Modal/Dialog/FileName").GetComponent<InputField>().text = id;
                ui.Find("Modal/Dialog/保存").GetComponent<Button>().onClick.Invoke();
                Assert.IsTrue(Window.Instance.IsOpen("window_start"));
                string message = ui.Find("Status/Message").GetComponent<Text>().text;
                StringAssert.Contains("已保存并重载", message);
                ui.Find("Header/Actions/退出").GetComponent<Button>().onClick.Invoke();

                untouched = manager.mModMap.ContainsKey(UiDesignStore.ModId) && manager.mEnabledModList.Count == 0 &&
                    !IO.File.Exists(IO.Path.Combine(path, "modList.txt"));
                var title = Window.Instance.CreateWindow("window_start").ugui_instance;
                Assert.AreNotSame(original, title);
                Assert.IsTrue(title && title.IsOpen, "重载后应返回标题页");
                var project = title.transform.Find("layout/edit");
                Assert.AreEqual("项目说明", project.GetComponentInChildren<Text>().text);
                Assert.IsFalse(title.transform.Find("layout/UiDesignerLauncher"));
                Assert.AreEqual(project.GetSiblingIndex() + 1, title.transform.Find("layout/quit").GetSiblingIndex());
                var restored = Window.Instance.CreateWindow("window_start_project").ugui_instance;
                Assert.IsTrue(restored.IsOpen, "退出工坊后应保留项目子界面");
                var list = restored.transform.Find("layout_1");
                var launcher = list.Find("UiDesignerLauncher");
                Assert.IsTrue(launcher.GetComponent<Button>().IsInteractable());
                Assert.AreEqual(list.Find("portraitEditor").GetSiblingIndex() + 1, launcher.GetSiblingIndex());
                Assert.AreEqual(1, Array.FindAll(restored.GetComponentsInChildren<Button>(true),
                    b => b.name == "UiDesignerLauncher").Length);
                Window.Instance.Close("window_start_project");
                Assert.IsTrue(title.IsOpen);
                Assert.IsTrue(title.transform.Find("UiDesignerEntries"), "重载后应出现标题入口列表");
                var content = title.transform.Find("UiDesignerEntries").GetComponent<ScrollRect>().content;
                var entry = content.Find(id).GetComponent<Button>();
                menu = entry.isActiveAndEnabled;
                entry.onClick.Invoke();
                opened = Window.Instance.IsOpen(id);
                var custom = Window.Instance.CreateWindow(id).ugui_instance;
                custom.GetComponentInChildren<JsonWindowButton>().GetComponent<Button>().onClick.Invoke();
                closed = !Window.Instance.IsOpen(id);
            }
            finally
            {
                manager.mModMap = oldMap;
                manager.mEnabledModList = oldEnabled;
                Core.Game.Instance.UIRoot = previous;
                UObject.Destroy(stage);
                if (IO.Directory.Exists(path)) IO.Directory.Delete(path, true);
            }
            yield return new ExitPlayMode();
            Assert.IsTrue(hit, "顶部按钮未收到指针 " + hitInfo);
            Assert.IsTrue(menu && opened && closed, "标题页入口未能正常打开、关闭已保存的窗口");
            Assert.IsTrue(untouched, "编辑器不应自动改变用户启用的模组");
        }
    }
}
