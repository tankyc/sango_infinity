/*
 * 文件名：EventSlotResolver.cs
 * 描述：角色槽解析器——把 EventActorSlot 的声明解析成实际的游戏对象
 * 创建日期：2026-09-25
 * 最后修改：2026-09-25
 */

using System.Collections.Generic;

namespace Sango.Core.Event
{
    /// <summary>
    /// 角色槽解析器。
    ///
    /// 职责：按 <see cref="EventActorSlot"/> 声明的 Source / SourceArg / Filters，
    /// 从当前剧本里把一个具体对象找出来，绑进 <see cref="EventContext"/>。
    ///
    /// 【确定性】同一次触发的解析结果必须可复现：
    ///   · 随机来源用 GameRandom，但结果一旦绑定就不再重抽；
    ///   · 解析顺序为"声明顺序"，前一个槽的结果可以被后一个槽引用（如 TroopOfPerson 引用武将槽）。
    ///
    /// 【失败策略】任何 Optional=false 的槽解析失败 → 整个事件放弃触发
    /// （不改世界状态、不计触发次数），这是安全的退化方向。
    /// </summary>
    public static class EventSlotResolver
    {
        /// <summary>
        /// 校验一个槽位声明是否配置完整（不涉及世界状态，编辑器与运行时都用）。
        /// </summary>
        /// <param name="slot">槽位声明</param>
        /// <param name="reason">不完整时的中文原因</param>
        /// <returns>是否配置完整</returns>
        public static bool Validate(EventActorSlot slot, out string reason)
        {
            reason = null;

            if (slot == null)
            {
                reason = "槽位声明为空";
                return false;
            }

            if (string.IsNullOrEmpty(slot.Key))
            {
                reason = "槽位缺少 Key";
                return false;
            }

            if (slot.Type != EventSlotType.Cell && slot.Alternatives != null && slot.Alternatives.Count > 0)
            {
                // 备选列表非空时不会走主来源。主来源的默认 Fixed 不应拦截有效备选。
                for (int i = 0; i < slot.Alternatives.Count; i++)
                {
                    var alt = slot.Alternatives[i];
                    if (alt == null) continue;
                    if (alt.Source != EventSlotSource.Fixed ||
                        (slot.Type != EventSlotType.Troop && !string.IsNullOrEmpty(alt.SourceArg))) return true;
                }
                reason = $"槽位 {slot.Key} 缺少可用的备选来源";
                return false;
            }

            if (slot.Type == EventSlotType.Troop && slot.Source == EventSlotSource.Fixed)
            {
                reason = $"部队槽 {slot.Key} 不能用 Fixed 绑定：部队是运行时对象，Id 每局都会变，请改用 TroopOfPerson / ForceBestTroop / NeighborTroop / EventEntity";
                return false;
            }

            if (slot.Source == EventSlotSource.Fixed && string.IsNullOrEmpty(slot.SourceArg))
            {
                reason = $"槽位 {slot.Key} 的 Source 为 Fixed 但没有 SourceArg（对象 Id）";
                return false;
            }

            return true;
        }

        /// <summary>
        /// 解析全部槽位并绑定到上下文。
        /// </summary>
        /// <param name="definition">事件定义</param>
        /// <param name="context">运行时上下文（结果写入其 database 与 boundSlots）</param>
        /// <returns>true = 所有必需槽位都绑定成功；false = 有必需槽位失败（事件应放弃）</returns>
        public static bool ResolveAll(EventDefinition definition, EventContext context)
            => ResolveAll(definition, context, null);

