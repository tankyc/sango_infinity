using System;
using System.Collections.Generic;
using System.Text;
using Sango.Mod;
using IO = System.IO;
using Node = Sango.UI.JsonWindowLayout.Node;

namespace Sango.UI
{
    /// <summary>每个编辑会话只写入自己创建的模组。外部模组始终只读。</summary>
    public sealed class UiDesignStore
    {
        public const string ModId = "uidesigner";
        public const string ModName = "我的界面设计";
        const string DirectoryName = "UiDesigner";
        const string Origin = "designer=Sango.UiDesignStore.v1";
        const string PatchFormat = "designerPatches=1";
        const string TitleName = "window_start";
        const string Menu = "UiDesignerEntries";
        const string Prefix = "window_mod_";
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        static readonly StringComparison Paths = IO.Path.DirectorySeparatorChar == '\\'
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        readonly string modsRoot;
        public string ModDirectory { get; }
        string windowPath, windowSource, menuSource, templatePath, templateSource, patchPath, patchSource;

        public sealed class Entry
        {
            internal readonly UiDesignStore Store;
            internal readonly string Folder;
            public readonly string Name, Source;
            public readonly bool IsMine, IsTemplate;
            public string Label { get; internal set; }
            public bool TitleButton { get; internal set; }

            internal Entry(UiDesignStore store, string folder, string source, string name, bool mine, bool template)
            {
                Store = store;
                Folder = folder;
                Source = source;
                Name = name;
                IsMine = mine;
                IsTemplate = template;
                Label = name;
            }
        }

        public UiDesignStore(string modsRoot = null)
        {
            string root = modsRoot ?? Path.ModRootPath;
#if UNITY_EDITOR
            if (string.IsNullOrWhiteSpace(root) && IO.File.Exists(Path.settingSavePath))
            {
                string dataRoot = IO.File.ReadAllText(Path.settingSavePath).Trim();
                if (dataRoot.Length != 0) root = IO.Path.Combine(dataRoot, "Mods");
            }
#endif
            if (string.IsNullOrWhiteSpace(root)) throw new IO.IOException("模组目录尚未初始化");
            this.modsRoot = IO.Path.GetFullPath(root);
            ModDirectory = IO.Path.Combine(this.modsRoot, DirectoryName);
        }

        public bool IsEnabled => ModManager.Instance.mEnabledModList?.Exists(IsLocal) == true;

        bool IsLocal(Mod.Mod mod) => mod != null && mod.Id == ModId && !string.IsNullOrEmpty(mod.ModDir) &&
            string.Equals(IO.Path.GetFullPath(mod.ModDir).TrimEnd('/', '\\'), ModDirectory, Paths);

        public void BeginNew()
        {
            windowPath = windowSource = menuSource = templatePath = templateSource = null;
            patchPath = patchSource = null;
        }

        public List<Entry> ListWindows() => ListEntries(false);
        public List<Entry> ListTemplates() => ListEntries(true);

        List<Entry> ListEntries(bool templates)
        {
            var result = new List<Entry>();
            if (!IO.Directory.Exists(modsRoot)) return result;
            CheckLink(modsRoot);
            foreach (string folder in IO.Directory.EnumerateDirectories(modsRoot))
            {
                try
                {
                    if (!ReadInfo(folder, out _, out var source, out var mine)) continue;
                    string directory = UiFolder(folder, templates);
                    if (!IO.Directory.Exists(directory)) continue;
                    var menu = mine && !templates ? InspectMenu(out _) : null;
                    foreach (string file in IO.Directory.EnumerateFiles(directory, templates ? "*.json" : "window_mod_*.json"))
                    {
                        string name = IO.Path.GetFileNameWithoutExtension(file);
                        if (!ValidName(name, templates)) continue;
                        try
                        {
                            using var input = OpenReader(file);
                            if (JsonWindowLayout.Read(input).mode != "create") continue;
                            var entry = new Entry(this, folder, source, name, mine, templates);
                            Describe(entry, menu);
                            result.Add(entry);
                        }
                        catch (Exception e) when (Unusable(e)) { } // 跳过单个坏文件，不能挡住其它设计。
                    }
                }
                catch (Exception e) when (Unusable(e) && !string.Equals(folder, ModDirectory, Paths)) { }
            }
            result.Sort((a, b) => a.IsMine != b.IsMine ? (a.IsMine ? -1 : 1)
                : string.CompareOrdinal(a.Name, b.Name));
            return result;
        }

