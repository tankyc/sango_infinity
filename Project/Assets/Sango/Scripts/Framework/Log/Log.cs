/*
'*******************************************************************
'Tank Framework
'*******************************************************************
*/
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using UnityEngine;
namespace Sango
{
    /// <summary>
    /// 日志所属模块（运行期开关的粒度）。
    /// <para>调用方不需要改代码：<see cref="Log"/> 通过 <see cref="CallerFilePathAttribute"/> 拿到调用方文件路径，
    /// 自动把每条日志归到对应模块，并按模块开关决定是否输出。</para>
    /// <para>当前正在做 AI 模块，所以默认只开启 <see cref="AI"/>；其它模块可在运行期按需打开，
    /// 例如 <c>Sango.Log.EnableOnly(Sango.LogModule.AI)</c>、<c>Sango.Log.SetEnabled(Sango.LogModule.City, true)</c>。</para>
    /// </summary>
    public enum LogModule : int
    {
        /// <summary>未归类的日志（默认关闭）。</summary>
        Other = 0,
        /// <summary>AI（战线规划 / 编队 / 人才 / 物流 / 部队战术）。</summary>
        AI,
        /// <summary>城市与据点（含内政、建筑、计略）。</summary>
        City,
        /// <summary>军团。</summary>
        Corps,
        /// <summary>部队与战斗（含战法、编队单位）。</summary>
        Troop,
        /// <summary>势力与外交。</summary>
        Force,
        /// <summary>武将与人际关系。</summary>
        Person,
        /// <summary>事件与条件。</summary>
        Event,
        /// <summary>地图与地图编辑。</summary>
        Map,
        /// <summary>界面。</summary>
        UI,
        /// <summary>渲染。</summary>
        Render,
        /// <summary>框架层（资源 / 平台 / IO 等）。</summary>
        Framework,
        /// <summary>编辑器工具。</summary>
        Editor,
        /// <summary>控制台窗口。</summary>
        Console,
        /// <summary>数据加载与序列化。</summary>
        Data,
        /// <summary>剧本与流程。</summary>
        Scenario,
        /// <summary>Mod。</summary>
        Mod,
        /// <summary>舌战。</summary>
        Debate,
        /// <summary>单挑。</summary>
        Duel,
        /// <summary>遥测与报错。</summary>
        Telemetry,
        /// <summary>游戏主流程（GameStart / Game 等）。</summary>
        Game,
        /// <summary>模块数量（数组长度用，不是有效模块）。</summary>
        Count
    }

    /// <summary>
    /// 游戏日志管理器. 所有游戏日志需要从该处打印.
    ///
    /// 【两道开关】
    ///   1) 编译期：Info / Warning 标了 [Conditional("UNITY_EDITOR")]、[Conditional("SANGO_DEBUG")]
    ///      与 [Conditional("SANGO_LOG")]。
    ///      · 编辑器里（UNITY_EDITOR）始终编译进来，方便直接看日志，无需改任何配置；
    ///      · 打包构建里，上面三个宏都没定义时，编译器把**调用连同实参求值一起删除** ——
    ///        `Log.Info($"...{a}{b}")` 既不构造字符串也不发生调用，零开销；
    ///      · 需要在真机/开发包看日志时，在 Player Settings 里加 SANGO_LOG 即可；它比重型调试宏
    ///        SANGO_DEBUG 轻，不会顺带打开工程里其它 `#if SANGO_DEBUG` 的调试分支
    ///        （旧习惯已定义 SANGO_DEBUG 的工程同样生效）。
    ///   2) 运行期：按 <see cref="LogModule"/> 分模块开关（见 <see cref="DefaultModule"/>）。
    ///      默认只开 AI（当前正在做的模块），其它模块关闭；开关只影响 Info / Warning。
    ///      Error 默认**无视模块开关始终输出**（线上排障依赖它），可用 <see cref="ErrorAlwaysOn"/> 关掉。
    ///
    /// 注意：运行期开关能省掉的是"格式化 + 输出"；实参（如插值字符串）在进入方法前已经构造。
    ///       完全不需要日志的构建仍应靠编译期开关整体剔除。
    /// todo: 日志在真机上写入文件,文件需要定期清理,防止塞满用户储存空间
    /// </summary>
    public static class Log
    {
        /// <summary>
        /// 日志输出类型,用来格式化日志的标题,标题颜色.
        /// 是否输出由编译期开关（UNITY_EDITOR / SANGO_DEBUG / SANGO_LOG）与运行期模块开关共同决定，类型只影响标题与颜色。
        /// </summary>
        public enum LogType : int
        {
            None,
            Assets,
            Network,
            Object,
            Script,
            UI,
            World,
            Sound,
            Game,
            Download,
            Other
        }

