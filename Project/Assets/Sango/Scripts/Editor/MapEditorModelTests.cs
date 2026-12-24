using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Sango.Core;
using Sango.Render;
using Sango.Tools;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using IO = System.IO;

namespace Sango.Tests.EditMode
{
    public sealed class MapEditorModelTests
    {
        [TestCase("Tree")]
        [TestCase("Default")]
        [TestCase("Building")]
        [TestCase("BuildingNoOutLine")]
        public void PickingResolvesChildColliderAndFallsBackOnlyToVisibleAnchors(string layer)
        {
            var cameraObject = new GameObject("Editor pick camera");
            var root = new GameObject("Model");
            try
            {
                var camera = cameraObject.AddComponent<Camera>();
                camera.enabled = false;
                camera.pixelRect = new UnityEngine.Rect(0, 0, 400, 400);
                camera.transform.position = new Vector3(5000, 5000, 5000);
                var map = new MapRender();
                var item = root.AddComponent<MapObject>();
                item.Awake();
                item.position = camera.transform.position + Vector3.forward * 20;
                item.manager = map;
                item.editorShow = false;
                item.visible = true;
                item.editorShow = true;
                item.isAdded = true;
                var child = new GameObject("Child");
                child.transform.SetParent(root.transform, false);
                child.layer = LayerMask.NameToLayer(layer);
                var box = child.AddComponent<BoxCollider>();
                Physics.SyncTransforms();

                var models = new List<IMapManageObject> { item };
                var hits = new RaycastHit[8];
                Vector2 center = camera.WorldToScreenPoint(item.position);
                MapObject Pick(float offset, float radius) => ModelBrush.PickObject(camera,
                    center + Vector2.right * offset, 100, radius, map, models, hits);

                Assert.AreSame(item, Pick(2, 0), "The ray must hit even without tolerance");
                item.canSave = false;
                Assert.IsNull(Pick(0, 16), "Scenario buildings belong to the city tool");
                item.canSave = true;
                box.enabled = false;
                Assert.AreSame(item, Pick(12, 16));
                Assert.IsNull(Pick(30, 16));
                item.visible = false;
                Assert.IsNull(Pick(1, 16));
                item.editorShow = false;
                item.visible = true;
                item.editorShow = true;
                item.isAdded = false;
                Assert.IsNull(Pick(1, 16));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(cameraObject);
            }
        }

        static void CheckGizmoTransform(MapEditor editor, MapObject item)
        {
            var gizmo = RTEditor.EditorGizmoSystem.Instance.ActiveGizmo;
            Assert.IsTrue(gizmo);
            var before = new RTEditor.ObjectTransformSnapshot();
            var after = new RTEditor.ObjectTransformSnapshot();
            var original = item.position;
            before.TakeSnapshot(item.gameObject);
            item.transform.position += Vector3.right * 24;
            item.transform.rotation = Quaternion.Euler(0, 75, 0);
            item.transform.localScale = Vector3.one * 3;
            after.TakeSnapshot(item.gameObject);
            new RTEditor.PostGizmoTransformedObjectsAction(
                new List<RTEditor.ObjectTransformSnapshot> { before },
                new List<RTEditor.ObjectTransformSnapshot> { after }, gizmo).Execute();
            Assert.IsTrue(editor.undoRedoManager.Undo());
            Assert.AreEqual(original, item.position);
            Assert.Less(Vector3.Distance(Vector3.one * 2, item.scale), .001f);
            Assert.IsTrue(editor.undoRedoManager.Redo());
            Assert.AreEqual(original + Vector3.right * 24, item.position);
            Assert.AreEqual(75f, item.rotation.y, .001f);
            Assert.Less(Vector3.Distance(Vector3.one * 3, item.scale), .001f);
            Assert.AreSame(item, editor.model_brush.SelectedObject);
        }

        static void CheckSavedModel(MapEditor editor, int copiedId)
        {
            string dir = IO.Path.Combine(IO.Path.GetTempPath(), "MapStudio-Model-" + System.Guid.NewGuid().ToString("N"));
            string file = IO.Path.Combine(dir, "模型.bin");
            try
            {
                Assert.IsTrue(editor.SaveDocument(file, false));
                // Keep a second live borrower to catch both leaking and double decrementing
                // the first when the old map root is destroyed at the end of this frame.
                var template = new GameObject("Editor pool fixture");
                template.transform.SetParent(editor.transform, false);
                template.SetActive(false);
                var key = new object();
                var manager = PoolManager.Instance;
                var previous = manager.onCreatePoolObject;
                PoolManager.GameObjectPoolObject source = null;
                try
                {
                    manager.onCreatePoolObject = (owner, asset) => source = new PoolManager.GameObjectPoolObject(owner, asset);
                    Assert.IsTrue(PoolManager.Add(key, template));
                }
                finally { manager.onCreatePoolObject = previous; }
                var pool = (PoolNode<GameObject, PoolManager.GameObjectPoolObject>)source.headNode;
                var anchor = MapObject.Create();
                anchor.editorShow = false;
                editor.map.AddDynamic(anchor);
                var child = PoolManager.Get(key);
                anchor.loadedModel = child;
                child.transform.SetParent(anchor.transform, false);
                var other = PoolManager.Get(key);
                try
                {
                    Assert.AreEqual(2, pool.useCount);
                    editor.OpenDocument(file, false);
                    Assert.AreEqual(1, pool.useCount);
                    Assert.IsFalse(PoolManager.ReleaseOnDestroy(child));
                    Assert.AreEqual(1, pool.useCount);
                    Assert.IsEmpty(pool.instance_list);
                }
                finally { PoolManager.Recycle(other); }
                Assert.AreEqual(0, pool.useCount);
                Assert.IsFalse(PoolManager.ReleaseOnDestroy(other));
                Assert.AreEqual(1, pool.instance_list.Count);
                var item = editor.map.mapModels.dynamicObjects.Find(obj => obj.objId == copiedId);
                Assert.NotNull(item);
                Assert.AreEqual(5, item.modelId);
                Assert.Zero(item.bindId);
            }
            finally
            {
                if (IO.Directory.Exists(dir)) IO.Directory.Delete(dir, true);
            }
        }

