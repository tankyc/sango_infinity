namespace Sango.Core
{
    /// <summary>
    /// 异族 / 贼「根城」系统。
    ///
    ///   · <c>OnScenarioStart</c>：清候选位缓存 + 补正势力类型。**不生成根城**
    /// （前 6 个月也不生成）。
    ///   · <c>OnMonthUpdate</c>：月度生成根城
    ///   · <c>OnTurnStart</c>：每回合遍历所有根城增援
    ///
    /// 36 回合/年 ÷ 12 月 = 3 回合/月。
    /// </summary>
    [GameSystem(order = 100)]
    public class BanditCampSystem : GameSystem
    {
        /// <summary>
        /// 系统初始化：订阅剧本开始 / 月度 / 回合开始。
        /// </summary>
        public override void Init()
        {
            Name = "根城";
            // 先退订再订阅：GameSystem 是单例，重复 Init 不能把同一回调挂两次
            GameEvent.OnScenarioStart -= OnScenarioStart;
            GameEvent.OnScenarioStart += OnScenarioStart;
            GameEvent.OnMonthUpdate -= OnMonthUpdate;
            GameEvent.OnMonthUpdate += OnMonthUpdate;
            GameEvent.OnTurnStart -= OnTurnStart;
            GameEvent.OnTurnStart += OnTurnStart;
        }

        /// <summary>
        /// 系统清理：退订事件，避免回主菜单后残留回调。
        /// </summary>
        public override void Clear()
        {
            GameEvent.OnScenarioStart -= OnScenarioStart;
            GameEvent.OnMonthUpdate -= OnMonthUpdate;
            GameEvent.OnTurnStart -= OnTurnStart;
            BanditCampPlacer.ResetCache();
        }

        /// <summary>
        /// 剧本开始：清上局残留的候选位缓存，并补正剧本缺失的势力类型。
        /// </summary>
        /// <param name="scenario">当前剧本</param>
        void OnScenarioStart(Scenario scenario)
        {
            BanditCampPlacer.ResetCache();

            if (scenario == null || scenario.forceSet == null)
                return;

            for (int i = 0; i < scenario.forceSet.Count; i++)
                BanditCampPlacer.EnsureForceType(scenario.forceSet[i]);
        }

        /// <summary>
        /// 月度：尝试长出新根城。
        /// </summary>
        /// <param name="scenario">当前剧本</param>
        void OnMonthUpdate(Scenario scenario)
        {
            BanditCampPlacer.TrySpawnMonthly(scenario);
        }

        /// <summary>
        /// 每回合：所有根城按概率增援。
        /// </summary>
        /// <param name="scenario">当前剧本</param>
        void OnTurnStart(Scenario scenario)
        {
            BanditTroopFactory.TrySpawnAll(scenario);
        }
    }
}