        internal static bool ResolveAll(EventDefinition definition, EventContext context, List<BoundSlotRef> inherited)
        {
            if (definition == null || context == null) return false;
            if (definition.Slots == null || definition.Slots.Count == 0) return true;

            for (int i = 0; i < definition.Slots.Count; i++)
            {
                EventActorSlot slot = definition.Slots[i];
                if (slot == null || string.IsNullOrEmpty(slot.Key)) continue;

                // 继承失败的同名同类型槽位不可重新抽取其他对象。派生槽位仍按定义顺序求值。
                if (inherited != null && WasScheduled(slot, inherited))
                {
                    if (MatchType(context.GetSlot(slot.Key), slot.Type) || slot.Optional) continue;
                    context.slotFailReason = $"继承槽位 {slot.Key} 的对象已失效";
                    return false;
                }

                if (!Validate(slot, out string invalidReason))
                {
                    Log.Error($"事件 {definition} 的槽位配置非法：{invalidReason}");
                    if (!slot.Optional)
                    {
                        context.slotFailReason = invalidReason;
                        return false;
                    }
                    continue;
                }

                // Cell 槽位走独立通道：Cell 不继承 SangoObject，塞不进普通槽位字典。
                // 这是"多实体 / 格子注入"改造的一部分，供建筑选址、火攻落点、地形改写使用。
                if (slot.Type == EventSlotType.Cell)
                {
                    Cell cell = ResolveCell(slot, context);
                    if (cell == null)
                    {
                        string cellReason = $"格子槽位 {slot.Key} 解析失败（来源 {slot.Source}）";
                        if (slot.Optional)
                        {
                            Log.Warning($"事件 {definition} 的{cellReason}（可选槽位，置空继续）");
                            continue;
                        }

                        context.slotFailReason = cellReason;
                        Log.Info($"事件 {definition} 的{cellReason}，放弃本次触发");
                        return false;
                    }

                    context.BindCellSlot(slot.Key, cell);
                    continue;
                }

                SangoObject resolved = Resolve(slot, context);
                if (resolved == null)
                {
                    string reason = $"槽位 {slot} 解析失败";
                    if (slot.Optional)
                    {
                        // 可选槽位允许为空：后续引用它的指令 / 效果会跳过
                        Log.Warning($"事件 {definition} 的{reason}（可选槽位，置空继续）");
                        continue;
                    }

                    context.slotFailReason = reason;
                    Log.Info($"事件 {definition} 的{reason}，放弃本次触发");
                    return false;
                }

                context.BindSlot(slot.Key, slot.Type, resolved);
            }

            return true;
        }

        static bool WasScheduled(EventActorSlot slot, List<BoundSlotRef> bindings)
        {
            for (int i = 0; i < bindings.Count; i++)
                if (bindings[i].Key == slot.Key && bindings[i].Type == slot.Type) return true;
            return false;
        }

        /// <summary>
        /// 解析单个槽位（不做 Optional 处理，由 ResolveAll 统一决定失败策略）。
        /// </summary>
        /// <param name="slot">槽位声明</param>
        /// <param name="context">运行时上下文</param>
        /// <returns>解析到的对象；失败返回 null</returns>
        public static SangoObject Resolve(EventActorSlot slot, EventContext context)
        {
            if (slot == null) return null;

            // 备选来源：按顺序尝试，第一个成功的即采用
            if (slot.Alternatives != null && slot.Alternatives.Count > 0)
            {
                for (int i = 0; i < slot.Alternatives.Count; i++)
                {
                    EventSlotAlternative alt = slot.Alternatives[i];
                    if (alt == null) continue;
                    SangoObject result = ResolveBySource(slot, alt.Source, alt.SourceArg, alt.ScopeSlot, alt.Filters, context);
                    if (result != null) return result;
                }
                return null;
            }

            return ResolveBySource(slot, slot.Source, slot.SourceArg, slot.ScopeSlot, slot.Filters, context);
        }

