using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Sango.Core;
using Sango.Tools;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Sango.Tests.EditMode
{
    public class MapEditorStudioTests
    {
        static void Click(MapEditor editor, string name)
        {
            Canvas.ForceUpdateCanvases();
            var button = editor.GetComponentsInChildren<Button>().FirstOrDefault(b => b.name == name);
            if (!button || !button.IsInteractable())
                Assert.Fail($"Missing action {name}. Active controls: " +
                    string.Join(", ", editor.GetComponentsInChildren<Button>().Select(b=>b.name)));
            var t = (RectTransform)button.transform;
            var pos = RectTransformUtility.WorldToScreenPoint(null, t.TransformPoint(t.rect.center));
            var ev = new PointerEventData(EventSystem.current) {position=pos, button=PointerEventData.InputButton.Left};
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(ev,hits);
            Assert.IsNotEmpty(hits, name);
            Assert.AreSame(button.gameObject, ExecuteEvents.GetEventHandler<IPointerClickHandler>(hits[0].gameObject),
                name+" at "+pos+" hits "+string.Join(", ",hits.Select(h=>h.gameObject.name+" on "+h.gameObject.transform.root.name+" / "+h.sortingOrder)));
            ExecuteEvents.Execute(button.gameObject,ev,ExecuteEvents.pointerClickHandler);
        }

        static IEnumerator Settle()
        {
            // EditMode can advance more than one test step between two player frames.
            // Wait for LateUpdate to bind the next drawer, not just an editor tick.
            int start = Time.frameCount;
            float deadline = Time.realtimeSinceStartup + 5;
            while (Time.frameCount - start < 2 && Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.GreaterOrEqual(Time.frameCount - start, 2);
        }

        static void SwipeOverSlider(StudioSlider slider)
        {
            var t = (RectTransform)slider.transform;
            var start = RectTransformUtility.WorldToScreenPoint(null,t.TransformPoint(t.rect.center));
            var ev = new PointerEventData(EventSystem.current)
            {
                pointerId = 0, position = start, pressPosition = start, button = PointerEventData.InputButton.Left
            };
            float before = slider.value;
            slider.OnPointerDown(ev);
            ev.position += new Vector2(20, 100);
            slider.OnBeginDrag(ev);
            slider.OnDrag(ev);
            slider.OnPointerUp(ev);
            slider.OnEndDrag(ev);
            Assert.AreEqual(before,slider.value,"Vertical touch navigation must preserve brush size.");
        }

        [UnityTest]
        public IEnumerator OpenMapAndEditUsingTheCanvas()
        {
            yield return new EnterPlayMode();
            if (!UnityEngine.Object.FindObjectOfType<GameStart>()) yield return SceneManager.LoadSceneAsync("Game");
            for (int i=0; i<150 && Window.Instance.GetWindow("window_start")?.ugui_instance==null; ++i)
                yield return null;
            Game.Instance.EnterMapEditor();
            yield return null;
            var e=MapEditor.Active;
            try
            {
                yield return Settle();
                Assert.IsTrue(e.GetComponentsInChildren<Text>().Any(label =>
                    label.text == "无限三国志"));
                Click(e,"打开地图");
                yield return Settle();
                Assert.IsTrue(e.windows.IsModalOpen);
                var search=e.GetComponentInChildren<InputField>();
                search.text="DefaultMap";
                yield return Settle();
                var entry=e.GetComponentsInChildren<Button>().First(b => b.name.StartsWith("内置") && b.name.EndsWith("DefaultMap"));
                Click(e,entry.name);
                yield return Settle();
                Assert.IsTrue(e.IsMapReady);
                Assert.IsFalse(e.windows.IsModalOpen);
                Click(e,"地形");
                yield return Settle();
                Click(e,"贴图");
                yield return Settle();
                Assert.AreEqual(TerrainBrush.BrushType.Texture,e.terrain_brush.brushType);
                Click(e,"底图");
                yield return Settle();
                Assert.AreEqual(TerrainBrush.BrushType.BaseMap,e.terrain_brush.brushType);
                var slider=e.GetComponentInChildren<StudioSlider>();
                SwipeOverSlider(slider);
                slider.value=.5f;
                yield return null;
                Assert.AreEqual(Mathf.Round(82.5f),e.terrain_brush.size);
                Assert.IsFalse(e.GetComponentInChildren<ScrollRect>().horizontal);
                foreach (string tool in new[]{"地格","模型","标记","城池","天空","特效","文件","视图"})
                {
                    Click(e,tool);
                    yield return Settle();
                }
                Click(e,"文件");
                yield return Settle();
                var grid=e.map.mapGrid;
                var previous=Scenario.Cur;
                Click(e,"剧本编辑器");
                yield return Settle();
                Click(e,"新建关联剧本");
                yield return Settle();
                Assert.AreSame(previous,Scenario.Cur);
                Assert.AreSame(grid,e.map.mapGrid);
                Assert.IsTrue(e.autoSave.IsDirty);
                Assert.AreEqual("新剧本",e.scenario.Info.name);
                var nameField=e.GetComponentsInChildren<InputField>().First(x=>x.text=="新剧本");
                nameField.text="赤壁";
                nameField.onEndEdit.Invoke(nameField.text);
                yield return Settle();
                Assert.AreEqual("赤壁",e.scenario.Info.name);
                Click(e,"文件");
                yield return Settle();
                Click(e,"地图纠错 · 归属 / 孤岛 / 边缘 / 城路");
                yield return Settle();
                Assert.IsTrue(e.GetComponentsInChildren<Text>().Any(label => label.text=="地图纠错"));
            }
            finally { if(e) UnityEngine.Object.Destroy(e.gameObject); }
            for(int i=0;i<120 && MapEditor.IsEditOn;i++) yield return null;
            yield return new ExitPlayMode();
        }
    }
}