        static bool Unusable(Exception e) => e is IO.IOException || e is IO.InvalidDataException ||
            e is UnauthorizedAccessException || e is Newtonsoft.Json.JsonException ||
            e is ArgumentException || e is OverflowException || e is InvalidCastException;

        public JsonWindowLayout Open(Entry entry)
        {
            CheckLink(modsRoot);
            if (entry == null || entry.Store != this || !ReadInfo(entry.Folder, out _, out _, out var mine) ||
                entry.IsMine != mine) throw new IO.IOException("模组已变更，请刷新列表");
            string file = Child(UiFolder(entry.Folder, entry.IsTemplate), entry.Name + ".json");
            string raw = Read(file) ?? throw new IO.FileNotFoundException("找不到设计文件", file);
            var doc = JsonWindowLayout.Parse(raw);
            if (doc.mode != "create") throw new IO.InvalidDataException("仅支持打开 create 窗口");
            if (entry.IsTemplate)
            {
                templatePath = mine ? file : null;
                templateSource = mine ? raw : null;
            }
            else
            {
                string menu = null;
                Describe(entry, mine ? InspectMenu(out menu) : null);
                BeginNew();
                if (mine)
                {
                    windowPath = file;
                    windowSource = raw;
                    menuSource = menu;
                }
            }
            return doc;
        }

        public string SaveTemplate(string name, JsonWindowLayout layout) => Save(name, layout, true, false, null);

        public string SaveWindow(string name, JsonWindowLayout layout, bool titleButton = true, string label = null)
            => Save(name, layout, false, titleButton, label);

        string ScriptPath(string name)
        {
            CheckLink(modsRoot);
            if (!ValidName(name, false) || windowPath == null ||
                !ReadInfo(ModDirectory, out _, out _, out var mine) || !mine ||
                Child(UiFolder(ModDirectory, false), name + ".json") != windowPath)
                throw new IO.IOException("请先将自建窗口保存到「我的界面设计」，再编辑 Lua 脚本");
            if (Read(windowPath) != windowSource) throw new IO.IOException("窗口已变化，请重新打开");
            return Child(Child(Child(ModDirectory, "Lua"), "Windows"), name + ".lua");
        }

        public string ReadScript(string name) => Read(ScriptPath(name));

        public void SaveScript(string name, string source, string previous)
        {
            if (string.IsNullOrWhiteSpace(source) || Utf8.GetByteCount(source) > Core.ModLuaHost.MaxBytes)
                throw new IO.InvalidDataException("Lua 脚本不能为空或超过 1 MiB");
            string path = ScriptPath(name);
            using var handle = WriteLock();
            if (Read(path) != previous) throw new IO.IOException("脚本已在外部修改，请重新打开");
            IO.Directory.CreateDirectory(IO.Path.GetDirectoryName(path));
            string main = Child(Child(ModDirectory, "Lua"), "Main.lua");
            // 仅首次创建入口，窗口独立保存，不解析或改写作者已有代码。
            ReplaceThen(path, source, previous, () =>
            {
                if (!IO.File.Exists(main)) Replace(main, "-- 模组入口，窗口脚本按窗口标识自动加载。\nreturn {}\n", null);
            });
        }

        internal bool ReloadScript()
        {
            var mod = ModManager.Instance.mEnabledModList?.Find(IsLocal);
            var lua = Core.Game.Instance.Lua;
            if (mod == null || lua.Env == null) return false;
            lua.ReloadMod(mod);
            return true;
        }

        string OriginalPath(string name)
        {
            if (!ModAssetPath.IsValidPrivateKey(name) || !name.StartsWith("window_", StringComparison.Ordinal) ||
                !UiOriginalWindow.Contains(name))
                throw new IO.InvalidDataException("未登记的原版窗口");
            CheckLink(modsRoot);
            CheckLink(ModDirectory);
            return Child(UiFolder(ModDirectory, false), name + ".json");
        }

        /// <summary>读取本工坊对原版窗口的修改，剥离标题页自动入口。无修改时返回 null。</summary>
        public JsonWindowLayout OpenPatch(string name)
        {
            string file = OriginalPath(name);
            if (IO.Directory.Exists(ModDirectory) && (!ReadInfo(ModDirectory, out _, out _, out var mine) || !mine))
                throw new IO.IOException("UiDesigner 目录已被其它内容占用");
            var saved = ReadPatch(file);
            BeginNew();
            patchPath = file;
            patchSource = saved.Source;
            return saved.Edits;
        }

