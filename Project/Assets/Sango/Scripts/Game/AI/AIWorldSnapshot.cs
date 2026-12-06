/*
 * 文件名：AIWorldSnapshot.cs
 * 描述：AI 世界快照与索引（方案 6.1）。
 *
 * 目的：
 *   消灭 `scenario.troopsSet.Find(...)`、`personSet` 全表扫描等
 *   "每个据点/每支部队都扫一遍世界"的热点，把 O(对象数 × 全表) 降为 O(对象数)。
 *
 * 生命周期：
 *   · 每个大回合在 Scenario.TurnStart 结束后构建一次（Build）；
 *   · 单个势力行动前可调用 RefreshForce 局部刷新该势力的部队/武将切片，
 *     并同步重建这些成员在按城 / 目标 / 在途索引里的登记，
 *     保证本回合新造的部队不会因为快照过期而"凭空消失"；
 *   · 快照只读，任何执行层都不要通过它修改世界。
 *
 * 说明：索引里保存的是对象引用而非副本，查询方仍然要自行判 IsAlive，
 *       这与旧代码的语义保持一致（旧代码同样在遍历时判存活）。
 */

using System.Collections.Generic;

namespace Sango.Core
{
    /// <summary>AI 世界快照：按城市 / 势力 / 军团 / 目标切片的索引。</summary>
    public sealed class AIWorldSnapshot
    {
        /// <summary>当前有效快照（单线程前提）。</summary>
        public static AIWorldSnapshot Current { get; private set; }

        public Scenario Scenario { get; private set; }
        public int Turn { get; private set; }
        /// <summary>版本号：每次重建 +1，供下游判断是否需要重算派生数据。</summary>
        public int Version { get; private set; }

        // ---- 部队索引 ----
        readonly Dictionary<int, List<Troop>> troopsByCity = new Dictionary<int, List<Troop>>();
        readonly Dictionary<int, List<Troop>> troopsByForce = new Dictionary<int, List<Troop>>();
        readonly Dictionary<int, List<Troop>> troopsByCorps = new Dictionary<int, List<Troop>>();
        readonly Dictionary<int, List<Troop>> inTransitByDestCity = new Dictionary<int, List<Troop>>();
        readonly Dictionary<int, List<Troop>> troopsByTargetCity = new Dictionary<int, List<Troop>>();

        // ---- 武将索引 ----
        readonly Dictionary<int, List<Person>> personsByCity = new Dictionary<int, List<Person>>();
        readonly Dictionary<int, List<Person>> personsByForce = new Dictionary<int, List<Person>>();
        readonly Dictionary<int, List<Person>> freePersonsByCity = new Dictionary<int, List<Person>>();

        // ---- 城市 / 建筑索引 ----
        readonly Dictionary<int, List<City>> citiesByForce = new Dictionary<int, List<City>>();
        readonly Dictionary<int, List<Building>> buildingsByCity = new Dictionary<int, List<Building>>();
        readonly Dictionary<int, List<Building>> buildingsByForce = new Dictionary<int, List<Building>>();
        // 中立完工爆炸陷阱：完工后 BelongForce 会被清成 null（见 Building.OnCompleted），
        // 因此不会出现在 buildingsByForce 里。组合技的点火 / 连锁火需要单独索引。
        readonly List<Building> completedNeutralTraps = new List<Building>();

        // 按城索引的登记键：记录对象上一次被登记到的城市 Id。
        // RefreshForce 依靠它精确摘除旧条目，不必为了找旧位置扫描全表。
        readonly Dictionary<int, int> troopCityKey = new Dictionary<int, int>();
        readonly Dictionary<int, int> troopTargetCityKey = new Dictionary<int, int>();
        readonly Dictionary<int, int> troopTransitCityKey = new Dictionary<int, int>();
        readonly Dictionary<int, int> personCityKey = new Dictionary<int, int>();
        readonly Dictionary<int, int> personFreeCityKey = new Dictionary<int, int>();

        // 本回合新发出的运输 / 支援目标（快照构建之后才出现的，属于"实时覆盖层"）
        static readonly HashSet<int> liveTransportDests = new HashSet<int>();

