using System;
using System.Collections.Generic;
using System.Threading;
using Sango.Core.Tools;
using UnityEngine;
using XLua;

namespace Sango.Core
{
    public delegate object ModGameCallback(int count, object a, object b, object c, object d, object e, object f);

    public sealed partial class ModLuaHost
    {
        readonly Dictionary<int, ModGameSignal.Listener> listeners = new Dictionary<int, ModGameSignal.Listener>();
        int nextToken;
        bool released;
        internal IContextMenuData MenuContext;

        public int Subscribe(string name, ModGameCallback callback)
        {
            if (released || callback == null || listeners.Count >= 1024) return 0;
            var listener = ModGameSignal.Listen(name, this, callback);
            if (listener == null) return 0;
            listeners.Add(++nextToken, listener);
            return nextToken;
        }

        public bool Unsubscribe(int token)
        {
            if (!listeners.TryGetValue(token, out var listener)) return false;
            listener.Remove();
            return listeners.Remove(token);
        }

        internal void Release()
        {
            released = true;
            foreach (var listener in listeners.Values) listener.Remove();
            listeners.Clear();
        }

        // 菜单可比模组活得更久。点击时检查原宿主是否仍在，不在菜单里保存 Lua 回调。
        public bool AddMenu(string title, string window, int order)
        {
            if (released || MenuContext == null || string.IsNullOrWhiteSpace(title) ||
                string.IsNullOrEmpty(window) || !Sango.UI.JsonWindowLayout.IsCustomWindow(window)) return false;
            MenuContext.Add(title, order, null, _ => { if (!released) Open(window); });
            return true;
        }
    }

    // 每种事件至多一条 C# 转发。仅在订阅变化时复制数组，分发中的新增监听从下一次开始生效。
    internal sealed partial class ModGameSignal
    {
        static readonly Dictionary<string, ModGameSignal> live = new Dictionary<string, ModGameSignal>();
        static int depth;
        readonly int ownerThread = Thread.CurrentThread.ManagedThreadId;
        readonly string name;
        System.Action<bool> toggle;
        Listener[] handlers = Array.Empty<Listener>();
        bool sending;

        ModGameSignal(string name)
        {
            this.name = name;
            Bind();
        }

        bool Ready => Thread.CurrentThread.ManagedThreadId == ownerThread && !sending && depth < 12;

        internal sealed class Listener
        {
            internal ModGameSignal signal;
            internal ModLuaHost host;
            internal ModGameCallback callback;
            internal void Remove()
            {
                callback = null;
                signal.Detach(this);
            }
        }

        internal static Listener Listen(string name, ModLuaHost host, ModGameCallback callback)
        {
            if (!live.TryGetValue(name, out var signal))
            {
                signal = new ModGameSignal(name);
                if (signal.toggle == null) return null;
                live.Add(name, signal);
                signal.toggle(true);
            }
            var item = new Listener { signal = signal, host = host, callback = callback };
            Array.Resize(ref signal.handlers, signal.handlers.Length + 1);
            signal.handlers[signal.handlers.Length - 1] = item;
            return item;
        }

        void Detach(Listener item)
        {
            int index = Array.IndexOf(handlers, item);
            var remaining = new Listener[handlers.Length - 1];
            Array.Copy(handlers, remaining, index);
            Array.Copy(handlers, index + 1, remaining, index, remaining.Length - index);
            handlers = remaining;
            if (remaining.Length != 0) return;
            toggle(false);
            live.Remove(name);
        }

        internal static ResumeOnDispose Pause()
        {
            foreach (var signal in live.Values) signal.toggle(false);
            return new ResumeOnDispose();
        }

        internal readonly struct ResumeOnDispose : IDisposable
        {
            public void Dispose()
            {
                foreach (var signal in live.Values) signal.toggle(true);
            }
        }

        static object Value(object v)
        {
            if (v is OverrideData<int> number) return number.Value;
            if (v is OverrideData<bool> flag) return flag.Value;
            if (v is IContextMenuData) return true;
            if (v is CityWorkContext work) return work.speedFactor;
            return v;
        }

        string Query(int level) => Ready ? Send(1, level) : null;

        // 所有可改写参数都在末尾。这里只写回 Value，池对象的回收仍由游戏调用方负责。
        string Send(int count, object a = null, object b = null, object c = null,
            object d = null, object e = null, object f = null)
        {
            sending = true;
            depth++;
            try
            {
                string answer = null;
                var last = count switch { 2 => b, 3 => c, 4 => d, 5 => e, 6 => f, _ => a };
                foreach (var item in handlers)
                {
                    if (item.callback == null) continue;
                    var previous = item.host.MenuContext;
                    item.host.MenuContext = a as IContextMenuData;
                    try
                    {
                        var result = item.callback(count, Value(a), Value(b), Value(c), Value(d), Value(e), Value(f));
                        if (result is LuaTable costs)
                        {
                            using (costs)
                            {
                                if (name != nameof(GameEvent.OnCityResearchCost)) continue;
                                int gold = ModGameData.Integer(costs.Get<int, object>(1));
                                int points = ModGameData.Integer(costs.Get<int, object>(2));
                                int turns = ModGameData.Integer(costs.Get<int, object>(3));
                                ((OverrideData<int>)d).Value = gold;
                                ((OverrideData<int>)e).Value = points;
                                ((OverrideData<int>)f).Value = turns;
                            }
                        }
                        else if (result != null && last is OverrideData<int> number)
                            number.Value = ModGameData.Integer(result);
                        else if (result is bool value && last is OverrideData<bool> flag)
                            flag.Value = value;
                        else if (result != null && last is CityWorkContext work)
                            work.speedFactor = ModGameData.Integer(result);
                        else if (result is string text && text.Length > 0)
                            answer = text;
                    }
                    catch (Exception ex) { Debug.LogWarning($"[xLua] {item.host.Id}/{name}：{ex.Message}"); }
                    finally { item.host.MenuContext = previous; }
                }
                return answer;
            }
            finally { depth--; sending = false; }
        }

        static string Coordinates(Cell cell) => cell == null ? null : $"{cell.x},{cell.y}";
        static string Coordinates(Vector3 pos) => FormattableString.Invariant($"{pos.x},{pos.y},{pos.z}");

        static string People(Person[] people) => people == null ? null :
            string.Join(",", Array.ConvertAll(people, p => p?.Id ?? 0));

        static string People(SangoObjectList<Person> people)
        {
            if (people == null) return null;
            var ids = new int[people.Count];
            for (int i = 0; i < ids.Length; i++) ids[i] = people[i]?.Id ?? 0;
            return string.Join(",", ids);
        }
    }
}
