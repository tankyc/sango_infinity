using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Sango.Loader;
using UnityEngine;
using IO = System.IO;

namespace Sango.UI
{
    /// <summary>模组初始化时登记文件名。除显式预读外，只在首次创建时解析。</summary>
    public sealed class JsonWindowCatalog
    {
        sealed class Layer
        {
            public string path, modId;
            public JsonWindowLayout layout;
            public bool failed;
            Task pending;
            Exception readError;

            JsonWindowLayout ReadFile()
            {
                using var stream = IO.File.OpenRead(path);
                if (stream.Length > JsonWindowLayout.MaxBytes) throw new InvalidDataException("文件超过 4 MiB");
                using var reader = new StreamReader(stream);
                return JsonWindowLayout.Read(reader);
            }

            public void Prefetch()
            {
                if (pending != null || layout != null || failed) return;
                pending = Task.Run(() =>
                {
                    try { layout = ReadFile(); }
                    catch (Exception e) { readError = e; }
                });
            }

            public JsonWindowLayout Read()
            {
                if (pending != null)
                {
                    pending.GetAwaiter().GetResult();
                    pending = null;
                    if (readError != null) throw readError;
                }
                return layout ??= ReadFile();
            }

            public void Reject(Exception e)
            {
                failed = true;
                readError = null;
                layout = null;
                Debug.LogWarning($"[JSON UI] 忽略 {path}，{e.Message}");
            }
        }

        // 每轮登记都使用新键，旧窗口关闭后只会进入旧池，不会混用两套配置。
        sealed class WindowFiles : List<Layer>
        {
            public bool standalone;
        }
        readonly Dictionary<string, WindowFiles> files = new Dictionary<string, WindowFiles>(StringComparer.Ordinal);
        public const string Folder = "UI/Windows";

        public void AddRoot(string root, string modId = null)
        {
            if (string.IsNullOrEmpty(root)) return;
            string folder = IO.Path.Combine(root, Folder);
            if (!IO.Directory.Exists(folder)) return;
            try
            {
                foreach (string path in IO.Directory.EnumerateFiles(folder, "window_*.json"))
                {
                    var name = IO.Path.GetFileNameWithoutExtension(path);
                    if (!ModAssetPath.IsValidPrivateKey(name)) continue;
                    if (!files.TryGetValue(name, out var list)) files.Add(name, list = new WindowFiles());
                    list.Add(new Layer { path = path, modId = modId });
                }
            }
            catch (Exception e) { Debug.LogWarning($"[JSON UI] 无法枚举 {folder}，{e.Message}"); }
        }

        public bool Contains(string name) => files.ContainsKey(name);

        internal void CollectStandalone(HashSet<string> names)
        {
            foreach (var pair in files)
                if (pair.Value.standalone) names.Add(pair.Key);
        }

        // 仅预读已知即将打开的窗口，不在线程池上访问任何 Unity 对象。
        public void Prefetch(string name)
        {
#if !UNITY_WEBGL || UNITY_EDITOR
            if (files.TryGetValue(name, out var layers))
                foreach (var layer in layers) layer.Prefetch();
#endif
        }

        public GameObject Create(string name, bool pooled = false)
        {
            if (!files.TryGetValue(name, out var layers)) return null;
            if (pooled)
            {
                var existing = PoolManager.Get(layers);
                if (existing) return existing;
            }
            GameObject root = Build(name, layers);
            if (!root) return null;
            if (!pooled) return root;

            // 只在模板上做一次字体缩放和音效扫描。不能在每次出池时累加字号。
            root.name = name;
            root.transform.SetParent(Core.Game.Instance.UIRoot, false);
            Core.GameSetting.Instance.UpdateTargetGameObject(root);
            UIControlSound.BindWindow(root);
            PoolManager.AddTemplate(layers, root);
            return PoolManager.Get(layers);
        }

        static GameObject Build(string name, WindowFiles layers)
        {
            // 从高优先级回溯到首份完整布局，然后按启用顺序叠加补丁。
            // 某层失败时丢弃临时树并跳过该层重试，不会污染低优先级的实例。
            while (true)
            {
                int start = -1;
                for (int i = layers.Count - 1; i >= 0; --i)
                {
                    var layer = layers[i];
                    if (layer.failed) continue;
                    try
                    {
                        var layout = layer.Read();
                        start = i;
                        if (layout.mode != "patch") break;
                    }
                    catch (Exception e) { layer.Reject(e); }
                }
                if (start < 0) return null;

                GameObject root = null;
                int current = start;
                try
                {
                    var layout = layers[start].layout;
                    JsonWindowBindings bindings = null;
                    if (layout.mode == "rebuild")
                    {
#if UNITY_EDITOR
                        // 组件表可选。编辑器不能为了探测旧版资源而加载剥离了类型树的发布包。
                        bindings = UnityEditor.AssetDatabase.LoadAssetAtPath<JsonWindowBindings>(
                            $"Assets/Mods/Content/Assets/UI/Bindings/{name}.asset");
#else
                        bindings = ObjectLoader.LoadObject<JsonWindowBindings>($"Assets/UI/Bindings/{name}.asset");
#endif
                    }
                    GameObject prefab = null;
                    if (!bindings && layout.mode != "create")
                        prefab = ObjectLoader.LoadObject<GameObject>($"Assets/UI/Prefab/{name}.prefab");
                    if (layout.mode == "create" && !JsonWindowLayout.IsCustomWindow(name))
                        throw new InvalidDataException("自建窗口需要 window_mod_ 前缀，原窗口请使用 patch 或 rebuild");
                    root = layout.Build(name, bindings, prefab);
                    // 只由创建窗口的那一层指定脚本归属，补丁不能改绑其它模组。
                    if (layout.mode == "create")
                        root.GetComponent<ModLuaWindow>().Owner = layers[start].modId;
                    for (current = start + 1; current < layers.Count; ++current)
                        if (!layers[current].failed) layers[current].layout.ApplyPatch(root);
                    layers.standalone = layout.mode == "create";
                    return root;
                }
                catch (Exception e)
                {
                    JsonWindowLayout.Dispose(root);
                    layers[current].Reject(e);
                }
            }
        }
    }
}