        /// <summary>
        /// 按具体来源解析。
        /// </summary>
        /// <param name="slot">槽位声明（取 Type）</param>
        /// <param name="source">来源</param>
        /// <param name="sourceArg">来源参数</param>
        /// <param name="scopeSlot">作用域槽位</param>
        /// <param name="filters">筛选条件</param>
        /// <param name="context">运行时上下文</param>
        /// <returns>解析到的对象；失败返回 null</returns>
        static SangoObject ResolveBySource(EventActorSlot slot, EventSlotSource source, string sourceArg, string scopeSlot,
            EventSlotFilter filters, EventContext context)
        {
            Scenario scenario = Scenario.Cur;
            if (scenario == null) return null;

            switch (source)
            {
                case EventSlotSource.Fixed:
                    {
                        if (slot.Type == EventSlotType.Troop) return null;
                        if (!int.TryParse(sourceArg, out int id))
                        {
                            Log.Warning($"槽位 {slot.Key} 的 SourceArg \"{sourceArg}\" 不是合法 Id");
                            return null;
                        }
                        return EventConditionEvaluator.ResolveObject(scenario, slot.Type, id);
                    }

                case EventSlotSource.EventEntity:
                    // hook 注入的实体：类型必须匹配，否则视为解析失败
                    if (context == null || context.eventEntity == null) return null;
                    return MatchType(context.eventEntity, slot.Type) ? context.eventEntity : null;

                // ---- 多实体注入：索引 1/2/3 分别对应 hook 的第 2/3/4 个参数 ----
                case EventSlotSource.EventEntity2:
                    return MatchEventEntity(context, 1, slot);

                case EventSlotSource.EventEntity3:
                    return MatchEventEntity(context, 2, slot);

                case EventSlotSource.EventEntity4:
                    return MatchEventEntity(context, 3, slot);

                case EventSlotSource.PlayerForce:
                    return FindPlayerForce(scenario);

                case EventSlotSource.ForceGovernor:
                    {
                        Force force = ResolveScopeForce(sourceArg, scopeSlot, context, slot);
                        return force != null ? force.mGovernor : null;
                    }

                case EventSlotSource.ForceCounsellor:
                    {
                        Force force = ResolveScopeForce(sourceArg, scopeSlot, context, slot);
                        return force != null ? force.mCounsellor : null;
                    }

                case EventSlotSource.ForceBestPerson:
                    {
                        Force force = ResolveScopeForce(sourceArg, scopeSlot, context, slot);
                        return FindBestPerson(force, sourceArg, filters, context);
                    }

                case EventSlotSource.ForceRandomPerson:
                    {
                        Force force = ResolveScopeForce(sourceArg, scopeSlot, context, slot);
                        return FindRandomPerson(force, filters, context);
                    }

                case EventSlotSource.CityGovernor:
                    {
                        City city = ResolveScopeCity(sourceArg, scopeSlot, context, slot);
                        return city != null ? city.Leader : null;
                    }

                case EventSlotSource.CityRandomPerson:
                    {
                        City city = ResolveScopeCity(sourceArg, scopeSlot, context, slot);
                        return FindRandomPersonInCity(city, filters, context);
                    }

                case EventSlotSource.PlayerMainCity:
                    {
                        Force force = FindPlayerForce(scenario);
                        return force != null ? force.CapitalCity : null;
                    }

                case EventSlotSource.TroopOfPerson:
                    {
                        Person person = context != null ? context.GetSlot<Person>(sourceArg) : null;
                        return person != null ? FindTroopOfPerson(scenario, person) : null;
                    }

                case EventSlotSource.ForceBestTroop:
                    {
                        Force force = ResolveScopeForce(sourceArg, scopeSlot, context, slot);
                        return FindBestTroop(scenario, force);
                    }

                case EventSlotSource.DerivedOfSlot:
                    return ResolveDerived(sourceArg, context);

                default:
                    // NeighborForce / NeighborCity / NeighborTroop / ScenarioVariable 属于 Phase 2，
                    // 这里明确报错而不是静默返回 null，避免"事件没触发却查不出原因"
                    Log.Warning($"槽位 {slot.Key} 使用了尚未实现的来源：{source}");
                    return null;
            }
        }

        #region 各来源的实现

        /// <summary>
        /// 按索引取 hook 注入的实体并做类型匹配。
        /// </summary>
        /// <param name="context">运行时上下文</param>
        /// <param name="index">实体序号（0-based，0 = 第一个）</param>
        /// <param name="slot">槽位声明（取 Type）</param>
        /// <returns>类型匹配的实体；无则 null</returns>
        static SangoObject MatchEventEntity(EventContext context, int index, EventActorSlot slot)
        {
            SangoObject entity = context != null ? context.GetEventEntity(index) : null;
            if (entity == null) return null;
            return MatchType(entity, slot.Type) ? entity : null;
        }

        /// <summary>
        /// 解析一个格子槽位（Type = Cell）。
        ///
        /// 支持的来源只有两种：
        ///   · EventCell     —— hook 直接注入的格子（建造、火攻、地形类 hook）；
        ///   · DerivedOfSlot —— 从已绑定的槽位对象上取格子（部队取 cell，城市 / 建筑取 CenterCell）。
        ///
        /// 其余来源对"格子"没有定义，这里明确告警而不是静默返回 null——
        /// 与 ResolveBySource 的 default 分支同一态度：宁可日志吵，也不要"事件不触发却查不出原因"。
        /// </summary>
        /// <param name="slot">槽位声明</param>
        /// <param name="context">运行时上下文</param>
        /// <returns>格子；失败返回 null</returns>
        static Cell ResolveCell(EventActorSlot slot, EventContext context)
        {
            if (slot == null || context == null) return null;

            switch (slot.Source)
            {
                case EventSlotSource.EventCell:
                    return context.eventCell;

                case EventSlotSource.DerivedOfSlot:
                    return GetCellOfObject(ResolveDerived(slot.SourceArg, context));

                default:
                    Log.Warning($"格子槽位 {slot.Key} 不支持来源 {slot.Source}（可用 EventCell / DerivedOfSlot）");
                    return null;
            }
        }

