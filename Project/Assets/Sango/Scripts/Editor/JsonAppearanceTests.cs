using System.IO;
using NUnit.Framework;
using Sango.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Layout = Sango.UI.JsonWindowLayout.Layout;
using Node = Sango.UI.JsonWindowLayout.Node;
using UObject = UnityEngine.Object;

namespace Sango.Tests.EditMode
{
    public sealed class JsonAppearanceTests
    {
        [Test]
        public void ContentLayoutAndItemSizesSurviveEditingAndPatching()
        {
            var parent = new GameObject("Design", typeof(RectTransform));
            GameObject rebuilt = null, patched = null;
            try
            {
                var layout = JsonWindowLayout.Parse(@"{""version"":1,""mode"":""create"",""nodes"":[
                    {""name"":""window_mod_example""},
                    {""name"":""Group"",""kind"":""ui.panel"",""parent"":0,""layout"":{""type"":""row"",""spacing"":[8,4],""padding"":[6,7,8,9],""childAlignment"":4,""controlWidth"":true}},
                    {""name"":""Value"",""kind"":""ui.statLight"",""parent"":1,""layout"":{""minimum"":[80,-1],""preferred"":[210,36],""flexible"":[1,0]},
                    ""outline"":""TextOutline"",""outlineWidth"":1.5,""outlineColor"":""#AABBCC80"",""gray"":true}]}");
                var preview = layout.BuildPreview((RectTransform)parent.transform);
                var group = preview[1].GetComponent<JsonWidget>();
                var row = group.content.GetComponent<HorizontalLayoutGroup>();
                Assert.AreSame(group.content, preview[2].parent);
                Assert.AreEqual(8, row.spacing);
                Assert.AreEqual(7, row.padding.right);
                Assert.AreEqual(TextAnchor.MiddleCenter, row.childAlignment);
                Assert.IsTrue(row.childControlWidth);
                var widget = preview[2].GetComponent<JsonWidget>();
                Assert.AreEqual(1.5f, widget.detail.GetComponent<TextOutline>().m_OutlineWidth);
                Assert.AreSame(TextOutline.SharedMaterial, widget.caption.material);
                Assert.IsTrue(widget.caption.GetComponent<TextOutline>().m_gray);
                new Layout { reverse = true, spacing = new float[] { 12, 4 } }.Apply(group.gameObject);
                group.Capture(layout.nodes[1]);
                widget.Capture(layout.nodes[2]);
                var copy = JsonWindowLayout.Parse(layout.ToJson());
                Assert.AreEqual("#AABBCC80", copy.nodes[2].outlineColor);
                Assert.IsTrue(copy.nodes[2].gray.Value);
                rebuilt = copy.Build("window_mod_example");
                var content = rebuilt.transform.Find("Group/Content");
                var restored = content.GetComponent<HorizontalLayoutGroup>();
                Assert.AreEqual(12, restored.spacing);
                Assert.IsTrue(restored.reverseArrangement);
                var element = content.Find("Value").GetComponent<LayoutElement>();
                Assert.AreEqual(210, element.preferredWidth);
                Assert.AreEqual(80, element.minWidth);
                Assert.AreEqual(1, element.flexibleWidth);
                var patch = JsonWindowLayout.Parse(@"{""version"":1,""mode"":""patch"",""nodes"":[
                    {""path"":""Group"",""layout"":{""type"":""free""}},
                    {""path"":""Group/Content/Value"",""pos"":[25,7],""outline"":""none"",""layout"":{""ignore"":true}}]}");
                patched = patch.Build("window_mod_example", null, rebuilt);
                var item = patched.transform.Find("Group/Content/Value").GetComponent<JsonWidget>();
                Assert.IsFalse(item.caption.GetComponent<TextOutline>().enabled);
                Assert.AreNotSame(TextOutline.SharedMaterial, item.caption.material);
                Assert.IsTrue(item.GetComponent<LayoutElement>().ignoreLayout);
                Assert.IsFalse(item.transform.parent.GetComponent<HorizontalLayoutGroup>().enabled);
                Assert.IsTrue(restored.enabled);
                Assert.AreEqual(new Vector2(25, 7), ((RectTransform)item.transform).anchoredPosition);
            }
            finally
            {
                if (patched) UObject.DestroyImmediate(patched);
                if (rebuilt) UObject.DestroyImmediate(rebuilt);
                UObject.DestroyImmediate(parent);
            }
        }

        [Test]
        public void ExistingDialogCanSwitchOutlineWithoutChangingSource()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Mods/Content/Assets/UI/Prefab/window_dialog5.prefab");
            var label = prefab.transform.Find("bg_panel2/content").GetComponent<Text>();
            var original = label.material;
            var patch = new JsonWindowLayout { version = 1, mode = "patch", nodes = new[]
            {
                new Node { path = "bg_panel2/content", outline = "Outline", outlineWidth = 3 },
                new Node { path = "bg_panel2/content", outline = "Shadow", outlineWidth = 2 },
                new Node { path = "bg_panel2/content", outline = "TextOutline", outlineWidth = 1.5f }
            }};
            var go = JsonWindowLayout.Parse(patch.ToJson()).Build(prefab.name, null, prefab);
            try
            {
                var changed = go.transform.Find("bg_panel2/content").GetComponent<Text>();
                foreach (var old in changed.GetComponents<Shadow>()) Assert.IsFalse(old.enabled);
                Assert.AreSame(original, label.material);
                Assert.AreSame(TextOutline.SharedMaterial, changed.material);
                Assert.AreEqual(1.5f, changed.GetComponent<TextOutline>().m_OutlineWidth);
                Assert.IsTrue(changed.GetComponent<TextOutline>().enabled);
            }
            finally { UObject.DestroyImmediate(go); }
        }

