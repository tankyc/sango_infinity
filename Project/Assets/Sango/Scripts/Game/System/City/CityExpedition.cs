using Sango.UI;
using System;
using System.Collections.Generic;

namespace Sango.Core.Player
{
    /// <summary>
    /// 都市军事「出征」Job 的玩家侧入口系统：注册「军事/出征」菜单、定义选将界面的列（默认按统率倒序）、
    /// 维护目标部队的兵种与兵力配置并派发执行。部队属性与行军的实际结算不在本类，统一委托 Troop 与 City 侧逻辑。
    /// </summary>
    [GameSystem]
    public class CityExpedition : CityBaseSystem
    {
        /// <summary>
        /// 「统率」列在 customTitleList 中的下标，供选将界面打开时指定默认排序列。
        /// 调整出征列顺序时必须同步本值，否则默认排序会落到错误的列上。
        /// </summary>
        public const int CommandSortTitleIndex = 3;

        public List<TroopType> ActivedLandTroopTypes = new List<TroopType>();
        public List<TroopType> ActivedWaterTroopTypes = new List<TroopType>();

        public int CurSelectLandTrropTypeIndex { get; set; }
        public int CurSelectWaterTrropTypeIndex { get; set; }

        public Troop TargetTroop { get; set; }

        /// <summary>
        /// 本次出征是否已经真正派发过部队（即 <see cref="DoJob"/> 是否成功执行）。
        ///
        /// 只有它为 true 时 <see cref="OnBack"/> 才应该做"取消出征"的回滚：
        ///   · 玩家还没点出征（只是打开界面看了眼，或被别的系统顶到下面）时，
        ///     钱粮、行动点都没动过，武将也还在 freePersons 里，
        ///     照常回滚会把武将重复加进自由列表，并且 TargetTroop 没有主将还会空引用。
        /// 每次 <see cref="OnEnter"/> 重置，回滚完成后一并复位。
        /// </summary>
        bool dispatched;

        public CityExpedition()
        {
            customTitleName = "出征";
            // 统率列使用出征专用副本（倒序），配合 CommandSortTitleIndex 使选将界面打开时统率最高者在前。
            customTitleList = new List<ObjectSortTitle>()
            {
                PersonSortFunction.SortByName,
                PersonSortFunction.SortByLevel,
                PersonSortFunction.SortByTroopsLimit,
                CreateExpeditionCommandSortTitle(),
                PersonSortFunction.SortByStrength,
                PersonSortFunction.SortByIntelligence,
                PersonSortFunction.SortByPolitics,
                PersonSortFunction.SortByGlamour,
                PersonSortFunction.SortBySpearLv,
                PersonSortFunction.SortByHalberdLv,
                PersonSortFunction.SortByCrossbowLv,
                PersonSortFunction.SortByRideLv,
                PersonSortFunction.SortByWaterLv,
                PersonSortFunction.SortByMachineLv,
                PersonSortFunction.SortByFeatureList,
            };
            customMenuName = "军事/出征";
            customMenuOrder = 1100;
            windowName = "window_city_create_troop";
        }

        /// <summary>创建出征专用统率列：按统率倒序，使统率最高的武将排在选将列表前部。</summary>
        private static PersonSortFunction.SortTitle CreateExpeditionCommandSortTitle()
        {
            // 取共享静态列的副本再覆写比较器，避免把其它界面的统率列默认排序方向一起改成倒序。
            PersonSortFunction.SortTitle sortTitle = PersonSortFunction.SortByCommand.Copy();
            sortTitle.valueSortFunc = (a, b) => b.Command.CompareTo(a.Command);
            return sortTitle;
        }

        protected override bool MenuCanShow()
        {
            return true;
        }

        public override bool IsValid
        {
            get
            {
                // 出阵位已满（周边没有空地站部队）则不可出征 ——
                // 对齐原版 can_deploy_command 的 has_empty_place（s11_sys_person_order_military.cpp:210-219）
                if (!TargetCity.HasEmptyCellForTroop())
                    return false;
                return TargetCity.troops > 0 && TargetCity.food > 0 && TargetCity.freePersons.Count > 0 &&
                    TargetCity.BelongCorps.ActionPoint >= TargetCity.GetJobCostAP(CityJobType.MakeTroop);
            }
        }