        /// <summary>
        /// 取一个游戏对象所在的格子。
        /// 部队取自身所在格；城市与建筑取中心格；其余对象没有"所处格子"的概念，返回 null。
        /// </summary>
        /// <param name="obj">游戏对象</param>
        /// <returns>格子；无则 null</returns>
        static Cell GetCellOfObject(SangoObject obj)
        {
            if (obj == null) return null;

            // 顺序不能颠倒：City 继承 BuildingBase，先判 City 更直观，也不影响结果
            if (obj is Troop troop) return troop.cell;
            if (obj is City city) return city.CenterCell;
            if (obj is Building building) return building.CenterCell;
            return null;
        }

        /// <summary>找玩家操作的势力（可能有多家，取第一个）</summary>
        /// <param name="scenario">剧本</param>
        /// <returns>玩家势力；没有返回 null</returns>
        static Force FindPlayerForce(Scenario scenario)
        {
            if (scenario.forceSet == null) return null;
            for (int i = 0; i < scenario.forceSet.Count; i++)
            {
                Force force = scenario.forceSet[i];
                if (force != null && force.IsPlayer) return force;
            }
            return null;
        }

        /// <summary>
        /// 解析来源指向的势力：scopeSlot 优先（引用别的槽），否则用 sourceArg 当势力 Id。
        /// </summary>
        /// <param name="sourceArg">势力 Id 字符串</param>
        /// <param name="scopeSlot">作用域槽位 Key</param>
        /// <param name="context">上下文</param>
        /// <param name="slot">当前槽位（仅用于日志）</param>
        /// <returns>势力；失败返回 null</returns>
        static Force ResolveScopeForce(string sourceArg, string scopeSlot, EventContext context, EventActorSlot slot)
        {
            if (!string.IsNullOrEmpty(scopeSlot) && context != null)
            {
                Force fromSlot = context.GetSlot<Force>(scopeSlot);
                if (fromSlot != null) return fromSlot;
            }

            if (!string.IsNullOrEmpty(sourceArg) && int.TryParse(sourceArg, out int forceId))
                return Scenario.Cur.forceSet != null ? Scenario.Cur.forceSet.Get(forceId) : null;

            Log.Warning($"槽位 {slot.Key} 无法确定所属势力（ScopeSlot={scopeSlot}, SourceArg={sourceArg}）");
            return null;
        }

        /// <summary>解析来源指向的城市</summary>
        /// <param name="sourceArg">城市 Id 字符串</param>
        /// <param name="scopeSlot">作用域槽位 Key</param>
        /// <param name="context">上下文</param>
        /// <param name="slot">当前槽位（仅用于日志）</param>
        /// <returns>城市；失败返回 null</returns>
        static City ResolveScopeCity(string sourceArg, string scopeSlot, EventContext context, EventActorSlot slot)
        {
            if (!string.IsNullOrEmpty(scopeSlot) && context != null)
            {
                City fromSlot = context.GetSlot<City>(scopeSlot);
                if (fromSlot != null) return fromSlot;
            }

            if (!string.IsNullOrEmpty(sourceArg) && int.TryParse(sourceArg, out int cityId))
                return Scenario.Cur.citySet != null ? Scenario.Cur.citySet.Get(cityId) : null;

            Log.Warning($"槽位 {slot.Key} 无法确定所属城市（ScopeSlot={scopeSlot}, SourceArg={sourceArg}）");
            return null;
        }

        // 按原 Force.ForEachPerson 的全局顺序单趟选择，平分时保留第一个。
        static Person FindBestPerson(Force force, string attributeName, EventSlotFilter filters, EventContext context)
        {
            var persons = Scenario.Cur?.personSet;
            if (force == null || persons == null) return null;
            if (string.IsNullOrEmpty(attributeName)) attributeName = "Intelligence";
            var readAttribute = AttributeReader(attributeName);
            Person best = null;
            int bestValue = int.MinValue;
            for (int i = 0; i < persons.Count; i++)
            {
                Person person = persons[i];
                if (person == null || !person.IsAlive || person.BelongForce != force ||
                    !PassFilters(person, filters, context)) continue;
                int value = readAttribute != null ? readAttribute(person) : ReadOtherAttribute(person, attributeName);
                if (best == null || value > bestValue)
                {
                    best = person;
                    bestValue = value;
                }
            }
            return best;
        }