        /// <summary>空节点数组表示恢复原版。其余模组可能仍有自己的同名补丁。</summary>
        public string SavePatch(string name, JsonWindowLayout patch)
        {
            string file = OriginalPath(name);
            if (patch?.mode != "patch" || patch.version != 1 || patch.nodes == null)
                throw new IO.InvalidDataException("原版窗口只能保存 version=1 的 patch 补丁");
            var edits = patch.nodes.Length == 0 ? null : JsonWindowLayout.Parse(Encode(patch));
            if (name == TitleName && edits != null)
                foreach (var node in edits.nodes)
                    if ((node.path == "" && node.name == Menu) || node.path == Menu ||
                        node.path.StartsWith(Menu + "/", StringComparison.Ordinal))
                        throw new IO.InvalidDataException("请在自建窗口的保存对话框中修改标题入口");

            if (file == patchPath && patchSource != null && !IO.Directory.Exists(ModDirectory))
                throw new IO.IOException("工坊模组已被删除，请重新打开原窗口");
            if (edits == null && !IO.Directory.Exists(ModDirectory)) return file;
            EnsureLocal(null);
            using var handle = WriteLock();
            var saved = ReadPatch(file);
            if (file == patchPath ? patchSource != saved.Source : saved.Edits != null)
                throw new IO.IOException("补丁已变化或尚未打开，请重新打开原窗口");
            saved.Edits = edits;
            string next = saved.Encode();
            if (next != saved.Source)
            {
                IO.Directory.CreateDirectory(UiFolder(ModDirectory, false));
                saved.Write(next);
            }
            if (name == TitleName && menuSource == saved.Source) menuSource = next;
            patchPath = file;
            patchSource = next;
            return file;
        }

        IO.FileStream WriteLock() => new IO.FileStream(Child(ModDirectory, ".ui-write.lock"),
            IO.FileMode.CreateNew, IO.FileAccess.ReadWrite, IO.FileShare.None, 1, IO.FileOptions.DeleteOnClose);

        string Save(string name, JsonWindowLayout layout, bool template, bool button, string label)
        {
            if (!ValidName(name, template))
                throw new IO.InvalidDataException(template ? "模板名只允许字母、汉字、数字、下划线和短横线，不能用设备名" :
                    "窗口名请用 window_mod_ 加英文、数字、下划线或短横线，且不能使用管理器名称");
            if (layout?.mode != "create" || layout.nodes == null || layout.nodes.Length == 0)
                throw new IO.InvalidDataException("只能保存 create 设计");
            // 先校验副本，不能因为保存失败或另存为就修改画布中的根节点。
            var copy = JsonWindowLayout.Parse(layout.ToJson());
            if (!template) copy.nodes[0].name = name;
            string data = Encode(copy);
            EnsureLocal(template ? null : name);
            string folder = UiFolder(ModDirectory, template);
            IO.Directory.CreateDirectory(folder);
            string file = Child(folder, name + ".json");
            using var handle = WriteLock();
            string previous = Read(file);
            bool known = string.Equals(file, template ? templatePath : windowPath, StringComparison.Ordinal);
            if (known ? previous != (template ? templateSource : windowSource) : previous != null)
                throw new IO.IOException(known ? "文件已在外部修改，请重新打开或另存" : "名称已存在，请改名或先打开原设计");

            if (template)
            {
                Replace(file, data, previous);
                templatePath = file;
                templateSource = data;
                return file;
            }

            var title = ReadPatch(TitlePath());
            if (known && title.Source != menuSource) throw new IO.IOException("标题入口已变化，请重新打开");
            var buttons = title.Buttons;
            int index = buttons.FindIndex(n => n.name == name);
            if (index < 0 && (button || !string.IsNullOrWhiteSpace(label))) buttons.Add(Button(name, label, button));
            if (index >= 0) buttons[index] = Button(name, label, button);
            string nextMenu = title.Encode();
            ReplaceThen(file, data, previous, () => title.Write(nextMenu));
            if (patchPath == title.File && patchSource == title.Source) patchSource = nextMenu;
            windowPath = file;
            windowSource = data;
            menuSource = nextMenu;
            return file;
        }