        /// <inheritdoc/>
        public override string GetInvalidReason(City city)
        {
            if (city != null)
                TargetCity = city;
            if (!TargetCity.HasEmptyCellForTroop())
                return "出阵位已满";
            if (TargetCity.troops <= 0)
                return "城中无兵";
            if (TargetCity.food <= 0)
                return "城中无粮";
            if (TargetCity.freePersons.Count <= 0)
                return "无空闲武将";
            // 与 IsValid 同源：走本城口径（军事府可减半）
            if (TargetCity.BelongCorps.ActionPoint < TargetCity.GetJobCostAP(CityJobType.MakeTroop))
                return "行动力不足";
            return null;
        }
        public override void UpdateJobValue()
        {
            if (personList.Count == 0) return;

            TargetTroop.Leader = personList[0];

            if (personList.Count > 1)
                TargetTroop.Member1 = personList[1];
            else
                TargetTroop.Member1 = null;
            if (personList.Count > 2)
                TargetTroop.Member2 = personList[2];
            else
                TargetTroop.Member2 = null;

            // 【特技预览】TargetTroop 是 OnEnter 里 new 出来的预览对象，没有走 Troop.Init，
            // 因此特技 Action 尚未装配（actionList 为空）—— 像"骑战"（剑兵→骑兵）这种
            // 在 OnTroopBeforeInitSkill 里改写兵种的特技不会生效，界面会按剑兵显示攻防/移动力。
            // 这里按当前选将重装配一次，保证预览口径与实际出阵（Troop.Init）一致。
            // 换将后特技会变，所以必须每次调用都重装配，不能只在首次做。
            TargetTroop.InitActionList();

            // 【换将后回退】当前选中的可能是特殊兵（validItemId != 0），而刚上阵的武将没带对应道具。
            // 此时不能继续用它算属性/扣兵装，自动回退到第一个可用兵种（基础兵种永远可用）。
            if (!IsTroopTypeUsable(ActivedLandTroopTypes[CurSelectLandTrropTypeIndex]))
            {
                int fallback = ActivedLandTroopTypes.FindIndex(x => IsTroopTypeUsable(x));
                if (fallback >= 0)
                    CurSelectLandTrropTypeIndex = fallback;
            }
            if (!IsTroopTypeUsable(ActivedWaterTroopTypes[CurSelectWaterTrropTypeIndex]))
            {
                int fallback = ActivedWaterTroopTypes.FindIndex(x => IsTroopTypeUsable(x));
                if (fallback >= 0)
                    CurSelectWaterTrropTypeIndex = fallback;
            }

            // 装备附加兵种：选将变化后，若玩家没有手动改选（仍在默认索引 0），
            // 按主将当前装备的 troopTypeId 重新选默认陆战兵种。
            // 玩家手动改选后 CurSelectLandTrropTypeIndex != 0，不再覆盖。
            if (personList.Count > 0 && CurSelectLandTrropTypeIndex == 0)
            {
                int equipId = TroopTypeResolver.GetEquipTroopTypeId(personList[0]);
                if (equipId > 0)
                {
                    int index = -1;
                    for (int i = 0; i < ActivedLandTroopTypes.Count; i++)
                    {
                        TroopType t = ActivedLandTroopTypes[i];
                        if (t != null && t.Id == equipId)
                        {
                            index = i;
                            break;
                        }
                    }
                    if (index > 0 && IsTroopTypeUsable(ActivedLandTroopTypes[index]))
                        CurSelectLandTrropTypeIndex = index;
                }
            }

            // 界面选中的是"玩家选择的兵种"，必须按主动选择处理（清掉上次特技替换留下的
            // 原始兵种与兵装覆盖），否则改选骑兵时会继续沿用剑兵的免兵装口径
            ApplyLandTypeByChoice(ActivedLandTroopTypes[CurSelectLandTrropTypeIndex]);
            ApplyWaterTypeByChoice(ActivedWaterTroopTypes[CurSelectWaterTrropTypeIndex]);

            TargetTroop.CalculateMaxTroops(Scenario.Cur);

            if (TargetTroop.troops > TargetTroop.MaxTroops)
                TargetTroop.troops = TargetTroop.MaxTroops;

            int troop = TargetTroop.troops;
            troop = Math.Min(troop, TargetCity.troops);
            // 走实际兵装消耗：兵种被特技替换过（如「骑战」剑兵→骑兵）时沿用替换前兵种，
            // 否则骑兵的军马需求会把可出兵数夹成 0
            troop = TargetCity.itemStore.CheckCostMin(TargetTroop.LandCostItems, troop);
            troop = TargetCity.itemStore.CheckCostMin(TargetTroop.WaterCostItems, troop);

            TargetTroop.troops = troop;

            TargetTroop.CalculateAttribute(Scenario.Cur);
        }

