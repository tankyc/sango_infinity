using System;
using Sango.Core;
using XLua;

namespace Sango.EditorTools
{
    public static class SangoXLuaConfig
    {
        [LuaCallCSharp]
        public static readonly Type[] Exports =
        {
            typeof(GameLuaApi), typeof(ModLuaHost), typeof(ModWindowApi)
        };

        [CSharpCallLua]
        public static readonly Type[] Callbacks =
        {
            typeof(System.Action),
            typeof(System.Action<float>),
            typeof(Func<string, string>),
            typeof(ModLuaFactory),
            typeof(ModGameCallback),
            typeof(ModLuaDispatch)
        };
    }
}
