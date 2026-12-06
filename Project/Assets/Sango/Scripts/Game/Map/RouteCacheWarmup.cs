/*
 * 文件名：RouteCacheWarmup.cs
 * 描述：地图路线缓存的异步预热驱动器。
 *
 * 时机：
 *   · GameInit 加载完 Mod 后 Ensure()；
 *   · 等待 Scenario.Cur 出现并完成城池准备；
 *   · 若 RouteCachePersistence 已经从磁盘恢复缓存，直接结束；
 *   · 否则按帧预算调用 RouteCache.BuildAdjacent，构建完成后异步写盘。
 */

using UnityEngine;

namespace Sango.Core
{
    /// <summary>路线缓存异步预热。</summary>
    public sealed class RouteCacheWarmup : MonoBehaviour
    {
        static RouteCacheWarmup instance;

        Scenario scenario;
        float readyAt;
        int phase; // 0=等待稳定，1=构建中，2=完成

        /// <summary>在 GameInit（Mod 加载完）后调用一次。</summary>
        public static void Ensure()
        {
            if (instance != null)
                return;
            GameObject go = new GameObject("RouteCacheWarmup");
            UnityEngine.Object.DontDestroyOnLoad(go);
            instance = go.AddComponent<RouteCacheWarmup>();
        }

        void Update()
        {
            Scenario current = Scenario.Cur;
            if (current == null)
            {
                scenario = null;
                phase = 0;
                return;
            }

            if (current != scenario)
            {
                scenario = current;
                phase = 0;
                // 让读档/首帧稳定一下，避免和世界初始化抢同一帧。
                readyAt = Time.realtimeSinceStartup;
            }

            if (phase == 2)
                return;

            if (phase == 0)
            {
                if (Time.realtimeSinceStartup - readyAt < 1.0f)
                    return;
                // 已从磁盘恢复：不需要预热，也不回写。
                if (RouteCache.LoadedFromCache && RouteCache.CachedScenario == current)
                {
                    phase = 2;
                    return;
                }
                // 调试叠加层可能已经手动建完了，直接落盘。
                if (RouteCache.BuildComplete && RouteCache.CachedScenario == current)
                {
                    phase = 2;
                    SaveSnapshot(current);
                    return;
                }
                phase = 1;
            }

            if (phase == 1)
            {
                RouteCache.BuildAdjacent(current, 3f);
                if (RouteCache.BuildComplete)
                {
                    phase = 2;
                    SaveSnapshot(current);
                }
            }
        }

        static void SaveSnapshot(Scenario current)
        {
            RouteCacheFile file = RouteCachePersistence.CreateSnapshot(current);
            if (file != null)
                RouteCachePersistence.SaveAsync(file);
        }
    }
}