        public override void OnEnter()
        {
            dispatched = false;
            personList.Clear();

            // 【清理上次残留的预览部队】预览对象装配过特技 Action（见 UpdateJobValue），
            // 但没走 Troop.Init 的生命周期；玩家若上次是"取消"关掉的界面，这些订阅会永久残留。
            // 用 Render == null 判定"仍是预览对象"：出阵成功的部队已完成 Init（Render 非空），
            // 它的 Action 归部队自己的 Clear 管，不能在这里退订。
            if (TargetTroop != null && TargetTroop.Render == null)
                TargetTroop.ClearActionList();

            TargetTroop = new Troop();
            // 统一兵种解析：科技 + 特殊兵道具口径只在 TroopTypeResolver 一处维护
            TroopTypeResolver.BuildActiveTypes(TargetCity.freePersons, ActivedLandTroopTypes, ActivedWaterTroopTypes);

            // 【防空列表】下面要按下标取陆上 / 水上兵种，任一列表为空就会 ArgumentOutOfRangeException。
            // 正常情况下不会发生：剑兵 / 枪兵 / 戟兵 / 弩兵 / 骑兵 均无科技前置（validTechId = 0），
            // 走舸同样无前置，所以两个列表至少有基础兵种。
            // 一旦为空说明兵种表缺失或科技判定异常，直接结束本系统并留日志，别把崩栈丢给玩家。
            if (ActivedLandTroopTypes.Count == 0 || ActivedWaterTroopTypes.Count == 0)
            {
                Sango.Log.Error($"{TargetCity?.Name} 出征界面无法打开：可用兵种不足"
                    + $"（陆上 {ActivedLandTroopTypes.Count} 种，水上 {ActivedWaterTroopTypes.Count} 种，"
                    + $"空闲武将 {TargetCity?.freePersons.Count} 人），请检查兵种表与势力科技配置");
                Done();
                return;
            }

            CurSelectLandTrropTypeIndex = 0;
            CurSelectWaterTrropTypeIndex = 0;

            TargetTroop.LandTroopType = ActivedLandTroopTypes[CurSelectLandTrropTypeIndex];
            TargetTroop.WaterTroopType = ActivedWaterTroopTypes[CurSelectWaterTrropTypeIndex];

            TargetTroop.morale = TargetCity.morale;
            //TargetTroop.MaxMorale = TargetCity.MaxMorale;
            TargetTroop.energy = TargetCity.energy;
            if (TargetTroop.troops == 0)
            {
                TargetTroop.troops = 1;
                TargetTroop.MaxTroops = 5000;
            }

            UpdateJobValue();
            RefreshTeamCandidates();          // 推荐队伍面板的候选（可用 / 人员被占用）

            Window.Instance.Open(windowName);
        }

        public override void DoJob()
        {
            if (TargetTroop.troops <= 0) return;
            if (TargetTroop.food <= 0) return;
            if (personList.Count == 0) return;

            // 【空引用修复】主将必须存在：EnsureTroop → Troop.Init 建头名板时会取
            // troop.Leader.headIconID（UITroopHeadbar.Init），主将为空会抛空引用把出征流程打断；
            // 即便建出来了，部队也会成为无主部队（BelongForce 为空），在地图上点选同样会崩
            // （TroopSystem.OnClick）。正常界面流程 UpdateJobValue 已同步主将，
            // 这里兜的是界面残留 / 脏数据：能按当前编队第一位补齐就补，补不了直接拒绝出阵。
            if (TargetTroop.Leader == null && personList[0] != null)
                TargetTroop.Leader = personList[0];
            if (TargetTroop.Leader == null)
            {
                Sango.Log.Warning($"{TargetCity?.Name} 出征失败：部队主将为空");
                return;
            }

            // 【特殊兵最终闸门】界面已按上阵武将置灰，这里防"先选特殊兵、后把带道具的武将换下"
            // 的窗口期：兵种仍是特殊兵、但上阵武将已经没人持有道具，此时代扣兵装/出阵都不合法。
            if (!IsTroopTypeUsable(TargetTroop.LandTroopType)
                || !IsTroopTypeUsable(TargetTroop.WaterTroopType))
            {
                Sango.Log.Warning($"{TargetCity.Name} 出征失败：所选特殊兵种需要上阵武将持有对应道具");
                return;
            }

            // 【出征前最后一道夹取】兵力超编在这里收口，两种越界都要拦：
            //   ① 超过主将带兵上限 MaxTroops（换将 / 摘副将后的残留值）；
            //   ② 超过城内现有兵力 —— 否则下面 `TargetCity.troops -= troops` 会把城池打成负数。
            // 前面的 UpdateJobValue / SetTroops 已经夹过一遍，这里防的是"界面打开之后被外部改动"
            // （城池被攻、武将调离、读档残留等）的窗口期。
            if (TargetTroop.MaxTroops > 0 && TargetTroop.troops > TargetTroop.MaxTroops)
                TargetTroop.troops = TargetTroop.MaxTroops;
            if (TargetTroop.troops > TargetCity.troops)
                TargetTroop.troops = TargetCity.troops;
            if (TargetTroop.troops <= 0) return;

            ContextMenu.CloseAll();
            TargetTroop.ActionOver = false;
            TargetTroop.IsAlive = true;

            // 扣装口径必须与入城归还（Troop.EnterCity → LandCostItems）一致，
            // 否则特技换兵种后会出现"按剑兵扣、按骑兵还"的凭空产出
            TargetCity.itemStore.Cost(TargetTroop.LandCostItems, TargetTroop.troops);
            TargetCity.itemStore.Cost(TargetTroop.WaterCostItems, TargetTroop.troops);
            TargetCity.troops -= TargetTroop.troops;
            TargetCity.food -= TargetTroop.food;

            // 【经济守恒】资金必须走 AddGold（内含 [0, GoldLimit] 夹取），且
            // "部队携带额 = 实际扣款额"，否则回城 EnterCity → AddGold(gold) 会多退。
            // 旧实现 `TargetCity.gold -= TargetTroop.gold` 是裸字段减法：
            // 城内金不足时直接扣成负数，负数额度之后会在 AddGold 里被夹成 0（凭空抹账）。
            int payGold = TargetTroop.gold;
            if (payGold < 0) payGold = 0;
            if (payGold > TargetCity.gold) payGold = TargetCity.gold;
            TargetTroop.gold = payGold;
            TargetCity.AddGold(-payGold);

            TargetTroop.ForEachPerson(person =>
            {
                TargetCity.freePersons.Remove(person);
            });
            TargetCity.Render?.UpdateRender();
            // 走本城口径：军事府可让出阵 AP 减半（与 IsValid :89 同源）
            // BelongCorps 由主将实时推导，主将脱离编制/数据不全时可能为 null，
            // 直接调用会抛空引用把出征流程打断（实战崩栈：CityExpedition.DoJob）。
            if (TargetTroop.BelongCorps != null)
                TargetTroop.BelongCorps.ReduceActionPoint(TargetCity.GetJobCostAP(CityJobType.MakeTroop));
            TargetCity.EnsureTroop(TargetTroop, Scenario.Cur);
            AIPlanningState.PlayerSortie(TargetTroop);
            // 标记已派发：此后从 TroopSystem（含"部队返回"的 BackTo）退回本系统时，
            // OnBack 才需要把这次出征回滚掉。放在真正扣完钱粮、部队已进城之后置位，
            // 保证"标记为真"与"确实发生过扣减/派发"严格对齐。
            dispatched = true;
            Window.Instance.SetVisible(windowName, false);
            GameSystem.GetSystem<TroopSystem>().Start(TargetTroop);
        }