        // 在模组管理器中登记本地目录，仅把编辑模组加到本次布局重载的副本中。
        // 不调用会移除其它同 ID 目录的安装流程，不写 modList.txt。
        public void Reload()
        {
            CheckLink(modsRoot);
            if (!ReadInfo(ModDirectory, out _, out _, out var mine) || !mine)
                throw new IO.IOException("找不到编辑模组");
            var manager = ModManager.Instance;
            var mod = manager.LoadMod(ModDirectory) ?? throw new IO.IOException("读取编辑模组失败");
            mod.ModDir = ModDirectory.Replace('\\', '/');
            if (manager.mModMap != null)
            {
                if (manager.mModMap.TryGetValue(ModId, out var existing))
                {
                    if (!IsLocal(existing)) throw new IO.IOException("模组 ID 已被占用");
                    mod = existing;
                }
                else
                {
                    manager.mModMap.Add(ModId, mod);
                    Core.GameEvent.OnModUpdate?.Invoke(mod);
                }
            }
            var enabled = manager.mEnabledModList == null ? new List<Mod.Mod>() : new List<Mod.Mod>(manager.mEnabledModList);
            if (!enabled.Exists(IsLocal)) enabled.Add(mod);
            Window.Instance.ReloadLayouts(enabled);
        }

        void EnsureLocal(string windowName)
        {
            IO.Directory.CreateDirectory(modsRoot);
            CheckLink(modsRoot);
            foreach (string folder in IO.Directory.EnumerateDirectories(modsRoot))
            {
                if (string.Equals(folder, ModDirectory, Paths)) continue;
                string id;
                try { if (!ReadInfo(folder, out id, out _, out _)) continue; }
                catch (Exception e) when (Unusable(e)) { continue; }
                if (id == ModId) throw new IO.IOException("另一个模组已使用 ID " + ModId);
                if (windowName != null && IO.File.Exists(Child(UiFolder(folder, false), windowName + ".json")))
                    throw new IO.IOException("另一个模组已有同名窗口，请给副本改名");
            }
            if (!IO.Directory.Exists(ModDirectory))
            {
                string staging = IO.Path.Combine(modsRoot, ".uidesigner-" + Guid.NewGuid().ToString("N"));
                IO.Directory.CreateDirectory(staging);
                string info = Child(staging, "mod.info");
                try
                {
                    IO.File.WriteAllText(info, $"id={ModId}\nname={ModName}\nversion=1.0\ndescription=游戏内界面编辑器保存的自定义窗口与原版补丁\n{Origin}\n{PatchFormat}\n", Utf8);
                    IO.Directory.Move(staging, ModDirectory);
                }
                finally
                {
                    if (IO.Directory.Exists(staging))
                    {
                        IO.File.Delete(info);
                        IO.Directory.Delete(staging);
                    }
                }
            }
            if (!ReadInfo(ModDirectory, out _, out _, out var mine) || !mine)
                throw new IO.IOException("UiDesigner 目录已被其它内容占用，未写入");
        }

        bool ReadInfo(string folder, out string id, out string source, out bool mine)
        {
            id = source = null;
            mine = false;
            if (IO.Path.GetFileName(folder).StartsWith(".", StringComparison.Ordinal)) return false;
            CheckLink(folder);
            string info = Read(Child(folder, "mod.info"));
            if (info == null) return false;
            bool owner = false;
            foreach (string line in info.Split('\n'))
            {
                int split = line.IndexOf('=');
                if (split < 1) continue;
                string key = line.Substring(0, split).Trim();
                if (key.Equals("id", StringComparison.OrdinalIgnoreCase)) id = line.Substring(split + 1).Trim();
                if (key.Equals("name", StringComparison.OrdinalIgnoreCase)) source = line.Substring(split + 1).Trim();
                if (line.Trim() == Origin) owner = true;
            }
            if (!ModAssetPath.IsValidPrivateKey(id)) return false;
            if (string.IsNullOrWhiteSpace(source)) source = id;
            mine = owner && id == ModId && string.Equals(folder, ModDirectory, Paths);
            return true;
        }

