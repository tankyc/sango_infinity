using System;
using UnityEngine;
using XLua;

namespace Sango.Core
{
    /// <summary>游戏主线程共享的 Lua 环境，生命周期由 Game 管理。</summary>
    public sealed partial class GameLua : IDisposable
    {
        public LuaEnv Env { get; private set; }

        public void Init()
        {
            if (Env != null) return;

            var env = new LuaEnv();
            try
            {
                env.DoString("require('Sango.Main')", "Sango.Bootstrap");
                Env = env;
            }
            catch
            {
                env.Dispose();
                throw;
            }
        }

        float nextTick;

        public void Tick()
        {
            if (Env == null) return;
            float now = Time.unscaledTime;
            if (now < nextTick) return;
            nextTick = now + 1f;
            Env.Tick();
        }

        public void Dispose()
        {
            UnloadMods();
            Env?.Dispose();
            Env = null;
            nextTick = 0;
        }
    }

    /// <summary>供包内 Lua 脚本调用的游戏接口。</summary>
    public static class GameLuaApi
    {
        public static string Version => Application.version;
        public static string PlatformName => Platform.targetPlatform.ToString();
        public static void Info(string message) => Log.Info(message, Log.LogType.Script);
    }
}
