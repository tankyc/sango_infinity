using System;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Sango.Core;
using Sango.UI;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using IO = System.IO;
using Node = Sango.UI.JsonWindowLayout.Node;
using UObject = UnityEngine.Object;

namespace Sango.Tests.EditMode
{
    public sealed partial class ModLuaTests
    {
        const string Id = "window_mod_lua_test";
        string root;
        GameLua lua;

        void InitEditor()
        {
            Assert.IsFalse(Application.isPlaying);
            Assert.IsNull(Game.Instance.Lua.Env);
            root = IO.Path.Combine(IO.Path.GetTempPath(), "SangoLua-" + Guid.NewGuid().ToString("N"));
            lua = Game.Instance.Lua;
            lua.Init();
        }

        [TearDown]
        public void TearDown()
        {
            lua?.Dispose();
            lua = null;
            if (root != null && IO.Directory.Exists(root)) IO.Directory.Delete(root, true);
            root = null;
        }

        static Mod.Mod ReadMod(string folder)
        {
            var mod = new Mod.ModManager().LoadMod(folder);
            typeof(Mod.Mod).GetProperty("ModDir").SetValue(mod, folder);
            return mod;
        }

        Mod.Mod Create(string id, string source)
        {
            string folder = IO.Path.Combine(root, id);
            IO.Directory.CreateDirectory(IO.Path.Combine(folder, "Lua"));
            IO.File.WriteAllText(IO.Path.Combine(folder, "mod.info"), "id=" + id);
            IO.File.WriteAllText(IO.Path.Combine(folder, "Lua", "Main.lua"), source);
            IO.File.WriteAllText(IO.Path.Combine(folder, "Lua", "Data.lua"), "return '" + id + "'");
            string dir = IO.Directory.CreateDirectory(IO.Path.Combine(folder, "UI", "Windows")).FullName;
            var layout = new JsonWindowLayout
            {
                mode = "create", version = 1, nodes = new[] {
                    new Node { name = Id, kind = "panel" },
                    new Node { name = "Title", kind = "text", parent = 0 },
                    new Node { name = "Change", kind = "ui.input", parent = 0, change = "lua:rename" }
                }
            };
            IO.File.WriteAllText(IO.Path.Combine(dir, Id + ".json"), layout.ToJson());
            return ReadMod(folder);
        }

        static ModLuaWindow Build(Mod.Mod mod, string name = Id)
        {
            var catalog = new JsonWindowCatalog();
            catalog.AddRoot(mod.ModDir, mod.Id);
            var window = catalog.Create(name).GetComponent<ModLuaWindow>();
            window.Open();
            return window;
        }

        [UnityTest]
        public System.Collections.IEnumerator DemoRespondsToSliderAndButtonAndRetainsStateAcrossOpen()
        {
            yield return new EnterPlayMode();
            var runtime = Game.Instance.Lua;
            runtime.Init();
            var mod = ReadMod(IO.Path.GetFullPath("../Data/JSON-UI/LuaBudget"));
            runtime.LoadMods(new[] { mod });
            var window = Build(mod, "window_mod_lua_budget");
            string start, max, less, reopened, reset;
            bool disabled, closed;
            try
            {
                JsonWidget Find(string key) => Array.Find(window.GetComponentsInChildren<JsonWidget>(true), w => w.name == key);
                var label = Find("Total").caption;
                start = label.text;
                ((Slider)Find("Carts").control).value = 1f;
                max = label.text;
                disabled = !Find("More").control.interactable;
                Find("Less").GetComponent<Button>().onClick.Invoke();
                less = label.text;
                Find("Back").GetComponent<Button>().onClick.Invoke();
                closed = !window.IsOpen;
                window.Open();
                reopened = label.text;
                Find("Reset").GetComponent<Button>().onClick.Invoke();
                reset = label.text;
            }
            finally
            {
                window.Close();
                UObject.Destroy(window.gameObject);
                runtime.Dispose();
            }
            yield return new ExitPlayMode();
            StringAssert.Contains("1000 石", start);
            StringAssert.Contains("4000 石", max);
            StringAssert.Contains("3800 石", less);
            Assert.AreEqual(less, reopened);
            Assert.AreEqual(start, reset);
            Assert.IsTrue(disabled && closed);
        }

        [Test]
        public void ModulesArePrivateAndBadModsDoNotBlockOthers()
        {
            InitEditor();
            const string code = @"
                assert(not CS and not os and not io and not debug and not package and not _G)
                assert(not touched)
                touched = true
                local id, count = require('Data'), 0
                return {
                    onLoad = function() count = 1 end,
                    onOpen = function(ui) ui.setText('Title', id .. count) end,
                    onClose = function() count = count + 1 end,
                    actions = { rename = function(ui, key)
                        count = count + 1
                        ui.setText('Title', ui.getText(key) .. count)
                    end }
                }";
            var a = Create("one", code);
            var b = Create("two", code);
            var bad = Create("bad", "require('../Main')");
            LogAssert.Expect(LogType.Warning, new Regex(@"\[xLua\] bad/Lua/Main.lua"));
            lua.LoadMods(new[] { a, bad, b, a });
            var one = Build(a);
            var two = Build(b);
            try
            {
                var text = one.transform.Find("Title").GetComponent<Text>();
                Assert.AreEqual("one1", text.text);
                Assert.AreEqual("two1", two.transform.Find("Title").GetComponent<Text>().text);
                one.Close();
                one.Open();
                Assert.AreEqual("one2", text.text);
                var field = one.transform.Find("Change").GetComponent<InputField>();
                field.text = "新名";
                field.onEndEdit.Invoke(field.text);
                Assert.AreEqual("新名3", text.text);
                lua.UnloadMods();
                one.Close();
                one.Open();
                Assert.AreEqual("新名3", text.text);
                lua.LoadMods(new[] { a });
                one.Open();
                Assert.AreEqual("one1", text.text);
            }
            finally
            {
                UObject.DestroyImmediate(one.gameObject);
                UObject.DestroyImmediate(two.gameObject);
            }
        }

