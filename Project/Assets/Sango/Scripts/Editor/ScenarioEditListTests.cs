using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Sango.Core;
using Sango.UI;
using UnityEditor;
using UnityEngine.EventSystems;
using UnityEngine;
using UObject = UnityEngine.Object;

namespace Sango.Tests.EditMode
{
    public sealed class ScenarioEditListTests
    {
        sealed class IdColumn : ObjectSortTitle
        {
            public int reads;
            public IdColumn(string label) { name = label; width = 2.5f; }
            public override string GetValueStr(SangoObject obj) { ++reads; return obj.Id.ToString(); }
            public override int Sort(SangoObject a, SangoObject b) => a.Id.CompareTo(b.Id);
            public override object GetValue(SangoObject obj) => obj.Id;
            public override void SetValue(SangoObject obj, object value) { }
        }

        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        GameObject host;
        UIScenarioEdit screen;
        UIObjectDisplayPlane list;
        List<SangoObject> source;
        IdColumn id;

        T Field<T>(string key) => (T)typeof(UIScenarioEdit).GetField(key, Private).GetValue(screen);
        void Call(string key, params object[] args) => typeof(UIScenarioEdit).GetMethod(key, Private).Invoke(screen, args);

        [SetUp]
        public void SetUp()
        {
            // 用实际剧本编辑器预制体检查旧版的选中列接线，保持非激活，避免启动游戏系统。
            host = new GameObject("ScenarioListTest", typeof(RectTransform));
            host.SetActive(false);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Mods/Content/Assets/UI/Prefab/window_scenario_edit.prefab");
            screen = UObject.Instantiate(prefab, host.transform, false).GetComponent<UIScenarioEdit>();
            list = screen.objectList;
            list.hasId = true;
            Call("BindEvents");
            typeof(UIScenarioEdit).GetField("currentTab", Private).SetValue(screen, 1);
            var page = Field<Array>("pages").GetValue(1);
            id = new IdColumn("编号");
            page.GetType().GetField("titles").SetValue(page,
                new List<ObjectSortTitle> { id, new IdColumn("属性"), new IdColumn("附加列") });
            source = Field<List<SangoObject>>("sourceRows");
            source.Add(new Person { Id = 101 });
            source.Add(new Person { Id = 7 });
            source.Add(new Person { Id = 55 });
            Call("ApplyFilter", true);
        }

        [TearDown]
        public void TearDown() => UObject.DestroyImmediate(host);

        void CheckSelection(params int[] ids)
        {
            var selected = new List<SangoObject>();
            list.GetSelectObjects(selected);
            CollectionAssert.AreEqual(ids, selected.ConvertAll(x => x.Id));
            CollectionAssert.AreEqual(ids, Field<List<Person>>("selectedPersons").ConvertAll(x => x.Id));
            Assert.AreEqual(ids.Length == 0 ? null : (int?)ids[ids.Length - 1], Field<Person>("selectedPerson")?.Id);
            Assert.AreEqual(ids.Length > 0, screen.deleteButton.interactable);
        }

        [Test]
        public void TouchRowsScrollWithoutChangingSelectionOrFiringClicks()
        {
            list.EnableTouchScrolling();
            list.EnableTouchScrolling();
            for (int i = 0; i < 30; ++i) source.Add(new Person { Id = 300 + i });
            Call("ApplyFilter", true);
            list.SetMultiSelect(new List<int> { 1 });
            var row = list.uIObjectListItems[0];
            Assert.AreEqual(10, list.uIObjectListItems.Length);
            Assert.AreEqual(50, ((RectTransform)row.transform).rect.height);
            var trigger = row.GetComponent<EventTrigger>();
            var e = new PointerEventData(null) { pointerId = 11, eligibleForClick = true };
            trigger.OnPointerDown(e);
            e.position = list.maskRect.TransformVector(new Vector3(0, 150, 0));
            trigger.OnDrag(e);
            trigger.OnPointerUp(e);
            Assert.IsFalse(e.eligibleForClick);
            Assert.AreEqual(3, row.index);
            CheckSelection(7);
        }

