using System.Collections.Generic;

namespace Sango.Core
{
    /// <summary>
    /// 授予 / 没收珍品（宝物与装备）的**统一规则层**。
    ///
    /// 【为什么单独成类】
    ///   授予与没收改的是同一批状态（国库 / 武将背包 / 装备栏 / 宝物 / 特效动作表），
    ///   只是方向相反。玩家侧入口（CityGrantItem）只负责"能不能点、给谁点"，
    ///   数据侧（City.JobGrantItem / City.JobConfiscateItem）只负责扣技巧点与记账，
    ///   两边的规则口径**全部**收口在本类，避免出现"窗口允许、执行失败"这种分叉
    ///   （与 CityReward 的 IsRewardTarget 同思路）。
    ///
    /// 【状态口径】
    ///   一件珍品（<see cref="ItemType.IsRareItem"/>）在同一时刻只可能存在三个位置之一：
    ///     ① 势力国库（<see cref="Force.Treasury"/>）—— 未分配
    ///     ② 武将背包（<see cref="Person.itemStore"/>）—— 已分配
    ///     ③ 武将装备栏 / 宝物（<see cref="Person.EquippedWeapon"/> 等）—— 已分配且已生效
    ///   因为珍品的 storeKind 就是自身 Id（每件唯一），所以"背包里有"与"已装备"是同时成立的：
    ///   装备栏是**视图**，背包是**账本**。授予 / 没收必须同时改这两处，否则会出现
    ///   "卸下来了但背包里还在"这类幽灵道具。
    ///
    /// 【栏位规则】（与 <see cref="ItemType.GetEquipSlot"/> 同一口径）
    ///   · 武器 / 铠甲 / 马匹（含宝物里的宝剑、长柄、暗器、宝弓、名马）→ 装入对应装备栏才生效
    ///   · 其余宝物（书籍 / 玉器 / 珍玩 / 兵符）→ 随身携带，每人限 1 件，授予即生效
    ///   替换时**被换下的旧道具退回国库**（不留在武将背包里），见 <see cref="Grant"/>。
    ///
    /// 【成本与定位】本功能是**装备管理**，不是人事赏罚（2026-10 改版）：
    ///   · 不消耗行动力、不限每回合次数 —— 可以在同一界面连续给多名武将调整装备
    ///   · **不改变忠诚**（授予 / 没收纯属搬运；忠诚只走褒赏 / 出征等原有链路）
    ///   · 每变更**一件**珍品扣技巧点（<see cref="GetTechniqueCost"/>，默认 50，
    ///     剧本设置里的 <see cref="ScenarioVariables.itemChangeTechniqueCost"/> 可调，配 0 = 免费）
    ///   成本判定同样收口在本类：<see cref="CanGrant"/> / <see cref="CanConfiscate"/> 负责拦，
    ///   <see cref="Grant"/> / <see cref="Confiscate"/> 负责扣，两边口径一致。
    /// </summary>
    public static class ItemGrantRules
    {
        #region 拒绝原因（直接给 UI 显示，避免各处自己拼文案）

        /// <summary>校验通过</summary>
        public const string ReasonNone = "";
        /// <summary>道具不是珍品（宝物 / 装备）</summary>
        public const string ReasonNotRare = "只有宝物与装备可以授予 / 没收";
        /// <summary>国库里没有这件珍品</summary>
        public const string ReasonNoTreasuryItem = "国库里没有这件珍品";
        /// <summary>国库已满</summary>
        public const string ReasonTreasuryFull = "国库已满，请先腾出空位";
        /// <summary>对象不是本势力在职武将</summary>
        public const string ReasonNotBelong = "只能授予 / 没收本势力武将的物品";
        /// <summary>对象不在本城（出征在外或已调离）</summary>
        public const string ReasonNotInCity = "只能对本城武将操作";
        /// <summary>该武将身上没有这件珍品</summary>
        public const string ReasonNoPersonItem = "该武将身上没有这件珍品";
        /// <summary>势力技巧点不足（成本见 <see cref="GetTechniqueCost"/>）</summary>
        public const string ReasonNotEnoughTechnique = "技巧点不足，无法完成装备变更";

        #endregion

        #region 势力灭亡 / 投降时的特殊宝物移交

        /// <summary>
        /// "特殊宝物"在本工程 ItemTypes.json 里的 Id：
        /// 66 = 玉玺（宝物 / 玉器），67 = 铜雀（宝物 / 珍玩）。
        /// 对应 Open311 的 ItemType_ImperialSeal / ItemType_BronzePheasant
        /// （判定见 s11_sys_scen_person.cpp:1716-1731 person_lose_special_items）。
        /// </summary>
        public static readonly int[] SpecialItemIds = { 66, 67 };

