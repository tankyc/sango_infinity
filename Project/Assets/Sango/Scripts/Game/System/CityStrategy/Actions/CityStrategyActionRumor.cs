namespace Sango.Core
{
    /// <summary>
    /// 流言：使者抵达敌方据点后散布谣言，按原版口径逐人判定抵抗、降低部分武将的忠诚；
    /// 目标为都市（非港/关）时同时降低治安。
    /// 治安是都市独有属性，港口和关隘没有治安概念，因此治安下降只对都市生效。
    /// 结算是四态（成功未被发现 / 成功露馅 / 失败 / 失败被擒），对齐原版流言结算钩子的返回值契约。
    /// </summary>
    public class CityStrategyActionRumor : CityStrategyActionBase
    {
        /// <summary>
        /// 构造流言行为
        /// </summary>
        /// <param name="sender">发起方势力</param>
        /// <param name="fromCity">出发据点</param>
        /// <param name="diplomat">使者武将</param>
        /// <param name="targetCity">被施法的敌方据点，同时是使者目的地</param>
        /// <param name="targetForce">被施法据点的所属势力，用于取抵抗者和失败反噬</param>
        public CityStrategyActionRumor(Force sender, City fromCity, Person diplomat, City targetCity, Force targetForce)
            : base(CityStrategyType.Rumor, CityJobType.Rumor, sender, fromCity, diplomat, targetCity, targetForce, null)
        {
        }

        /// <summary>
        /// 任务参数3：被施法据点的所属势力 Id。
        /// 这里存的是派遣时的快照，抵达后据点若已易主，效果仍然落在据点本身（按城市 Id 结算），
        /// 只有抵抗智力和反噬关系沿用这个快照势力
        /// </summary>
        public override int MissionParam3 => TargetForceA?.Id ?? 0;

        /// <summary>
        /// 检查是否具备施放条件：目标据点有效且归属其他存活势力。
        /// 另加一道同城冷却：目标据点处于流言免疫窗内时不允许派遣，避免玩家/AI 白花路费。
        /// </summary>
        /// <returns>可以施放返回 true</returns>
        public override bool CanPerform()
        {
            if (Sender == null || TargetCity == null)
                return false;
            Force owner = TargetCity.BelongForce;
            if (owner == null || !owner.IsAlive)
                return false;
            // 流言是攻心术，对自己人施放没有意义，也会在客户端造成治安/忠诚的无端抖动
            if (owner == Sender)
                return false;
            // 同城冷却：刚被流言打过的据点短期内免疫，掐断"同一座城被每回合反复刷忠诚"
            if (TargetCity.IsRumorImmune())
                return false;
            return true;
        }

        /// <summary>
        /// 只有流言会让使者亲身潜入敌城，因此也只有它有被捕风险（二虎竞食只是挑拨关系，不存在潜入现场）。
        /// </summary>
        /// <returns>恒为 true</returns>
        protected override bool CanBeCaptured()
        {
            return Diplomat != null;
        }

        /// <summary>
        /// 计算成功率：抵抗者按"目标势力军师 → 被施法据点太守 → 目标势力君主"的回退链取单人智力，
        /// 与原版流言结算契约一致（721 AI优化-流言.cpp:34-40）。
        /// 不再取"据点内最高智力与军师的算术平均"，也不再把"没设军师"当成抵抗值 0。
        /// </summary>
        /// <returns>成功率（0-100 百分比）</returns>
        public override int CalculateSuccessRate()
        {
            Resister = GetResistance(TargetForceA, TargetCity);
            int rate = CalculateRate(Diplomat?.Intelligence ?? 0, Resister?.Intelligence ?? 0);

            // 【计略府】流言成功率 +20%
            // 对齐 calc_rumor_score（s11_sys_person_order_strategy.cpp:1170-1178）：
            //   无计略府 `facility_coef = 10`，有则 `= 12`；
            //   该项以 `actor_int * actor_int * facility_coef / 10` 参与，
            //   即把"智力平方"这一主导项放大 20%，因此整体成功率约 +20%。
            City fromCity = Diplomat?.BelongCity;
            if (fromCity != null
                && CityFacilityRequirement.HasGovFacility(fromCity, InteriorFacilityKind.StrategemOffice))
            {
                rate = rate * 120 / 100;
            }

            SuccessRate = System.Math.Min(rate, 100);
            return SuccessRate;
        }

        /// <summary>
        /// 结算流言的四种结果：
        /// 成功（无论是否露馅）都照常掉忠诚与治安；露馅与失败才反噬关系；失败且被捕额外把使者收进敌城俘虏。
        /// </summary>
        /// <param name="result">本次计略的四态结果</param>
        public override void Perform(CityStrategyResult result)
        {
            switch (result)
            {
                case CityStrategyResult.SucceededUndetected:
                    BroadcastEffect(ApplyEffects(), false);
                    break;
                case CityStrategyResult.SucceededDetected:
                    // 事成但露馅：效果保留，另付一份较轻的关系代价，并给对方留下报复的因由
                    BroadcastEffect(ApplyEffects(), true);
                    OnDetected();
                    break;
                case CityStrategyResult.FailedCaptured:
                    OnFailed();
                    TryCaptureEnvoy();
                    break;
                default:
                    OnFailed();
                    break;
            }

            // 【已移除】原先这里会给受害者记一笔"计略仇"（AddCityStrategyGrudge），
            // 供势力级 AI 在后续回合报复性施计。势力级主动施计已整体删除，
            // 主动施计全部由据点命令 AIOrderId_Strategy 触发，因此这份凭据没有消费者。
        }

        /// <summary>
        /// 落地流言的数值效果：逐人对忠诚做"抵抗判定 + 降幅"，都市另掉治安。
        ///
        /// 对齐出处：Open311 <c>PersonOrderManager::person_rumor_damage</c>
        /// （s11_sys_person_order_strategy.cpp:1343-1384）：
        /// <list type="number">
        /// <item>候选只取 都督 / 太守 / 一般（<b>不含君主</b>，也不含事件 / 异族 / 贼）；</item>
        /// <item>候选随机打乱后逐人判定抵抗率
        ///   <c>智力 / 12 + 4 − 野心</c>（约 0~12%），命中即跳过；</item>
        /// <item>已伤到 8 人后，后续每多一人抵抗率 +15（很快接近必免），
        ///   所以原版一次流言通常只影响城中最靠前的 8~10 人，而不是整城；</item>
        /// <item>降幅 <c>giri − rand( max((使者智力−40)/9, 2) ) − 5</c>，即 −1 ~ −10；</item>
        /// <item>与目标势力君主 亲爱 / 夫妻 / 义兄弟 的武将不吃流言。</item>
        /// </list>
        ///
        /// 【旧实现的偏差】原实现给整城每人固定 −8~−15（再按义理加权），
        /// 一次就能把 50 名武将的忠诚全部压低，是"忠诚总在掉"的主要来源之一。
        /// </summary>
        /// <returns>供广播与日志复述的效果摘要</returns>
        private string ApplyEffects()
        {
            ScenarioVariables variables = Scenario.Cur.Variables;

            // 同城冷却：使者可能是在免疫窗开启前出发的，抵达时再兜一次底。
            // 返回 null 表示"效果未落地"，由 BroadcastEffect 换一句不带"奏效"的文案
            if (TargetCity.IsRumorImmune())
            {
#if SANGO_DEBUG
                Sango.Log.Info($"@计略@流言抵达 <{TargetCity?.Name}> 时该城仍在免疫窗内，效果不落地");
#endif
                return null;
            }

            // 1) 候选：都督 / 太守 / 一般（对齐原版 test_mibun({Totoku, Taishu, Ippan})）
            System.Collections.Generic.List<Person> candidates =
                new System.Collections.Generic.List<Person>(TargetCity.allPersons.Count);
            TargetCity.allPersons.ForEach(person =>
            {
                if (person == null || !person.IsAlive)
                    return;
                if (person.IsSpecialPerson)
                    return;
                if (person.state != (int)PersonStateType.Commander
                    && person.state != (int)PersonStateType.Leader
                    && person.state != (int)PersonStateType.Normal)
                    return;
                candidates.Add(person);
            });

            // 2) 洗牌：原版按随机顺序决定谁先承受伤害；GameRandom 是确定性随机，回放/双端一致
            for (int i = candidates.Count - 1; i > 0; --i)
            {
                int j = GameRandom.Range(0, i + 1);
                Person tmp = candidates[i];
                candidates[i] = candidates[j];
                candidates[j] = tmp;
            }

            Person targetGovernor = TargetCity.BelongForce != null ? TargetCity.BelongForce.mGovernor : null;
            int diplomatIntelligence = Diplomat != null ? Diplomat.Intelligence : 0;
            // 原版上界 max((使者智力 − 40) / 9, 2)，rand_int 取 0..上界−1
            int intelligenceRange = System.Math.Max((diplomatIntelligence - 40) / 9, 2);

            int loyaltyFloor = variables.cityStrategyRumorLoyaltyFloor;
            int affectedCount = 0;
            int minDrop = int.MaxValue;
            int maxDrop = 0;

            for (int i = 0; i < candidates.Count; ++i)
            {
                Person person = candidates[i];
                if (person == null || !person.IsAlive)
                    continue;

                // 抵抗率：智力/12 + 4 − 野心；已伤到 8 人后每多一人 +15（clamp 到 99）
                int resistChance = person.Intelligence / 12
                                 + (affectedCount <= 7 ? 0 : (affectedCount - 7) * 15)
                                 + 4 - person.ambition;
                if (resistChance < 0) resistChance = 0;
                else if (resistChance > 99) resistChance = 99;
                if (GameRandom.Chance(resistChance))
                    continue;

                // 与目标势力君主有亲密关系的武将不吃流言（对齐原版 is_gikyoudai / is_fuufu / is_like）
                if (targetGovernor != null
                    && (person.IsLike(targetGovernor)
                        || person.IsSpouse(targetGovernor)
                        || person.IsBrotherGroupmate(targetGovernor)))
                    continue;

                // 降幅：giri(0..4) − rand(0..上界−1) − 5 → 正数表示"掉多少"
                int giri = person.mArgumentation != null ? person.mArgumentation.kind - 1 : 2;
                int drop = 5 + GameRandom.Range(0, intelligenceRange) - giri;
                if (drop <= 0)
                    continue;

                // 忠诚下限闸门（项目保留的保护，原版没有）：绝不把忠诚压到 floor 以下
                if (loyaltyFloor > 0)
                    drop = System.Math.Min(drop, person.loyalty - loyaltyFloor);
                if (drop <= 0)
                    continue;

                person.AddLoyalty(-drop);
                // 标记"被流言动摇"，供 CityAI 优先褒奖、把忠诚补回来（见 cityStrategyRumorVictimRewardTurns）
                person.lastRumorTurn = Scenario.Cur.TurnCount;
                affectedCount++;
                if (drop < minDrop)
                    minDrop = drop;
                if (drop > maxDrop)
                    maxDrop = drop;
            }

            // 治安下降：只对都市生效，港/关无治安属性
            int securityDrop = 0;
            if (TargetCity.IsCity())
            {
                securityDrop = GameRandom.Range(variables.cityStrategyRumorSecurityDropMin, variables.cityStrategyRumorSecurityDropMax + 1);
                TargetCity.AddSecurity(-securityDrop);
            }

            // 开启同城冷却：只要流言在城中落地（无论忠诚是否还有下降空间）就记录，防止同一座城被连续刷
            TargetCity.MarkRumorHit();

            // 记仇不在这里做：是否记账取决于"有没有暴露发起方"，见 Perform 末尾

            // 广播里带上实际生效的武将在数与治安降幅：港/关不降治安，所以治安句必须按 securityDrop 条件拼接
            string effect;
            if (affectedCount <= 0)
                effect = "但城中军心稳固，未有人被谣言动摇";
            else if (minDrop == maxDrop)
                effect = $"{affectedCount} 名武将忠诚下降 {maxDrop}";
            else
                effect = $"{affectedCount} 名武将忠诚下降 {minDrop}~{maxDrop}";
            if (securityDrop > 0)
                effect += $"，治安下降 {securityDrop}";
            return effect;
        }

        /// <summary>
        /// 广播流言效果。
        /// </summary>
        /// <param name="effect">效果摘要；为空表示流言抵达时目标城已处于免疫窗，效果未落地</param>
        /// <param name="detected">是否附带露馅说明</param>
        private void BroadcastEffect(string effect, bool detected)
        {
            // 效果为空：流言扑空（目标城在使者抵达前已进入免疫窗），不能再说"奏效"
            if (string.IsNullOrEmpty(effect))
            {
                BroadcastMessage($"{Sender?.ColorName}派{Diplomat?.ColorName ?? "使者"}施放的{GetActionName()}扑了个空，{TargetCity?.ColorName}军民对谣言早有防备。");
                return;
            }

            string headline = detected ? "奏效，但使者露了行迹" : "奏效";
            BroadcastMessage($"{Sender?.ColorName}派{Diplomat?.ColorName ?? "使者"}施放的{GetActionName()}{headline}，{TargetCity?.ColorName}城中{effect}。");

#if SANGO_DEBUG
            Sango.Log.Info($"@计略@{Sender?.Name} 的{GetActionName()}对 <{TargetCity.Name}> 生效（露馅：{(detected ? "是" : "否")}，抵抗者：{Resister?.Name ?? "无"}）：{effect}");
#endif
        }

        /// <summary>
        /// 尝试把使者收进被施法据点的俘虏名单。
        /// 君主不可收押（City.AddCaptive 会拒绝），此时退回"普通失败"口径，让使者照常返程。
        /// </summary>
        private void TryCaptureEnvoy()
        {
            if (TargetCity == null || Diplomat == null)
                return;

            if (TargetCity.AddCaptive(Diplomat) != null)
            {
                EnvoyCaptured = true;
                BroadcastMessage($"{Diplomat.ColorName} 在散布流言情形败露，被{TargetCity.ColorName}当场收押。");
            }
#if SANGO_DEBUG
            Sango.Log.Info($"@计略@流言失败且使者被捕：{Diplomat?.Name} → 关押于 {TargetCity?.Name}，结果={EnvoyCaptured}");
#endif
        }
    }
}