        public override void OnBack(ICommandEvent whoGone)
        {
            if (whoGone is ObjectSelectSystem) return;
            if (whoGone is TroopSystem)
            {
                base.OnBack(whoGone);
                
                Window.Instance.SetVisible(windowName, true);

                // 只有"确实派发过部队"才需要回滚：钱粮/行动点是 DoJob 扣的，武将是 DoJob 从
                // freePersons 摘掉的，没派发过就什么都没发生。这里不能用"主将是否为空"来判断，
                // 因为玩家已经选好将但还没点出征时主将同样非空——那种情况下若照常回滚，
                // 会把武将重复加回自由列表（此时他们并未被摘掉）；
                // 而主将为空时 TargetTroop.BelongCorps 为空又会抛空引用异常，
                // 把上层流程的回调（例如登用 PersonRecruit 在 Back() 之后才调用的 doneAction）打断，
                // 对应渲染事件永不完成、Scenario.Run 每帧提前返回，表现为整个回合卡死。
                if (!dispatched)
                    return;

                dispatched = false;



                // 回滚金额必须与 :199 的扣减同源，否则回滚会多退/少退
                if (TargetTroop.BelongCorps != null)
                    TargetTroop.BelongCorps.ReduceActionPoint(-TargetCity.GetJobCostAP(CityJobType.MakeTroop));
                // 取消组建的回滚：部队尚未出发，直接收回
                TargetTroop.formationUpload = null;
            TargetTroop.formationManual = false;
            TargetTroop.EnterCity(TargetCity);
                TargetTroop.ForEachPerson(person =>
                {
                    TargetCity.freePersons.Add(person);
                    person.ActionOver = false;
                });
            }
        }

        public void AutoMakeTroop(int troopTypeKind)
        {
            List<TroopType> troopTypes = ActivedLandTroopTypes.FindAll(x => x.kind == troopTypeKind);
            TroopType targetTroopType = troopTypes[troopTypes.Count - 1];
            CurSelectLandTrropTypeIndex = ActivedLandTroopTypes.FindIndex(x => x == targetTroopType);
            AutoMakeTroop(targetTroopType);
        }

        public void AutoMakeTroop(TroopType troopType)
        {
            personList.Clear();
            Person[] people = ForceAI.CounsellorRecommendMakeTroop(TargetCity.freePersons, troopType, 3, TargetCity);
            if (people == null || people.Length == 0)
                return;
            for (int i = 0; i < people.Length; i++)
            {
                Person person = people[i];
                if (person == null) continue;
                personList.Add(person);
            }

            // 【特殊兵校验】放在选人之后：自动编队会重新挑人，只有**这批上阵武将**里
            // 有人持有对应道具时才允许组建特殊兵（不能因为城里其他人有道具就放行）
            if (!IsTroopTypeUsable(troopType))
            {
                Sango.Log.Info($"{TargetCity?.Name} 自动编队：陆上兵种 {troopType?.Name} 不可组建"
                    + "（上阵武将未持有对应道具或科技不满足）");
                return;
            }

            // 按主动选择处理：清掉上次特技替换留下的原始兵种与兵装覆盖
            ApplyLandTypeByChoice(troopType);
            ApplyWaterTypeByChoice(ActivedWaterTroopTypes[CurSelectWaterTrropTypeIndex]);

            TargetTroop.Leader = personList[0];

            if (personList.Count > 1) TargetTroop.Member1 = personList[1];
            if (personList.Count > 2) TargetTroop.Member2 = personList[2];

            TargetTroop.CalculateMaxTroops(Scenario.Cur);
            TargetTroop.CalculateAttribute(Scenario.Cur);

            SetTroops(TargetTroop.MaxTroops);
        }