        /// <summary>
        /// 剥夺并移交"特殊宝物"（玉玺 / 铜雀），对齐 Open311 的
        /// `person_lose_special_items(self, by)`（s11_sys_scen_person.cpp:1716-1731）。
        ///
        /// 【原版语义】遍历该武将随身道具，凡类型是玉玺 / 铜雀的一律转给 <paramref name="to"/>；
        /// <paramref name="to"/> 为空时道具直接消失（原版 `item_disappear`）。
        ///
        /// 【调用点】
        ///   · 势力投降合并：`force_ruin(self, true, by)` 末尾
        ///     `person_lose_special_items(kunshu, dest_kunshu)`（s11_sys_scen_force.cpp:997-1000）——
        ///     投降君主把玉玺 / 铜雀交给受降方君主；
        ///   · 势力彻底灭亡：同函数 `dest_kunshu` 为空 → 道具销毁。
        /// </summary>
        /// <param name="from">被剥夺者（通常是灭亡 / 投降势力的君主）</param>
        /// <param name="to">接收者（受降方君主），为空表示销毁</param>
        /// <returns>实际移交 / 销毁的件数</returns>
        public static int TransferSpecialItems(Person from, Person to)
        {
            if (from == null || from.itemStore == null)
                return 0;

            Scenario scenario = Scenario.Cur;
            if (scenario == null || scenario.CommonData == null)
                return 0;

            // 接收方就是自己时没有搬运的意义（原版也不会出现）
            if (to == from)
                to = null;

            int n = 0;
            for (int i = 0; i < SpecialItemIds.Length; i++)
            {
                ItemType item = scenario.CommonData.ItemTypes.Get(SpecialItemIds[i]);
                if (item == null)
                    continue;

                int has = from.itemStore.GetNumber(item);
                if (has <= 0)
                    continue;

                from.itemStore.Remove(item, has);
                n += has;

                if (to != null)
                    to.itemStore.Add(item, has);

                Sango.Log.Info(to != null
                    ? $"*[宝物]{from.Name} 的{item.Name}移交给 {to.Name}（{has} 件）"
                    : $"*[宝物]{from.Name} 的{item.Name}随势力灭亡消失（{has} 件）");
            }

            if (n > 0)
            {
                from.InitPersonActions();
                if (to != null)
                    to.InitPersonActions();
            }
            return n;
        }

        #endregion

        /// <summary>
        /// 是否为可授予 / 没收的对象。
        ///
        /// 口径（对应决策点 D4：限"在本城"）：
        ///   · 存活、非在野、非俘虏（被俘 / 在野武将不领本势力赏赐）
        ///   · 属于目标城市所属势力
        ///   · 归属城市就是执行操作的城市
        ///   · **未随军出征**（在外的武将 grant 会让忠诚掉/涨发生在战场上，本期不做）
        /// 注意：不要求武将"本回合空闲"——授予 / 没收不占用被操作武将的行动
        /// （该武将当回合仍可内政 / 出征），只消耗势力的行动力。
        /// </summary>
        /// <param name="person">待判定武将</param>
        /// <param name="city">执行操作的城市（即发起势力在本城）</param>
        /// <returns>可以作为授予 / 没收对象返回 true</returns>
        public static bool IsGrantTarget(Person person, City city)
        {
            if (person == null || city == null)
                return false;

            if (!person.IsAlive || person.IsDead || person.IsWild || person.IsPrisoner)
                return false;

            Force force = city.BelongForce;
            if (force == null || person.BelongForce != force)
                return false;

            if (person.BelongCity != city)
                return false;

            // 随军出征 = 不在本城
            if (person.mBelongTroop != null)
                return false;

            return true;
        }

        /// <summary>
        /// 是否为本势力在职武将（不要求"在当前城 / 未出征"）。
        /// 用于跨城没收原持有人：宝物列表要覆盖全势力，原持有人可能在别的城或随军出征。
        /// 在野 / 俘虏 / 死亡一律不算，避免把道具从不可用对象身上取走。
        /// </summary>
        /// <param name="person">待判定武将</param>
        /// <param name="force">势力</param>
        /// <returns>本势力在职武将返回 true</returns>
        public static bool IsForceMember(Person person, Force force)
        {
            if (person == null || force == null)
                return false;
            if (!person.IsAlive || person.IsDead || person.IsWild || person.IsPrisoner)
                return false;
            return person.BelongForce == force;
        }