        [Test]
        public void ShaderMeshPreservesQuadsUvsAndSkipsDuplicateComponents()
        {
            var stage = new GameObject("Stage", typeof(RectTransform), typeof(Canvas));
            try
            {
                var canvas = stage.GetComponent<Canvas>();
                canvas.additionalShaderChannels = AdditionalCanvasShaderChannels.None;
                var child = new GameObject("Glyph", typeof(RectTransform));
                child.transform.SetParent(stage.transform, false);
                var text = child.AddComponent<Text>();
                text.font = Resources.Load<Font>("kaiti");
                var first = child.AddComponent<TextOutline>();
                var second = child.AddComponent<TextOutline>();
                Assert.AreSame(TextOutline.SharedMaterial, text.material);
                Assert.AreEqual(1, text.material.passCount);
                Assert.IsFalse(ShaderUtil.ShaderHasError(text.material.shader));
                Assert.AreEqual(AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.TexCoord2, canvas.additionalShaderChannels);
                first.m_OutlineWidth = 2;
                first.SetGray(true);
                first.m_OutlineColor = new Color(.1f, .2f, .3f, .5f);
                var verts = new UIVertex[4];
                for (int i = 0; i < 4; ++i)
                {
                    verts[i] = UIVertex.simpleVert;
                    float x = i == 0 || i == 3 ? 0 : 10, y = i < 2 ? 10 : 0;
                    verts[i].position = new Vector3(x, y);
                    verts[i].uv0 = new Vector4(.2f + y * .01f, .5f - x * .01f, 0, 0);
                }
                using var vh = new VertexHelper();
                vh.AddUIVertexQuad(verts);
                vh.AddUIVertexQuad(new UIVertex[4]);
                first.ModifyMesh(vh);
                second.ModifyMesh(vh);
                Assert.AreEqual(8, vh.currentVertCount);
                Assert.AreEqual(12, vh.currentIndexCount);
                var v = new UIVertex();
                vh.PopulateUIVertex(ref v, 0);
                Assert.AreEqual(new Vector3(-2, 12), v.position);
                Assert.That((v.uv0 - new Vector4(.32f, .52f, 2, 1)).sqrMagnitude, Is.LessThan(1e-8f));
                Assert.That((v.uv1 - new Vector4(.2f, .4f, .3f, .5f)).sqrMagnitude, Is.LessThan(1e-8f));
                Assert.AreEqual((Vector4)first.m_OutlineColor, v.uv2);
                vh.PopulateUIVertex(ref v, 4);
                Assert.AreEqual(Vector4.zero, v.uv0);
                first.enabled = false;
                vh.Clear();
                vh.AddUIVertexQuad(verts);
                first.ModifyMesh(vh);
                second.ModifyMesh(vh);
                vh.PopulateUIVertex(ref v, 0);
                Assert.AreEqual(new Vector3(-1, 11), v.position);
            }
            finally { UObject.DestroyImmediate(stage); }
        }

        [TestCase(@"""outline"":""customScript""")]
        [TestCase(@"""outlineWidth"":-1")]
        [TestCase(@"""outlineWidth"":9")]
        [TestCase(@"""outline"":""none"",""gray"":true")]
        [TestCase(@"""outline"":""Shadow"",""outline"":""TextOutline""")]
        [TestCase(@"""layout"":{""padding"":[1,2]}")]
        [TestCase(@"""layout"":{""cellSize"":[0,40]}")]
        [TestCase(@"""layout"":{""rows"":2,""columns"":4}")]
        [TestCase(@"""layout"":{""columns"":1,""columns"":3}")]
        [TestCase(@"""layout"":{""type"":""grid"",""reverse"":true}")]
        [TestCase(@"""layout"":{""type"":""bad""}")]
        [TestCase(@"""layout"":{""custom"":true}")]
        public void RejectsInvalidStylesAndLayouts(string fields)
        {
            Assert.Throws<InvalidDataException>(() => JsonWindowLayout.Parse(
                @"{""version"":1,""mode"":""patch"",""nodes"":[{""path"":""a""," + fields + "}]}"));
        }
    }
}