        /// <summary>
        /// 登记"某目标城已有运输 / 支援部队在途"。
        /// 快照按回合构建，而运输队是在回合内的据点调度阶段才创建的，
        /// 因此必须用这个覆盖层补齐"同回合新建"的情况，避免重复发车。
        /// </summary>
        public static void NoteTransportDeployed(int destCityId)
        {
            if (destCityId > 0)
                liveTransportDests.Add(destCityId);
        }

        /// <summary>清空实时覆盖层（每回合构建快照时调用）。</summary>
        static void ClearLiveTransport()
        {
            liveTransportDests.Clear();
        }

        /// <summary>取得当前快照；不存在或回合不符时构建。</summary>
        public static AIWorldSnapshot EnsureCurrent(Scenario scenario)
        {
            if (scenario == null)
                return null;
            if (Current == null || Current.Scenario != scenario || Current.Turn != scenario.TurnCount)
                return Build(scenario);
            return Current;
        }

        /// <summary>强制重建快照。</summary>
        public static AIWorldSnapshot Build(Scenario scenario)
        {
            if (scenario == null)
                return null;

            if (Current == null || Current.Scenario != scenario)
            {
                // 剧本切换 / 读取新档：跨回合保留的规划记忆（目标迟滞、调动冷却）必须清空，
                // 否则旧剧本的实体 Id 会污染新剧本。
                if (Current != null)
                {
                    FrontPlanner.ClearMemory();
                    FrontGraph.Clear();
                    AIThreatMap.Clear();
                    AIDecisionTrace.Clear();
                    ComboPlanner.Clear();
                    CooperationPlanner.Clear();
                    FieldTempoPlanner.Clear();
                    StratagemSelector.Clear();
                    DisplacementPlanner.ResetStats();
                    // 路线缓存如果已经按新剧本同步载入，就不要清掉；只有仍属于旧剧本时才清理。
                    if (RouteCache.CachedScenario != scenario)
                    {
                        ChokepointIndex.Clear();
                        RouteCache.Clear();
                    }
                    PersonnelPlanner.Clear();
                    LogisticsPlanner.Clear();
                    TacticalCoordinator.Reset();
                    // 换剧本后回合号可能从头开始，必须清掉摘要间隔与累计值，否则新剧本长期不输出摘要。
                    AIDiagnostics.ResetForScenario();
                }
                Current = new AIWorldSnapshot();
            }
            AIWorldSnapshot snap = Current;

            using (AIDiagnostics.Measure(AIDiagPhase.Snapshot))
            {
                snap.Scenario = scenario;
                snap.Turn = scenario.TurnCount;
                snap.Version++;
                snap.ClearIndexes();
                snap.RebuildAll();
            }
            return snap;
        }

        /// <summary>
        /// 局部刷新某势力的切片（部队归属在回合中会变化）。
        /// 重建该势力的部队 / 武将 / 城市切片，并同步重建本势力成员的按城索引
        /// （所属城、攻打目标城、运输在途目标城、武将所在城 / 空闲武将）。
        ///
        /// 按城索引按"对象上一次登记的城市"精确摘除旧条目后再登记，只处理本势力成员，
        /// 不做全表清理，因此不会随世界规模退化；重复调用也不会产生重复条目。
        /// 兜底：回合内阵亡 / 离场对象已从 troopsSet 移除、无法反查，其引用由下一回合的
        ///       Build 全量重建清理（消费方按既有约定判 IsAlive）；跨势力转移且同时换城的
        ///       对象同样由下一次 Build 修正（快照本就每回合重建一次）。
        /// </summary>
        public void RefreshForce(Force force)
        {
            if (force == null || Scenario == null)
                return;

            int forceId = force.Id;

            // 按势力切片整体重建（先移除旧列表，避免累积重复）。
            troopsByForce.Remove(forceId);
            personsByForce.Remove(forceId);
            citiesByForce.Remove(forceId);
            // 懒创建：没有成员的势力仍然不留下空列表（与旧行为一致）。
            List<Troop> forceTroops = null;
            List<Person> forcePersons = null;
            List<City> forceCities = null;

            for (int i = 0; i < Scenario.troopsSet.Count; i++)
            {
                Troop troop = Scenario.troopsSet[i];
                if (troop == null || !troop.IsAlive || troop.BelongForce != force)
                    continue;
                if (forceTroops == null)
                    forceTroops = GetOrCreate(troopsByForce, forceId);
                forceTroops.Add(troop);
                // 与 Build 共用同一套按城索引口径：先摘旧键，再按当前状态登记。
                IndexTroopCityViews(troop);
            }

            for (int i = 0; i < Scenario.personSet.Count; i++)
            {
                Person person = Scenario.personSet[i];
                if (person == null || !person.IsAlive || person.BelongForce != force)
                    continue;
                if (forcePersons == null)
                    forcePersons = GetOrCreate(personsByForce, forceId);
                forcePersons.Add(person);
                IndexPersonCityViews(person);
            }

            for (int i = 0; i < Scenario.citySet.Count; i++)
            {
                City city = Scenario.citySet[i];
                if (city == null || !city.IsAlive || city.BelongForce != force)
                    continue;
                if (forceCities == null)
                    forceCities = GetOrCreate(citiesByForce, forceId);
                forceCities.Add(city);
            }

            Version++;
        }