        /// <summary>
        /// 装备变更的技巧点成本（授予或没收**一件**珍品）。
        /// 口径取自剧本设置 <see cref="ScenarioVariables.itemChangeTechniqueCost"/>，默认 50；
        /// 配 0 = 免费。所有调用方都从这里取值，禁止硬编码（与规则 32 的"数值走配置"一致）。
        /// </summary>
        /// <returns>本次变更需要消耗的技巧点（&gt;= 0）</returns>
        public static int GetTechniqueCost()
        {
            Scenario scenario = Scenario.Cur;
            if (scenario == null || scenario.Variables == null)
                return 50;

            int cost = scenario.Variables.itemChangeTechniqueCost;
            return cost < 0 ? 0 : cost;
        }

        /// <summary>
        /// 势力是否有足够技巧点支付一次装备变更。
        ///
        /// 注意：这里判的是"够不够一次"，UI 侧可以连续操作，每执行一次就重新判一次；
        /// 成本配成 0 时恒为 true（沙盒调试）。
        /// </summary>
        /// <param name="force">势力</param>
        /// <returns>够付返回 true</returns>
        public static bool CanPayTechnique(Force force)
        {
            if (force == null)
                return false;

            return force.TechniquePoint >= GetTechniqueCost();
        }

        /// <summary>
        /// 拼「技巧点不足」的具体文案（需要 / 当前），供窗口红字直接显示。
        /// 比 "技巧点不足" 多给两个数字，玩家能直接判断还差多少。
        /// </summary>
        /// <param name="force">势力</param>
        /// <returns>中文原因文案</returns>
        static string BuildNotEnoughTechniqueReason(Force force)
        {
            int need = GetTechniqueCost();
            int have = force != null ? force.TechniquePoint : 0;
            return $"技巧点不足（需要 {need}，当前 {have}）";
        }

        /// <summary>
        /// 列出国库里当前可授予的珍品（未分配状态）。
        /// 只做归类，不排序；排序由 UI 侧按品级 / 名称处理。
        /// </summary>
        /// <param name="force">势力</param>
        /// <param name="result">结果列表（会先清空）</param>
        public static void GetGrantItemList(Force force, List<ItemType> result)
        {
            if (result == null)
                return;

            result.Clear();
            if (force == null)
                return;

            force.GetTreasuryItems(result, true);
        }

        /// <summary>
        /// 列出该武将身上（装备栏 + 宝物 + 背包账本）所有可被没收的珍品。
        /// 以背包账本为准遍历：装备栏里的道具必然也记账在背包里（见类注释）。
        /// </summary>
        /// <param name="person">武将</param>
        /// <param name="result">结果列表（会先清空）</param>
        public static void GetConfiscatableItems(Person person, List<ItemType> result)
        {
            if (result == null)
                return;

            result.Clear();
            if (person == null || person.itemStore == null)
                return;

            Scenario scenario = Scenario.Cur;
            if (scenario == null || scenario.CommonData == null)
                return;

            foreach (KeyValuePair<int, int> kv in person.itemStore.Items)
            {
                if (kv.Value <= 0)
                    continue;

                ItemType item = scenario.CommonData.ItemTypes.Get(kv.Key);
                if (item != null && item.IsRareItem())
                    result.Add(item);
            }
        }

        /// <summary>
        /// 校验"能否把国库里的这件珍品授予该武将"。
        /// UI 的确认按钮与执行侧共用本方法，避免口径分叉。
        /// </summary>
        /// <param name="city">执行操作的城市</param>
        /// <param name="person">目标武将</param>
        /// <param name="item">待授予珍品</param>
        /// <param name="reason">不通过时的中文原因（通过时为空串）</param>
        /// <returns>可授予返回 true</returns>
        public static bool CanGrant(City city, Person person, ItemType item, out string reason)
        {
            if (item == null || !item.IsRareItem())
            {
                reason = ReasonNotRare;
                return false;
            }

            if (!IsGrantTarget(person, city))
            {
                reason = person != null && city != null && person.BelongCity != city
                    ? ReasonNotInCity : ReasonNotBelong;
                return false;
            }

            Force force = city.BelongForce;
            // 成本：每变更一件扣技巧点（与 Grant 里的扣费同源，避免"UI 允许、执行时扣不起"）
            if (!CanPayTechnique(force))
            {
                reason = BuildNotEnoughTechniqueReason(force);
                return false;
            }

            // 国库里必须真有这件（一件珍品只可能在一个位置，见类注释）
            if (!force.HasTreasury(item))
            {
                reason = ReasonNoTreasuryItem;
                return false;
            }

            reason = ReasonNone;
            return true;
        }