        [Test]
        public void FailingActionDoesNotBreakSubsequentCallbacksOrOtherMods()
        {
            InitEditor();
            var mod = Create("recover", @"
                local first = true
                return { actions = { rename = function(ui, key)
                    if first then
                        first = false
                        for i = 1, 2000000 do local n = i + 1 end
                    end
                    ui.setText('#1', ui.getText(key))
                end } }");
            lua.LoadMods(new[] { mod });
            var window = Build(mod);
            try
            {
                var input = window.transform.Find("Change").GetComponent<InputField>();
                var title = window.transform.Find("Title").GetComponent<Text>();
                input.text = "已恢复";
                LogAssert.Expect(LogType.Warning, new Regex("exceeded instruction limit"));
                input.onEndEdit.Invoke(input.text);
                Assert.AreNotEqual(input.text, title.text);
                input.onEndEdit.Invoke(input.text);
                Assert.AreEqual(input.text, title.text);
            }
            finally { UObject.DestroyImmediate(window.gameObject); }
        }

        [Test]
        public void WorkshopGeneratesScriptAndRefusesStaleWrites()
        {
            InitEditor();
            Assert.IsEmpty(Resources.FindObjectsOfTypeAll<UiDesigner>());
            var store = new UiDesignStore(root);
            var editor = UiDesigner.Show(store);
            try
            {
                var ui = editor.transform;
                void Click(string path) => ui.Find(path).GetComponent<Button>().onClick.Invoke();
                Click("Header/Actions/新建");
                editor.Document.Edit(2, n => n.click = "lua:confirm");
                Click("Header/Actions/保存为模组");
                ui.Find("Modal/Dialog/FileName").GetComponent<InputField>().text = Id;
                Click("Modal/Dialog/保存");
                Click("Header/Actions/Lua 脚本");
                var input = ui.Find("Modal/Dialog/LuaSource").GetComponent<InputField>();
                StringAssert.Contains("actions[\"confirm\"]", input.text);
                input.text = "return {";
                LogAssert.Expect(LogType.Warning, new Regex(@"\[界面工坊\].*LuaException"));
                Click("Modal/Dialog/保存脚本");
                Assert.IsNull(store.ReadScript(Id));
                input.text = "return {onOpen=function(ui) ui.setText('Back','完成') end}";
                Click("Modal/Dialog/保存脚本");
                var original = store.ReadScript(Id);
                Assert.IsNotNull(original);
                Assert.IsFalse(IO.File.Exists(IO.Path.Combine(root, "modList.txt")));
                var mod = ReadMod(store.ModDirectory);
                lua.LoadMods(new[] { mod });
                var window = Build(mod);
                try { Assert.AreEqual("完成", Array.Find(window.GetComponentsInChildren<JsonWidget>(), x => x.name == "Back").caption.text); }
                finally { UObject.DestroyImmediate(window.gameObject); }
                store.SaveScript(Id, "return {}", original);
                Assert.Throws<IO.IOException>(() => store.SaveScript(Id, "return {a=1}", original));
                Assert.Throws<IO.IOException>(() => store.ReadScript("../Main"));
                Assert.AreEqual("return {}", store.ReadScript(Id));
            }
            finally { UObject.DestroyImmediate(editor.gameObject); }
        }

        [TestCase("lua:")]
        [TestCase("lua:foo()")]
        [TestCase("lua:CS.Test")]
        [TestCase("lua:12")]
        public void InvalidActionsAreRejected(string action)
        {
            Assert.IsFalse(JsonWindowLayout.IsLuaAction(action));
            Assert.Throws<IO.InvalidDataException>(() => JsonWindowLayout.Parse(
                "{\"version\":1,\"mode\":\"create\",\"nodes\":[{\"name\":\"B\",\"kind\":\"button\",\"click\":\"" + action + "\"}]}"));
        }

        [Test]
        public void LuaActionsAreLimitedToCustomInteractiveNodes()
        {
            Assert.Throws<IO.InvalidDataException>(() => JsonWindowLayout.Parse(
                @"{""version"":1,""mode"":""patch"",""nodes"":[{""path"":"""",""click"":""lua:add""}]}"));
            Assert.Throws<IO.InvalidDataException>(() => JsonWindowLayout.Parse(
                @"{""version"":1,""mode"":""create"",""nodes"":[{""name"":""Panel"",""change"":""lua:add""}]}"));
        }
    }
}