        void ClearIndexes()
        {
            troopsByCity.Clear();
            troopsByForce.Clear();
            troopsByCorps.Clear();
            inTransitByDestCity.Clear();
            troopsByTargetCity.Clear();
            personsByCity.Clear();
            personsByForce.Clear();
            freePersonsByCity.Clear();
            citiesByForce.Clear();
            buildingsByCity.Clear();
            buildingsByForce.Clear();
            completedNeutralTraps.Clear();
            troopCityKey.Clear();
            troopTargetCityKey.Clear();
            troopTransitCityKey.Clear();
            personCityKey.Clear();
            personFreeCityKey.Clear();
            ClearLiveTransport();
        }

        void RebuildAll()
        {
            for (int i = 0; i < Scenario.citySet.Count; i++)
            {
                City city = Scenario.citySet[i];
                if (city == null || !city.IsAlive)
                    continue;
                AddCity(city);
            }

            for (int i = 0; i < Scenario.troopsSet.Count; i++)
            {
                Troop troop = Scenario.troopsSet[i];
                if (troop == null || !troop.IsAlive)
                    continue;
                AddTroop(troop);
            }

            for (int i = 0; i < Scenario.personSet.Count; i++)
            {
                Person person = Scenario.personSet[i];
                if (person == null || !person.IsAlive)
                    continue;
                AddPerson(person);
            }

            for (int i = 0; i < Scenario.buildingSet.Count; i++)
            {
                Building building = Scenario.buildingSet[i];
                if (building == null)
                    continue;
                if (building.BelongCity != null)
                    GetOrCreate(buildingsByCity, building.BelongCity.Id).Add(building);
                if (building.BelongForce != null)
                    GetOrCreate(buildingsByForce, building.BelongForce.Id).Add(building);
                // 完工后中立化的爆炸陷阱（火种 / 火球 / 火船等）单独登记，
                // 供组合技的 Ignite / CrossFire 检索；未完工的陷阱仍归属建造方，不在此列。
                if (building.BelongForce == null && building.isComplate && building.IsAlive)
                {
                    BuildingType type = building.BuildingType;
                    if (type != null && type.IsExplosive)
                        completedNeutralTraps.Add(building);
                }
            }
        }

        void AddCity(City city)
        {
            Force force = city.BelongForce;
            if (force != null)
                GetOrCreate(citiesByForce, force.Id).Add(city);
        }

        void AddTroop(Troop troop)
        {
            Force force = troop.BelongForce;
            if (force != null)
                GetOrCreate(troopsByForce, force.Id).Add(troop);

            Corps corps = troop.BelongCorps;
            if (corps != null)
                GetOrCreate(troopsByCorps, corps.Id).Add(troop);

            IndexTroopCityViews(troop);
        }