        /// <summary>
        /// 自动编队：按 AI 出征的思路自动挑武将，并把兵种切到推荐 / 适性最高的一个。
        ///   ① 本城能立刻凑齐一支推荐队伍（含"最低兵力"门槛判定）→ 直接用它的成员与推荐兵种；
        ///   ② 没有可用推荐队伍 → 取军事能力最高的武将，选其兵种适性最高的可造兵种，再按顾问推荐挑人。
        /// </summary>
        /// <returns>false = 本城没有可用武将 / 没有可组建的兵种</returns>
        public bool AutoMakeFormation()
        {
            if (TargetCity == null || TargetCity.freePersons == null || TargetCity.freePersons.Count == 0)
                return false;

            // ① 推荐队伍优先（与 CityAI.AIMakeTroop 同一套判定口径）
            TroopTeamCandidate teamPick;
            if (TroopTeamService.TryPickForAI(TargetCity, ActiveTroopTypes(),
                    TargetCity.ResolveRing(), out teamPick)
                && ApplyTeam(teamPick.team))
            {
                // ApplyTeam 只负责选人/选兵种，兵力仍是建造时的默认值(1)；
                // 自动编队必须补一次满编，否则 AI 出征只会带 1 个兵。
                SetTroops(TargetTroop.MaxTroops);
                return true;
            }

            // ② 兜底：按适性选兵种，再按顾问推荐挑人
            TroopType bestTroopType = PickBestTroopType();
            if (bestTroopType == null)
                return false;

            // 同步"当前选中兵种"下标，避免后续 UpdateJobValue 又把兵种改回原来的
            int index = ActivedLandTroopTypes.FindIndex(x => x == bestTroopType);
            if (index >= 0)
                CurSelectLandTrropTypeIndex = index;

            AutoMakeTroop(bestTroopType);
            return personList.Count > 0;
        }

        /// <summary>
        /// 自动编队的兜底选兵种：取军事能力最高的空闲武将，选其兵种适性最高的一个
        /// （并列时取 id 小的基础兵种），与 <c>CityAI.AIMakeTroop</c> 的兜底口径一致。
        /// </summary>
        private TroopType PickBestTroopType()
        {
            List<TroopType> candidates = ActivedLandTroopTypes;
            if (candidates == null || candidates.Count == 0)
                candidates = ActivedWaterTroopTypes;
            if (candidates == null || candidates.Count == 0)
                return null;

            // 主将候选：军事能力最高的空闲武将（不改动 freePersons 的顺序）
            Person person = null;
            for (int i = 0; i < TargetCity.freePersons.Count; i++)
            {
                Person p = TargetCity.freePersons[i];
                if (p == null || p.IsDead || p.IsPrisoner) continue;
                if (person == null || p.MilitaryAbility > person.MilitaryAbility)
                    person = p;
            }
            if (person == null)
                return null;

            TroopType best = null;
            int bestLevel = -1;
            for (int i = 0; i < candidates.Count; i++)
            {
                TroopType troopType = candidates[i];
                if (troopType == null) continue;

                int level = Troop.CheckTroopTypeLevel(troopType, person);
                if (level > bestLevel || (level == bestLevel && best != null && troopType.Id < best.Id))
                {
                    bestLevel = level;
                    best = troopType;
                }
            }
            return best != null ? best : candidates[0];
        }

        // ==================== 推荐队伍 / 我的队伍（出征界面的子面板 · 逻辑层） ====================
        // 界面只负责显示与点击：候选列表来自 teamCandidates，列表项成员用 UIPersonItem.SetPerson 展示。

        /// <summary>面板候选：可用（freePersons 满足）+ 人员满足但不可用（allPersons 满足）。</summary>
        public List<TroopTeamCandidate> teamCandidates = new List<TroopTeamCandidate>();

        /// <summary>面板当前选中的候选下标（-1 = 未选）。</summary>
        public int selectedTeamIndex = -1;

        /// <summary>当前选中的候选（未选 / 越界返回 null）。</summary>
        public TroopTeamCandidate SelectedTeamCandidate
        {
            get
            {
                if (selectedTeamIndex < 0 || selectedTeamIndex >= teamCandidates.Count)
                    return null;
                return teamCandidates[selectedTeamIndex];
            }
        }

        /// <summary>当前可造兵种（陆 + 水），用于解析队伍的推荐兵种。</summary>
        public List<TroopType> ActiveTroopTypes()
        {
            List<TroopType> all = new List<TroopType>();
            if (ActivedLandTroopTypes != null) all.AddRange(ActivedLandTroopTypes);
            if (ActivedWaterTroopTypes != null) all.AddRange(ActivedWaterTroopTypes);
            return all;
        }

