/*
 * 文件名：FrontGraph.cs
 * 描述：战线图 FrontGraph（方案 7.1.1 / 7.1.2）。
 *
 * 每回合开局构建一次：
 *   · 节点：存活据点，带归属、邻接数、经济产出、州归属、战线层级；
 *   · 基础价值：经济 + 交通枢纽 + 州统一 + 敌方核心 + 城防，权重进 AIConfig；
 *   · 战线层级：0 后方 / 1 中间 / 2 前线 / 3 交战。
 *
 * 距离与威胁是"相对出发城"的，因此不固化进节点，由 FrontPlanner 消费时叠加。
 */

using System.Collections.Generic;

namespace Sango.Core
{
    /// <summary>战线图节点。</summary>
    public sealed class FrontNode
    {
        public City City;
        /// <summary>与出发城无关的基础战略价值。</summary>
        public float BaseValue;
        /// <summary>0 后方 / 1 中间 / 2 前线 / 3 交战。</summary>
        public int FrontLevel;
    }

    /// <summary>战线图（回合级缓存）。</summary>
    public static class FrontGraph
    {
        static readonly Dictionary<int, FrontNode> nodes = new Dictionary<int, FrontNode>(64);

        public static void Clear()
        {
            nodes.Clear();
        }

        public static FrontNode Get(int cityId)
        {
            FrontNode node;
            return nodes.TryGetValue(cityId, out node) ? node : null;
        }

        public static float ValueOf(City city)
        {
            if (city == null)
                return 0;
            FrontNode node;
            return nodes.TryGetValue(city.Id, out node) ? node.BaseValue : 0;
        }

        /// <summary>构建本回合战线图。</summary>
        public static void Build(Scenario scenario, AIWorldSnapshot snapshot)
        {
            nodes.Clear();
            if (scenario == null)
                return;
            if (snapshot == null)
                snapshot = AIWorldSnapshot.EnsureCurrent(scenario);
            if (snapshot == null)
                return;

            AIConfig cfg = AIConfig.Instance;
            if (cfg == null)
                return;

            for (int i = 0; i < scenario.citySet.Count; i++)
            {
                City city = scenario.citySet[i];
                if (city == null || !city.IsAlive)
                    continue;

                FrontNode node = new FrontNode();
                node.City = city;

                float value = 0;
                value += cfg.frontValueEconomy * (city.commerce + city.agriculture) * 0.001f;
                value += cfg.frontValueChoke * (city.NeighborList != null ? city.NeighborList.Count : 0) * 0.1f;
                if (city.ProvinceId > 0)
                    value += cfg.frontValueProvince * 0.01f;
                if (city.BelongForce != null)
                    value += cfg.frontValueEnemy * 0.01f;
                value += cfg.frontValueDefense * (city.FightPower * 0.0005f);
                if (city.IsCity())
                    value += 1.5f;

                node.BaseValue = value;

                // 战线层级
                bool enemyNear = false;
                bool ownNear = false;
                if (city.NeighborList != null)
                {
                    for (int n = 0; n < city.NeighborList.Count; n++)
                    {
                        City nb = city.NeighborList[n];
                        if (nb == null || !nb.IsAlive)
                            continue;
                        if (city.BelongForce != null && nb.BelongForce != null
                            && city.BelongForce.IsEnemy(nb.BelongForce))
                            enemyNear = true;
                        if (nb.BelongForce == city.BelongForce)
                            ownNear = true;
                    }
                }

                bool underAttack = snapshot.TroopsAttacking(city.Id) != null;
                node.FrontLevel = underAttack ? 3 : (enemyNear ? 2 : (ownNear ? 1 : 0));

                nodes[city.Id] = node;
            }
        }
    }
}
