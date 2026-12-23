/*
 * 文件名：ShortScenarioCache.cs
 * 描述：剧本 / 存档"预览摘要"（ShortScenario.LoadContent）的磁盘缓存。
 *
 * 【参考实现】地图路线多路缓存（RouteCachePersistence + RouteCacheVersion）：
 *   第一次算完把结果落盘 → 下次同一份地图直接读缓存，跳过重算。
 *   本文件把这套做法搬到剧本预览上：
 *   · 第一次从源文件（剧本 JSON / 存档 JSON）解析后生成缓存；
 *   · 之后同一文件优先读缓存，源文件一个 token 都不扫。
 *
 * 【为什么需要】
 *   · 剧本 JSON 单文件约 1.7MB（personSet ≈ 850 条、citySet 87 条、corpsSet 44 条、
 *     forceSet 44 条），而剧本选择 / 读档界面只用到"势力 + 主公军师 + 城池"这一小撮；
 *   · 现有加载虽然已用 reader.Skip() 跳过无关 entry，但**仍要把整份 JSON 逐 token 读完**，
 *     而 UIScenarioSelect / UIGameSaveLoad 都是按鼠标悬停（Update 每帧）触发首次加载，
 *     首次悬停会明显卡一下；
 *   · 缓存文件只保留预览真正会读的字段（写入口径见 ShortScenarioConverters 的 WriteJson），
 *     实测体积 20~30KB，读取耗时降到 1ms 量级。
 *
 * 【校验口径】与路线缓存同思路，但对大文件不做全量 SHA1（那会把省下的时间全花回去）：
 *   · 源文件字节数 + 最后写入时间（UTC Ticks）：文件被重写 / 被模组替换后自动失效；
 *   · 缓存格式版本（Version）：解析口径变化时 +1，旧缓存自动作废（见 History）；
 *   · 缓存文件名带"源文件完整路径"的哈希：不同模组下的同名剧本互不覆盖。
 *
 * 【线程口径】与 RouteCachePersistence 一致：
 *   · 读取只在主线程（调用方就是 UI 的 LoadContent）；
 *   · 写入在主线程只做快照 + 序列化（20KB 量级，亚毫秒），真正写盘交给线程池。
 *
 * 【失效兜底】缓存读失败 / 版本不符 / 签名不符 / 内容不完整 → 静默退回源文件解析，
 *   由源文件那条路径重新生成缓存，不会因为缓存问题让剧本列表打不开。
 */

