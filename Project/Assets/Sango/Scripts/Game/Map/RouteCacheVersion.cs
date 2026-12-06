/*
 * 文件名：RouteCacheVersion.cs
 * 描述：路线缓存算法版本记录。
 *
 * 规则：
 *   · 修改窄口判定 / 备用路算法 / 影响结果的阈值时，Current +1，并在 History 追加一行；
 *   · 即使忘记 +1，RouteCache.ParameterFingerprint / ChokepointIndex.ParameterFingerprint
 *     也会随参数变化，缓存签名不一致 → 下次加载地图自动重新预热；
 *   · 缓存文件同时保存 version 与 signature.algorithmFingerprint，便于排查。
 */

namespace Sango.Core
{
    /// <summary>路线缓存算法版本记录。</summary>
    public static class RouteCacheVersion
    {
        /// <summary>当前算法版本。</summary>
        public const int Current = 3;

        /// <summary>版本历史（只追加，不修改旧行）。</summary>
        public const string History =
            "v1 2026-12-05 初版：窄口 Portal 屏蔽法（8 组多路）；" +
            "v2 2026-12-05 主路整体屏蔽 + 连续分离段校验（38 组多路，武威-安定 2 条），并加入地图/地形/城池签名与磁盘缓存；" +
            "v3 2026-12-05 签名加入算法参数指纹，调参或改算法后自动重新预热。";

        /// <summary>算法指纹：版本 + 路线参数 + 窄口参数。</summary>
        public static string Fingerprint
        {
            get
            {
                return "route-v" + Current
                    + "|" + RouteCache.ParameterFingerprint
                    + "|" + ChokepointIndex.ParameterFingerprint;
            }
        }
    }
}