        /// <summary>读武将属性值（走公共属性，符合项目规则）</summary>
        /// <param name="person">武将</param>
        /// <param name="attributeName">属性名：Command / Strength / Intelligence / Politics / Glamour</param>
        /// <returns>属性值；读不到返回 0</returns>
        public static int ToAttributeValue(Person person, string attributeName)
        {
            if (person == null || string.IsNullOrEmpty(attributeName)) return 0;
            var read = AttributeReader(attributeName);
            return read != null ? read(person) : ReadOtherAttribute(person, attributeName);
        }

        static System.Func<Person, int> AttributeReader(string name)
        {
            switch (name)
            {
                case nameof(Person.Command): return p => p.Command;
                case nameof(Person.Strength): return p => p.Strength;
                case nameof(Person.Intelligence): return p => p.Intelligence;
                case nameof(Person.Politics): return p => p.Politics;
                case nameof(Person.Glamour): return p => p.Glamour;
                case nameof(Person.loyalty): return p => p.loyalty;
                default: return null;
            }
        }

        static int ReadOtherAttribute(Person person, string attributeName)
        {
            object value = EventValue.GetObjectField(person, attributeName);
            return value is int i ? i : 0;
        }

        // 每线程缓存一份空缓冲。借出时摘下，属性求值重入也不会清空外层名单。
        sealed class PersonCandidates
        {
            [System.ThreadStatic] static PersonCandidates spare;
            public readonly List<Person> ordered = new List<Person>();
            public readonly HashSet<Person> seen = new HashSet<Person>();

            public static PersonCandidates Rent()
            {
                var buffer = spare ?? new PersonCandidates();
                spare = null;
                return buffer;
            }

            public void Release()
            {
                if (ordered.Capacity > 4096 || seen.Count > 4096) return;
                ordered.Clear();
                seen.Clear();
                spare = this;
            }

            public Person Pick() => ordered.Count == 0 ? null : ordered[GameRandom.Range(0, ordered.Count)];
        }

        static Person FindRandomPerson(Force force, EventSlotFilter filters, EventContext context)
        {
            var persons = Scenario.Cur?.personSet;
            if (force == null || persons == null) return null;
            var candidates = PersonCandidates.Rent();
            try
            {
                for (int i = 0; i < persons.Count; i++)
                {
                    Person p = persons[i];
                    if (p != null && p.IsAlive && p.BelongForce == force && PassFilters(p, filters, context))
                        candidates.ordered.Add(p);
                }
                return candidates.Pick();
            }
            finally { candidates.Release(); }
        }

        static Person FindRandomPersonInCity(City city, EventSlotFilter filters, EventContext context)
        {
            if (city == null) return null;
            var candidates = PersonCandidates.Rent();
            try
            {
                CollectFromList(city.wildPersons, candidates, filters, context);
                CollectFromList(city.freePersons, candidates, filters, context);
                CollectFromList(city.allPersons?.objects, candidates, filters, context);
                return candidates.Pick();
            }
            finally { candidates.Release(); }
        }

        // 集合只判重，抽签用的列表始终按首次通过筛选的顺序排列。
        static void CollectFromList(List<Person> source, PersonCandidates into, EventSlotFilter filters, EventContext context)
        {
            if (source == null) return;
            for (int i = 0; i < source.Count; i++)
            {
                Person person = source[i];
                if (person == null || !into.seen.Add(person)) continue;
                if (PassFilters(person, filters, context)) into.ordered.Add(person);
            }
        }

        /// <summary>找某武将所在的部队（主将或副将）</summary>
        /// <param name="scenario">剧本</param>
        /// <param name="person">武将</param>
        /// <returns>部队；不在任何部队里返回 null</returns>
        public static Troop FindTroopOfPerson(Scenario scenario, Person person)
        {
            if (scenario == null || person == null || scenario.troopsSet == null) return null;

            for (int i = 0; i < scenario.troopsSet.Count; i++)
            {
                Troop troop = scenario.troopsSet[i];
                if (troop == null) continue;
                if (troop.Leader == person || troop.Member1 == person || troop.Member2 == person)
                    return troop;
            }
            return null;
        }

        /// <summary>找势力内兵力最多的部队</summary>
        /// <param name="scenario">剧本</param>
        /// <param name="force">势力</param>
        /// <returns>部队；没有返回 null</returns>
        static Troop FindBestTroop(Scenario scenario, Force force)
        {
            if (scenario == null || force == null || scenario.troopsSet == null) return null;

            Troop best = null;
            for (int i = 0; i < scenario.troopsSet.Count; i++)
            {
                Troop troop = scenario.troopsSet[i];
                if (troop == null || troop.BelongForce != force) continue;
                if (best == null || troop.troops > best.troops) best = troop;
            }
            return best;
        }