using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace Sango.Core
{
    /// <summary>
    /// 预览缓存的有效性签名。
    ///
    /// 只用文件元信息（长度 + 最后写入时间），不读源文件内容 ——
    /// 读内容做哈希会把"读缓存"变成"读半份源文件"，收益就被吃掉了。
    /// </summary>
    public sealed class ShortScenarioCacheSignature
    {
        /// <summary>源文件字节数</summary>
        public long length;

        /// <summary>源文件最后写入时间（UTC Ticks）</summary>
        public long writeTicks;
    }

    /// <summary>
    /// 预览缓存文件内容：只含预览真正需要的三个集合。
    ///
    /// 刻意不缓存 Info / Map / CommonData / Variables：
    ///   · Info 由 ShortScenario.LoadInfo 只读文件头部就地解析（几 KB，已经很快）；
    ///   · Map 由 ShortMap.Init 读地图 bin 的文件头（同样便宜）；
    ///   · CommonData / Variables 是全局数据 / 预览不读，缓存进来毫无意义。
    /// </summary>
    [JsonObject(MemberSerialization.OptIn)]
    public sealed class ShortScenarioCacheFile
    {
        /// <summary>缓存格式版本（与 <see cref="ShortScenarioCache.Version"/> 对应）</summary>
        [JsonProperty] public int version;

        /// <summary>有效性签名</summary>
        [JsonProperty] public ShortScenarioCacheSignature signature;

        /// <summary>生成时间（UTC，仅用于排查，不参与校验）</summary>
        [JsonProperty] public string builtAtUtc;

        /// <summary>势力摘要</summary>
        [JsonProperty] public SangoObjectSet<ShortForce> forceSet;

        /// <summary>武将摘要（只含主公 / 军师，与预览加载口径一致）</summary>
        [JsonProperty] public SangoObjectSet<ShortPerson> personSet;

        /// <summary>城池摘要</summary>
        [JsonProperty] public SangoObjectSet<ShortCity> citySet;

        /// <summary>
        /// 源文件路径（不序列化，仅用于推导缓存落盘位置，见 ShortScenarioCache.GetCachePath）。
        /// </summary>
        [JsonIgnore] public string sourcePath;

        // 仅用于拦截编辑保存前生成、尚未完成写盘的快照。磁盘格式不变。
        [JsonIgnore] internal long revision;
    }

    /// <summary>
    /// 剧本预览缓存的读写与校验（对应路线缓存的 RouteCachePersistence）。
    /// </summary>
    public static class ShortScenarioCache
    {
        /// <summary>
        /// 缓存格式 / 解析口径版本：修改缓存字段口径（读或写的字段集合）时 +1。
        /// 忘记 +1 也不致命 —— 源文件长度 / 修改时间变了同样会失效。
        /// </summary>
        public const int Version = 1;

        /// <summary>版本历史（只追加，不修改旧行）</summary>
        public const string History =
            "v1 2026-12-14 初版：forceSet（Id/名/君主/军师/旗号/国号/爵位/说明）"
            + " + personSet（仅主公军师：Id/名/归属势力/归属城/头像/立绘）"
            + " + citySet（Id/名/归属势力/建筑类型/坐标/兵力/资金/粮草/特色）";
        // 说明：上面列出的字段集合就是"预览必须"的全部数据，其余一律不缓存。

        /// <summary>写盘互斥：多个剧本可能在同一帧触发写入</summary>
        static readonly object FileLock = new object();

        // 只为显式失效的文件留记录。其它剧本即使同时在写缓存也无需作废。
        sealed class Invalidation
        {
            public long revision;
            public bool bypass;
        }
        static Dictionary<string, Invalidation> invalidations;
        static long revision;

        /// <summary>剧本成功保存或删除后调用。只处理该源文件的预览缓存，不影响保存结果。</summary>
        internal static void Invalidate(string path)
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(Sango.Path.SaveRootPath)) return;
            try
            {
                string cachePath = GetCachePath(path);
                lock (FileLock)
                {
                    invalidations ??= new Dictionary<string, Invalidation>(StringComparer.Ordinal);
                    if (!invalidations.TryGetValue(cachePath, out var state))
                        invalidations.Add(cachePath, state = new Invalidation());
                    state.revision = Interlocked.Increment(ref revision);
                    // 删除失败（如文件只读）也不能再命中同长度、同时间戳的旧摘要。
                    state.bypass = true;
                    if (System.IO.File.Exists(cachePath)) System.IO.File.Delete(cachePath);
                }
            }
            catch (Exception e)
            {
                Sango.Log.Warning("[剧本缓存] 清理失败，将从源文件重建：" + e.Message, Sango.Log.LogType.World);
            }
        }

        /// <summary>序列化设置（延迟创建，读写共用，保证往返口径一致）</summary>
        static JsonSerializerSettings serializerSettings;

        /// <summary>是否已经打开过缓存日志的总开关</summary>
        static bool logEnabled;

        /// <summary>
        /// 缓存目录：与路线缓存并列放在存档目录下，随存档目录一起被清理 / 备份。
        /// </summary>
        public static string CacheDir
        {
            get { return Sango.Path.SaveRootPath + "/Save/ScenarioCache"; }
        }

        /// <summary>
        /// 缓存日志归在 Scenario 模块，默认关闭；首次使用缓存时打开一次，
        /// 让"缓存命中 / 未命中 / 保存完成"这几条能在控制台看到（与路线缓存的做法一致）。
        /// </summary>
        static void EnableLogs()
        {
            if (logEnabled)
                return;
            logEnabled = true;
            Sango.Log.SetEnabled(Sango.LogModule.Scenario, true);
        }

        /// <summary>
        /// 读写共用的序列化设置：挂上零反射的 Short* 转换器 + 对象集合转换器。
        ///
        /// 用同一套设置读写，保证"缓存写进去的东西"与"缓存读出来的东西"完全对称：
        /// 写出走 ShortForceConverter.WriteJson 等（只写预览字段），
        /// 读回走同一批 ReadJson，不会出现默认反射序列化把无关字段写进来的情况。
        /// </summary>
        static JsonSerializerSettings Settings
        {
            get
            {
                if (serializerSettings != null)
                    return serializerSettings;

                JsonSerializerSettings settings = new JsonSerializerSettings();
                settings.Formatting = Formatting.None;
                // 对象集合：{"1":{...},"2":{...}}，与剧本 JSON 本身的结构一致
                settings.Converters.Add(new SangoObjectSetConverter<ShortForce>());
                settings.Converters.Add(new SangoObjectSetConverter<ShortPerson>());
                settings.Converters.Add(new SangoObjectSetConverter<ShortCity>());
                // 单对象：手写 token 解析，零反射
                settings.Converters.Add(new ShortForceConverter());
                settings.Converters.Add(new ShortPersonConverter());
                settings.Converters.Add(new ShortCityConverter());
                serializerSettings = settings;
                return serializerSettings;
            }
        }

        /// <summary>
        /// 尝试从磁盘缓存恢复预览数据。
        /// </summary>
        /// <param name="sourcePath">剧本 / 存档源文件路径（缓存签名与文件名都按它推导）</param>
        /// <param name="forceSet">输出：势力集合（失败时为 null）</param>
        /// <param name="personSet">输出：主公 / 军师集合（失败时为 null）</param>
        /// <param name="citySet">输出：城池集合（失败时为 null）</param>
        /// <returns>true = 已从缓存恢复，调用方不必再解析源文件</returns>
        public static bool TryLoad(string sourcePath,
            out SangoObjectSet<ShortForce> forceSet,
            out SangoObjectSet<ShortPerson> personSet,
            out SangoObjectSet<ShortCity> citySet)
        {
            forceSet = null;
            personSet = null;
            citySet = null;

            if (string.IsNullOrEmpty(sourcePath))
                return false;
            // 存档根目录还没就绪（例如编辑器工具在 Path.Init 之前调用）时不碰缓存：
            // 此时 CacheDir 会退化成"/Save/..."这种盘符根路径，既读不到也不该往那儿写
            if (string.IsNullOrEmpty(Sango.Path.SaveRootPath))
                return false;

            // 签名只依赖文件元信息，源文件不存在时无从校验，直接放弃
            ShortScenarioCacheSignature current;
            if (!TryBuildSignature(sourcePath, out current))
                return false;

            string cachePath = GetCachePath(sourcePath);
            if (!System.IO.File.Exists(cachePath))
                return false;

            EnableLogs();

            ShortScenarioCacheFile file = null;
            try
            {
                string json;
                lock (FileLock)
                {
                    if (invalidations != null && invalidations.TryGetValue(cachePath, out var state) && state.bypass)
                        return false;
                    json = System.IO.File.ReadAllText(cachePath, Encoding.UTF8);
                }
                file = JsonConvert.DeserializeObject<ShortScenarioCacheFile>(json, Settings);
            }
            catch (Exception e)
            {
                // 缓存文件被写坏 / 被手工改过：当作没有缓存，让源文件路径重新生成
                Sango.Log.Warning("[剧本缓存] 读取失败，将改用源文件重建：" + e.Message,
                    Sango.Log.LogType.World);
                return false;
            }

            if (file == null || file.version != Version || file.signature == null)
            {
                Sango.Log.Info("[剧本缓存] 版本不符（缓存 v"
                    + (file == null ? "?" : file.version.ToString()) + "，当前 v" + Version
                    + "），改用源文件重建", Sango.Log.LogType.World);
                return false;
            }

            if (!SignatureEquals(file.signature, current))
            {
                Sango.Log.Info("[剧本缓存] 源文件已变化（长度 / 修改时间不一致），改用源文件重建",
                    Sango.Log.LogType.World);
                return false;
            }

            // 内容完整性：三个集合都必须存在，且城池不能为空
            // （正常剧本至少有一座城；为空说明缓存是被中断写入的残片）
            if (file.forceSet == null || file.personSet == null || file.citySet == null
                || file.citySet.DataCount <= 0)
            {
                Sango.Log.Warning("[剧本缓存] 缓存内容不完整，改用源文件重建", Sango.Log.LogType.World);
                return false;
            }

            forceSet = file.forceSet;
            personSet = file.personSet;
            citySet = file.citySet;
            Sango.Log.Info("[剧本缓存] 已从缓存加载：" + cachePath + " | 势力=" + forceSet.DataCount
                + " 武将=" + personSet.DataCount + " 城池=" + citySet.DataCount,
                Sango.Log.LogType.World);
            return true;
        }

        /// <summary>
        /// 用当前已经解析好的预览数据生成缓存快照（主线程调用）。
        ///
        /// 只在"本次是从源文件解析出来的"时调用：从缓存加载的场景不必再写回，避免无谓 IO。
        /// 快照直接引用现有集合对象 —— 序列化在同一次调用的 SaveAsync 里同步完成，
        /// 之后即使集合被后续流程改动也不影响已序列化好的内容。
        /// </summary>
        /// <param name="scenario">已经加载完成的短剧本</param>
        /// <param name="sourcePath">源文件路径</param>
        /// <returns>快照；数据不全时返回 null（调用方直接忽略）</returns>
        public static ShortScenarioCacheFile CreateSnapshot(ShortScenario scenario, string sourcePath)
        {
            if (scenario == null || string.IsNullOrEmpty(sourcePath))
                return null;

            // 预览数据缺失时不落缓存：否则会把"不完整"固化下来，下次直接从缓存加载成残缺剧本
            if (scenario.forceSet == null || scenario.personSet == null || scenario.citySet == null)
                return null;
            if (scenario.citySet.DataCount <= 0)
                return null;

            // 已扩容成全量武将（LoadFullPersonContent）后不再生成预览缓存：
            // 预览缓存的口径是"只有主公 / 军师"，写进去会让下次预览多加载几百号人
            if (scenario.loadFullPersons)
                return null;

            long captured = Interlocked.Read(ref revision);
            ShortScenarioCacheSignature signature;
            if (!TryBuildSignature(sourcePath, out signature))
                return null;

            ShortScenarioCacheFile file = new ShortScenarioCacheFile();
            file.revision = captured;
            file.version = Version;
            file.signature = signature;
            file.builtAtUtc = DateTime.UtcNow.ToString("o");
            file.sourcePath = sourcePath;
            file.forceSet = scenario.forceSet;
            file.personSet = scenario.personSet;
            file.citySet = scenario.citySet;
            return file;
        }

        /// <summary>
        /// 异步落盘：主线程序列化（20KB 量级），线程池写文件（与路线缓存同款 tmp + 替换）。
        /// </summary>
        /// <param name="file">CreateSnapshot 生成的快照</param>
        public static void SaveAsync(ShortScenarioCacheFile file) => _ = QueueSave(file);

        static Task QueueSave(ShortScenarioCacheFile file)
        {
            if (file == null || file.signature == null || string.IsNullOrEmpty(file.sourcePath))
                return Task.CompletedTask;
            // 存档根目录未就绪时不写盘（理由见 TryLoad 里的同名判断）
            if (string.IsNullOrEmpty(Sango.Path.SaveRootPath))
                return Task.CompletedTask;

            EnableLogs();

            string path = GetCachePath(file.sourcePath);
            string dir = CacheDir;
            long captured = file.revision;

            // 序列化放在调用线程（主线程）完成：
            // 快照里引用的是游戏对象，跨线程边读边写可能与后续流程的改动打架
            string json;
            try
            {
                json = JsonConvert.SerializeObject(file, Formatting.None, Settings);
            }
            catch (Exception e)
            {
                Sango.Log.Warning("[剧本缓存] 序列化失败，本次不落盘：" + e.Message,
                    Sango.Log.LogType.World);
                return Task.CompletedTask;
            }

            return Task.Run(delegate
            {
                try
                {
                    lock (FileLock)
                    {
                        Invalidation state = null;
                        if (invalidations != null && invalidations.TryGetValue(path, out state) && captured < state.revision)
                            return;
                        System.IO.Directory.CreateDirectory(dir);
                        Scenario.WriteFileSafely(path, tmp =>
                            System.IO.File.WriteAllText(tmp, json, new UTF8Encoding(false)));
                        if (state != null) state.bypass = false;
                    }
                    Sango.Log.Info("[剧本缓存] 已保存(v" + Version + ")：" + path,
                        Sango.Log.LogType.World);
                }
                catch (Exception e)
                {
                    Sango.Log.Warning("[剧本缓存] 保存失败：" + e.Message, Sango.Log.LogType.World);
                }
            });
        }

        // ============================ 内部实现 ============================

        /// <summary>按源文件的长度 + 最后写入时间生成签名；文件不存在 / 读不到信息时返回 false。</summary>
        static bool TryBuildSignature(string sourcePath, out ShortScenarioCacheSignature signature)
        {
            signature = null;
            try
            {
                System.IO.FileInfo info = new System.IO.FileInfo(sourcePath);
                if (!info.Exists)
                    return false;

                ShortScenarioCacheSignature result = new ShortScenarioCacheSignature();
                result.length = info.Length;
                result.writeTicks = info.LastWriteTimeUtc.Ticks;
                signature = result;
                return true;
            }
            catch (Exception)
            {
                // 路径非法 / 无权限：当作没有缓存即可，调用方会退回源文件路径
                return false;
            }
        }

        /// <summary>两个签名是否一致（长度 + 修改时间都相同才算命中）。</summary>
        static bool SignatureEquals(ShortScenarioCacheSignature saved, ShortScenarioCacheSignature current)
        {
            if (saved == null || current == null)
                return false;
            return saved.length == current.length && saved.writeTicks == current.writeTicks;
        }

        /// <summary>
        /// 缓存文件路径：<c>Save/ScenarioCache/ShortScenario_&lt;文件名&gt;_&lt;路径哈希&gt;.json</c>。
        ///
        /// 带路径哈希是为了区分不同模组下的同名剧本（Mods/a/Scenario/Scenario1.json 与
        /// Mods/b/Scenario/Scenario1.json 各有一份缓存，互不覆盖）。
        /// </summary>
        static string GetCachePath(string sourcePath)
        {
            // 目录扫描返回正斜杠，编辑器通过 Path.Combine 得到的同一文件在 Windows 上是反斜杠。
            if (System.IO.Path.DirectorySeparatorChar == '\\') sourcePath = sourcePath.Replace('\\', '/');
            string name;
            try
            {
                name = System.IO.Path.GetFileName(sourcePath);
            }
            catch (Exception)
            {
                name = sourcePath;
            }
            return CacheDir + "/ShortScenario_" + SanitizeFileName(name)
                + "_" + HashPath(sourcePath) + ".json";
        }

        /// <summary>把文件名里对文件系统非法的字符替换成下划线。</summary>
        static string SanitizeFileName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return "Unknown";

            char[] invalid = System.IO.Path.GetInvalidFileNameChars();
            StringBuilder sb = new StringBuilder(name.Length);
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                bool bad = false;
                for (int j = 0; j < invalid.Length; j++)
                {
                    if (c == invalid[j])
                    {
                        bad = true;
                        break;
                    }
                }
                sb.Append(bad ? '_' : c);
            }
            return sb.ToString();
        }

        /// <summary>
        /// 源文件路径的稳定短哈希（FNV-1a 32 位，8 位十六进制）。
        /// 只用于区分缓存文件，不做安全校验。
        /// </summary>
        static string HashPath(string path)
        {
            unchecked
            {
                uint hash = 2166136261u;
                for (int i = 0; i < path.Length; i++)
                {
                    hash ^= path[i];
                    hash *= 16777619u;
                }
                return hash.ToString("x8");
            }
        }
    }
}
