/*
 * 文件名：PlayerCoalitionSystem.cs
 * 描述：反玩家合纵系统——玩家坐大后，电脑势力按季度有概率结成同盟共同抵抗玩家
 * 创建日期：2026-12-02
 * 最后修改：2026-12-02
 *
 * 【规则】
 *   · 玩家城池数 ≥ 配置门槛（ScenarioVariables.coalitionMinPlayerCityCount）后启用；
 *   · 每个季度（ScenarioEventManager 的 OnSeasonUpdate，一年 4 次）掷一次概率；
 *   · 命中后，所有存活的普通电脑势力共同加入一张 Alliance（同盟），持续 2 年（72 回合）；
 *   · 冷却不是固定回合数：只有"电脑势力数比上次合纵时更少"（即又有势力灭亡）后，
 *     才会重新进入可触发状态；否则每季度都静默跳过。
 *
 * 【为什么冷却要按势力数而不是回合数】
 *   需求要表达的是"天下又少了一家，诸势力才愿意重新合纵"。
 *   固定回合冷却无法表达这个语义，因此把上次合纵时的电脑势力数记在
 *   Scenario.EventStates 的私有变量里（随存档持久化），每次季度判定时比较。
 *
 * 【为什么用一张多势力 Alliance 而不是两两结盟】
 *   Force.IsAlliance 从 AllianceList 派生位掩码，只判"对方是否出现在同一张协议的
 *   ForceList 里"，天然支持多势力同盟；到期也由 Alliance.OnTurnStart 统一摘除。
 *   两两结盟会生成 N×(N-1)/2 张协议，清理与存档都更重。
 */

using System.Collections.Generic;
using Sango.Core.Event;
using Sango.Core.Player;

namespace Sango.Core
{
    /// <summary>
    /// 反玩家合纵系统：季度判定 + 全电脑势力同盟 + 按势力数解锁的冷却。
    /// </summary>
    [GameSystem(order = 110, nickName = "PlayerCoalitionSystem")]
    public class PlayerCoalitionSystem : GameSystem
    {
        /// <summary>
        /// 合纵演出事件 Id（对应 Data/ScenarioEvent/2200_合纵抗强.json）。
        /// 同时借用该事件的 EventRunState 保存冷却基线，避免给 Scenario 新增序列化字段。
        /// </summary>
        public const int CoalitionEventId = 2200;

        /// <summary>事件私有变量名：上次合纵触发时的电脑势力数</summary>
        const string VarBaselineForceCount = "CoalitionBaselineForceCount";

        /// <summary>默认同盟持续回合数：1 回合 = 1 旬，1 年 36 回合，2 年 = 72 回合</summary>
        const int DefaultDurationTurns = 72;

        /// <summary>防止 Game.Init 被重复调用时重复订阅</summary>
        bool inited;

        /// <summary>初始化：订阅季度更替</summary>
        public override void Init()
        {
            if (inited) return;
            inited = true;
            GameEvent.OnSeasonUpdate += OnSeasonUpdate;
        }

        /// <summary>季度判定入口</summary>
        /// <param name="scenario">当前剧本</param>
        void OnSeasonUpdate(Scenario scenario)
        {
            if (scenario == null || !scenario.IsAlive) return;

            ScenarioVariables variables = scenario.Variables;
            if (variables == null) return;

            int minCityCount = variables.coalitionMinPlayerCityCount;
            int chance = variables.coalitionSeasonChance;
            if (minCityCount <= 0 || chance <= 0) return;

            Force player = FindPlayerForce(scenario);
            if (player == null || !player.IsAlive) return;

            int playerCityCount = CountCities(scenario, player);
            if (playerCityCount < minCityCount) return;

            List<Force> participants = CollectAIForces(scenario);
            // 只有一家电脑势力时"结盟"没有意义（自己和自己结盟）
            if (participants.Count < 2) return;

            // 上一轮合纵仍在两年任期内：不提前重建，保证"结盟时间为 2 年"。
            // 任期内的势力灭亡会体现在后面的势力数比较里，到期后自然解锁冷却。
            if (HasActiveCoalition(scenario)) return;

            ScenarioEventManager eventManager = ScenarioEventManager.Instance;
            if (eventManager == null) return;

            // 冷却判定：基线为 0 表示本局尚未合纵过；否则必须等电脑势力数比上次更少
            int baseline = eventManager.GetEventVar(CoalitionEventId, VarBaselineForceCount, 0);
            if (baseline > 0 && participants.Count >= baseline)
                return;

            if (!GameRandom.Chance(chance))
                return;

            int duration = variables.coalitionDurationTurns;
            if (duration <= 0) duration = DefaultDurationTurns;

            // 清理异常残留的失效合纵协议（正常到期已由 Alliance.OnTurnStart 摘除）
            BreakPreviousCoalition(scenario);
            Alliance alliance = CreateCoalition(scenario, participants, duration);
            if (alliance == null) return;

            // 记录本次基线：只有存活电脑势力数跌破该值，冷却才会解除
            eventManager.SetEventVar(CoalitionEventId, VarBaselineForceCount, participants.Count);

            Sango.Log.Info($"@合纵@{player.Name} 已据 {playerCityCount} 城，{participants.Count} 个电脑势力结成同盟（{duration} 回合）");

            // 消息日志始终留一条记录；事件演出只是表现层，失败不影响同盟已成立的事实
            City capital = player.CapitalCity;
            PlayerMessage.AddTextMessage(
                $"【合纵】{player.ColorName}势大难制，天下{participants.Count}路诸侯歃血为盟，共抗{player.ColorName}。",
                player,
                capital != null ? capital.x : 0,
                capital != null ? capital.y : 0);

            if (!eventManager.FireEventNow(CoalitionEventId))
                Sango.Log.Warning("合纵：事件演出未能播放（可能正有其它事件在播放），同盟已照常成立");
        }