        /// <summary>
        /// 日志输出标题颜色,与LogType对应
        /// </summary>
        static string[] colorArray = { "",
                                         "yellow",      //Assets
                                         "#99ff00",     //Network
                                         "#33ddff",     //Object
                                         "#dddddd",     //Script
                                         "#00ff00",     //UI
                                         "#ff8800",     //World
                                         "#00ffff",     //Sound
                                         "#ff8888",     //Game
                                         "pink",        //Download
                                         "white",        //Other
                                     };

        /// <summary>模块标签颜色（编辑器下显示）</summary>
        const string ModuleColor = "#7fd3ff";

        // ==================== 运行期模块开关 ====================

        const int ModuleCount = (int)LogModule.Count;

        static readonly bool[] moduleEnabled = new bool[ModuleCount];

        /// <summary>
        /// 默认开放的模块。当前正在做 AI，所以默认只开 AI。
        /// 切换开发模块时只改这一行即可。
        /// </summary>
        public const LogModule DefaultModule = LogModule.AI;

        /// <summary>
        /// Error 是否无视模块开关始终输出。默认 true —— 线上排障依赖 Error。
        /// </summary>
        public static bool ErrorAlwaysOn { get; set; } = true;

        static Log()
        {
            ResetToDefault();
        }

        /// <summary>恢复默认：关闭全部模块，只开启 <see cref="DefaultModule"/>。</summary>
        public static void ResetToDefault()
        {
            DisableAll();
            moduleEnabled[(int)DefaultModule] = true;
        }

        /// <summary>指定模块的 Info / Warning 当前是否输出。</summary>
        public static bool IsEnabled(LogModule module)
        {
            return (uint)module < (uint)ModuleCount && moduleEnabled[(int)module];
        }

        /// <summary>设置单个模块的开关。</summary>
        public static void SetEnabled(LogModule module, bool enabled)
        {
            if ((uint)module >= (uint)ModuleCount)
                return;
            moduleEnabled[(int)module] = enabled;
        }

        /// <summary>只开启一个模块（其余全部关闭）。</summary>
        public static void EnableOnly(LogModule module)
        {
            DisableAll();
            SetEnabled(module, true);
        }

        /// <summary>开启全部模块。</summary>
        public static void EnableAll()
        {
            for (int i = 0; i < ModuleCount; i++)
                moduleEnabled[i] = true;
        }

        /// <summary>关闭全部模块（Error 仍受 <see cref="ErrorAlwaysOn"/> 保护）。</summary>
        public static void DisableAll()
        {
            for (int i = 0; i < ModuleCount; i++)
                moduleEnabled[i] = false;
        }

        // ==================== 调用方文件 → 模块 ====================

        /// <summary>
        /// 文件路径 → 模块 的缓存。
        /// 键来自 [CallerFilePath]，每个调用点是编译期常量，所以同一个文件只会归类一次；
        /// 用并发字典是为了兼容可能来自后台线程的日志（读路径无锁）。
        /// </summary>
        static readonly ConcurrentDictionary<string, LogModule> moduleCache =
            new ConcurrentDictionary<string, LogModule>(StringComparer.Ordinal);