        static bool ValidName(string name, bool template)
        {
            if (string.IsNullOrEmpty(name) || name.Length > 128) return false;
            if (!template) return JsonWindowLayout.IsCustomWindow(name);
            foreach (var c in name)
                if (!char.IsLetterOrDigit(c) && c != '_' && c != '-') return false;
            // 这些设备名即使有 .json 后缀，在 Windows 也不会被当作普通文件。
            if (name.Length == 3 || name.Length == 4)
            {
                string upper = name.ToUpperInvariant();
                if (upper == "CON" || upper == "PRN" || upper == "AUX" || upper == "NUL") return false;
                if (upper.Length == 4 && upper[3] >= '0' && upper[3] <= '9' &&
                    (upper.StartsWith("COM", StringComparison.Ordinal) || upper.StartsWith("LPT", StringComparison.Ordinal)))
                    return false;
            }
            return true;
        }

        static string UiFolder(string folder, bool template) => Child(Child(folder, "UI"), template ? "Templates" : "Windows");
        string TitlePath() => Child(UiFolder(ModDirectory, false), TitleName + ".json");

        static string Child(string parent, string name)
        {
            string p = IO.Path.Combine(parent, name);
            CheckLink(p);
            return p;
        }

        static void CheckLink(string path)
        {
            try
            {
                if ((IO.File.GetAttributes(path) & IO.FileAttributes.ReparsePoint) != 0)
                    throw new IO.IOException("不支持符号链接或目录联接");
            }
            catch (IO.DirectoryNotFoundException) { }
            catch (IO.FileNotFoundException) { }
        }

        static string Read(string path)
        {
            if (!IO.File.Exists(path)) return null;
            using var reader = OpenReader(path);
            return reader.ReadToEnd();
        }

        static IO.StreamReader OpenReader(string path)
        {
            CheckLink(path);
            var reader = new IO.StreamReader(path, Utf8);
            if (reader.BaseStream.Length <= JsonWindowLayout.MaxBytes) return reader;
            reader.Dispose();
            throw new IO.InvalidDataException("文件超过 4 MiB");
        }

        static string Encode(JsonWindowLayout doc)
        {
            string text = doc.ToJson();
            if (Utf8.GetByteCount(text) > JsonWindowLayout.MaxBytes) throw new IO.InvalidDataException("文件超过 4 MiB");
            return text;
        }

        // 先写依赖文件，最后替换运行时补丁。失败时只撤销仍然属于本次写入的内容。
        static void ReplaceThen(string file, string data, string previous, Action commit)
        {
            Replace(file, data, previous);
            try { commit(); }
            catch
            {
                if (previous != data && Read(file) == data) Replace(file, previous, data);
                throw;
            }
        }

        // 同目录暂存，最后一步原子替换。中途失败不会把原 JSON 截断。
        static void Replace(string file, string data, string previous)
        {
            if (previous == data) return;
            if (data == null)
            {
                if (Read(file) != previous) throw new IO.IOException("文件已在外部修改");
                IO.File.Delete(file);
                return;
            }
            string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                IO.File.WriteAllText(temp, data, Utf8);
                if (Read(file) != previous) throw new IO.IOException("文件已在外部修改");
                if (previous == null) IO.File.Move(temp, file);
                else IO.File.Replace(temp, file, null);
            }
            finally { if (IO.File.Exists(temp)) IO.File.Delete(temp); }
        }

        // 一个原版窗口只发布一个标准 JSON。旁文件不被运行时扫描，记录工坊修改的节点数及文件摘要。
        // 标题入口排在原版节点之后，因此不会改变原版补丁的路径解析和同级序号。
        sealed class PatchFile
        {
            public string File, Source, Stamp;
            public JsonWindowLayout Edits;
            public readonly List<Node> Buttons = new List<Node>();

            public string Encode()
            {
                if (Buttons.Count == 0) return Edits == null ? null : UiDesignStore.Encode(Edits);
                var all = Launcher(Buttons);
                if (Edits != null)
                {
                    var nodes = new Node[Edits.nodes.Length + all.nodes.Length];
                    Edits.nodes.CopyTo(nodes, 0);
                    all.nodes.CopyTo(nodes, Edits.nodes.Length);
                    all.nodes = nodes;
                }
                string text = UiDesignStore.Encode(all);
                JsonWindowLayout.Parse(text);
                return text;
            }

            public string Fingerprint(string source, int count)
            {
                if (source == null) return null;
                string header = count + "|UiDesignStore.v1|" + IO.Path.GetFileName(File) + "|";
                using var sha = System.Security.Cryptography.SHA256.Create();
                return header + Convert.ToBase64String(sha.ComputeHash(Utf8.GetBytes(header + source)));
            }