        /// <summary>
        /// 校验"能否从该武将身上没收这件珍品"。
        /// 注意国库容量：没收是**往国库放**，所以国库满时直接拒绝（授予则不受此限，
        /// 因为它是先取出再放回被替换的旧件，净占位不增加）。
        /// 国库容量 v1 暂不设上限（策划案 4.2，<see cref="Force.TreasuryLimit"/> 为 0 即不限），
        /// 此时 <see cref="Force.CanAddTreasury"/> 恒为 true，<see cref="ReasonTreasuryFull"/> 不会触发。
        ///
        /// 【跨城没收】<paramref name="checkInCity"/> = false 时只要求"本势力在职武将"
        /// （<see cref="IsForceMember"/>），不再要求正好站在执行城市。宝库/授予没收界面要
        /// 列出全势力宝物并把外城武将身上的宝物转授他人，需要先从原持有者身上取回，
        /// 因此必须放开城市限制；玩家侧新目标武将仍走默认的"本城"口径。
        /// </summary>
        /// <param name="city">执行操作的城市</param>
        /// <param name="person">目标武将</param>
        /// <param name="item">待没收珍品</param>
        /// <param name="reason">不通过时的中文原因（通过时为空串）</param>
        /// <param name="checkInCity">true = 沿用"本城武将"口径；false = 允许本势力任意城武将</param>
        /// <returns>可没收返回 true</returns>
        public static bool CanConfiscate(City city, Person person, ItemType item, out string reason, bool checkInCity = true)
        {
            if (item == null || !item.IsRareItem())
            {
                reason = ReasonNotRare;
                return false;
            }

            bool validPerson = checkInCity ? IsGrantTarget(person, city)
                : (city != null && person != null && IsForceMember(person, city.BelongForce));
            if (!validPerson)
            {
                reason = person != null && city != null && person.BelongCity != city
                    ? ReasonNotInCity : ReasonNotBelong;
                return false;
            }

            if (!person.HasItem(item.Id))
            {
                reason = ReasonNoPersonItem;
                return false;
            }

            Force force = city.BelongForce;
            if (force == null || !force.CanAddTreasury(1))
            {
                reason = ReasonTreasuryFull;
                return false;
            }

            // 成本：每变更一件扣技巧点（与 Confiscate 里的扣费同源）
            if (!CanPayTechnique(force))
            {
                reason = BuildNotEnoughTechniqueReason(force);
                return false;
            }

            reason = ReasonNone;
            return true;
        }

        /// <summary>
        /// 执行授予：扣技巧点 → 国库取出 → 武将背包记账 → 装入装备栏或宝物（旧件退回国库）→ 重建特效。
        ///
        /// 顺序说明（不能随意调换）：
        ///   ① 先从国库取走待授予道具，再处理被替换的旧件 ——
        ///      这样"国库刚好满"时也能完成替换（取出 1 件刚好腾出旧件的位置）。
        ///   ② 旧件必须先从武将背包移除，再放回国库，避免出现"背包与国库同时有"的重复记账。
        /// </summary>
        /// <param name="city">执行操作的城市</param>
        /// <param name="person">目标武将</param>
        /// <param name="item">待授予珍品</param>
        /// <param name="reason">不通过时的中文原因（通过时为空串）</param>
        /// <returns>被替换下来并已退回国库的旧道具；没有替换则返回 null</returns>
        public static ItemType Grant(City city, Person person, ItemType item, out string reason)
        {
            if (!CanGrant(city, person, item, out reason))
                return null;

            Force force = city.BelongForce;

            // 成本**预扣**：CanGrant 已确认够付，这里用同一口径再断言一次才扣 ——
            // 防止"校验通过 → 执行"之间成本被动态改大（Mod / 剧本变量在事件里被改写），
            // 那样会扣成负数。技巧点在任何情况下都不允许被扣成负值。
            int cost = GetTechniqueCost();
            if (cost > force.TechniquePoint)
            {
                reason = ReasonNotEnoughTechnique;
                return null;
            }

            if (cost > 0)
                force.GainTechniquePoint(-cost);

            force.RemoveTreasury(item, 1);
            person.itemStore.Add(item, 1);

            // 装入对应栏位；被换下的旧件退回国库（决策点 D6）
            ItemType replaced = EquipToSlot(person, item);
            if (replaced != null && replaced != item)
            {
                person.itemStore.Remove(replaced, 1);
                if (force.AddTreasury(replaced, 1) < 0)
                {
                    // 理论上不会发生（刚取出过一件），留日志便于排查异常数据
                    Sango.Log.Warning($"[授予]{person.Name}被替换的{replaced.Name}无法退回国库（{force.Name}国库已满）。");
                }
            }

            person.InitPersonActions();

            // 【授予后通知】一次性消耗品（万寿果等）在这里生效并把自己从背包移除。
            // 必须放在 InitPersonActions 之后：此时道具自带的 Action 才装配完成，
            // 否则订阅者还没创建，事件派发出去没人接。
            GameEvent.OnItemGranted?.Invoke(city, person, item);

            Sango.Log.Info($"@内政@[{force.Name}]<{city.Name}>授予{person.Name}{item.Name}，" +
                           $"消耗技巧点 {cost}（余 {force.TechniquePoint}）" +
                           (replaced != null ? $"，替换下{replaced.Name}已退回国库" : ""));

            reason = ReasonNone;
            return replaced;
        }