        /// <summary>不在 Game/AI 目录下、但属于 AI 的文件名（文件名全字匹配）。</summary>
        static readonly HashSet<string> aiFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "AIConfig.cs",
            "CityAI.cs",
            "CityAIOrderPlanner.cs",
            "CityAIOutpost.cs",
            "CityAIOutpostCommand.cs",
            "CorpsAI.cs",
            "CorpsAIDistrict.cs",
            "ForceAI.cs",
            "ForceAICommand.cs",
            "ForceAIHostile.cs",
            "ForceAIOutpost.cs",
            "GameAIDebug.cs",
            "PlayerDoTroopAI.cs",
            "GameDelegateForceToAI.cs",
            "TroopAIUtility.cs",
            "TroopAIFallback.cs",
            "TroopAIRole.cs",
            "TroopAITier.cs",
            "TroopAIType.cs",
            "CityStrategyAI.cs",
        };

        /// <summary>取得调用方文件所属模块（带缓存）。</summary>
        static LogModule ResolveModule(string callerFile)
        {
            if (string.IsNullOrEmpty(callerFile))
                return LogModule.Other;

            LogModule module;
            if (moduleCache.TryGetValue(callerFile, out module))
                return module;

            module = ClassifyModule(callerFile);
            moduleCache.TryAdd(callerFile, module);
            return module;
        }

        /// <summary>按文件路径归类模块。只会在某个文件第一次打日志时执行一次。</summary>
        static LogModule ClassifyModule(string callerFile)
        {
            string path = callerFile.Replace('\\', '/');

            int slash = path.LastIndexOf('/');
            string fileName = slash >= 0 ? path.Substring(slash + 1) : path;

            // AI：新架构目录优先，其次是散落在其它目录的 AI 类
            if (path.Contains("/Game/AI/"))
                return LogModule.AI;
            if (aiFileNames.Contains(fileName))
                return LogModule.AI;

            // 顶层/功能目录
            if (path.Contains("/Editor/"))
                return LogModule.Editor;
            if (path.Contains("/Console/"))
                return LogModule.Console;
            if (path.Contains("/Framework/"))
                return LogModule.Framework;
            if (path.Contains("/Map/"))
                return LogModule.Map;
            if (path.Contains("/UI/"))
                return LogModule.UI;
            if (path.Contains("/Game/Debate/"))
                return LogModule.Debate;
            if (path.Contains("/Game/Duel/"))
                return LogModule.Duel;
            if (path.Contains("/Game/Render/"))
                return LogModule.Render;

            // Game 下的功能模块
            if (path.Contains("/Game/Event/") || path.Contains("/Game/Action/Trigger/") || path.Contains("/Game/Condition/"))
                return LogModule.Event;
            if (path.Contains("/Game/Mod/"))
                return LogModule.Mod;
            if (path.Contains("/Game/Telemetry/"))
                return LogModule.Telemetry;
            if (path.Contains("/Game/Scenario/"))
                return LogModule.Scenario;
            if (path.Contains("/Game/Data/") || path.Contains("/Game/Json/") || path.Contains("/Game/Model/"))
                return LogModule.Data;

            if (path.Contains("/Object/City/") || path.Contains("/System/City/") || path.Contains("/System/CityStrategy/")
                || path.Contains("/System/Building/") || path.Contains("/System/BuildingWorking/")
                || path.Contains("/System/Governance/") || path.Contains("/Action/City/")
                || path.Contains("/Action/Building/") || path.Contains("/Object/Building/"))
                return LogModule.City;

            if (path.Contains("/Object/Corps/") || path.Contains("/System/Corps/"))
                return LogModule.Corps;

            if (path.Contains("/Object/Troop/") || path.Contains("/Object/TroopTeam/") || path.Contains("/System/Troop/")
                || path.Contains("/Action/Troop/") || path.Contains("/Object/Combat/")
                || path.Contains("/Object/Skill/") || path.Contains("/System/Skill/"))
                return LogModule.Troop;

            if (path.Contains("/Object/Force/") || path.Contains("/System/Diplomacy/") || path.Contains("/Action/ForceOnly/"))
                return LogModule.Force;

            if (path.Contains("/Object/Person/") || path.Contains("/System/Person/") || path.Contains("/System/Relationship/"))
                return LogModule.Person;

            if (path.Contains("/Game/"))
                return LogModule.Game;

            // Scripts 根目录下的文件（GameStart.cs 等）属于游戏主流程
            int scriptsIndex = path.LastIndexOf("/Scripts/", StringComparison.Ordinal);
            if (scriptsIndex >= 0 && path.IndexOf('/', scriptsIndex + 9) < 0)
                return LogModule.Game;

            return LogModule.Other;
        }

