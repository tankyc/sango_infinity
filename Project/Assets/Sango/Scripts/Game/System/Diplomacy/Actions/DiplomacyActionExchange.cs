namespace Sango.Core
{
    /// <summary>
    /// 俘虏交换（Exchange）—— 对齐 Open311 的 `try_exchange`
    /// （`s11_sys_person_order_diplomacy.cpp:1631-1841`）。
    ///
    /// 【流程】
    ///   1. 前置：至少一方有可交还的俘虏，发起方能支付约定的赎金；
    ///   2. 判定：`n = 政治 + rel_coef + 释放者价值/关系系数 - 相性/2 + 金/40`，
    ///      对比 `g = (价值²)/400 - like/2 + 100`；
    ///   3. 成功：支付赎金，双方 `PersonStateSystem.Release` 交换俘虏，技术点 +30。
    ///
    /// 【与原版的差异】
    ///   · 原版支持"只索要、不带回"（`release == nullptr`），这里同样允许 `OfferCaptive == null`；
    ///   · 原版 `get_horyo_value` 的具体权重未还原，本项目用五维均值近似（见 `DiplomacyRules.PersonValue`）。
    /// </summary>
    public class DiplomacyActionExchange : DiplomacyActionBase
    {
        /// <summary>我方交出的俘虏（可为 null = 只索要）</summary>
        public Person OfferCaptive { get; set; }

        /// <summary>我方索要的对方俘虏</summary>
        public Person RequestCaptive { get; set; }

        /// <summary>
        /// 直接指定本次交换/赎回涉及的两名俘虏（供从任务参数还原时使用）。
        /// 显式传入 null 表示该方向不参与本次交涉，不会被默认挑选逻辑覆盖。
        /// </summary>
        /// <param name="offerCaptive">我方交出的俘虏（可为 null）</param>
        /// <param name="requestCaptive">我方索要/赎回的俘虏（可为 null）</param>
        public void SetCaptives(Person offerCaptive, Person requestCaptive)
        {
            OfferCaptive = offerCaptive;
            RequestCaptive = requestCaptive;
        }

        /// <summary>
        /// 按双方是否携带俘虏，返回本次外交的口径名称。
        /// 同时有交还与索要时为“交换俘虏”；只有索要时为“赎回俘虏”；只有交还时为“归还俘虏”。
        /// </summary>
        /// <param name="hasOffer">是否存在我方交出的俘虏</param>
        /// <param name="hasRequest">是否存在我方索要/赎回的俘虏</param>
        /// <returns>口径名称</returns>
        public static string GetExchangeModeName(bool hasOffer, bool hasRequest)
        {
            if (hasOffer && hasRequest)
                return "交换俘虏";
            if (!hasOffer && hasRequest)
                return "赎回俘虏";
            if (hasOffer && !hasRequest)
                return "归还俘虏";
            // 双方都没有俘虏属于异常/兜底任务，保留通用名称
            return "俘虏交换";
        }

        /// <summary>
        /// 按俘虏对象返回本次外交的口径名称。
        /// </summary>
        /// <param name="offerCaptive">我方交出的俘虏</param>
        /// <param name="requestCaptive">我方索要/赎回的俘虏</param>
        /// <returns>口径名称</returns>
        public static string GetExchangeModeName(Person offerCaptive, Person requestCaptive)
        {
            return GetExchangeModeName(offerCaptive != null, requestCaptive != null);
        }

        /// <summary>
        /// 生成包含武将名字的俘虏摘要，供任务描述与结算日志复用。
        /// 同时交还并赎回时返回“交还A，赎回B”；仅赎回返回“赎回B”；仅归还返回“归还A”。
        /// </summary>
        /// <param name="offerName">我方交出的俘虏名字（无则为 null）</param>
        /// <param name="requestName">我方索要/赎回的俘虏名字（无则为 null）</param>
        /// <returns>俘虏摘要；双方均无时返回空串</returns>
        public static string GetCaptiveSummary(string offerName, string requestName)
        {
            bool hasOffer = !string.IsNullOrEmpty(offerName);
            bool hasRequest = !string.IsNullOrEmpty(requestName);
            if (hasOffer && hasRequest)
                return $"交还{offerName}，赎回{requestName}";
            if (!hasOffer && hasRequest)
                return $"赎回{requestName}";
            if (hasOffer && !hasRequest)
                return $"归还{offerName}";
            return string.Empty;
        }

        /// <summary>
        /// 按俘虏对象生成包含武将名字的摘要（转发到名字版本）。
        /// </summary>
        /// <param name="offerCaptive">我方交出的俘虏</param>
        /// <param name="requestCaptive">我方索要/赎回的俘虏</param>
        /// <returns>俘虏摘要</returns>
        public static string GetCaptiveSummary(Person offerCaptive, Person requestCaptive)
        {
            return GetCaptiveSummary(offerCaptive != null ? offerCaptive.Name : null,
                requestCaptive != null ? requestCaptive.Name : null);
        }

        public DiplomacyActionExchange(Force sender, Force receiver, Person diplomat = null, int resourceValue = 0)
            : base(DiplomacyActionType.Exchange, sender, receiver, diplomat, resourceValue)
        {
            PickDefaultCaptives();
        }

        /// <summary>指定双方人选时不再从名册中自动补人。零金表示只换人。</summary>
        public DiplomacyActionExchange(Force sender, Force receiver, Person diplomat, int gold, Person offer, Person request)
            : base(DiplomacyActionType.Exchange, sender, receiver, diplomat, gold)
        {
            SetCaptives(offer, request);
        }

        /// <summary>随军俘虏由部队关押，部队所在城可能属于第三方。</summary>
        public static Force GetHolder(Person person)
        {
            if (person == null || !person.IsAlive || person.IsDead || !person.IsPrisoner)
                return null;
            Troop troop = person.mBelongTroop;
            if (troop != null)
                return troop.IsAlive && troop.captiveList?.Contains(person) == true ? troop.BelongForce : null;
            City city = person.CurrentCity;
            return city?.captiveList?.Contains(person) == true ? city.BelongForce : null;
        }

        /// <summary>
        /// 收集所属势力为 ownerForce、当前正关押在 holderForce 据点或部队中的全部存活俘虏。
        /// 注意 Force.BeCaptiveList 存的是"本势力在外部沦为俘虏的武将"，并非本势力关押的敌俘。
        /// </summary>
        public static System.Collections.Generic.List<Person> CollectCaptivesHeldBy(Force ownerForce, Force holderForce)
        {
            System.Collections.Generic.List<Person> result = new System.Collections.Generic.List<Person>();
            if (ownerForce == null || holderForce == null || ownerForce == holderForce)
                return result;

            holderForce.ForEachCityBase(city =>
            {
                if (city == null || city.captiveList == null)
                    return;
                for (int i = 0; i < city.captiveList.Count; i++)
                {
                    Person p = city.captiveList[i];
                    if (p != null && p.IsAlive && !p.IsDead && p.IsPrisoner && p.BelongForce == ownerForce && !result.Contains(p))
                        result.Add(p);
                }
            });

            Scenario scenario = Scenario.Cur;
            if (scenario != null && scenario.troopsSet != null)
            {
                for (int i = 0; i < scenario.troopsSet.Count; i++)
                {
                    Troop t = scenario.troopsSet[i];
                    if (t == null || !t.IsAlive || t.BelongForce != holderForce || t.captiveList == null)
                        continue;
                    for (int j = 0; j < t.captiveList.Count; j++)
                    {
                        Person p = t.captiveList[j];
                        if (p != null && p.IsAlive && !p.IsDead && p.IsPrisoner && p.BelongForce == ownerForce && !result.Contains(p))
                            result.Add(p);
                    }
                }
            }

            return result;
        }

        /// <summary>判断 holderForce 是否关押了任意可参与俘虏交换/索还的外势力存活俘虏。</summary>
        public static bool HasAnyCaptiveHeldByForce(Force holderForce)
        {
            if (holderForce == null)
                return false;

            bool found = false;
            holderForce.ForEachCityBase(city =>
            {
                if (found || city == null || city.captiveList == null)
                    return;
                for (int i = 0; i < city.captiveList.Count; i++)
                {
                    Person p = city.captiveList[i];
                    if (p != null && p.IsAlive && !p.IsDead && p.IsPrisoner && p.BelongForce != null && p.BelongForce != holderForce && p.BelongForce.IsAlive)
                    {
                        found = true;
                        return;
                    }
                }
            });
            if (found)
                return true;

            Scenario scenario = Scenario.Cur;
            if (scenario != null && scenario.troopsSet != null)
            {
                for (int i = 0; i < scenario.troopsSet.Count; i++)
                {
                    Troop t = scenario.troopsSet[i];
                    if (t == null || !t.IsAlive || t.BelongForce != holderForce || t.captiveList == null)
                        continue;
                    for (int j = 0; j < t.captiveList.Count; j++)
                    {
                        Person p = t.captiveList[j];
                        if (p != null && p.IsAlive && !p.IsDead && p.IsPrisoner && p.BelongForce != null && p.BelongForce != holderForce && p.BelongForce.IsAlive)
                            return true;
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// 默认挑选：我方手里关押的对方俘虏作为交还筹码（OfferCaptive），对方手里关押的我方俘虏作为索要目标（RequestCaptive）。
        /// </summary>
        void PickDefaultCaptives()
        {
            if (OfferCaptive == null && Sender != null && Receiver != null)
            {
                System.Collections.Generic.List<Person> heldEnemyCaptives = CollectCaptivesHeldBy(Receiver, Sender);
                for (int i = 0; i < heldEnemyCaptives.Count; i++)
                {
                    Person p = heldEnemyCaptives[i];
                    if (OfferCaptive == null || DiplomacyRules.PersonValue(p) > DiplomacyRules.PersonValue(OfferCaptive))
                        OfferCaptive = p;
                }
            }

            if (RequestCaptive == null && Sender != null && Receiver != null)
            {
                System.Collections.Generic.List<Person> ownCaptivesInReceiver = CollectCaptivesHeldBy(Sender, Receiver);
                for (int i = 0; i < ownCaptivesInReceiver.Count; i++)
                {
                    Person p = ownCaptivesInReceiver[i];
                    if (RequestCaptive == null || DiplomacyRules.PersonValue(p) > DiplomacyRules.PersonValue(RequestCaptive))
                        RequestCaptive = p;
                }
            }
        }

        City PaymentCity => Diplomat != null ? Diplomat.BelongCity : Sender.CapitalCity;

        public override bool CanPerform()
        {
            if (Sender == null || Receiver == null || Sender == Receiver || !Sender.IsAlive || !Receiver.IsAlive)
                return false;

            // 至少要有一个方向（原版允许 release == nullptr 的"只索要"模式：
            // 不交还俘虏、只出钱把自家俘虏赎回来，AI 的赎买逻辑就复用这一种）
            if (OfferCaptive == null && RequestCaptive == null)
                return false;

            if (OfferCaptive != null && (OfferCaptive.BelongForce != Receiver || GetHolder(OfferCaptive) != Sender))
                return false;

            if (RequestCaptive != null && (RequestCaptive.BelongForce != Sender || GetHolder(RequestCaptive) != Receiver))
                return false;

            City payer = PaymentCity;
            City payee = Receiver.CapitalCity;
            return ResourceValue >= 0 && payer != null && payer.BelongForce == Sender && payer.gold >= ResourceValue
                && payee != null && payee.BelongForce == Receiver && payee.gold <= int.MaxValue - ResourceValue;
        }

        public override int CalculateSuccessRate()
        {
            DiplomacyRules.Result result = DiplomacyRules.TryExchange(
                Diplomat,
                Sender != null ? Sender.mGovernor : null,
                Receiver != null ? Receiver.mGovernor : null,
                Sender,
                Receiver,
                OfferCaptive,
                RequestCaptive,
                ResourceValue,
                Scenario.Cur.Variables.difficulty);

            LastResult = result;
            SuccessRate = DiplomacyRules.ToSuccessRate(result);
            return SuccessRate;
        }

        public override bool Perform()
        {
            if (!CanPerform())
            {
                GameEvent.OnDiplomacyExchange?.Invoke(Sender, Receiver, ResourceValue, false);
                return false;
            }

            int rate = CalculateSuccessRate();

            // 原版 try_exchange 返回 Debate → 确定性进入舌战（不掷骰、不落地失败）
            if (TryHandOverToDebate()) return false;

            bool success = rate >= 100 || GameRandom.Chance(rate);
            PerformWithoutCheck(success);
            return success;
        }

        public override void PerformWithoutCheck(bool success)
        {
            // 玩家确认和舌战改判都会绕过 Perform。途中脱逃、转押或资金不足时，整笔交易作废。
            if (!CanPerform())
            {
                Sango.Log.Info($"@外交@{Sender?.Name} 与 {Receiver?.Name} 的俘虏交涉因关押情况或资金变化而取消");
                GameEvent.OnDiplomacyExchange?.Invoke(Sender, Receiver, ResourceValue, false);
                return;
            }

            if (!success)
            {
                Sango.Log.Info($"@外交@{Sender.Name} 与 {Receiver.Name} 的俘虏交换被拒绝");

                // 广播失败事件：DebateTrigger 订阅它，按概率把这次失败转成舌战
                RaiseFailedEvent(0);
                GameEvent.OnDiplomacyExchange?.Invoke(Sender, Receiver, ResourceValue, false);
                return;
            }

            // 成交时一次性转账。收款地与外交送礼一致，按约定金额全额入账。
            PaymentCity.gold -= ResourceValue;
            Receiver.CapitalCity.gold += ResourceValue;

            if (RequestCaptive != null)
                PersonStateSystem.Release(RequestCaptive, RequestCaptive.CurrentCity, PersonChangeReason.Released);

            if (OfferCaptive != null)
                PersonStateSystem.Release(OfferCaptive, OfferCaptive.CurrentCity, PersonChangeReason.Released);

            Sender.GainTechniquePoint(DiplomacyRules.CeasefireTechGain);

            Sango.Log.Info($"@外交@{Sender.Name} 与 {Receiver.Name} 完成{GetExchangeModeName(OfferCaptive, RequestCaptive)}：" +
                           $"{GetCaptiveSummary(OfferCaptive, RequestCaptive)}，{Sender.Name}支付{ResourceValue}金");

            GameEvent.OnDiplomacyExchange?.Invoke(Sender, Receiver, ResourceValue, true);
        }
    }
}