        /// <summary>按当前状态登记部队的按城索引（Build 与 RefreshForce 共用）。</summary>
        void IndexTroopCityViews(Troop troop)
        {
            // 先摘掉上一次的登记：回合内部队会换城 / 换任务，直接追加会在旧索引里留下重复条目。
            RemoveTroopCityViews(troop);

            City home = troop.BelongCity;
            if (home != null)
            {
                GetOrCreate(troopsByCity, home.Id).Add(troop);
                troopCityKey[troop.Id] = home.Id;
            }

            // 运输/支援在途：部署意图目标（原版 get_deploy_id(dest, Transport)）
            if ((TroopDeployType)troop.deployType == TroopDeployType.Transport && troop.deployTarget > 0)
            {
                GetOrCreate(inTransitByDestCity, troop.deployTarget).Add(troop);
                troopTransitCityKey[troop.Id] = troop.deployTarget;
            }
            else if (troop.missionType == (int)MissionType.TroopTransformGoodsToCity && troop.missionTarget > 0)
            {
                GetOrCreate(inTransitByDestCity, troop.missionTarget).Add(troop);
                troopTransitCityKey[troop.Id] = troop.missionTarget;
            }

            // 正在攻打的目标城
            if (troop.missionType == (int)MissionType.TroopOccupyCity && troop.missionTarget > 0)
            {
                GetOrCreate(troopsByTargetCity, troop.missionTarget).Add(troop);
                troopTargetCityKey[troop.Id] = troop.missionTarget;
            }
        }

        /// <summary>摘除部队上一次登记的按城索引（依据登记键，不扫描全表）。</summary>
        void RemoveTroopCityViews(Troop troop)
        {
            int id = troop.Id;
            int cityId;
            if (troopCityKey.TryGetValue(id, out cityId))
            {
                RemoveFrom(troopsByCity, cityId, troop);
                troopCityKey.Remove(id);
            }
            if (troopTargetCityKey.TryGetValue(id, out cityId))
            {
                RemoveFrom(troopsByTargetCity, cityId, troop);
                troopTargetCityKey.Remove(id);
            }
            if (troopTransitCityKey.TryGetValue(id, out cityId))
            {
                RemoveFrom(inTransitByDestCity, cityId, troop);
                troopTransitCityKey.Remove(id);
            }
        }

        void AddPerson(Person person)
        {
            Force force = person.BelongForce;
            if (force != null)
                GetOrCreate(personsByForce, force.Id).Add(person);

            IndexPersonCityViews(person);
        }

        /// <summary>按当前状态登记武将的按城索引（Build 与 RefreshForce 共用）。</summary>
        void IndexPersonCityViews(Person person)
        {
            // 同样先摘旧键：武将换城 / 从空闲转为在职时，旧列表里不能留条目。
            RemovePersonCityViews(person);

            City city = person.BelongCity ?? person.CurrentCity;
            if (city == null)
                return;
            GetOrCreate(personsByCity, city.Id).Add(person);
            personCityKey[person.Id] = city.Id;
            if (person.IsFree)
            {
                GetOrCreate(freePersonsByCity, city.Id).Add(person);
                personFreeCityKey[person.Id] = city.Id;
            }
        }

        /// <summary>摘除武将上一次登记的按城索引（依据登记键，不扫描全表）。</summary>
        void RemovePersonCityViews(Person person)
        {
            int id = person.Id;
            int cityId;
            if (personCityKey.TryGetValue(id, out cityId))
            {
                RemoveFrom(personsByCity, cityId, person);
                personCityKey.Remove(id);
            }
            if (personFreeCityKey.TryGetValue(id, out cityId))
            {
                RemoveFrom(freePersonsByCity, cityId, person);
                personFreeCityKey.Remove(id);
            }
        }

        static void RemoveFrom<T>(Dictionary<int, List<T>> map, int key, T item)
        {
            List<T> list;
            if (!map.TryGetValue(key, out list))
                return;
            list.Remove(item);
            // 空列表直接移除，避免索引里留下大量空键造成泄漏。
            if (list.Count == 0)
                map.Remove(key);
        }

        static List<T> GetOrCreate<T>(Dictionary<int, List<T>> map, int key)
        {
            List<T> list;
            if (!map.TryGetValue(key, out list))
            {
                list = new List<T>(8);
                map[key] = list;
            }
            return list;
        }

        static List<T> GetOrEmpty<T>(Dictionary<int, List<T>> map, int key)
        {
            List<T> list;
            return map.TryGetValue(key, out list) ? list : null;
        }

        // ============================ 查询接口 ============================

        /// <summary>取某城编制内的部队（BelongCity 指向该城）。</summary>
        public List<Troop> TroopsOfCity(int cityId) { return GetOrEmpty(troopsByCity, cityId); }

        /// <summary>取某势力的部队。</summary>
        public List<Troop> TroopsOfForce(int forceId) { return GetOrEmpty(troopsByForce, forceId); }

        /// <summary>取某军团的部队。</summary>
        public List<Troop> TroopsOfCorps(int corpsId) { return GetOrEmpty(troopsByCorps, corpsId); }