        // ==================== 输出 ====================

        private static string format(object message, LogType t, LogModule m)
        {
            string text = message == null ? "null" : message.ToString();

#if UNITY_EDITOR
            string moduleTag = m == LogModule.Other
                ? string.Empty
                : string.Format("<color={0}><b>[{1}]</b></color> ", ModuleColor, m);
            if (t == LogType.None)
                return moduleTag + text;
            return moduleTag + string.Format("<color={0}><b>{1} : </b></color><color=#eeeeee>{2}</color>", colorArray[(int)t], t, text);
#else
            string moduleTag = m == LogModule.Other ? string.Empty : "[" + m + "] ";
            return moduleTag + text;
#endif
        }

        [Conditional("UNITY_EDITOR"), Conditional("SANGO_DEBUG"), Conditional("SANGO_LOG")]
        public static void Info(object message, [CallerFilePath] string callerFile = "")
        {
            LogModule m = ResolveModule(callerFile);
            if (!moduleEnabled[(int)m])
                return;
            UnityEngine.Debug.Log(format(message, LogType.None, m));
        }

        [Conditional("UNITY_EDITOR"), Conditional("SANGO_DEBUG"), Conditional("SANGO_LOG")]
        public static void Info(object message, LogType t, [CallerFilePath] string callerFile = "")
        {
            LogModule m = ResolveModule(callerFile);
            if (!moduleEnabled[(int)m])
                return;
            UnityEngine.Debug.Log(format(message, t, m));
        }

        public static void Error(object message, [CallerFilePath] string callerFile = "")
        {
            LogModule m = ResolveModule(callerFile);
            if (!ErrorAlwaysOn && !moduleEnabled[(int)m])
                return;
            UnityEngine.Debug.LogError(format(message, LogType.None, m));
        }

        public static void Error(object message, LogType t, [CallerFilePath] string callerFile = "")
        {
            LogModule m = ResolveModule(callerFile);
            if (!ErrorAlwaysOn && !moduleEnabled[(int)m])
                return;
            UnityEngine.Debug.LogError(format(message, t, m));
        }

        [Conditional("UNITY_EDITOR"), Conditional("SANGO_DEBUG"), Conditional("SANGO_LOG")]
        public static void Warning(object message, [CallerFilePath] string callerFile = "")
        {
            LogModule m = ResolveModule(callerFile);
            if (!moduleEnabled[(int)m])
                return;
            UnityEngine.Debug.LogWarning(format(message, LogType.None, m));
        }

        [Conditional("UNITY_EDITOR"), Conditional("SANGO_DEBUG"), Conditional("SANGO_LOG")]
        public static void Warning(object message, LogType t, [CallerFilePath] string callerFile = "")
        {
            LogModule m = ResolveModule(callerFile);
            if (!moduleEnabled[(int)m])
                return;
            UnityEngine.Debug.LogWarning(format(message, t, m));
        }

    }
}
