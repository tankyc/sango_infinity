namespace Sango.Core
{
    /// <summary>
    /// 部队出征意图。
    ///
    /// ScenarioAI 的 <c>context_-&gt;unit[].deploy_type / deploy_target</c> 里
    /// 由据点级 AI 出征命令写入
    /// 部队层只读它做决策
    ///
    /// Attack 意图和 Transport 意图在 order 失效后的走向完全不同。
    /// </summary>
    public enum TroopDeployType
    {
        /// <summary>无意图：只在自身领地内活动</summary>
        None = 0,

        /// <summary>进攻：目标是敌方或中立据点</summary>
        Attack = 1,

        /// <summary>防卫：目标是己方受威胁据点</summary>
        Defense = 2,

        /// <summary>输送：目标是己方据点，运兵/运粮/运兵装</summary>
        Transport = 3,

        /// <summary>建设：随军工程队，目标是建设地点</summary>
        Build = 4,
    }
}
