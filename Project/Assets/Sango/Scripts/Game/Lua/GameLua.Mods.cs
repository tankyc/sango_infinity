using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Sango.Core
{
    public delegate ModLuaDispatch ModLuaFactory(ModLuaHost host, string main);
    public delegate void ModLuaDispatch(string kind, ModWindowApi window, string action, string source);

    public sealed partial class GameLua
    {
        readonly Dictionary<string, (ModLuaHost host, ModLuaDispatch dispatch)> scripts =
            new Dictionary<string, (ModLuaHost, ModLuaDispatch)>();
        readonly List<string> order = new List<string>();
        ModLuaFactory factory;
        int depth;

        public void LoadMods(IEnumerable<Mod.Mod> enabled)
        {
            if (Env == null || enabled == null) return;
            foreach (var mod in enabled)
            {
                if (mod == null || string.IsNullOrEmpty(mod.Id) || string.IsNullOrEmpty(mod.ModDir) ||
                    scripts.ContainsKey(mod.Id)) continue;
                try { ReloadMod(mod); }
                catch (Exception e) { Debug.LogWarning($"[xLua] {mod.Id}/Lua/Main.lua 加载失败：{e.Message}"); }
            }
        }

        internal void ReloadMod(Mod.Mod mod)
        {
            var host = new ModLuaHost(mod);
            var main = host.ReadModule("Main");
            if (main == null)
            {
                UnloadMod(mod.Id);
                return;
            }
            factory ??= Env.LoadString<ModLuaFactory>("return require('Sango.ModLoader')(...)",
                "Sango.LoadMod");
            // 先编译新入口，失败时保留上次成功加载的版本。
            ModLuaDispatch dispatch;
            try { dispatch = factory(host, main); }
            catch
            {
                host.Release();
                throw;
            }
            UnloadMod(mod.Id);
            scripts.Add(mod.Id, (host, dispatch));
            order.Add(mod.Id);
            try { dispatch("load", null, null, null); }
            catch
            {
                UnloadMod(mod.Id);
                throw;
            }
        }

        internal bool HasMod(string id) => !string.IsNullOrEmpty(id) && scripts.ContainsKey(id);

        internal void Dispatch(string id, string kind, ModWindowApi window, string action = null, string source = null)
        {
            if (string.IsNullOrEmpty(id) || !scripts.TryGetValue(id, out var script))
            {
                if (action != null) Debug.LogWarning($"[xLua] {id} 未启用或缺少 Lua/Main.lua，无法执行 {action}");
                return;
            }
            if (depth >= 12)
            {
                Debug.LogWarning($"[xLua] {id} 窗口回调嵌套过深");
                return;
            }
            depth++;
            try { script.dispatch(kind, window, action, source); }
            catch (Exception e)
            {
                Debug.LogWarning($"[xLua] {id}/{window?.Name} {action ?? kind}：{e.Message}");
            }
            finally { depth--; }
        }

        internal void UnloadMod(string id)
        {
            if (!HasMod(id)) return;
            Dispatch(id, "unload", null);
            scripts[id].host.Release();
            scripts.Remove(id);
            order.Remove(id);
        }

        // 先释放所有强类型回调，再由 LuaEnv.Dispose 回收桥接对象。
        [MethodImpl(MethodImplOptions.NoInlining)]
        public void UnloadMods()
        {
            while (order.Count > 0) UnloadMod(order[order.Count - 1]);
            factory = null;
        }
    }
}