        /// <summary>
        /// 执行没收：扣技巧点 → 从装备栏卸下（若是已装备的道具）→ 从背包除名 → 放回国库 → 重建特效。
        /// </summary>
        /// <param name="city">执行操作的城市</param>
        /// <param name="person">目标武将</param>
        /// <param name="item">待没收珍品</param>
        /// <param name="reason">不通过时的中文原因（通过时为空串）</param>
        /// <param name="checkInCity">true = 只没收本城武将；false = 可没收本势力任意城武将</param>
        /// <returns>被没收的珍品；未执行返回 null</returns>
        public static ItemType Confiscate(City city, Person person, ItemType item, out string reason, bool checkInCity = true)
        {
            if (!CanConfiscate(city, person, item, out reason, checkInCity))
                return null;

            Force force = city.BelongForce;

            // ⓪ 成本**预扣**：与 CanConfiscate 同一口径，先断言够付再扣（技巧点不允许扣成负数）
            int cost = GetTechniqueCost();
            if (cost > force.TechniquePoint)
            {
                reason = ReasonNotEnoughTechnique;
                return null;
            }

            if (cost > 0)
                force.GainTechniquePoint(-cost);

            // ① 若正装备在栏位上，先卸下（UnequipXxx 内部会重建特效）
            UnequipFromSlot(person, item);
            // ② 背包除名（装备栏与背包是"视图 / 账本"的关系，必须同时清）
            person.itemStore.Remove(item, 1);
            // ③ 进国库（CanConfiscate 已确认有位）
            force.AddTreasury(item, 1);

            person.InitPersonActions();

            Sango.Log.Info($"@内政@[{force.Name}]<{city.Name}>没收{person.Name}的{item.Name}，" +
                           $"消耗技巧点 {cost}（余 {force.TechniquePoint}）");

            reason = ReasonNone;
            return item;
        }

        /// <summary>
        /// 把珍品装到它该待的位置：装备类与宝物里的武器 / 名马进装备栏，其余宝物进「宝物」格。
        /// </summary>
        /// <param name="person">目标武将</param>
        /// <param name="item">待装珍品</param>
        /// <returns>该栏位上原本的道具（被替换下来）；原本为空返回 null</returns>
        static ItemType EquipToSlot(Person person, ItemType item)
        {
            int slot = item.GetEquipSlot();
            switch ((EquipmentKind)slot)
            {
                case EquipmentKind.Weapon:
                    {
                        ItemType old = person.EquippedWeapon;
                        person.EquipWeapon(item);
                        return old;
                    }
                case EquipmentKind.Armor:
                    {
                        ItemType old = person.EquippedArmor;
                        person.EquipArmor(item);
                        return old;
                    }
                case EquipmentKind.Horse:
                    {
                        ItemType old = person.EquippedHorse;
                        person.EquipHorse(item);
                        return old;
                    }
                default:
                    {
                        // 其余宝物：进「宝物」格，每人 1 件，替换时旧宝退回国库
                        ItemType old = person.EquippedTreasure;
                        person.EquipTreasure(item);
                        return old;
                    }
            }
        }

        /// <summary>
        /// 若该珍品正装在某个栏位上则卸下；不在栏位上时不做任何事（只从背包除名即可）。
        /// </summary>
        /// <param name="person">目标武将</param>
        /// <param name="item">待卸下的珍品</param>
        static void UnequipFromSlot(Person person, ItemType item)
        {
            if (person.EquippedWeapon == item)
            {
                person.UnequipWeapon();
            }
            else if (person.EquippedArmor == item)
            {
                person.UnequipArmor();
            }
            else if (person.EquippedHorse == item)
            {
                person.UnequipHorse();
            }
            else if (person.EquippedTreasure == item)
            {
                person.UnequipTreasure();
            }
        }
    }
}