        /// <summary>当前界面选中的兵种（陆优先，与 <see cref="UpdateJobValue"/> 口径一致）。</summary>
        public TroopType CurrentTroopType()
        {
            if (ActivedLandTroopTypes != null && ActivedLandTroopTypes.Count > 0)
            {
                int i = Math.Min(Math.Max(CurSelectLandTrropTypeIndex, 0), ActivedLandTroopTypes.Count - 1);
                return ActivedLandTroopTypes[i];
            }
            if (ActivedWaterTroopTypes != null && ActivedWaterTroopTypes.Count > 0)
            {
                int i = Math.Min(Math.Max(CurSelectWaterTrropTypeIndex, 0), ActivedWaterTroopTypes.Count - 1);
                return ActivedWaterTroopTypes[i];
            }
            return null;
        }

        /// <summary>刷新候选列表（打开面板 / 编队变化后调用）。</summary>
        public void RefreshTeamCandidates()
        {
            teamCandidates = TroopTeamService.BuildList(TargetCity, ActiveTroopTypes());
            if (selectedTeamIndex >= teamCandidates.Count)
                selectedTeamIndex = -1;
        }

        /// <summary>
        /// 套用一支队伍：成员填进编队、兵种切成队伍推荐兵种，再走既有流程重算兵力与属性。
        /// </summary>
        /// <returns>false = 这支队伍现在用不了（人不在本城 / 被占用 / 兵种造不出）</returns>
        public bool ApplyTeam(TroopTeam team)
        {
            if (team == null)
                return false;

            TroopType troopType;
            List<Person> members = TroopTeamService.MatchMembers(team, TargetCity.freePersons,
                ActiveTroopTypes(), out troopType);
            if (members == null || members.Count == 0)
                return false;

            personList.Clear();
            personList.AddRange(members);

            if (troopType != null)
            {
                if (troopType.isLand)
                {
                    int idx = ActivedLandTroopTypes.FindIndex(x => x == troopType);
                    if (idx >= 0) CurSelectLandTrropTypeIndex = idx;
                }
                else
                {
                    int idx = ActivedWaterTroopTypes.FindIndex(x => x == troopType);
                    if (idx >= 0) CurSelectWaterTrropTypeIndex = idx;
                }
            }

            UpdateJobValue();
            return true;
        }

        /// <summary>最近一次保存的结果（界面据此提示"已新增 / 已更新"）。</summary>
        public TroopTeamSaveResult lastSaveResult = TroopTeamSaveResult.Failed;

        /// <summary>
        /// 保存当前编队（界面"新增 / 保存"都走这里）：
        ///   ① 已有**同名**队伍 → 更新它的信息；
        ///   ② 没有同名、但有**同样内容**的队伍（同兵种 + 同一批武将 / 同一组特技）→ 更新那一条并保留其名字；
        ///   ③ 都没有 → 新增。
        /// 之后刷新面板并选中被保存的那一条；结果见 <see cref="lastSaveResult"/>。
        /// </summary>
        public TroopTeam AddCurrentAsTeam(string name = null)
        {
            lastSaveResult = TroopTeamSaveResult.Failed;
            if (personList.Count == 0)
                return null;

            TroopTeam team = TroopTeamService.CaptureFrom(personList, CurrentTroopType(), name);
            TroopTeamSaveResult result;
            int index = CustomTroopTeams.SaveTeam(team, out result);
            lastSaveResult = result;
            if (index < 0)
                return null;

            RefreshTeamCandidates();

            // 注意：面板排序（可用优先）与队伍库顺序不同，选中项要按名字重新定位
            TroopTeam saved = CustomTroopTeams.Get(index);
            selectedTeamIndex = FindTeamIndex(saved != null ? saved.name : team.name);
            return saved != null ? saved : team;
        }

        /// <summary>
        /// 快捷保存当前编队（出征界面 bg/save 用）：已存在**完全相同的武将组合**时不再重复保存。
        /// 队伍按武将 ID 保存（<see cref="TroopTeamService.CaptureFrom"/> → memberPersonIds）。
        /// </summary>
        /// <param name="created">输出：true = 新建了一支队伍，false = 命中了已有的同组合队伍</param>
        /// <returns>命中的队伍；编队为空 / 超上限时返回 null</returns>
        public TroopTeam QuickSaveCurrentTeam(out bool created)
        {
            created = false;
            if (personList.Count == 0)
                return null;

            // 去重：已有相同武将组合的队伍就直接用它，不再新增
            TroopTeam exist = FindTeamWithSameMembers();
            if (exist != null)
            {
                selectedTeamIndex = FindTeamIndex(exist.name);
                return exist;
            }

            TroopTeam team = AddCurrentAsTeam();
            created = team != null;
            return team;
        }

        /// <summary>
        /// 按武将 ID 组合（与顺序无关）找一支已存在的队伍（只查"我的队伍"），没有返回 null。
        /// </summary>
        public TroopTeam FindTeamWithSameMembers()
        {
            if (personList.Count == 0)
                return null;

            for (int i = 0; i < CustomTroopTeams.teams.Count; i++)
            {
                TroopTeam team = CustomTroopTeams.teams[i];
                if (IsSameMembers(team, personList))
                    return team;
            }
            return null;
        }

