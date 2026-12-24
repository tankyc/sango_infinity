//using FairyGUI;

using Sango.Core;
using Sango.Loader;
using Sango.UI;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Sango
{

    public class Window : Singleton<Window>
    {

        public class WindowInterface
        {
            //public FairyGUI.Window fgui_instance;
            public UGUIWindow ugui_instance;

            public bool HasValid()
            {
                //return fgui_instance != null || ugui_instance != null;
                return ugui_instance != null;
            }

            public void SetVisible(bool b)
            {
                if (ugui_instance == null) return;
                if (ugui_instance.gameObject.activeSelf != b)
                    ugui_instance.gameObject.SetActive(b);
            }

            public bool IsVisible()
            {
                if (ugui_instance == null) return false;
                return ugui_instance.gameObject.activeSelf;
            }

            public void Open()
            {
                //fgui_instance?.Show();
                ugui_instance?.Open();

            }

            public void Open(params object[] objects)
            {
                //fgui_instance?.Show();
                ugui_instance?.Open(objects);

            }

            public void Close()
            {
                //fgui_instance?.Hide();
                ugui_instance?.Close();
            }
            public void Refresh()
            {
                //fgui_instance?.Refresh();
                ugui_instance?.Refresh();
            }
        }

        public struct PackageInfo
        {
            public string name;
            public int count;
        }
        Dictionary<string, PackageInfo> packageMap = new Dictionary<string, PackageInfo>();

        public struct WindowInfo
        {
            public string name;
            public string packageName;
            public string resName;
            public string scriptName;
            public WindowInterface instance;
        }
        Dictionary<string, WindowInfo> windowMap = new Dictionary<string, WindowInfo>();
        JsonWindowCatalog layouts = new JsonWindowCatalog();
        readonly HashSet<string> staleLayouts = new HashSet<string>();
        readonly HashSet<string> retiredLayouts = new HashSet<string>();

        public void ReloadLayouts(List<Mod.Mod> enabled)
        {
            var next = new JsonWindowCatalog();
            next.AddRoot(Path.ContentRootPath);
            if (enabled != null)
                foreach (var mod in enabled) next.AddRoot(mod.ModDir, mod.Id);
            // 只有确实由 create 新建且已停用的窗口才跳过资源包查找。
            layouts.CollectStandalone(retiredLayouts);
            retiredLayouts.RemoveWhere(next.Contains);
            foreach (var pair in windowMap)
                if (pair.Value.instance != null && (layouts.Contains(pair.Key) || next.Contains(pair.Key)))
                    staleLayouts.Add(pair.Key);
            layouts = next;
            layouts.Prefetch("window_start");
        }

        public void PrefetchLayout(string name) => layouts.Prefetch(name);

        internal bool OpenModWindow(string name)
        {
            if (!layouts.Contains(name)) return false;
            return IsOpen(name) || Open(name) != null;
        }

        public delegate Window CreateFunc(string pkgName, string resName);
        Dictionary<string, CreateFunc> CreateMap = new Dictionary<string, CreateFunc>();

        public bool AddPackage(string fileName, string pkgName)
        {
            //PackageInfo info;
            //int count = 1;
            //if (packageMap.TryGetValue(pkgName, out info))
            //{
            //    info.count++;
            //    count = info.count;
            //    packageMap[pkgName] = info;
            //}
            //else
            //{
            //    packageMap.Add(pkgName, new PackageInfo()
            //    {
            //        name = fileName,
            //        count = count
            //    });
            //}

            //var finalKey = $"{pkgName}_{count}";
            //UIPackage pkg = UILoader.AddPackage(fileName, finalKey);
            //if (pkg != null)
            //{
            //    List<PackageItem> items = pkg.GetItems();
            //    foreach (PackageItem packageItem in items)
            //    {
            //        if (packageItem.type == PackageItemType.Component && packageItem.name.StartsWith("window_"))
            //        {
            //            RegisterWindow(packageItem.name, pkg.customId, packageItem.name, packageItem.name);
            //        }
            //    }
            //}
            //return pkg != null;
            return false;
        }

        public string FindPackage(string pkgName, string resName)
        {
            //PackageInfo info;
            //if (packageMap.TryGetValue(pkgName, out info))
            //{
            //    for (int i = info.count - 1; i >= 0; i--)
            //    {
            //        string finalKey = $"{pkgName}_{i}";
            //        if (UILoader.CheckItem(pkgName, resName))
            //        {
            //            return finalKey;
            //        }
            //    }
            //}
            return null;
        }

        //public GObject CreateObject(string pkgName, string resName)
        //{
        //    PackageInfo info;
        //    if (packageMap.TryGetValue(pkgName, out info))
        //    {
        //        for (int i = info.count - 1; i >= 0; i--)
        //        {
        //            string finalKey = $"{pkgName}_{i}";
        //            GObject obj = UILoader.CreateObject(finalKey, resName);
        //            if (obj != null)
        //            {
        //                return obj;
        //            }
        //        }
        //    }
        //    return null;
        //}
        public void RegisterWindow(string windowName, string pkgName, string resName)
        {
            WindowInfo info = new WindowInfo()
            {
                name = windowName,
                packageName = pkgName,
                resName = resName,
                scriptName = ""
            };

            if (!windowMap.TryAdd(windowName, info))
                windowMap[windowName] = info;
        }
        public void RegisterWindow(string windowName, string pkgName, string resName, string tableName)
        {
            WindowInfo info = new WindowInfo()
            {
                name = windowName,
                packageName = pkgName,
                resName = resName,
                scriptName = tableName
            };

            if (!windowMap.TryAdd(windowName, info))
                windowMap[windowName] = info;
        }

        string[] upperFirstChar(string s, string sep)
        {
            string[] split = s.Split(sep);
            for (int i = 0; i < split.Length; ++i)
            {
                string dst = split[i];
                split[i] = char.ToUpper(dst[0]) + dst.Substring(1);
            }
            return split;
        }

        public WindowInterface CreateNewWindow(string windowName)
        {
            if (retiredLayouts.Contains(windowName)) return null;
            var obj = layouts.Create(windowName, true);
            bool prepared = obj != null;
            if (!prepared) obj = PoolManager.Create($"Assets/UI/Prefab/{windowName}.prefab");
            if (!obj) return null;
            var instance = Attach(windowName, obj, prepared);
            instance.ugui_instance.OnCloseAction = () => PoolManager.Recycle(obj);
            obj.transform.SetAsLastSibling();
            return instance;
        }

        static WindowInterface Attach(string name, GameObject obj, bool prepared)
        {
            obj.name = name;
            obj.transform.SetParent(Game.Instance.UIRoot, false);
            if (!prepared)
            {
                GameSetting.Instance.UpdateTargetGameObject(obj);
                UIControlSound.BindWindow(obj);
            }
            if (!obj.TryGetComponent<UGUIWindow>(out var window)) window = obj.AddComponent<UGUIWindow>();
            if (Application.isMobilePlatform && (window is UIScenarioEdit || window is UIScenarioSelect ||
                window is UIStartProject || window is UIDataEdit) && obj.transform is RectTransform rect &&
                rect.anchorMin == Vector2.zero && rect.anchorMax == Vector2.one)
                EditorMobileLayout.Install(rect, new Vector2(1920, 1080));
            return new WindowInterface { ugui_instance = window };
        }

        public WindowInterface CreateWindow(string windowName)
        {
            if (windowMap.TryGetValue(windowName, out var info))
            {
                // 重新登记模组时，不打断尚在显示的对话。关闭后再换用新布局。
                if (staleLayouts.Count == 0 || !staleLayouts.Contains(windowName)) return info.instance;
                var old = info.instance?.ugui_instance;
                if (old && old.IsOpen) return info.instance;
                if (old) GameObject.Destroy(old.gameObject);
                windowMap.Remove(windowName);
                staleLayouts.Remove(windowName);
            }

            if (retiredLayouts.Contains(windowName)) return null;
            if (windowName == "window_loading") layouts.Prefetch("window_game");
            var obj = layouts.Create(windowName);
            if (!obj)
            {
                var prefab = ObjectLoader.LoadObject<GameObject>($"Assets/UI/Prefab/{windowName}.prefab");
                if (!prefab) return null;
                obj = GameObject.Instantiate(prefab);
            }

            var instance = Attach(windowName, obj, false);
            windowMap.Add(windowName, new WindowInfo { name = windowName, instance = instance });
            return instance;
        }

        public void Init(int screenX, int screenY)
        {
            // 移动端控制台和编辑器也有直接放在 Game 场景里的按钮。
            var root = Game.Instance.UIRoot;
            if (root) UIControlSound.BindWindow(root.gameObject);
        }

        public WindowInterface Open(string windowName)
        {
        Sango.Log.Info($"显示窗口:{windowName}", Sango.Log.LogType.UI);
            WindowInterface win = CreateWindow(windowName);
            if (win != null)
            {
                win.Open();
                Sango.Core.GameEvent.OnWindowCreate?.Invoke(windowName, win);
            }
            return win;
        }

        public WindowInterface Open(string windowName, params object[] objects)
        {
        Sango.Log.Info($"显示窗口:{windowName}", Sango.Log.LogType.UI);
            WindowInterface win = CreateWindow(windowName);
            if (win != null)
            {
                win.Open(objects);
                Sango.Core.GameEvent.OnWindowCreate?.Invoke(windowName, win);
            }
            return win;
        }

        public T Open<T>(string windowName) where T : UGUIWindow
        {
            WindowInterface win = Open(windowName);
            return win == null ? null : win.ugui_instance as T;
        }

        public T Open<T>(string windowName, params object[] objects) where T : UGUIWindow
        {
            WindowInterface win = Open(windowName, objects);
            return win == null ? null : win.ugui_instance as T;
        }


        public WindowInterface OpenNew(string windowName)
        {
        Sango.Log.Info($"显示窗口:{windowName}", Sango.Log.LogType.UI);
            WindowInterface win = CreateNewWindow(windowName);
            if (win != null)
            {
                win.Open();
                Sango.Core.GameEvent.OnWindowCreate?.Invoke(windowName, win);
            }
            return win;
        }

        public WindowInterface OpenNew(string windowName, params object[] objects)
        {
        Sango.Log.Info($"显示窗口:{windowName}", Sango.Log.LogType.UI);
            WindowInterface win = CreateNewWindow(windowName);
            if (win != null)
            {
                win.Open(objects);
                Sango.Core.GameEvent.OnWindowCreate?.Invoke(windowName, win);
            }
            return win;
        }

        public T OpenNew<T>(string windowName) where T : UGUIWindow
        {
            WindowInterface win = OpenNew(windowName);
            return win == null ? null : win.ugui_instance as T;
        }

        public T OpenNew<T>(string windowName, params object[] objects) where T : UGUIWindow
        {
            WindowInterface win = OpenNew(windowName, objects);
            return win == null ? null : win.ugui_instance as T;
        }


        public WindowInterface GetWindow(string windowName)
        {
            WindowInfo info;
            if (windowMap.TryGetValue(windowName, out info))
                return info.instance;
            return null;
        }

        public void Close(string windowName)
        {
        Sango.Log.Info($"隐藏窗口:{windowName}", Sango.Log.LogType.UI);
            WindowInfo info;
            if (windowMap.TryGetValue(windowName, out info))
            {
                if (info.instance != null)
                {
                    if (info.instance.ugui_instance != null)
                        info.instance.ugui_instance.Close();
                    //if (info.instance.fgui_instance != null)
                    //    info.instance.fgui_instance.Hide();
                }
            }

            // 【兜底】windowMap 里的条目可能指向已被池回收 / 已销毁的实例 —— 典型场景是读档：
            //   CloseAll() 让所有窗口走 OnCloseAction → PoolManager.Recycle，
            //   紧接着 Open("window_loading") 又从池里取回同一个对象，
            //   之后 Scenario.Start 里的 Close("window_loading") 就会因为 instance 失效而变成空操作，
            //   表现为"loading 遮罩关不掉、剧本却已经在跑"。
            // 这里按名字把 UIRoot 下残留的同名节点直接隐藏，保证关闭动作一定能落地。
            HideResidualWindow(windowName);
        }

        /// <summary>
        /// 按名字直接隐藏场景里残留的窗口节点（<see cref="Close(string)"/> 的兜底）。
        ///
        /// 实例名由 <see cref="CreateNewWindow(string)"/> 显式设为 windowName，
        /// 但也兼容 Instantiate 产生的 "name(Clone)" 后缀。
        /// </summary>
        /// <param name="windowName">窗口名</param>
        static void HideResidualWindow(string windowName)
        {
            if (string.IsNullOrEmpty(windowName))
                return;

            Sango.Core.Game game = Sango.Core.Game.Instance;
            Transform root = game != null ? game.UIRoot : null;
            if (root == null)
                return;

            string clonePrefix = windowName + "(";
            for (int i = 0; i < root.childCount; i++)
            {
                Transform child = root.GetChild(i);
                if (child == null || !child.gameObject.activeSelf)
                    continue;
                string childName = child.name;
                if (childName == windowName || childName.StartsWith(clonePrefix))
                    child.gameObject.SetActive(false);
            }
        }

        public void CloseAll()
        {
            foreach (WindowInfo info in windowMap.Values)
            {
                if (info.instance != null)
                {
                    if (info.instance.ugui_instance != null)
                        info.instance.ugui_instance.Close();
                }
            }
        }

        public void DestroyAll()
        {
            foreach (WindowInfo info in windowMap.Values)
            {
                if (info.instance != null)
                {
                    if (info.instance.ugui_instance != null)

                    {
                        GameObject.Destroy(info.instance.ugui_instance.gameObject);
                    }
                }
            }
            windowMap.Clear();
            staleLayouts.Clear();
        }


        public bool IsOpen(string windowName)
        {
            WindowInfo info;
            if (windowMap.TryGetValue(windowName, out info))
            {
                if (info.instance != null)
                {
                    if (info.instance.ugui_instance != null)
                        return info.instance.ugui_instance.IsOpen;
                }
            }
            return false;
        }

        public void SetVisible(string windowName, bool b)
        {
            WindowInfo info;
            if (!windowMap.TryGetValue(windowName, out info))
                return;

            info.instance.SetVisible(b);

        }


        //public static FairyGUI.Window CreateWindow(string pkgName, string resName, LuaTable luaTable, bool fullScreen = true)
        //{
        //    FairyGUI.Window win = new FairyGUI.Window();
        //    win.contentPane = UILoader.CreateObject(pkgName, resName) as FairyGUI.GComponent;
        //    win.SetLuaPeer(luaTable);
        //    if (fullScreen)
        //        win.MakeFullScreen();
        //    return win;
        //}

        public WindowInterface NewWindow(string windowName)
        {
            //WindowInfo info;
            //if (windowMap.TryGetValue(windowName, out info))
            //{
            //    FairyGUI.Window win = new FairyGUI.Window();
            //    win.contentPane = UILoader.CreateObject(info.packageName, info.resName) as FairyGUI.GComponent;
            //    LuaTable table = FindPeerTable(info);
            //    if (table != null)
            //        win.SetLuaPeer(table);
            //    WindowInterface windowInterface = new WindowInterface() { fgui_instance = win };
            //    Sango.Core.Event.OnWindowCreate?.Invoke(windowName, windowInterface);
            //    return windowInterface;
            //}
            return null;
        }
    }
}