        /// <summary>取目标为该城、且正在运输/支援途中的部队。</summary>
        public List<Troop> InTransitTo(int cityId) { return GetOrEmpty(inTransitByDestCity, cityId); }

        /// <summary>取正在攻打该城的部队。</summary>
        public List<Troop> TroopsAttacking(int cityId) { return GetOrEmpty(troopsByTargetCity, cityId); }

        /// <summary>取某城的武将。</summary>
        public List<Person> PersonsOfCity(int cityId) { return GetOrEmpty(personsByCity, cityId); }

        /// <summary>取某城的空闲武将。</summary>
        public List<Person> FreePersonsOfCity(int cityId) { return GetOrEmpty(freePersonsByCity, cityId); }

        /// <summary>取某势力的武将。</summary>
        public List<Person> PersonsOfForce(int forceId) { return GetOrEmpty(personsByForce, forceId); }

        /// <summary>取某势力的城市。</summary>
        public List<City> CitiesOfForce(int forceId) { return GetOrEmpty(citiesByForce, forceId); }

        /// <summary>取某城的建筑。</summary>
        public List<Building> BuildingsOfCity(int cityId) { return GetOrEmpty(buildingsByCity, cityId); }

        /// <summary>取某势力的建筑（含建在境外领地上的己方陷阱）。</summary>
        public List<Building> BuildingsOfForce(int forceId) { return GetOrEmpty(buildingsByForce, forceId); }

        /// <summary>取所有已完工、已中立化的爆炸陷阱（火种 / 火球 / 火船等）。</summary>
        public List<Building> CompletedNeutralTraps { get { return completedNeutralTraps; } }

        // ---------- 语义化快捷查询（替代旧全表扫描） ----------

        /// <summary>
        /// 该据点是否已有同势力运输/驻防部队在途。语义对齐 CityAIOutpostCommand.IsTransporting。
        /// </summary>
        public bool IsTransportingTo(City city, Force force)
        {
            if (city == null)
                return false;

            // 同回合新建的运输 / 支援队（覆盖层）
            if (liveTransportDests.Contains(city.Id))
                return true;

            List<Troop> list = GetOrEmpty(inTransitByDestCity, city.Id);
            if (list != null)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    Troop troop = list[i];
                    if (troop == null || !troop.IsAlive)
                        continue;
                    if (force != null && troop.BelongForce != force)
                        continue;
                    if ((TroopDeployType)troop.deployType == TroopDeployType.Transport
                        && troop.deployTarget == city.Id)
                        return true;
                    if (troop.missionType == (int)MissionType.TroopTransformGoodsToCity
                        && troop.missionTarget == city.Id)
                        return true;
                }
            }

            // 驻防型支援走 TroopProtectCity，不在运输索引里，按势力部队切片兜一次。
            if (force == null)
                return false;
            List<Troop> forceTroops = GetOrEmpty(troopsByForce, force.Id);
            if (forceTroops == null)
                return false;
            for (int i = 0; i < forceTroops.Count; i++)
            {
                Troop troop = forceTroops[i];
                if (troop == null || !troop.IsAlive)
                    continue;
                if (troop.garrisonLastBattleTurn > 0
                    && troop.missionType == (int)MissionType.TroopProtectCity
                    && troop.missionTarget == city.Id)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 该城是否有部队正在执行 TroopOccupyCity（替代 CityAI.DecideAttackTarget 里的
        /// scenario.troopsSet.Find(x =&gt; x.IsAlive &amp;&amp; x.BelongCity == city)）。
        /// </summary>
        public Troop FindActiveOccupyTroop(City city)
        {
            if (city == null)
                return null;
            List<Troop> list = GetOrEmpty(troopsByCity, city.Id);
            if (list == null)
                return null;
            for (int i = 0; i < list.Count; i++)
            {
                Troop troop = list[i];
                // 复检 BelongCity：切片按回合初 / RefreshForce 登记，回合内部队可能已经离城。
                // 口径与全表回退查询（CityAI.DecideAttackTarget 的 x.BelongCity == city）保持一致。
                if (troop != null && troop.IsAlive && troop.BelongCity == city
                    && troop.missionType == (int)MissionType.TroopOccupyCity)
                    return troop;
            }
            return null;
        }
    }
}
