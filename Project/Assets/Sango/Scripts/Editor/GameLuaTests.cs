using System;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using Sango.Core;
using XLua;

namespace Sango.Tests.EditMode
{
    public sealed class GameLuaTests
    {
        [Test]
        public void EntryLoadsFromResourcesAndReadsGameApi()
        {
            using (var lua = new GameLua())
            {
                lua.Init();
                var values = lua.Env.DoString(
                    "local m = package.loaded['Sango.Main']; return _VERSION, m.version, m.platform");
                CollectionAssert.AreEqual(new[] { "Lua 5.3", GameLuaApi.Version, GameLuaApi.PlatformName }, values);
                Assert.IsTrue(DelegateBridge.Gen_Flag, "请运行 XLua/Generate Code 生成 IL2CPP 绑定");
                Assert.AreEqual("三国!", InvokeCallback(lua.Env, "三国"));
                lua.Tick();
            }
        }

        // xLua 要求先释放所有 Lua 委托，再销毁环境。
        [MethodImpl(MethodImplOptions.NoInlining)]
        static string InvokeCallback(LuaEnv env, string text)
        {
            var callback = env.LoadString<Func<string, string>>("return (...) .. '!'");
            return callback(text);
        }

        [Test]
        public void RepeatedInitKeepsStateAndRestartCreatesFreshEnvironment()
        {
            using (var lua = new GameLua())
            {
                lua.Init();
                var original = lua.Env;
                lua.Init();
                Assert.AreSame(original, lua.Env);
                lua.Dispose();
                Assert.IsNull(lua.Env);
                lua.Tick();
                lua.Dispose();
                lua.Init();
                Assert.AreNotSame(original, lua.Env);
            }
        }
    }
}