        [Test]
        public void TouchScrollLocksHorizontalAxisAndEditRequiresSameObjectAndField()
        {
            list.EnableTouchScrolling();
            list.sortItems[2].width = 150;
            list.UpdateSortContent();
            list.RefreshRows();
            var row = list.uIObjectListItems[0];
            var trigger = row.GetComponent<EventTrigger>();
            var e = new PointerEventData(null) { pointerId = 4, eligibleForClick = true };
            trigger.OnPointerDown(e);
            e.position = list.maskRect.TransformVector(new Vector3(-140, 10, 0));
            trigger.OnDrag(e);
            float value = list.scrollbar_h.value;
            Assert.Greater(value, 0);
            e.position = list.maskRect.TransformVector(new Vector3(-200, 300, 0));
            trigger.OnDrag(e);
            trigger.OnPointerUp(e);
            Assert.Greater(list.scrollbar_h.value, value);
            Assert.IsFalse(e.eligibleForClick);
            var field = screen.GetComponentInChildren<UIObjectFieldEdit>(true);
            Assert.IsFalse(field.IsEditClick(row.idItem, 1));
            Assert.IsFalse(field.IsEditClick(row.textItem, 1.1f));
            row.textItem.SetObject(source[1]);
            Assert.IsFalse(field.IsEditClick(row.textItem, 1.2f));
            row.textItem.SetObjectSortTitle(id);
            Assert.IsFalse(field.IsEditClick(row.textItem, 1.3f));
            Assert.IsTrue(field.IsEditClick(row.textItem, 1.65f));
            Assert.IsFalse(field.IsEditClick(row.textItem, 1.7f));
        }

        [Test]
        public void SortAndSelectionHeaderKeepIdentitiesAndLastClickedPrimary()
        {
            list.SetMultiSelect(new List<int> { 1, 0, 1, -1, 500 });
            CheckSelection(7, 101);
            list.idTitleItem.OnButtonClick();
            CollectionAssert.AreEqual(new[] { 101, 55, 7 }, list.Objects.ConvertAll(x => x.Id));
            CheckSelection(7, 101);
            Assert.IsTrue(list.sortBySelectItem);
            list.sortBySelectItem.OnButtonClick();
            CollectionAssert.AreEqual(new[] { 101, 7, 55 }, list.Objects.ConvertAll(x => x.Id));
            CheckSelection(7, 101);
            screen.unSelectAllButton.onClick.Invoke();
            CheckSelection();
        }

        [Test]
        public void EndEditThenFilterClickRunsOnceAndDiscardsHiddenSelections()
        {
            screen.selectAllButton.onClick.Invoke();
            CheckSelection(101, 7, 55);
            screen.filterInput.SetTextWithoutNotify("编号：7");
            screen.filterInput.onEndEdit.Invoke(screen.filterInput.text);
            CheckSelection(7);
            int reads = id.reads;
            screen.filterButton.onClick.Invoke();
            Assert.AreEqual(reads, id.reads);
            Assert.AreEqual(1, list.Objects.Count);
            screen.filterClearButton.onClick.Invoke();
            Assert.AreEqual(3, list.Objects.Count);
            CheckSelection(7);
            Call("SetFilter", "编号:");
            Assert.IsEmpty(list.Objects);
            CheckSelection();
        }

        [Test]
        public void SortingReusesColumnsAndKeepsScrollWhileNewQueryStartsAtTop()
        {
            for (int i = 200; i < 320; ++i) source.Add(new Person { Id = i });
            Call("ApplyFilter", true);
            list.OnScrollBarValueChange(.75f);
            int first = list.uIObjectListItems[0].index;
            Assert.Greater(first, 0);
            var callback = list.idTitleItem.onClick;
            list.idTitleItem.OnButtonClick();
            Assert.AreEqual(first, list.uIObjectListItems[0].index);
            Call("SetFilter", "编号＞300");
            Assert.AreEqual(0, list.uIObjectListItems[0].index);
            Assert.AreSame(callback, list.idTitleItem.onClick);
            Assert.AreEqual(319, list.Objects[0].Id);
            list.SelectAll();
            Call("ResetEditorPages");
            Assert.IsEmpty(source);
            Assert.IsEmpty(list.Objects);
            Assert.IsEmpty(Field<List<Person>>("selectedPersons"));
            Assert.IsEmpty(screen.filterInput.text);
        }
    }
}