            public void Write(string next)
            {
                if (next == Source) return;
                string mark = Fingerprint(next, Edits?.nodes.Length ?? 0);
                ReplaceThen(File + ".workshop", mark, Stamp, () => Replace(File, next, Source));
            }
        }

        PatchFile ReadPatch(string file)
        {
            CheckLink(file + ".workshop");
            var saved = new PatchFile { File = file, Source = Read(file), Stamp = Read(file + ".workshop") };
            if (saved.Source == null && saved.Stamp == null) return saved;
            bool title = IO.Path.GetFileName(file) == TitleName + ".json";
            int count = 0;
            if (saved.Stamp != null)
            {
                int end = saved.Stamp.IndexOf('|');
                if (end <= 0 || end > 4 || !int.TryParse(saved.Stamp.Substring(0, end), out count) || count < 0 ||
                    saved.Stamp != saved.Fingerprint(saved.Source, count))
                    throw new IO.IOException("补丁或工坊记录已在外部修改，未覆盖");
            }
            else if (!title || Read(Child(ModDirectory, "mod.info"))?.Contains(PatchFormat) != false)
                throw new IO.IOException("现有补丁不属于工坊，未覆盖");

            var patch = JsonWindowLayout.Parse(saved.Source);
            if (patch.mode != "patch" || count > patch.nodes.Length || (!title && count != patch.nodes.Length))
                throw new IO.InvalidDataException("工坊补丁记录不匹配");
            if (count < patch.nodes.Length)
            {
                for (int i = count + 1; i < patch.nodes.Length; ++i)
                {
                    var n = patch.nodes[i];
                    if (!ValidName(n.name, false)) throw new IO.InvalidDataException("不支持手写标题入口");
                    saved.Buttons.Add(Button(n.name, n.text, n.active == true));
                }
                Array.Resize(ref patch.nodes, count);
            }
            if (count > 0) saved.Edits = patch;
            if (saved.Stamp == null)
            {
                // 兼容旧工坊生成的纯入口。只接受逐字一致且能在本模组找到对应窗口的旧版文件。
                if (saved.Encode() != saved.Source) throw new IO.IOException("标题补丁已由其它工具修改，未覆盖");
                foreach (var button in saved.Buttons)
                {
                    string target = Child(UiFolder(ModDirectory, false), button.name + ".json");
                    using var input = OpenReader(target);
                    var window = JsonWindowLayout.Read(input);
                    if (window.mode != "create" || window.nodes[0].name != button.name)
                        throw new IO.IOException("标题入口与工坊窗口不匹配，未覆盖");
                }
            }
            return saved;
        }

        static Node Button(string name, string label, bool visible)
        {
            return new Node
            {
                path = Menu, name = name, kind = "ui.buttonBlue", size = new float[] { 218, 38 },
                text = string.IsNullOrWhiteSpace(label) ? name.Substring(Prefix.Length) : label.Trim(),
                click = "open:" + name, active = visible, fontSize = 19
            };
        }

        static JsonWindowLayout Launcher(List<Node> buttons)
        {
            int count = buttons.FindAll(n => n.active == true).Count;
            var nodes = new Node[buttons.Count + 1];
            nodes[0] = new Node
            {
                path = "", name = Menu, kind = "ui.list", active = count != 0,
                min = new[] { 0f, .5f }, max = new[] { 0f, .5f }, pivot = new[] { 0f, .5f },
                pos = new float[] { 44, 0, 0 }, size = new float[] { 236, Math.Min(6, count) * 44 + 8 }
            };
            buttons.CopyTo(nodes, 1);
            return new JsonWindowLayout { mode = "patch", version = 1, nodes = nodes };
        }

        // 入口文件损坏时仍可打开窗口、提取模板。保存窗口时会再次严格校验，不覆盖手写补丁。
        List<Node> InspectMenu(out string source)
        {
            source = null;
            try
            {
                var saved = ReadPatch(TitlePath());
                source = saved.Source;
                return saved.Buttons;
            }
            catch (Exception e) when (Unusable(e)) { return null; }
        }

        static void Describe(Entry entry, List<Node> buttons)
        {
            if (entry.IsTemplate) return;
            var button = buttons?.Find(n => n.name == entry.Name);
            entry.Label = button?.text ?? entry.Name.Substring(Prefix.Length);
            entry.TitleButton = button?.active ?? !entry.IsMine;
        }
    }
}
