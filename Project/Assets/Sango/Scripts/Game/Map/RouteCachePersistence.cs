/*
 * 文件名：RouteCachePersistence.cs
 * 描述：把窄口索引 + 相邻城对路线缓存持久化到 Save/RouteCache/ 下。
 *
 * 流程：
 *   1. 地图/城池就绪后（Scenario.OnWorldLoaded 末尾）同步调用 TryLoadSync：
 *      对比地图文件（长度 + 修改时间 + SHA1）和城池布局哈希，一致则直接恢复；
 *   2. 若没有缓存或校验失败，RouteCacheWarmup 在游戏开始后按帧异步预热，
 *      完成后把快照写到 Save/RouteCache/RouteCache_<地图名>.json；
 *   3. 下次加载同一张地图时走第 1 步，完全跳过 130ms 的路线计算。
 *
 * 校验口径：
 *   · 地图文件：长度、UTC 修改时间、SHA1 —— 模组替换地图后会失效；
 *   · 城池布局：城池 Id / 中心坐标 / 相邻城 Id —— 同一张地图换了剧本也会失效；
 *   · 算法版本：RouteCachePersistence.CacheVersion —— 升级算法后强制重算。
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using UnityEngine;

namespace Sango.Core
{
    /// <summary>路线缓存的磁盘快照。</summary>
    public sealed class RouteCacheFile
    {
        public int version;
        public RouteCacheSignature signature;
        public int narrowCellCount;
        public List<RoutePortalData> portals = new List<RoutePortalData>();
        public List<RoutePairData> pairs = new List<RoutePairData>();
        public int multiRoutePairs;
        public int cachedRouteCount;
        public string builtAtUtc;
    }

    /// <summary>缓存有效性签名。</summary>
    public sealed class RouteCacheSignature
    {
        public int algoVersion;
        public string mapName;
        public string mapFile;
        public long fileLength;
        public long fileWriteTicks;
        public string fileSha1;
        public string cityHash;
        /// <summary>最终地形（含 MapFix）指纹：地形类型 Id + 可通行 + 城池占地。</summary>
        public string terrainHash;
        /// <summary>算法参数指纹：版本 + 路线/窄口参数，调参后自动失效。</summary>
        public string algorithmFingerprint;
    }

    public sealed class RoutePortalData
    {
        public int id;
        public int cx;
        public int cy;
        public int minNeighbors;
        public bool hasBuilding;
        public List<int> xs = new List<int>();
        public List<int> ys = new List<int>();
    }

    public sealed class RoutePairData
    {
        public int a;
        public int b;
        public List<RouteData> routes = new List<RouteData>();
    }

    public sealed class RouteData
    {
        public int cost;
        public int index;
        public List<int> xs = new List<int>();
        public List<int> ys = new List<int>();
        public List<int> gates = new List<int>();
    }

    /// <summary>路线缓存的读写与校验。</summary>
    public static class RouteCachePersistence
    {
        /// <summary>算法版本：统一由 RouteCacheVersion 记录，旧缓存自动失效。</summary>
        public const int CacheVersion = RouteCacheVersion.Current;

        static readonly object FileLock = new object();
        static bool cacheLogEnabled;

        /// <summary>缓存日志归在 Map 模块，默认关闭；首次使用缓存时打开，便于排查。</summary>
        static void EnableCacheLogs()
        {
            if (cacheLogEnabled)
                return;
            cacheLogEnabled = true;
            Sango.Log.SetEnabled(Sango.LogModule.Map, true);
        }

        public static string CacheDir
        {
            get { return Sango.Path.SaveRootPath + "/Save/RouteCache"; }
        }

        /// <summary>加载地图时同步读取；返回 true 表示已从磁盘恢复，无需再算。</summary>
        public static bool TryLoadSync(Scenario scenario)
        {
            if (scenario == null || scenario.Map == null)
                return false;
            EnableCacheLogs();

            // OnWorldLoaded 可能被事件和协程各触发一次，避免重复清空+读取。
            if (RouteCache.CachedScenario == scenario
                && (RouteCache.LoadedFromCache || RouteCache.BuildComplete))
                return RouteCache.LoadedFromCache;

            ChokepointIndex.Clear();
            RouteCache.Clear();

            if (!CityDataReady(scenario))
                return false;

            RouteCacheSignature current;
            string error;
            if (!TryBuildSignature(scenario, out current, out error))
            {
                Sango.Log.Warning("[路线缓存] 跳过读取：" + error, Sango.Log.LogType.World);
                return false;
            }

            string path = GetCachePath(current.mapName);
            if (!System.IO.File.Exists(path))
            {
                Sango.Log.Info("[路线缓存] 无缓存文件，将在进入游戏后异步预热：" + path,
                    Sango.Log.LogType.World);
                return false;
            }

            RouteCacheFile file = null;
            try
            {
                string json;
                lock (FileLock)
                {
                    json = System.IO.File.ReadAllText(path, Encoding.UTF8);
                }
                file = JsonConvert.DeserializeObject<RouteCacheFile>(json);
            }
            catch (Exception e)
            {
                Sango.Log.Warning("[路线缓存] 读取失败，将重新预热：" + e.Message,
                    Sango.Log.LogType.World);
                return false;
            }

            if (file == null || file.version != CacheVersion || file.signature == null)
            {
                Sango.Log.Info("[路线缓存] 版本不符（文件 v" + (file == null ? "?" : file.version.ToString())
                    + "，当前 v" + CacheVersion + "），将重新预热", Sango.Log.LogType.World);
                return false;
            }

            // 算法版本/参数变化优先单独提示：这类失效不是地图问题，而是代码升级。
            bool algoSame = file.signature.algoVersion == current.algoVersion
                && string.Equals(file.signature.algorithmFingerprint,
                    current.algorithmFingerprint, StringComparison.OrdinalIgnoreCase);
            if (!algoSame)
            {
                Sango.Log.Info("[路线缓存] 算法版本/参数已变化（缓存 v" + file.signature.algoVersion
                    + " → 当前 v" + current.algoVersion + "），旧缓存失效，将重新预热",
                    Sango.Log.LogType.World);
                return false;
            }

            if (!SignatureEquals(file.signature, current))
            {
                Sango.Log.Info("[路线缓存] 地图文件或城池布局已变化，旧缓存失效", Sango.Log.LogType.World);
                return false;
            }

            System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
            List<MapPortal> portals = BuildPortals(scenario, file.portals);
            List<CityRoutePair> pairs;
            Dictionary<long, List<MapRoute>> routes;
            if (!BuildRoutes(scenario, file.pairs, out pairs, out routes))
            {
                ChokepointIndex.Clear();
                RouteCache.Clear();
                Sango.Log.Warning("[路线缓存] 缓存内容与当前地图不匹配，已丢弃", Sango.Log.LogType.World);
                return false;
            }

            ChokepointIndex.Restore(scenario, portals, file.narrowCellCount,
                "缓存加载 窄口格=" + file.narrowCellCount + " 口子=" + portals.Count);
            RouteCache.Restore(scenario, pairs, routes, file.multiRoutePairs, file.cachedRouteCount,
                "缓存加载 城对=" + pairs.Count + " 多路=" + file.multiRoutePairs
                + " 路线=" + file.cachedRouteCount + " 算法=v" + CacheVersion);

            watch.Stop();
            Sango.Log.Info("[路线缓存] 已从文件加载(v" + CacheVersion + ")：" + path + " 用时="
                + watch.Elapsed.TotalMilliseconds.ToString("F1") + "ms | " + RouteCache.StatsText,
                Sango.Log.LogType.World);
            return true;
        }

        /// <summary>把当前已构建的索引/路线导出为快照（主线程调用）。</summary>
        public static RouteCacheFile CreateSnapshot(Scenario scenario)
        {
            if (scenario == null || scenario.Map == null || !RouteCache.BuildComplete)
                return null;

            RouteCacheSignature signature;
            string error;
            if (!TryBuildSignature(scenario, out signature, out error))
                return null;

            RouteCacheFile file = new RouteCacheFile();
            file.version = CacheVersion;
            file.signature = signature;
            file.multiRoutePairs = RouteCache.MultiRoutePairs;
            file.cachedRouteCount = RouteCache.CachedRouteCount;
            file.builtAtUtc = DateTime.UtcNow.ToString("o");

            List<MapPortal> portalList = ChokepointIndex.Portals;
            file.narrowCellCount = ChokepointIndex.NarrowCellCount;
            for (int i = 0; i < portalList.Count; i++)
            {
                MapPortal portal = portalList[i];
                if (portal == null)
                    continue;
                RoutePortalData data = new RoutePortalData();
                data.id = portal.Id;
                if (portal.Center != null)
                {
                    data.cx = portal.Center.x;
                    data.cy = portal.Center.y;
                }
                data.minNeighbors = portal.MinPassableNeighbors;
                data.hasBuilding = portal.HasBuilding;
                for (int c = 0; c < portal.Cells.Count; c++)
                {
                    Cell cell = portal.Cells[c];
                    if (cell == null)
                        continue;
                    data.xs.Add(cell.x);
                    data.ys.Add(cell.y);
                }
                file.portals.Add(data);
            }

            List<CityRoutePair> pairList = RouteCache.AdjacentPairs;
            for (int i = 0; i < pairList.Count; i++)
            {
                CityRoutePair pair = pairList[i];
                if (pair == null || pair.A == null || pair.B == null)
                    continue;
                List<MapRoute> routes = RouteCache.GetRoutes(pair.A, pair.B);
                if (routes == null)
                    continue;

                RoutePairData pairData = new RoutePairData();
                pairData.a = pair.A.Id;
                pairData.b = pair.B.Id;
                for (int r = 0; r < routes.Count; r++)
                {
                    MapRoute route = routes[r];
                    if (route == null)
                        continue;
                    RouteData routeData = new RouteData();
                    routeData.cost = route.Cost;
                    routeData.index = route.Index;
                    for (int c = 0; c < route.Cells.Count; c++)
                    {
                        Cell cell = route.Cells[c];
                        if (cell == null)
                            continue;
                        routeData.xs.Add(cell.x);
                        routeData.ys.Add(cell.y);
                    }
                    for (int g = 0; g < route.Gates.Count; g++)
                        routeData.gates.Add(route.Gates[g]);
                    pairData.routes.Add(routeData);
                }
                file.pairs.Add(pairData);
            }

            return file;
        }

        /// <summary>异步写盘（序列化与文件 IO 都在线程池，主线程只做快照）。</summary>
        public static void SaveAsync(RouteCacheFile file)
        {
            if (file == null || file.signature == null)
                return;
            EnableCacheLogs();

            string path = GetCachePath(file.signature.mapName);
            string dir = CacheDir;

            Task.Run(delegate
            {
                try
                {
                    string json = JsonConvert.SerializeObject(file, Formatting.None);
                    lock (FileLock)
                    {
                        System.IO.Directory.CreateDirectory(dir);
                        string tmp = path + ".tmp";
                        System.IO.File.WriteAllText(tmp, json, new UTF8Encoding(false));
                        if (System.IO.File.Exists(path))
                        {
                            try { System.IO.File.Replace(tmp, path, null); }
                            catch (Exception)
                            {
                                System.IO.File.Delete(path);
                                System.IO.File.Move(tmp, path);
                            }
                        }
                        else
                        {
                            System.IO.File.Move(tmp, path);
                        }
                    }
                    Sango.Log.Info("[路线缓存] 异步保存完成(v" + CacheVersion + ")：" + path, Sango.Log.LogType.World);
                }
                catch (Exception e)
                {
                    Sango.Log.Warning("[路线缓存] 异步保存失败：" + e.Message, Sango.Log.LogType.World);
                }
            });
        }

        // ============================ 内部实现 ============================

        static bool CityDataReady(Scenario scenario)
        {
            if (scenario.citySet == null)
                return false;
            for (int i = 0; i < scenario.citySet.Count; i++)
            {
                City city = scenario.citySet[i];
                if (city != null && city.CenterCell != null && city.NeighborList != null)
                    return true;
            }
            return false;
        }

        static bool TryBuildSignature(Scenario scenario, out RouteCacheSignature signature, out string error)
        {
            signature = null;
            error = null;

            string mapName = scenario.Map != null ? scenario.Map.Name : null;
            if (string.IsNullOrEmpty(mapName) && scenario.Info != null)
                mapName = scenario.Info.mapType;
            if (string.IsNullOrEmpty(mapName))
            {
                error = "地图名为空";
                return false;
            }

            string mapFile = scenario.Map != null ? scenario.Map.FileName : null;
            if (string.IsNullOrEmpty(mapFile) || !System.IO.File.Exists(mapFile))
            {
                error = "地图文件不存在：" + mapFile;
                return false;
            }

            System.IO.FileInfo info = new System.IO.FileInfo(mapFile);
            RouteCacheSignature result = new RouteCacheSignature();
            result.algoVersion = CacheVersion;
            result.mapName = mapName;
            result.mapFile = info.Name;
            result.fileLength = info.Length;
            result.fileWriteTicks = info.LastWriteTimeUtc.Ticks;
            result.fileSha1 = Sha1File(mapFile);
            result.cityHash = ComputeCityHash(scenario);
            result.terrainHash = ComputeTerrainHash(scenario);
            result.algorithmFingerprint = RouteCacheVersion.Fingerprint;
            signature = result;
            return true;
        }

        static bool SignatureEquals(RouteCacheSignature saved, RouteCacheSignature current)
        {
            if (saved == null || current == null)
                return false;
            if (saved.algoVersion != current.algoVersion)
                return false;
            if (saved.fileLength != current.fileLength)
                return false;
            if (saved.fileWriteTicks != current.fileWriteTicks)
                return false;
            if (!string.Equals(saved.fileSha1, current.fileSha1, StringComparison.OrdinalIgnoreCase))
                return false;
            if (!string.Equals(saved.terrainHash, current.terrainHash, StringComparison.OrdinalIgnoreCase))
                return false;
            if (!string.Equals(saved.algorithmFingerprint, current.algorithmFingerprint, StringComparison.OrdinalIgnoreCase))
                return false;
            return string.Equals(saved.cityHash, current.cityHash, StringComparison.OrdinalIgnoreCase);
        }

        static string ComputeCityHash(Scenario scenario)
        {
            StringBuilder sb = new StringBuilder(8192);
            for (int i = 0; i < scenario.citySet.Count; i++)
            {
                City city = scenario.citySet[i];
                if (city == null || city.CenterCell == null)
                    continue;
                sb.Append(city.Id).Append(':')
                    .Append(city.CenterCell.x).Append(',')
                    .Append(city.CenterCell.y).Append(':');
                if (city.NeighborList != null)
                {
                    for (int n = 0; n < city.NeighborList.Count; n++)
                    {
                        City nb = city.NeighborList[n];
                        sb.Append(nb == null ? -1 : nb.Id).Append(',');
                    }
                }
                sb.Append(';');
            }
            return Sha1String(sb.ToString());
        }

        /// <summary>
        /// 最终地形指纹：地图二进制之外，MapFix / 模组也可能改地形。
        /// 只取会影响路线几何的字段：地形类型、可通行、城池占地。
        /// </summary>
        static string ComputeTerrainHash(Scenario scenario)
        {
            int width = scenario.Map.Width;
            int height = scenario.Map.Height;
            ulong hash = 14695981039346656037UL;
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    Cell cell = scenario.Map.GetCell(x, y);
                    int terrainId = (cell != null && cell.TerrainType != null) ? cell.TerrainType.Id : -1;
                    int passable = (cell != null && cell.moveAble) ? 1 : 0;
                    int cityId = 0;
                    if (cell != null)
                    {
                        City owner = cell.building as City;
                        if (owner != null)
                            cityId = owner.Id + 1;
                    }
                    unchecked
                    {
                        hash ^= (uint)terrainId;
                        hash *= 1099511628211UL;
                        hash ^= (uint)passable;
                        hash *= 1099511628211UL;
                        hash ^= (uint)cityId;
                        hash *= 1099511628211UL;
                    }
                }
            }
            return hash.ToString("x16");
        }

        static List<MapPortal> BuildPortals(Scenario scenario, List<RoutePortalData> source)
        {
            List<MapPortal> result = new List<MapPortal>(source != null ? source.Count : 0);
            if (source == null)
                return result;

            for (int i = 0; i < source.Count; i++)
            {
                RoutePortalData data = source[i];
                if (data == null)
                    continue;
                MapPortal portal = new MapPortal();
                portal.Id = result.Count;
                portal.Center = scenario.Map.GetCell(data.cx, data.cy);
                portal.MinPassableNeighbors = data.minNeighbors;
                portal.HasBuilding = data.hasBuilding;
                int count = Math.Min(data.xs.Count, data.ys.Count);
                for (int c = 0; c < count; c++)
                {
                    Cell cell = scenario.Map.GetCell(data.xs[c], data.ys[c]);
                    if (cell != null)
                        portal.Cells.Add(cell);
                }
                if (portal.Cells.Count > 0)
                    result.Add(portal);
            }
            return result;
        }

        static bool BuildRoutes(Scenario scenario, List<RoutePairData> source,
            out List<CityRoutePair> pairs, out Dictionary<long, List<MapRoute>> routes)
        {
            pairs = new List<CityRoutePair>();
            routes = new Dictionary<long, List<MapRoute>>();

            if (source == null)
                return true;

            for (int i = 0; i < source.Count; i++)
            {
                RoutePairData pairData = source[i];
                if (pairData == null)
                    continue;

                City ca = scenario.citySet.Get(pairData.a);
                City cb = scenario.citySet.Get(pairData.b);
                if (ca == null || cb == null || ca == cb)
                    continue;

                City from = ca.Id <= cb.Id ? ca : cb;
                City to = ca.Id <= cb.Id ? cb : ca;
                List<MapRoute> list = new List<MapRoute>(pairData.routes != null ? pairData.routes.Count : 0);

                if (pairData.routes != null)
                {
                    for (int r = 0; r < pairData.routes.Count; r++)
                    {
                        RouteData routeData = pairData.routes[r];
                        if (routeData == null)
                            continue;
                        MapRoute route = new MapRoute();
                        route.From = from;
                        route.To = to;
                        route.Cost = routeData.cost;
                        route.Index = routeData.index;

                        int count = Math.Min(routeData.xs.Count, routeData.ys.Count);
                        for (int c = 0; c < count; c++)
                        {
                            Cell cell = scenario.Map.GetCell(routeData.xs[c], routeData.ys[c]);
                            if (cell == null)
                            {
                                route.Cells.Clear();
                                break;
                            }
                            route.Cells.Add(cell);
                        }
                        if (route.Cells.Count == 0)
                            continue;
                        if (routeData.gates != null)
                            route.Gates.AddRange(routeData.gates);
                        list.Add(route);
                    }
                }

                CityRoutePair pair = new CityRoutePair();
                pair.A = from;
                pair.B = to;
                pairs.Add(pair);
                routes[PairKey(from.Id, to.Id)] = list;
            }
            return true;
        }

        static long PairKey(int a, int b)
        {
            int lo = Math.Min(a, b);
            int hi = Math.Max(a, b);
            return ((long)lo << 32) | (uint)hi;
        }

        static string GetCachePath(string mapName)
        {
            return CacheDir + "/RouteCache_" + SanitizeFileName(mapName) + ".json";
        }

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

        static string Sha1File(string path)
        {
            using (SHA1 sha = SHA1.Create())
            using (System.IO.FileStream fs = new System.IO.FileStream(path, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.Read))
            {
                return ToHex(sha.ComputeHash(fs));
            }
        }

        static string Sha1String(string text)
        {
            using (SHA1 sha = SHA1.Create())
            {
                return ToHex(sha.ComputeHash(Encoding.UTF8.GetBytes(text)));
            }
        }

        static string ToHex(byte[] data)
        {
            StringBuilder sb = new StringBuilder(data.Length * 2);
            for (int i = 0; i < data.Length; i++)
                sb.Append(data[i].ToString("x2"));
            return sb.ToString();
        }
    }
}