        [UnityTest]
        public IEnumerator DesktopSelectionCopyDeleteAndUndoUseTheMapRegistry()
        {
            yield return new EnterPlayMode();
            if (!UnityEngine.Object.FindObjectOfType<GameStart>())
                yield return SceneManager.LoadSceneAsync("Game");
            for (int i = 0; i < 100 && Window.Instance.GetWindow("window_start")?.ugui_instance == null; i++)
                yield return null;
            Game.Instance.EnterMapEditor();
            yield return null;
            yield return null;
            var editor = MapEditor.Active;
            Assert.IsTrue(editor);
            try
            {
                editor.CreateNewMap(128, 128, "Default");
                editor.SelectTool(MapEditor.Tool.Model);
                yield return null;
                var models = editor.map.mapModels;
                var objects = models.dynamicObjects;
                var point = new Vector3(160, 0, 160);
                models.CreateModel(101, 6, 0, 5, point, Vector3.up * 30, Vector3.one * 2);
                var source = (MapObject)objects[objects.Count - 1];
                source.bindId = 42;
                var selection = RTEditor.EditorObjectSelection.Instance;
                Assert.IsTrue(selection.AddObjectToSelection(source.gameObject, false));
                Assert.AreSame(source, editor.model_brush.SelectedObject);
                editor.windows.ShowNewMapWindow();
                Assert.IsTrue(selection.HostBlocksInput);
                editor.windows.CloseAll();

                int start = objects.Count;
                var history = editor.undoRedoManager;
                int original = history.Count;
                new RTEditor.ObjectDuplicationAction(new List<GameObject> { source.gameObject }).Execute();
                Assert.AreEqual(start + 1, objects.Count);
                Assert.AreEqual(original + 1, history.Count);
                var copy = (MapObject)objects[start];
                Assert.AreSame(copy, editor.model_brush.SelectedObject);
                Assert.AreSame(copy.gameObject, selection.LastSelectedGameObject);
                Assert.IsTrue(copy.isAdded);
                Assert.AreNotEqual(source.objId, copy.objId);
                Assert.AreEqual(source.modelId, copy.modelId);
                Assert.AreEqual(source.position, copy.position);
                Assert.AreEqual(source.scale, copy.scale);
                Assert.AreEqual(42, source.bindId);
                Assert.Zero(copy.bindId);
                source.bindId = 0;

                Assert.IsTrue(history.Undo());
                Assert.AreSame(source, editor.model_brush.SelectedObject);
                Assert.IsFalse(copy.isAdded);
                Assert.AreEqual(start, objects.Count);
                Assert.IsTrue(history.Redo());
                Assert.AreSame(copy, editor.model_brush.SelectedObject);
                Assert.AreSame(copy, objects[start]);
                CheckGizmoTransform(editor, copy);

                new RTEditor.DeleteSelectedObjectsAction().Execute();
                Assert.IsNull(editor.model_brush.SelectedObject);
                Assert.IsFalse(copy.isAdded);
                Assert.IsTrue(history.Undo());
                Assert.AreSame(copy, editor.model_brush.SelectedObject);
                // Deleting again discards the old redo entry. It must not destroy the
                // object owned by this new delete action at the end of the frame.
                new RTEditor.DeleteSelectedObjectsAction().Execute();
                yield return null;
                Assert.IsTrue(copy);
                Assert.IsTrue(history.Undo());
                Assert.AreSame(copy, editor.model_brush.SelectedObject);
                Assert.IsTrue(history.Redo());
                Assert.IsNull(editor.model_brush.SelectedObject);
                Assert.IsTrue(history.Undo());

                selection.ClearSelection(false);
                selection.SetSelectedObjects(new List<GameObject> { source.gameObject, copy.gameObject }, false);
                Assert.AreEqual(2, selection.NumberOfSelectedObjects);
                Assert.IsNull(editor.model_brush.SelectedObject);
                new RTEditor.ObjectDuplicationAction(new List<GameObject>(selection.SelectedGameObjects)).Execute();
                Assert.AreEqual(start + 3, objects.Count);
                Assert.AreNotEqual(objects[start + 1].objId, objects[start + 2].objId);
                Assert.IsTrue(history.Undo());
                Assert.AreEqual(start + 1, objects.Count);
                Assert.IsTrue(history.Redo());
                Assert.AreEqual(start + 3, objects.Count);
                int copiedId = copy.objId;

                editor.SelectTool(MapEditor.Tool.Pan);
                Assert.IsNull(selection.DuplicateOverride);
                Assert.IsTrue(history.Undo());
                Assert.AreEqual(0, selection.NumberOfSelectedObjects);
                CheckSavedModel(editor, copiedId);
            }
            finally
            {
                if (editor) UnityEngine.Object.Destroy(editor.gameObject);
            }
            for (int i = 0; i < 200 && MapEditor.IsEditOn; i++) yield return null;
            yield return new ExitPlayMode();
        }
    }
}