        /// <summary>找到玩家操作的势力（多玩家 / 多势力剧本取第一个存活者）</summary>
        static Force FindPlayerForce(Scenario scenario)
        {
            for (int i = 0; i < scenario.forceSet.Count; i++)
            {
                Force force = scenario.forceSet[i];
                if (force != null && force.IsAlive && force.IsPlayer)
                    return force;
            }
            return null;
        }

        /// <summary>统计势力实际拥有的城池数（与事件条件 ForceCityCount 同口径，忽略港口 / 关隘）</summary>
        static int CountCities(Scenario scenario, Force force)
        {
            int count = 0;
            for (int i = 0; i < scenario.citySet.Count; i++)
            {
                City city = scenario.citySet[i];
                if (city == null || !city.IsAlive) continue;
                if (city.BelongForce != force) continue;
                if (!city.IsCity()) continue;
                count++;
            }
            return count;
        }

        /// <summary>收集参与合纵的电脑势力：存活、普通势力（排除异民族 / 贼）、有君主</summary>
        static List<Force> CollectAIForces(Scenario scenario)
        {
            List<Force> list = new List<Force>();
            for (int i = 0; i < scenario.forceSet.Count; i++)
            {
                Force force = scenario.forceSet[i];
                if (force == null || !force.IsAlive || force.IsPlayer) continue;
                if (!force.IsNormal) continue;
                if (force.mGovernor == null) continue;
                list.Add(force);
            }
            return list;
        }

        /// <summary>是否仍有生效中的合纵同盟（用于保证两年任期内不提前重建）</summary>
        static bool HasActiveCoalition(Scenario scenario)
        {
            for (int i = 1; i < scenario.allianceSet.Count; i++)
            {
                Alliance alliance = scenario.allianceSet[i];
                if (alliance != null && alliance.isCoalition && alliance.IsAlive && alliance.leftCount > 0)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 解除上一轮合纵同盟。
        /// 只处理带 <see cref="Alliance.isCoalition"/> 标记的协议，不会误伤普通外交同盟。
        /// </summary>
        static void BreakPreviousCoalition(Scenario scenario)
        {
            List<Alliance> expired = null;
            for (int i = 1; i < scenario.allianceSet.Count; i++)
            {
                Alliance alliance = scenario.allianceSet[i];
                if (alliance == null || !alliance.isCoalition || !alliance.IsAlive) continue;
                if (expired == null) expired = new List<Alliance>();
                expired.Add(alliance);
            }

            if (expired == null) return;

            for (int i = 0; i < expired.Count; i++)
            {
                Alliance alliance = expired[i];
                // 先失效，避免同帧后续 AI 判定继续把它当有效同盟
                alliance.IsAlive = false;

                if (alliance.ForceList != null)
                {
                    for (int j = 0; j < alliance.ForceList.Count; j++)
                    {
                        Force force = alliance.ForceList.Get(j);
                        if (force != null && force.AllianceList != null && force.AllianceList.Contains(alliance))
                            force.AllianceList.Remove(alliance);
                    }
                }

                scenario.Remove(alliance);
            }

            // 多势力合纵不走 DiplomacyAction* 的事件出口，这里直接通知迷雾撤销共享视野。
            FogSystem.Instance?.OnVariablesChanged();
        }

        /// <summary>把参战电脑势力登记成一张多势力同盟</summary>
        static Alliance CreateCoalition(Scenario scenario, List<Force> participants, int duration)
        {
            if (participants == null || participants.Count < 2) return null;

            Alliance alliance = new Alliance()
            {
                ForceList = new SangoObjectList<Force>(participants.Count),
                leftCount = duration,
                allianceType = AllianceType.Alliance,
                isCoalition = true,
                IsAlive = true
            };

            for (int i = 0; i < participants.Count; i++)
                alliance.ForceList.Add(participants[i]);

            // ① 进场景（分配 Id，随存档序列化）
            scenario.Add(alliance);

            // ② 挂到每个参与势力的协议列表（AI 判定与到期摘除都读这里）
            for (int i = 0; i < participants.Count; i++)
            {
                Force force = participants[i];
                if (force != null && force.AllianceList != null)
                    force.AllianceList.Add(alliance);
            }

            // 多势力合纵不走 DiplomacyActionAlliance 的事件出口，这里直接通知迷雾重算共享视野。
            FogSystem.Instance?.OnVariablesChanged();

            return alliance;
        }
    }
}