        /// <summary>队伍的固定武将与给定编队是否为同一组人（只比 id，与顺序无关）。</summary>
        private static bool IsSameMembers(TroopTeam team, List<Person> members)
        {
            if (team == null || members == null)
                return false;

            int[] ids = team.FixedMemberIds;
            if (ids.Length != members.Count)
                return false;

            for (int i = 0; i < members.Count; i++)
            {
                Person person = members[i];
                int id = person != null ? person.Id : 0;
                bool find = false;
                for (int j = 0; j < ids.Length; j++)
                {
                    if (ids[j] == id)
                    {
                        find = true;
                        break;
                    }
                }
                if (!find)
                    return false;
            }
            return true;
        }

        /// <summary>保存：把当前编队覆盖到选中的队伍（选中的是推荐模板时 = 另存为同名"我的队伍"）。</summary>
        public bool SaveCurrentToSelected()
        {
            TroopTeamCandidate sel = SelectedTeamCandidate;
            if (sel == null || sel.team == null)
                return AddCurrentAsTeam() != null;          // 没选中的按"新增"处理
            return AddCurrentAsTeam(sel.name) != null;
        }

        /// <summary>删除：删掉选中的"我的队伍"（推荐模板只读，删不了）。</summary>
        public bool DeleteSelectedTeam()
        {
            TroopTeamCandidate sel = SelectedTeamCandidate;
            if (sel == null || !sel.custom || sel.team == null)
                return false;

            bool ok = CustomTroopTeams.Remove(sel.team.name);
            if (ok)
            {
                RefreshTeamCandidates();
                selectedTeamIndex = -1;
            }
            return ok;
        }

        /// <summary>在候选列表里按名字找下标（找不到 -1）。</summary>
        public int FindTeamIndex(string name)
        {
            if (string.IsNullOrEmpty(name))
                return -1;
            for (int i = 0; i < teamCandidates.Count; i++)
            {
                if (teamCandidates[i] != null && teamCandidates[i].team != null
                    && teamCandidates[i].team.name == name)
                    return i;
            }
            return -1;
        }

        public void AutoMakeBuildTroop()
        {
            personList.Clear();
            Scenario scenario = Scenario.Cur;
            BuildingType buildingType = scenario.GetObject<BuildingType>(31);
            Person[] people = ForceAI.CounsellorRecommendBuild(TargetCity.freePersons, buildingType);
            if (people == null || people.Length == 0)
                return;
            for (int i = 0; i < people.Length; i++)
            {
                Person person = people[i];
                if (person == null) continue;
                personList.Add(person);
            }

            // 剑兵走主动选择口径，清掉上一次预览可能残留的兵装覆盖
            ApplyLandTypeByChoice(scenario.GetObject<TroopType>(1));
            ApplyWaterTypeByChoice(ActivedWaterTroopTypes[CurSelectWaterTrropTypeIndex]);
            CurSelectLandTrropTypeIndex = 0;

            TargetTroop.Leader = personList[0];

            if (personList.Count > 1) TargetTroop.Member1 = personList[1];
            if (personList.Count > 2) TargetTroop.Member2 = personList[2];

            TargetTroop.CalculateMaxTroops(scenario);
            TargetTroop.CalculateAttribute(scenario);

            SetTroops(3000);

            // 【经济守恒 · 修复"编制建设部队可无中生有金钱"】
            // 旧实现无条件写 1000，与城内实际资金脱钩：
            //   · 城内不足 1000 时，DoJob 的裸减法会把 city.gold 扣成负数；
            //   · City.AddGold（City.cs:1030-1039）在下次结算（月度支出 / 回城结算）时
            //     会把负数夹成 0 —— 欠账被凭空抹掉；
            //   · 部队回城时 EnterCity → AddGold(gold) 再把 1000 加回来，差额就成了净增。
            // 这里先按城内资金夹取，保证"编成即扣、扣多少带多少"。
            TargetTroop.gold = Math.Max(0, Math.Min(1000, TargetCity.gold));
        }


        public void SetTroops(int num)
        {
            // 【上限收口】num 的调用方有两类：传 TargetTroop.MaxTroops 的（自动编队 / 换兵种），
            // 以及传固定值的（AutoMakeBuildTroop 传 3000）。后者在主将带兵上限低于该固定值时
            // 会直接把部队写成超编，所以这里统一再与 MaxTroops 取一次 min。
            // MaxTroops 尚未计算（<=0）时不夹，保持旧行为。
            int maxTroopNum = num;
            if (TargetTroop.MaxTroops > 0)
                maxTroopNum = Math.Min(maxTroopNum, TargetTroop.MaxTroops);
            maxTroopNum = Math.Min(maxTroopNum, TargetCity.troops);
            maxTroopNum = TargetCity.itemStore.CheckCostMin(TargetTroop.LandCostItems, maxTroopNum);
            maxTroopNum = TargetCity.itemStore.CheckCostMin(TargetTroop.WaterCostItems, maxTroopNum);
            int wonderFood = (int)(maxTroopNum * Scenario.Cur.Variables.baseFoodCostInTroop * 20);
            int food = Math.Min(wonderFood, TargetCity.food);

            TargetTroop.troops = maxTroopNum;
            TargetTroop.food = food;
        }