        /// <summary>
        /// 由另一槽位派生。SourceArg 形如 "SlotKey.BelongForce"。
        /// </summary>
        /// <param name="sourceArg">派生表达式</param>
        /// <param name="context">上下文</param>
        /// <returns>派生对象；失败返回 null</returns>
        static SangoObject ResolveDerived(string sourceArg, EventContext context)
        {
            if (string.IsNullOrEmpty(sourceArg) || context == null) return null;

            int dot = sourceArg.IndexOf('.');
            if (dot <= 0)
            {
                Log.Warning($"DerivedOfSlot 的 SourceArg \"{sourceArg}\" 格式应为 \"槽位Key.属性名\"");
                return null;
            }

            string slotKey = sourceArg.Substring(0, dot);
            string field = sourceArg.Substring(dot + 1);

            object value = EventValue.GetObjectField(context.GetSlot(slotKey), field);
            return value as SangoObject;
        }

        /// <summary>判断对象是否符合槽位声明的类型</summary>
        /// <param name="obj">对象</param>
        /// <param name="type">期望类型</param>
        /// <returns>是否匹配</returns>
        static bool MatchType(SangoObject obj, EventSlotType type)
        {
            if (obj == null) return false;
            switch (type)
            {
                case EventSlotType.Force: return obj is Force;
                case EventSlotType.Corps: return obj is Corps;
                case EventSlotType.City: return obj is City;
                case EventSlotType.Person: return obj is Person;
                case EventSlotType.Troop: return obj is Troop;
                case EventSlotType.Skill: return obj is SkillInstance;
                case EventSlotType.Building: return obj is Building;
                default: return false;
            }
        }

        public static bool PassFilters(Person person, EventSlotFilter filters)
            => PassFilters(person, filters, null);

        static bool PassFilters(Person person, EventSlotFilter filters, EventContext context)
        {
            if (person == null) return false;
            if (filters == null) return true;

            if (filters.Alive.HasValue && (person.state != (int)PersonStateType.Dead) != filters.Alive.Value)
                return false;

            if (filters.Belong == "InForce" && person.BelongForce == null) return false;
            if (filters.Belong == "InCity" && person.BelongCity == null) return false;
            if (filters.Belong == "Free" && !person.IsWild) return false;

            if (filters.Gender >= 0 && person.sex != filters.Gender) return false;

            if (!string.IsNullOrEmpty(filters.Attribute))
            {
                int value = ToAttributeValue(person, filters.Attribute);
                if (filters.AttributeMin >= 0 && value < filters.AttributeMin) return false;
                if (filters.AttributeMax >= 0 && value > filters.AttributeMax) return false;
            }

            if (filters.LoyaltyMin >= 0 && person.loyalty < filters.LoyaltyMin) return false;
            if (filters.LoyaltyMax >= 0 && person.loyalty > filters.LoyaltyMax) return false;

            if (filters.Free.HasValue && person.IsFree != filters.Free.Value) return false;

            if (filters.ExcludeIds != null && filters.ExcludeIds.Contains(person.Id)) return false;

            if (filters.ExcludeSlotKeys != null)
            {
                for (int i = 0; i < filters.ExcludeSlotKeys.Count; i++)
                    if (context?.GetSlot(filters.ExcludeSlotKeys[i]) == person) return false;
            }

            if (filters.SameForceAsSlot != null && filters.SameForceAsSlot.Count > 0)
            {
                Force force = person.BelongForce;
                if (force == null) return false;
                for (int i = 0; i < filters.SameForceAsSlot.Count; i++)
                {
                    Force expected = context?.GetSlot(filters.SameForceAsSlot[i]) switch
                    {
                        Force f => f,
                        Person p => p.BelongForce,
                        Corps c => c.BelongForce,
                        Troop t => t.BelongForce,
                        BuildingBase b => b.BelongForce,
                        _ => null
                    };
                    if (force != expected) return false;
                }
            }

            if (filters.SkillIdList != null && filters.SkillIdList.Count > 0)
            {
                for (int i = 0; i < filters.SkillIdList.Count; i++)
                {
                    int id = filters.SkillIdList[i];
                    if (id > 0 && person.HasFeature(id)) return true;
                }
                return false;
            }
            return true;
        }

        #endregion
    }
}