        /// <summary>
        /// 该兵种当前能否由**已上阵的武将**组建。
        ///
        /// 【特殊兵的判定口径】<c>validItemId != 0</c> 的兵种必须有上阵武将持有该道具。
        /// 不能只看"城里空闲武将列表里有人持有"——那样玩家把道具武将留在城里、
        /// 派另外三人出征，也能编出特殊兵，与"持有道具才能编成"的设定不符。
        ///
        /// 【科技】<c>validTechId</c> 在 <see cref="TroopType.CheckActivTroopTypeList"/>
        /// 构建候选列表时已过滤一次，这里再判一次，防"界面打开后势力科技变化 / 兵种被外部改选"。
        /// </summary>
        /// <param name="troopType">待判定的兵种</param>
        /// <returns>可组建返回 true</returns>
        public bool IsTroopTypeUsable(TroopType troopType)
        {
            // 统一口径：科技（势力）+ 特殊兵道具（已上阵武将）
            return TroopTypeResolver.IsUsable(
                TargetCity != null ? TargetCity.BelongForce : null,
                personList,
                troopType);
        }

        /// <summary>
        /// 应用**玩家主动选择**的陆战兵种。
        ///
        /// 【为什么不能只赋值】「骑战」这类兵种替换特技会在 Troop 上留下
        /// <c>originLandTroopTypeId</c> 与兵装消耗覆盖。玩家后来主动改选骑兵时，
        /// 若不清掉这两项，属性重算的"恢复分支"会把这支骑兵仍当成"剑兵变的"，
        /// 继续沿用剑兵的免兵装口径（玩家选骑兵却不用马）。
        /// 清掉后由 <see cref="Troop.CalculateAttribute"/> 按新兵种重新判定：
        /// 选剑兵 → 特技再换回骑兵（免兵装）；选骑兵 → 特技不命中，按骑兵正常耗马。
        /// </summary>
        /// <param name="troopType">玩家选择的兵种</param>
        void ApplyLandTypeByChoice(TroopType troopType)
        {
            TargetTroop.LandTroopType = troopType;
            TargetTroop.originLandTroopTypeId = 0;
            TargetTroop.landCostItemsOverride = null;
            TargetTroop.landCostItemsOverrideTargetId = 0;
        }

        /// <summary>应用玩家主动选择的水战兵种，语义同 <see cref="ApplyLandTypeByChoice"/></summary>
        /// <param name="troopType">玩家选择的兵种</param>
        void ApplyWaterTypeByChoice(TroopType troopType)
        {
            TargetTroop.WaterTroopType = troopType;
            TargetTroop.originWaterTroopTypeId = 0;
            TargetTroop.waterCostItemsOverride = null;
            TargetTroop.waterCostItemsOverrideTargetId = 0;
        }

        public void SetWaterType(TroopType troopType)
        {
            if (TargetTroop == null)
                return;
            if (troopType == null)
                return;
            if (TargetTroop.Leader == null)
            {
                Sango.Log.Info($"{TargetCity?.Name} 出征：尚未指定主将，暂不切换水上兵种");
                return;
            }
            // 特殊兵兜底：界面已置灰，这里防"自动编队 / 快捷键 / 外部调用"绕过
            if (!IsTroopTypeUsable(troopType))
            {
                Sango.Log.Info($"{TargetCity?.Name} 出征：水上兵种 {troopType?.Name} 当前不可组建"
                    + "（上阵武将未持有对应道具或科技不满足）");
                return;
            }

            ApplyWaterTypeByChoice(troopType);
            if (personList.Count <= 0)
                return;

            TargetTroop.CalculateAttribute(Scenario.Cur);
            SetTroops(TargetTroop.MaxTroops);
        }

        public void SetLandType(TroopType troopType)
        {
            if (TargetTroop == null)
                return;
            if (troopType == null)
                return;
            if (TargetTroop.Leader == null)
            {
                Sango.Log.Info($"{TargetCity?.Name} 出征：尚未指定主将，暂不切换陆上兵种");
                return;
            }
            // 特殊兵兜底：同上，界面置灰之外还要挡自动编队等入口
            if (!IsTroopTypeUsable(troopType))
            {
                Sango.Log.Info($"{TargetCity?.Name} 出征：陆上兵种 {troopType?.Name} 当前不可组建"
                    + "（上阵武将未持有对应道具或科技不满足）");
                return;
            }

            ApplyLandTypeByChoice(troopType);
            if (personList.Count <= 0)
                return;

            TargetTroop.CalculateAttribute(Scenario.Cur);
            SetTroops(TargetTroop.MaxTroops);
        }
    }
}
