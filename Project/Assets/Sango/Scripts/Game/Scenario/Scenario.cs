/*
 * 文件名：Scenario.cs
 * 描述：剧本类，管理游戏剧本的所有数据，包括势力、武将、城市、部队等
 * 创建日期：2026-03-27
 * 最后修改：2026-03-27
 */

using Newtonsoft.Json;
using Sango.Core.Action;
using Sango.Render;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using UnityEngine;
using Task = System.Threading.Tasks.Task;
using Sango.Core.Debate;
using Sango.Core.Event;

namespace Sango.Core
{
    /// <summary>
    /// 剧本类，管理游戏剧本的所有数据
    /// 包含势力、武将、城市、部队、建筑等游戏对象
    /// 负责剧本的加载、保存、运行等核心功能
    /// </summary>
    [JsonObject(MemberSerialization.OptIn)]
    public class Scenario : SangoObjectExtensionData
    {
        public static ScenarioVariables DefaultVariables = new ScenarioVariables();

        /// <summary>
        /// 无 BOM 的 UTF-8 编码。
        /// 存档写出时复用同一实例，避免每次保存都新建编码对象（Encoding.UTF8 会带 BOM，不能用）。
        /// </summary>
        static readonly System.Text.UTF8Encoding Utf8NoBom = new System.Text.UTF8Encoding(false);

        /// <summary>
        /// 火焰回合遍历的复用快照。
        ///
        /// 【为什么不能用下标范围】<see cref="SangoObjectSet{T}.Add"/> 分配 Id 时是
        /// "从 SearchingBeginIndex 起找第一个 null 槽"（SangoObjectSet.cs:64-76），
        /// 火焰被清掉后空槽会被复用 —— 新火焰的 Id 可能**小于**当前上界，
        /// 用 <c>for (i = 1; i &lt; set.Count; i++)</c> 挡不住它，会当回合再次蔓延。
        /// 因此改为先把活着的火焰抄成名单，再遍历名单。
        ///
        /// 只被主线程的回合流程使用，复用同一个 List 避免每回合分配。
        /// </summary>
        static readonly List<Fire> fireSnapshot = new List<Fire>();

        /// <summary>
        /// 获取对象类型
        /// </summary>
        public override SangoObjectType ObjectType { get { return SangoObjectType.Scenario; } }

        #region Data
        /// <summary>
        /// 剧本信息
        /// </summary>
        [JsonProperty(Order = -97)] public ScenarioInfo Info { get; internal set; }

        /// <summary>
        /// 剧本视图配置
        /// </summary>
        [JsonProperty(Order = -98)] public ScenarioView View { get; internal set; }

        /// <summary>
        /// 剧本公共数据
        /// </summary>
        [JsonProperty(Order = -96)] public ScenarioCommonData CommonData { internal set; get; }

        /// <summary>
        /// 剧本变量配置
        /// </summary>
        [JsonProperty(Order = -95)] public ScenarioVariables Variables { internal set; get; }

        /// <summary>
        /// 战争迷雾的"已探索"记忆（每 32 格压成一个 int 的位图）。
        /// 只跟随剧本存档序列化，"当前可见"是易失态，读档后由 FogSystem 重新展开。
        /// 老存档该字段为 null，读档后一切未探索，由玩家重新探索。
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int[] fogExploredData;

        /// <summary>
        /// 战争迷雾中玩家"已发现势力"Id 列表（随剧本存档序列化）。
        /// 老存档该字段为 null，读档后由 FogSystem 根据已探索据点、初始视野与盟约自动补齐基线。
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int[] fogKnownForceIds;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? hantuPopulationSeason;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public HantuPopulationHistory hantuPopulationHistory;

        // 开局参数页作出的选择只用于新局。读档使用档内状态。
        bool? selectedHantuPopulationMode;
        int? selectedHantuPopulationGrowthPreset;

        public void SetHantuPopulationMode(bool enabled)
        {
            bool wasEnabled = Variables.hantuPopulationEnabled;
            Variables.hantuPopulationEnabled = enabled;
            OnHantuPopulationModeChanged(wasEnabled);
        }

        public void SetHantuPopulationGrowthPreset(int preset)
        {
            Variables.hantuPopulationGrowthPreset = preset;
            OnHantuPopulationModeChanged(Variables.hantuPopulationEnabled);
        }

        internal void OnHantuPopulationModeChanged(bool wasEnabled)
        {
            if (this != Cur || !IsAlive)
            {
                selectedHantuPopulationMode = Variables.hantuPopulationEnabled;
                selectedHantuPopulationGrowthPreset = Variables.hantuPopulationGrowthPreset;
                return;
            }

            if (wasEnabled != Variables.hantuPopulationEnabled)
                HantuPopulation.Refresh(this);
        }

        /// <summary>
        /// 地图数据
        /// </summary>
        [JsonProperty(Order = -94)] public Map Map { internal set; get; }

        /// <summary>
        /// 剧本事件的运行时状态（每个事件的触发次数 / 冷却 / 私有变量 / 旗标）。
        /// 必须随存档持久化：否则读档后 Once 事件会重复触发。
        /// 读写入口统一走 ScenarioEventManager，外部不要直接改这个列表。
        /// </summary>
        [JsonProperty(Order = -93)] public List<EventRunState> EventStates { get; set; }

        /// <summary>
        /// 事件定时待办队列：跨回合战役事件（如官渡之战分 6 个阶段）的调度表。
        /// 条目携带"对象类型 + Id"的槽位绑定，跨回合后按类型重新解析，不持有对象引用。
        /// </summary>
        [JsonProperty(Order = -92)] public List<ScheduledEventItem> ScheduledEvents { get; set; }

        /// <summary>
        /// 势力集合
        /// </summary>
        [JsonConverter(typeof(SangoObjectSetConverter<Force>))]
        [JsonProperty] public SangoObjectSet<Force> forceSet = new SangoObjectSet<Force>();

        /// <summary>
        /// 军团集合
        /// </summary>
        [JsonConverter(typeof(SangoObjectSetConverter<Corps>))]
        [JsonProperty] public SangoObjectSet<Corps> corpsSet = new SangoObjectSet<Corps>();

        /// <summary>
        /// 城市集合（包含关卡和港口）
        /// </summary>
        [JsonConverter(typeof(SangoObjectSetCityConverter))]
        [JsonProperty] public SangoObjectSet<City> citySet = new SangoObjectSet<City>();

        /// <summary>
        /// 武将集合
        /// </summary>
        [JsonConverter(typeof(SangoObjectSetConverter<Person>))]
        [JsonProperty] public SangoObjectSet<Person> personSet = new SangoObjectSet<Person>();

        /// <summary>
        /// 当前皇帝武将 Id（汉室）。
        ///
        /// 对齐 Open311 的 `Scenario::emperor_`（s11_scen.h:4123，`person_id_t emperor_`，注释「황제 皇帝」）：
        /// 原版直接用该字段存皇帝武将的 person_id（灵帝/少帝/献帝），`get_emperor_id() &gt;= 0` 即「汉室尚存」，
        /// `change_emperor_id(-1)` 即皇帝退位（汉室衰微）。本项目皇帝为剧本武将「献帝」（PersonId 703，
        /// 类型为事件武将 type=2），故默认 703；-1 表示汉室已亡。对无汉室概念的自定义剧本（如金庸），
        /// personSet 中不存在 703 号武将，运行时自然判定为「汉室衰微」。
        /// </summary>
        [JsonProperty] public int emperorPersonId = 703;

        // ==================================================================
        // 在途武将表（对应 Open311 的 Scenario::actors_）
        //
        // 【为什么需要】回合结束时要推进所有"有未完成任务"的武将（出征返程、出使、
        // 登用、计略、运输等）。原先的实现是每回合遍历整个 personSet（1000~2000 人），
        // 逐个进 Person.OnTurnEnd -> UpdateMission，再由 missionType 分支决定做不做
        // ——绝大多数人 missionType == 0，纯粹空转。
        // Open311 用 actors_ 只收录任务中的武将，回合推进只遍历这张表。
        //
        // 【生命周期】运行期派生，不参与序列化：
        //   · 登记：Person.SetMission（任何任务下发时）
        //   · 移除：Person.ClearMission（任务结束/被取消/武将死亡）
        //   · 读档重建：Person.OnScenarioPrepare 里按 missionType 重新登记
        //   · 自愈：Scenario.UpdateActors 每个回合清理"已死亡/已无任务"的残留条目
        // ==================================================================

        /// <summary>在途武将（有未完成任务者）</summary>
        readonly List<Person> actors = new List<Person>();

        /// <summary>在途武将 Id 索引，用于 O(1) 去重</summary>
        readonly HashSet<int> actorIdSet = new HashSet<int>();

        /// <summary>在途武将表的只读视图（供调试/统计查看，不要直接改）</summary>
        public IReadOnlyList<Person> Actors => actors;

        /// <summary>
        /// 登记一个在途武将（对应 Open311 的 set_actor）。
        /// 幂等：同一武将重复登记不会产生多条记录。
        /// </summary>
        /// <param name="person">武将</param>
        public void RegisterActor(Person person)
        {
            if (person == null)
                return;
            if (actorIdSet.Add(person.Id))
                actors.Add(person);
        }

        /// <summary>
        /// 移除一个在途武将（对应 Open311 在 reset_order/cancel_order 里的摘除）。
        /// </summary>
        /// <param name="person">武将</param>
        public void UnregisterActor(Person person)
        {
            if (person == null)
                return;
            if (!actorIdSet.Remove(person.Id))
                return;

            // 列表移除是 O(n)，但在途表本身很小（通常个位数），且只在任务结束时触发
            for (int i = 0; i < actors.Count; i++)
            {
                Person p = actors[i];
                if (p == null || p.Id == person.Id)
                {
                    actors.RemoveAt(i);
                    return;
                }
            }
        }

        /// <summary>
        /// 清理在途表中的失效条目（对应 Open311 的 update_actors）。
        /// 结束的途径很多（死亡、被俘、城中止、势力灭亡），
        /// 不能保证每条都走到 UnregisterActor，所以每个回合开始推进前先扫一遍。
        /// </summary>
        /// <returns>清理掉的条目数</returns>
        public int UpdateActors()
        {
            int removed = 0;
            for (int i = actors.Count - 1; i >= 0; i--)
            {
                Person person = actors[i];
                if (person == null || !person.IsAlive || person.IsDead || person.missionType == 0)
                {
                    if (person != null)
                        actorIdSet.Remove(person.Id);
                    actors.RemoveAt(i);
                    removed++;
                }
            }
            return removed;
        }

        /// <summary>
        /// 全量重建在途武将表。读档/开局后调用一次即可，
        /// 对应 Open311 里 actors_ 的"由所有人物的 order_id 派生"语义。
        /// </summary>
        public void RebuildActors()
        {
            actors.Clear();
            actorIdSet.Clear();

            if (personSet == null)
                return;

            for (int i = 0; i < personSet.Count; i++)
            {
                Person person = personSet[i];
                if (person != null && person.IsAlive && !person.IsDead && person.missionType != 0)
                    RegisterActor(person);
            }

            if (actors.Count > 0)
                Sango.Log.Info($"*[在途武将]重建完成，共 {actors.Count} 人在执行任务");
        }

        /// <summary>
        /// 部队集合
        /// </summary>
        [JsonConverter(typeof(SangoObjectSetConverter<Troop>))]
        [JsonProperty] public SangoObjectSet<Troop> troopsSet = new SangoObjectSet<Troop>();

        /// <summary>
        /// 建筑集合
        /// </summary>
        [JsonConverter(typeof(SangoObjectSetConverter<Building>))]
        [JsonProperty] public SangoObjectSet<Building> buildingSet = new SangoObjectSet<Building>();

        /// <summary>
        /// 火焰集合
        /// </summary>
        [JsonConverter(typeof(SangoObjectSetConverter<Fire>))]
        [JsonProperty] public SangoObjectSet<Fire> fireSet = new SangoObjectSet<Fire>();

        /// <summary>
        /// 结盟信息集合
        /// </summary>
        [JsonConverter(typeof(SangoObjectSetConverter<Alliance>))]
        [JsonProperty] public SangoObjectSet<Alliance> allianceSet = new SangoObjectSet<Alliance>();

        /// <summary>
        /// 势力关系矩阵
        /// </summary>
        [JsonProperty] public int[][] RelationMap { get; set; }

        /// <summary>
        /// 添加势力到剧本
        /// </summary>
        /// <param name="force">势力对象</param>
        /// <returns>添加的势力</returns>
        public Force Add(Force force) { forceSet.Add(force); return force; }

        /// <summary>
        /// 添加军团到剧本
        /// </summary>
        /// <param name="corps">军团对象</param>
        /// <returns>添加的军团</returns>
        public Corps Add(Corps corps) { corpsSet.Add(corps); return corps; }

        /// <summary>
        /// 添加城市到剧本
        /// </summary>
        /// <param name="city">城市对象</param>
        /// <returns>添加的城市</returns>
        public City Add(City city) { citySet.Add(city); return city; }

        /// <summary>
        /// 添加武将到剧本
        /// </summary>
        /// <param name="person">武将对象</param>
        /// <returns>添加的武将</returns>
        public Person Add(Person person) { personSet.Add(person); return person; }

        /// <summary>
        /// 添加部队到剧本
        /// </summary>
        /// <param name="troop">部队对象</param>
        /// <returns>添加的部队</returns>
        public Troop Add(Troop troop)
        {
            troopsSet.Add(troop);
            GameEvent.OnTroopCreated?.Invoke(troop, this);
            return troop;
        }

        /// <summary>
        /// 添加建筑到剧本
        /// </summary>
        /// <param name="building">建筑对象</param>
        /// <returns>添加的建筑</returns>
        public Building Add(Building building)
        {
            buildingSet.Add(building);
            GameEvent.OnBuildingCreated?.Invoke(building, this);
            return building;
        }

        /// <summary>
        /// 添加火焰到剧本
        /// </summary>
        /// <param name="fire">火焰对象</param>
        /// <returns>添加的火焰</returns>
        public Fire Add(Fire fire) { fireSet.Add(fire); return fire; }

        /// <summary>
        /// 添加同盟到剧本
        /// </summary>
        /// <param name="alliance">同盟对象</param>
        /// <returns>添加的同盟</returns>
        public Alliance Add(Alliance alliance) { allianceSet.Add(alliance); return alliance; }

        /// <summary>
        /// 从剧本移除势力
        /// </summary>
        /// <param name="force">势力对象</param>
        /// <returns>移除的势力</returns>
        public Force Remove(Force force)
        {
            forceSet.Remove(force); return force;
        }

        /// <summary>
        /// 从剧本移除军团
        /// </summary>
        /// <param name="corps">军团对象</param>
        /// <returns>移除的军团</returns>
        public Corps Remove(Corps corps) { corpsSet.Remove(corps); return corps; }

        /// <summary>
        /// 从剧本移除城市
        /// </summary>
        /// <param name="city">城市对象</param>
        /// <returns>移除的城市</returns>
        public City Remove(City city) { citySet.Remove(city); return city; }

        /// <summary>
        /// 从剧本移除武将
        /// </summary>
        /// <param name="person">武将对象</param>
        /// <returns>移除的武将</returns>
        public Person Remove(Person person) { personSet.Remove(person); return person; }

        /// <summary>
        /// 从剧本移除部队
        /// </summary>
        /// <param name="troop">部队对象</param>
        /// <returns>移除的部队</returns>
        public Troop Remove(Troop troop)
        {
            aiPlanning?.battles?.Removed(troop,false);
            if (troop != null && ScheduledEvents != null && ScheduledEvents.Count > 0 && troopsSet.Get(troop.Id) == troop)
            {
                for (int i = 0; i < ScheduledEvents.Count; i++)
                    ScheduledEvents[i]?.InvalidateTroop(troop.Id);
            }
            troopsSet.Remove(troop);
            return troop;
        }

        /// <summary>
        /// 从剧本移除建筑
        /// </summary>
        /// <param name="building">建筑对象</param>
        /// <returns>移除的建筑</returns>
        public Building Remove(Building building)
        {
            buildingSet.Remove(building);
            GameEvent.OnBuildingDestroyed?.Invoke(building, this);
            return building;
        }

        /// <summary>
        /// 从剧本移除火焰
        /// </summary>
        /// <param name="fire">火焰对象</param>
        /// <returns>移除的火焰</returns>
        public Fire Remove(Fire fire) { fireSet.Remove(fire); return fire; }

        /// <summary>
        /// 从剧本移除同盟
        /// </summary>
        /// <param name="alliance">同盟对象</param>
        /// <returns>移除的同盟</returns>
        public Alliance Remove(Alliance alliance) { allianceSet.Remove(alliance); return alliance; }

        /// <summary>
        /// 城市路径缓存映射。
        ///
        /// 键由 <see cref="CityPairKey"/> 打包成 long（出发城 id 在高位、目标城 id 在低位）——
        /// 原先是 <c>"{a}_{b}"</c> 字符串插值：取城距在人才部署里是"每岗位 × 每候选"级别的调用量，
        /// 每次插值都会产生一个短命字符串并重新计算哈希，是明确的 GC 与耗时热点。
        /// </summary>
        /// <remarks>
        /// 【就地初始化】本字段不参与存档：Scenario 标了 [JsonObject(MemberSerialization.OptIn)]，
        /// 而它没有 [JsonProperty]，读档后就是一个默认值的字段。
        /// 原先只在 Scenario.Init 里 new（见 Init 中的"初始化路径缓存"），
        /// 一旦世界初始化没走到那一步（读档中途异常、工具/调试路径直接构造 Scenario），
        /// FindShortestPath 里的 cityPathMap.TryGetValue 就会抛 NullReferenceException
        /// （实战崩在回合结束 Person.UpdateMission → Person.DoMove）。
        /// 就地初始化后最坏情况只是"缓存为空"，会重新做一次 BFS，不影响正确性。
        /// </remarks>
        public Dictionary<long, List<City>> cityPathMap = new Dictionary<long, List<City>>();

        /// <summary>
        /// 城市之间的直接路径
        /// </summary>
        public Dictionary<string, List<Cell>> cityDirectPath = new Dictionary<string, List<Cell>>();

        /// <summary>
        /// 据点距离双表（对应原版 kyoten_distance / kyoten_short_distance）。
        /// 开局算一次，运行期只读；AI 取城距请优先走它，不要每次 BFS。
        /// </summary>
        public CityDistanceTable cityDistanceTable;

        #endregion Data

        /// <summary>
        /// 当前运行的剧本
        /// </summary>
        public static Scenario Cur { get; private set; }

        /// <summary>
        /// 清空"当前剧本"静态引用（读档 / 数据解析失败收尾用）。
        /// 不清理的话，加载失败后 Scenario.Cur 仍指向只初始化了一半的对象，
        /// 后续 UI / 事件可能继续从半成品里取数据。
        /// </summary>
        public static void ClearCurrent()
        {
            Cur = null;
        }

        /// <summary>
        /// 所有剧本列表
        /// </summary>
        public static List<Scenario> all_scenario_list = new List<Scenario>();

        /// <summary>
        /// 当前选中的剧本
        /// </summary>
        public static Scenario CurSelected { get; set; }

        /// <summary>
        /// 剧本文件路径
        /// </summary>
        public string FilePath { internal set; get; }

        /// <summary>
        /// 待运行的势力队列
        /// </summary>
        private Queue<Force> runForces = new Queue<Force>();

        // null 表示旧档。空 remaining 表示本轮确实已没有待行动势力。
        sealed class TurnProgress
        {
            public int current;
            public int[] remaining;
            public bool started;
            public bool ended;
            public Dictionary<int, int> pending = new Dictionary<int, int>();
            public List<int> players = new List<int>();
        }

        [JsonProperty] TurnProgress turnProgress;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public AIPlanningState aiPlanning;

        void CaptureTurnProgress()
        {
            turnProgress = new TurnProgress
            {
                current = CurRunForce?.Id ?? 0,
                remaining = runForces.Select(f => f.Id).ToArray(),
                started = HasTurnStarted,
                ended = HasTurnEnded
            };
            forceSet.ForEach(f =>
            {
                if (f.IsPlayer) turnProgress.players.Add(f.Id);
                if (f.pendingPlayerControl >= 0) turnProgress.pending[f.Id] = f.pendingPlayerControl;
            });
        }

        void RestoreTurnProgress()
        {
            var progress = turnProgress;
            turnProgress = null;
            CurRunForce = null;
            runForces.Clear();
            if (progress?.remaining != null)
            {
                HasTurnStarted = progress.started;
                HasTurnEnded = progress.ended;
                var current = progress.current > 0 ? forceSet.Get(progress.current) : null;
                if (current?.IsAlive == true) CurRunForce = current;
                var seen = new HashSet<int> { progress.current };
                foreach (int id in progress.remaining)
                {
                    if (!seen.Add(id)) continue;
                    var force = forceSet.Get(id);
                    if (force?.IsAlive == true) runForces.Enqueue(force);
                }
                Info.curForceId = CurRunForce?.Id ?? 0;
                return;
            }

            MakeForceQuene();
            // 旧档只有当前势力。未找到时保留完整队列，避免误跳一轮。
            if (Info == null || Info.curForceId <= 0 || !runForces.Any(f => f.Id == Info.curForceId))
                return;
            do { CurRunForce = runForces.Dequeue(); } while (CurRunForce.Id != Info.curForceId);
            HasTurnStarted = true;
        }

        /// <summary>
        /// 当前正在运行的势力
        /// </summary>
        public Force CurRunForce { get; private set; }

        /// <summary>
        /// 当前季节
        /// </summary>
        public SeasonType CurSeason { get { return GameDefine.SeasonInMonth[Info.month - 1]; } }

        /// <summary>
        /// 开始玩家列表
        /// </summary>
        List<int> startPlayerList;

        /// <summary>
        /// 调试用暂停回合数
        /// </summary>
        internal int PauseTrunCount = -1;

        /// <summary>
        /// 当前回合数
        /// </summary>
        public int TurnCount => Info.turnCount;

        /// <summary>
        /// 是否处于"全局和平期"。
        ///
        /// 开局前若干回合（回合数由剧本变量 <see cref="ScenarioVariables.AIAttackProtectedCount"/> 配置）
        /// 所有 AI 势力一律不主动发起攻击行为，用于让玩家有时间熟悉操作、也让地图上的势力边界稳定下来。
        /// 受控的行为包括：出城攻城 / 夺回港关 / 跨城支援 / 前线补给与筑垒 / 部队自主改派攻击任务 / 破盟宣战。
        /// 玩家（含玩家委任的部队）不受此限制，AI 的防守与驱逐入侵敌军也照常执行。
        ///
        /// 判定收敛在这一处，所有 AI 进攻入口共用，避免规则分裂。
        /// </summary>
        public bool IsPeacePeriod => Variables != null && TurnCount < Variables.AIAttackProtectedCount;

        /// <summary>
        /// 当前季节编号：每年 4 季、每季 3 个月（一年 36 回合，每季 9 回合），
        /// 编号 = 年 × 4 + 季序号（季序号 0~3 分别对应 1~3 / 4~6 / 7~9 / 10~12 月）。
        ///
        /// 专供"每季度最多一次"这类跨回合限频使用：只要比较两次拿到的编号是否相同即可，
        /// 不必监听 <c>GameEvent.OnSeasonUpdate</c> 去逐回合清零标记，也不会被读档顺序打乱。
        /// </summary>
        public int SeasonStamp => Info.year * 4 + (Info.month - 1) / 3;

        /// <summary>
        /// 是否使用线程运行
        /// </summary>
        public bool useThreadRun = false;

        /// <summary>
        /// 异步任务
        /// </summary>
        Task task;

        /// <summary>
        /// 构造函数，根据文件路径创建剧本
        /// </summary>
        /// <param name="filePath">剧本文件路径</param>
        public Scenario(string filePath)
        {
            this.FilePath = filePath;
            LoadInfo();
        }

        /// <summary>
        /// 准备列表
        /// </summary>
        List<IDatabase> prepareList = new List<IDatabase>();

        /// <summary>
        /// 事件接收列表
        /// </summary>
        List<IDatabase> eventReciveList = new List<IDatabase>();

        /// <summary>
        /// 默认构造函数
        /// </summary>
        public Scenario()
        {
        }

        /// <summary>
        /// 获取指定类型的数据集合
        /// </summary>
        /// <typeparam name="T">数据类型</typeparam>
        /// <returns>数据集合</returns>
        public Database<T> GetDatabase<T>() where T : SangoObject, new()
        {
            Type tType = typeof(T);
            if (tType == typeof(Person))
            {
                return personSet as Database<T>;
            }
            else if (tType == typeof(Force))
            {
                return forceSet as Database<T>;
            }
            else if (tType == typeof(Troop))
            {
                return troopsSet as Database<T>;
            }
            else if (tType == typeof(City))
            {
                return citySet as Database<T>;
            }
            else if (tType == typeof(Port))
            {
                return citySet as Database<T>;
            }
            else if (tType == typeof(Gate))
            {
                return citySet as Database<T>;
            }
            else if (tType == typeof(Building))
            {
                return buildingSet as Database<T>;
            }
            else if (tType == typeof(Corps))
            {
                return corpsSet as Database<T>;
            }
            else if (tType == typeof(Fire))
            {
                return fireSet as Database<T>;
            }
            else if (tType == typeof(Alliance))
            {
                return allianceSet as Database<T>;
            }
            else if (tType == typeof(TerrainType))
            {
                return CommonData.TerrainTypes as Database<T>;
            }
            else if (tType == typeof(BuildingType))
            {
                return CommonData.BuildingTypes as Database<T>;
            }
            else if (tType == typeof(BuildingFeature))
            {
                return CommonData.BuildingFeatures as Database<T>;
            }
            else if (tType == typeof(Feature))
            {
                return CommonData.Features as Database<T>;
            }
            else if (tType == typeof(TroopType))
            {
                return CommonData.TroopTypes as Database<T>;
            }
            else if (tType == typeof(TroopAnimation))
            {
                return CommonData.TroopAnimations as Database<T>;
            }
            else if (tType == typeof(AttributeChangeType))
            {
                return CommonData.AttributeChangeTypes as Database<T>;
            }
            else if (tType == typeof(PersonAttributeType))
            {
                return CommonData.PersonAttributeTypes as Database<T>;
            }
            else if (tType == typeof(CityLevelType))
            {
                return CommonData.CityLevelTypes as Database<T>;
            }
            else if (tType == typeof(Flag))
            {
                return CommonData.Flags as Database<T>;
            }
            else if (tType == typeof(Province))
            {
                return CommonData.Provinces as Database<T>;
            }
            else if (tType == typeof(Region))
            {
                return CommonData.Regions as Database<T>;
            }
            else if (tType == typeof(Title))
            {
                return CommonData.Titles as Database<T>;
            }
            else if (tType == typeof(Nation))
            {
                return CommonData.Nations as Database<T>;
            }
            else if (tType == typeof(CityLevelType))
            {
                return CommonData.CityLevelTypes as Database<T>;
            }
            else if (tType == typeof(Official))
            {
                return CommonData.Officials as Database<T>;
            }
            else if (tType == typeof(Skill))
            {
                return CommonData.Skills as Database<T>;
            }
            else if (tType == typeof(PersonLevel))
            {
                return CommonData.PersonLevels as Database<T>;
            }
            else if (tType == typeof(ItemType))
            {
                return CommonData.ItemTypes as Database<T>;
            }
            else if (tType == typeof(JobType))
            {
                return CommonData.JobTypes as Database<T>;
            }
            else if (tType == typeof(Buff))
            {
                return CommonData.Buffs as Database<T>;
            }
            else if (tType == typeof(Technique))
            {
                return CommonData.Techniques as Database<T>;
            }
            else if (tType == typeof(Personality))
            {
                return CommonData.Personalities as Database<T>;
            }
            else if (tType == typeof(Argumentation))
            {
                return CommonData.Argumentations as Database<T>;
            }
            return null;
        }

        public T GetObject<T>(int id) where T : SangoObject, new()
        {
            return GetObject(id, typeof(T)) as T;
        }

        /// <summary>CommonData 缺失的告警是否已输出过（避免每帧刷屏）</summary>
        bool warnedCommonDataMissing;

        public object GetObject(int id, Type tType)
        {
            // 【全局兜底】CommonData 是所有"通用数据表"的唯一入口
            //（BuildingTypes / ItemTypes / JobTypes / CityLevelTypes / Titles / Skills …）。
            // 它一旦为 null，下面每个分支都会在 `CommonData.Xxx.Get(id)` 上抛空引用，
            // 表现是 AI、渲染、UI、存档同时炸，且堆栈分散在十几个毫不相干的位置
            //（实测：一次存档序列化失败把 CommonData 置空后，一局刷出 20+ 种空引用）。
            // 这里集中拦截：只报一次错并返回 null，让调用方按"对象不存在"降级，
            // 而不是把整局游戏打断。真正的修复点在 Save/Load 的异常安全（见 Save 与 LoadScenarioDataStage）。
            if (CommonData == null)
            {
                if (!warnedCommonDataMissing)
                {
                    warnedCommonDataMissing = true;
                    Sango.Log.Error(
                        "通用数据 CommonData 为 null，所有 IdRef 解析已降级返回 null：" +
                        "请检查最近一次存档/读档是否失败（残缺的 CommonData 会让建筑类型、城市规模、官职、工作等全部解析不到）",
                        Sango.Log.LogType.Object);
                }
                return null;
            }

            if (tType == typeof(Person))
            {
                return personSet.Get(id);
            }
            else if (tType == typeof(Force))
            {
                return forceSet.Get(id);
            }
            else if (tType == typeof(Troop))
            {
                return troopsSet.Get(id);
            }
            else if (tType == typeof(City))
            {
                return citySet.Get(id);
            }
            else if (tType == typeof(Building))
            {
                return buildingSet.Get(id);
            }
            else if (tType == typeof(Corps))
            {
                return corpsSet.Get(id);
            }
            else if (tType == typeof(Fire))
            {
                return fireSet.Get(id);
            }
            else if (tType == typeof(Alliance))
            {
                return allianceSet.Get(id);
            }
            else if (tType == typeof(TerrainType))
            {
                return CommonData.TerrainTypes.Get(id);
            }
            else if (tType == typeof(BuildingType))
            {
                return CommonData.BuildingTypes.Get(id);
            }
            else if (tType == typeof(BuildingFeature))
            {
                return CommonData.BuildingFeatures.Get(id);
            }
            else if (tType == typeof(Feature))
            {
                return CommonData.Features.Get(id);
            }
            else if (tType == typeof(TroopType))
            {
                return CommonData.TroopTypes.Get(id);
            }
            else if (tType == typeof(TroopAnimation))
            {
                return CommonData.TroopAnimations.Get(id);
            }
            else if (tType == typeof(AttributeChangeType))
            {
                return CommonData.AttributeChangeTypes.Get(id);
            }
            else if (tType == typeof(PersonAttributeType))
            {
                return CommonData.PersonAttributeTypes.Get(id);
            }
            else if (tType == typeof(CityLevelType))
            {
                return CommonData.CityLevelTypes.Get(id);
            }
            else if (tType == typeof(Flag))
            {
                return CommonData.Flags.Get(id);
            }
            else if (tType == typeof(Province))
            {
                return CommonData.Provinces.Get(id);
            }
            else if (tType == typeof(Region))
            {
                return CommonData.Regions.Get(id);
            }
            else if (tType == typeof(Title))
            {
                return CommonData.Titles.Get(id);
            }
            else if (tType == typeof(Nation))
            {
                return CommonData.Nations.Get(id);
            }
            else if (tType == typeof(CityLevelType))
            {
                return CommonData.CityLevelTypes.Get(id);
            }
            else if (tType == typeof(Official))
            {
                return CommonData.Officials.Get(id);
            }
            else if (tType == typeof(Skill))
            {
                return CommonData.Skills.Get(id);
            }
            else if (tType == typeof(PersonLevel))
            {
                return CommonData.PersonLevels.Get(id);
            }
            else if (tType == typeof(ItemType))
            {
                return CommonData.ItemTypes.Get(id);
            }
            else if (tType == typeof(JobType))
            {
                return CommonData.JobTypes.Get(id);
            }
            else if (tType == typeof(Buff))
            {
                return CommonData.Buffs.Get(id);
            }
            else if (tType == typeof(Technique))
            {
                return CommonData.Techniques.Get(id);
            }
            else if (tType == typeof(Personality))
            {
                return CommonData.Personalities.Get(id);
            }
            else if (tType == typeof(Argumentation))
            {
                return CommonData.Argumentations.Get(id);
            }
            //else if (tType == typeof(CityLevelType))
            //{
            //    return CommonData.CityLevelTypes.Get(id);
            //}
            //else if (tType == typeof(CityLevelType))
            //{
            //    return CommonData.CityLevelTypes.Get(id);
            //}
            return null;
        }
        /// <summary>
        /// 解析剧本覆盖声明 "tag:id"。
        /// </summary>
        /// <param name="overrides">覆盖声明字符串，例如 "汉土:1001"</param>
        /// <param name="tag">解析出的目标 tag</param>
        /// <param name="id">解析出的目标 id</param>
        /// <returns>格式合法返回 true；空串 / 无冒号 / id 不是整数返回 false</returns>
        internal static bool TryParseOverride(string overrides, out string tag, out int id)
        {
            tag = null;
            id = 0;
            if (string.IsNullOrEmpty(overrides))
                return false;

            // 用最后一个 ':' 分割，允许 tag 本身包含 ':'
            int colon = overrides.LastIndexOf(':');
            if (colon <= 0 || colon >= overrides.Length - 1)
                return false;

            tag = overrides.Substring(0, colon);
            return int.TryParse(overrides.Substring(colon + 1), out id);
        }

        /// <summary>
        /// 把一个剧本对象登记进列表：声明了 overrides 时替换 tag/id 匹配的已有条目（后加载者胜），否则追加。
        /// </summary>
        /// <typeparam name="T">Scenario 或 ShortScenario</typeparam>
        /// <param name="list">登记列表</param>
        /// <param name="getInfo">从列表元素取 ScenarioInfo 的委托</param>
        /// <param name="item">新登记的剧本对象</param>
        /// <param name="info">新剧本的 Info（覆盖成功后 tag/id 会被改写成目标值）</param>
        /// <returns>发生覆盖返回 true；否则返回 false</returns>
        internal static bool AddWithOverride<T>(List<T> list, System.Func<T, ScenarioInfo> getInfo, T item, ScenarioInfo info)
        {
            string tag;
            int id;
            // 存档也放在 Scenario 目录且会继承来源剧本的 overrides，但存档只是快照，
            // 绝不能反过来覆盖剧本本体（否则禁用模组后存档会顶掉原剧本）
            if (info == null || info.isSave || !TryParseOverride(info.overrides, out tag, out id))
            {
                list.Add(item);
                return false;
            }

            // 查找目标：用 tag + JSON 原始 id 匹配（不能用改写后的 Info.id，模组剧本会被 count 偏移）。
            // sourceId <= 0 的是老存档 / 非 LoadInfo 路径创建的条目，回退用 Info.id 匹配。
            // 此时新剧本尚未入列表，不会匹配到自己。
            int index = -1;
            for (int i = 0; i < list.Count; i++)
            {
                ScenarioInfo existing = getInfo(list[i]);
                if (existing == null || existing.tag != tag)
                    continue;
                int matchId = existing.sourceId > 0 ? existing.sourceId : existing.id;
                if (matchId == id)
                {
                    index = i;
                    break;
                }
            }

            if (index < 0)
            {
                Sango.Log.Warning($"[剧本覆盖] 未找到目标 {tag}:{id}，剧本[{info.name}]按独立新剧本加入");
                list.Add(item);
                return false;
            }

            ScenarioInfo oldInfo = getInfo(list[index]);
            // 身份沿用目标 tag/id：保证后续模组还能按同一个 "tag:id" 继续覆盖（链式覆盖）。
            // 注意 sourceId 也要对齐——覆盖者自身 JSON 的原始 id 可能与被覆盖者不同（如本例 1002 覆盖 1001），
            // 若沿用覆盖者的 sourceId，下游再按 1001 覆盖时就匹配不到了。
            info.tag = tag;
            info.id = id;
            info.sourceId = id;
            list[index] = item;
            string modsText = info.mods == null ? "未知" : string.Join(",", info.mods);
            Sango.Log.Info($"[剧本覆盖] {tag}:{id} 已被剧本[{info.name}]覆盖（原剧本：{oldInfo?.name ?? "未知"}，来源：{modsText}）");
            return true;
        }

        public static Scenario Add(string path)
        {
            if (!File.Exists(path))
                return null;

            Scenario scenario = new Scenario(path);
            AddWithOverride(all_scenario_list, s => s == null ? null : s.Info, scenario, scenario.Info);
            return scenario;
        }
        public void LoadInfo()
        {
            LoadInfo(FilePath);
        }
        public void LoadInfo(string path)
        {
            FilePath = path;

            using (StreamReader file = System.IO.File.OpenText(FilePath))
            using (JsonTextReader reader = new JsonTextReader(file))
            {
                while (reader.Read()) // Advances to the next token in the JSON stream.
                {
                    if (reader.TokenType == JsonToken.StartObject) // Check for start of an object in the JSON stream.
                    {
                        if (!string.IsNullOrEmpty(reader.Path) && reader.Path == "Info")
                        {
                            Info = JsonSerializer.CreateDefault().Deserialize<ScenarioInfo>(reader); // Deserialize the object.
                            // 回填 JSON 原始 id，供 overrides 覆盖匹配使用（Info.id 之后可能被模组偏移）
                            if (Info != null)
                                Info.sourceId = Info.id;
                            Name = Info.name;
                            return;
                        }
                    }
                }
            }
        }

        public void LoadVariables()
        {
            selectedHantuPopulationMode = null;
            selectedHantuPopulationGrowthPreset = null;
            // 【性能】Info（Order -97）与 Variables（Order -95）在文件里相邻且都在最前面，
            // 因此一趟流式扫描就能同时取回两者 —— 不再"先 LoadInfo 再 LoadVariables"各开一次文件、各扫一遍。
            // 两个目标都拿到（或扫到文件末尾）即结束。
            bool gotInfo = Info != null;
            bool gotVariables = false;

            using (StreamReader file = System.IO.File.OpenText(FilePath))
            using (JsonTextReader reader = new JsonTextReader(file))
            {
                while (reader.Read()) // Advances to the next token in the JSON stream.
                {
                    if (reader.TokenType != JsonToken.StartObject) // Check for start of an object in the JSON stream.
                        continue;
                    if (string.IsNullOrEmpty(reader.Path))
                        continue;

                    if (!gotInfo && reader.Path == "Info")
                    {
                        Info = JsonSerializer.CreateDefault().Deserialize<ScenarioInfo>(reader); // Deserialize the object.
                        Name = Info != null ? Info.name : Name;
                        gotInfo = true;
                    }
                    else if (!gotVariables && reader.Path == "Variables")
                    {
                        // 剧本里的 Variables 只作为开局默认值；玩家之后仍可在参数界面修改。
                        Variables = JsonSerializer.CreateDefault().Deserialize<ScenarioVariables>(reader);
                        gotVariables = true;
                    }

                    if (gotInfo && gotVariables)
                        break;
                }
            }

            if (Variables == null)
                Variables = new ScenarioVariables();

            // 剧本指定了默认参数预设 → 立即套用（空串 = 不读，沿用剧本自带 Variables）。
            // 进剧本参数界面 / 开局前都会走这里，所以界面一打开看到的就是预设值。
            if (Info != null && !Info.isSave && !string.IsNullOrEmpty(Info.variablesPreset))
                ScenarioVariablesPresetManager.TryApply(this, Info.variablesPreset);
        }

        public void LoadContent()
        {
            LoadContent(FilePath);
        }

        public void CheckPlayer()
        {

            if (turnProgress != null && startPlayerList == null)
            {
                forceSet.ForEach(f =>
                {
                    f.IsPlayer = turnProgress.players.Contains(f.Id);
                    f.pendingPlayerControl = turnProgress.pending.TryGetValue(f.Id, out int value) ? value : -1;
                });
                return;
            }
            if (startPlayerList != null)
            {
                Info.playerForceList = startPlayerList.ToArray();
                startPlayerList = null;
            }

            // 玩家确定
            if (Info.playerForceList != null && Info.playerForceList.Length > 0)
            {
                forceSet.ForEach(x =>
                {
                    for (int k = 0; k < Info.playerForceList.Length; k++)
                    {
                        if (Info.playerForceList[k] == x.Id)
                        {
                            x.IsPlayer = true;
                            return;
                        }
                    }
                });
            }

        }


        public void LoadBaseContent()
        {
            Cur = this;
            IsAlive = false;

            // 【重要】"是否加载过 base" 的判断只允许出现在这里（整个流程的最开头，判断一次）。
            // 读档时 Map.CellSet 是随存档 JSON 一起反序列化出来的，阶段方法内部若各自再判断一次，
            // 阶段3 就会在 Map.CellSet 非空时被跳过，导致 Map.Load(this) 与
            // GameEvent.OnScenarioPrepare 不再执行，读档出现数据处理缺失
            // （如武将 BelongCity 未挂接，进游戏后任务系统空引用）。
            if (Map != null && Map.CellSet != null)
                return;

            // 同步加载流程：依次执行三个阶段。
            // 分帧加载流程（见 StartScenarioRoutine）会逐阶段调用并在阶段之间让出一帧。
            LoadCommonDataStage();
            LoadScenarioDataStage();
            LoadMapDataStage();
        }

        /// <summary>
        /// 加载阶段1：解析通用数据。
        /// 解析 Data/Common 下全部 JSON（含 CustomEdit 与 Mod 目录）并实例化整个武将库。
        /// 注意：本方法不做"是否已加载"的判断，由调用方统一判断（见 LoadBaseContent）。
        /// </summary>
        public void LoadCommonDataStage()
        {
            CommonData = GameData.Instance.LoadNewCommonData();

            // 动态补全 Skill 类能力条目（Abilities.json 只手工填了基础能力与兵种适性）。
            // 必须在任何势力初始化之前执行 —— InitForceHiddenAbilities 要按槽位从表里挑能力。
            // 生成规则是确定性的，读档重新生成也能与存档里的 hiddenAbilityIds 对应上。
            AbilityStudySystem.EnsureSkillAbilities(this);

            if (!Info.isSave)
            {
                if (Variables == null)
                    Variables = new ScenarioVariables();

                if (Map == null)
                    Map = new Map();
            }

            // 武将库统一取 GameCustomEdit.CoreScenarioAddon（源文件 Data/PersonLibrary.json），
            // 不再读 ScenarioCommonData.PersonLibrary（该字段已移除，见其定义处的说明）。
            //
            // 【语义不变】Person.FormLib（Person.cs:5292-5299）只拷 Id / image / image_old，
            // 是"按 Id 预建骨架"，武将的实际数值（type / kanshitsu / ambition / 五维…）
            // 由阶段2 Populate 剧本 JSON 的 personSet 段填进来。因此换源不影响生成结果，
            // 只要求两份库的 Id 集合一致 —— 现场核对均为 1~832 连续。
            //
            // 【加载时序】CoreScenarioAddon 在 GameData.Init() → GameCustomEdit.Instance.Init()
            // 里一次性加载（GameData.cs:26），而本方法最早也在剧本加载时才调用，时序安全。
            GameCustomEdit customEdit = GameCustomEdit.Instance;
            ScenarioAddon coreAddon = customEdit != null ? customEdit.CoreScenarioAddon : null;
            if (coreAddon != null && coreAddon.PersonLibrary != null)
            {
                coreAddon.PersonLibrary.ForEach(personLib =>
                {
                    personSet.Add(Person.FormLib(personLib));
                });
            }
            else
            {
                // 走到这里说明 GameData.Init() 没跑或武将库文件缺失：
                // 继续下去会得到一个空 personSet（开局无任何武将），必须显式报出来。
                Sango.Log.Error(
                    "武将库加载失败：GameCustomEdit.CoreScenarioAddon 为空，"
                    + "请检查 Data/PersonLibrary.json 是否存在以及 GameData.Init() 是否执行",
                    Sango.Log.LogType.World);
            }
        }

        /// <summary>
        /// 加载阶段2：解析剧本本体 JSON。
        /// 用流式 JsonTextReader 就地填充整个 Scenario.json。
        /// 注意：本方法不做"是否已加载"的判断，由调用方统一判断（见 LoadBaseContent）。
        /// </summary>
        public void LoadScenarioDataStage()
        {
            hantuPopulationSeason = null;
            hantuPopulationHistory = null;
            // 【参数界面结果】参数界面已经以剧本文件为底套用过预设并做过玩家修改；
            // 下面 Populate 会用文件里的 Variables 段（通常只含剧本显式字段）重建整个变量对象，
            // 把玩家改过的其余参数清回默认值。这里先留住界面结果，Populate 后再放回去。
            ScenarioVariables configuredVariables = Variables;
            try
            {
                // 【性能】用流式 JsonTextReader 就地填充，避免把整份存档读成一个 string 常驻内存
                // （大地图 / 后期存档可达数十 MB，ReadAllText 会制造同量级的 LOH 分配）。
                using (StreamReader sr = System.IO.File.OpenText(FilePath))
                using (JsonTextReader jr = new JsonTextReader(sr))
                {
                    JsonSerializer.CreateDefault().Populate(jr, this);
                }
                if (Info?.isSave == false && configuredVariables != null)
                {
                    // 恢复参数界面的结果（剧本 Variables 只是默认值，玩家的修改以界面结果为准）。
                    Variables = configuredVariables;
                }
                if (Info?.isSave == false && Variables != null)
                {
                    if (selectedHantuPopulationMode.HasValue)
                        Variables.hantuPopulationEnabled = selectedHantuPopulationMode.Value;
                    if (selectedHantuPopulationGrowthPreset.HasValue)
                        Variables.hantuPopulationGrowthPreset = selectedHantuPopulationGrowthPreset.Value;
                }
            }
            catch (JsonSerializationException e)
            {
                // 典型原因：上一次写档中途抛异常，文件被截断在半条记录上
                //（实测：Unexpected end when deserializing object. Path 'buildingSet.93.Id'）
                Sango.Log.Error(
                    $"[读档失败] 存档/剧本 JSON 结构损坏，已中止解析：{FilePath}\n{e.Message}",
                    Sango.Log.LogType.World);
                throw;
            }
            catch (System.Exception e)
            {
                Sango.Log.Error(
                    $"[读档失败] 解析存档/剧本时发生异常，已中止解析：{FilePath}\n{e.GetType().Name}: {e.Message}",
                    Sango.Log.LogType.World);
                throw;
            }
            finally
            {
                // 【重要】此处不能删除：Scenario.CommonData 带 [JsonProperty]（见本类 CommonData 定义），
                // 剧本 JSON 里内嵌了一份（往往残缺/陈旧的）CommonData 段，
                // 上面的 Populate 会用这份内嵌数据覆盖/清空阶段1从 Data/Common 文件解析出的完整通用数据。
                // 因此必须再用文件数据恢复一次，否则会出现通用数据丢失
                // （技能、特性、兵种、州郡等集合为空，直接影响开局与UI显示）。
                //
                // 【必须放进 finally】原来这段写在 Populate 之后：Populate 一抛异常就被整体跳过，
                // CommonData 停留在存档里那份（可能为 null 或残缺），之后每一次 IdRef 解析
                //（建筑类型、城市规模、官职、工作…）都会空引用，表现为 AI/渲染/UI/存档全线报错，
                // 实测一份半截存档能刷出 20 多种互不相干的堆栈。
                if (CommonData == null)
                {
                    // 截断发生在 commonData 段之前时连这份都没有：回退到 Data/Common 解析出的新实例
                    CommonData = GameData.Instance.LoadNewCommonData();
                }
                else
                {
                    GameData.Instance.LoadCommonData(CommonData);
                }

                // 【关键·读档跳月份】Populate 会把存档里的 IsAlive(true) 一并回填，
                // 覆盖掉加载流程开头（LoadBaseContent / StartScenarioRoutine）设的 IsAlive = false。
                // 读档是分帧协程（阶段2 之后还有多个 yield），这几帧里 Game.Update() 只要看到
                // Scenario.Cur.IsAlive 为 true 就会调 Scenario.Run()：此时 runForces 队列还是空的，
                // RunForces() 直接判定"所有势力行动完毕"，于是 TurnEnd(turnCount++) + IncreaseDate(day += 10)
                // 白跑一个旬 —— 每多加载一帧就多一个旬，三帧就是一个月，表现为"读档后日期跳月份"。
                // 因此这里必须把守卫压回 false，由 OnWorldLoaded → Start() 末尾再统一置 true。
                // 解析失败时同样要压回 false：否则半截场景会被 Scenario.Run() 继续驱动。
                IsAlive = false;
            }
        }

        /// <summary>
        /// 加载阶段3：读取地图二进制数据并触发剧本准备事件。
        /// 注意：本方法不做"是否已加载"的判断，由调用方统一判断（见 LoadBaseContent）。
        /// 读档时 Map.CellSet 可能已由存档 JSON 反序列化出来，但 Map.Load(this)
        /// 与 OnScenarioPrepare 事件仍必须执行，不能因为该判断被跳过。
        /// </summary>
        public void LoadMapDataStage()
        {
            Map.Load(this);

            GameEvent.OnScenarioPrepare?.Invoke(this);
        }

        // The map editor already owns the terrain and live grid. ItemStore and
        // other JSON converters need this scenario only during deserialization.
        internal void LoadForMapEditor()
        {
            var previous = Cur;
            try
            {
                Cur = this;
                IsAlive = false;
                LoadCommonDataStage();
                LoadScenarioDataStage();
                InitLoadLists();
            }
            finally { Cur = previous; }
        }

        public void LoadContent(string path)
        {
            LoadBaseContent();
            InitLoadLists();
        }

        /// <summary>
        /// 注册开局准备清单（prepareList / eventReciveList）。
        /// 从 LoadContent 提取出来，供同步流程与分帧加载协程 StartScenarioRoutine 共用。
        /// 【重要】必须在 Prepare()/Init() 之前调用，否则所有对象的开局准备
        /// （引用解析、名单挂接等，见各对象 OnScenarioPrepare）都会被整体跳过，
        /// 进游戏后会出现大量空引用（如武将 CurrentCity 未解析）。
        /// </summary>
        public void InitLoadLists()
        {
            prepareList.Add(forceSet);  // 要先初始化势力科技
            prepareList.Add(citySet);   // city 在 corps之前 以city为准
            prepareList.Add(corpsSet);
            prepareList.Add(personSet);
            prepareList.Add(buildingSet);
            prepareList.Add(troopsSet);
            prepareList.Add(fireSet);
            // 同盟也要走 prepare：原清单漏了它 → Alliance.ForceList 的解析永远不会被触发。
            prepareList.Add(allianceSet);

            eventReciveList.Add(personSet);
            eventReciveList.Add(buildingSet);
            eventReciveList.Add(citySet);
            eventReciveList.Add(troopsSet);
            eventReciveList.Add(forceSet);
            eventReciveList.Add(fireSet);
        }

        /// <summary>
        /// 分帧加载标记：为 true 时 OnWorldLoaded 被回调触发后直接返回，
        /// 由分帧加载协程 StartScenarioRoutine 在下一帧显式调用 OnWorldLoaded 完成世界初始化。
        /// 仅供 StartScenarioRoutine 使用，读档等同步流程保持原行为。
        /// </summary>
        internal bool deferOnWorldLoaded;

        public void LoadWorld()
        {
            // 地图路径缺失时不再把 null 交给 MapRender.LoadMap（原实现会抛 ArgumentNullException）。
            if (Map == null || string.IsNullOrEmpty(Map.FileName))
            {
                Sango.Log.Error("[世界加载失败] 地图数据为空或地图文件名缺失，已中止世界初始化；"
                    + "请检查剧本文件是否完整（可能被截断）", Sango.Log.LogType.World);
                return;
            }

            MapRender.Instance.Init();
            // 新地形管线接入：订阅 OnMapLoaded，在 LoadMap 触发时装配 TerrainSango 并停掉旧地形绘制。
            // 必须放在 OnWorldLoaded 订阅之前：让地形先就绪，世界初始化（相机定位、镜头限制）再执行。
            // 想回退旧地形：把 TerrainSangoBootstrap.Enabled 置 false 即可，旧管线原样工作。
            Sango.Render.TerrainSango.TerrainSangoBootstrap.Install();
            MapRender.Instance.OnMapLoaded += OnWorldLoaded;
            MapRender.Instance.LoadMap(Map.FileName);
        }

        public void OnWorldLoaded()
        {
            // 分帧加载模式下：MapRender.LoadMap 结束时会同步触发 OnMapLoaded 回调，
            // 此刻只完成了地图数据加载，世界初始化属于下一个进度阶段，
            // 因此这里直接返回，由 StartScenarioRoutine 在让出一帧后显式调用本方法。
            if (deferOnWorldLoaded)
                return;

            //// 【幂等保护】本方法有两条触发路径：MapRender.OnMapLoaded 事件 + 分帧协程显式调用。
            //// 若 LoadMap 的回调迟到（异步加载），会在 deferOnWorldLoaded 已经置回 false 之后才到达，
            //// 于是 Prepare() 被执行两次 —— Person.OnScenarioPrepare 会再次
            //// `Father.sonList.Add(this)` / `LikePersonList.Add(...)`，触发
            //// SangoObjectList 的 "不能重复添加" 并中断开局。
            //// IsAlive 在 Start() 里被置 true，可用作"世界已初始化过"的标记。
            //if (IsAlive)
            //    return;

            // 【分段打点】读档出现"地图已读完、界面没出来"时，这五条日志能直接指出中断在哪一段
            Sango.Log.Info("世界初始化[1/5] 逻辑地图 Map.Init", Sango.Log.LogType.World);
            GameEvent.OnWorldLoadEnd?.Invoke(this);
            this.Map.Init(this);
            Sango.Log.Info("世界初始化[2/5] 剧本准备 Prepare", Sango.Log.LogType.World);
            GameEvent.OnScenarioPrepare?.Invoke(this);
            this.LoadModModify();
            this.Prepare();
            HantuPopulation.Prepare(this, initializeScenario: Info?.isSave == false);
            Sango.Log.Info("世界初始化[3/5] 剧本 Init", Sango.Log.LogType.World);
            this.Init(this);
            // 战争迷雾：地图、城池、部队都已就绪，按剧本开关初始化并全量重算一次视野。
            // 放在 Init 之后是为了拿到全部视野源；放在 Start 之前是为了首帧渲染就带正确遮罩。
            FogSystem fogSystem = FogSystem.Instance;
            if (fogSystem != null)
                fogSystem.OnWorldReady(this);
            // 地图与城池都已就绪：优先同步读取 Save/RouteCache 下的预热文件
            RouteCachePersistence.TryLoadSync(this);
            // 【新开局 · 忠诚度自检】只对新开局生效；读档必须保留玩家存档里的真实忠诚，
            // 不能被兜底逻辑覆盖。见 FixupInitialLoyalty 的说明。
            if (Info != null && !Info.isSave)
                FixupInitialLoyalty();
            Sango.Log.Info("世界初始化[4/5] 控制器 Reset", Sango.Log.LogType.World);
            GameController.Instance.Reset();
            Sango.Log.Info("世界初始化[5/5] 进入游戏 Start", Sango.Log.LogType.World);
            this.Start();
            // 【AI 预热】首个 PriorityAction 调用含约 32ms 的首次 JIT/初始化，
            // 放在加载阶段跑一次，避免落到第一个 AI 帧。只读评估，不写协同计划。
            TroopAIUtility.Warmup(this);
            FrontPlanner.Warmup(this);
            MapRender.Instance.OnMapLoaded -= OnWorldLoaded;
            Sango.Log.Info("世界初始化完成", Sango.Log.LogType.World);
        }

        /// <summary>
        /// 【新开局 · 忠诚度自检】把"在职武将"里明显非法的忠诚度修正为 100。
        ///
        /// 【背景】剧本 JSON 的在职武将数据里存在 loyalty = 0 的条目（例如乌丸 / 羌 / 山越 /
        /// 南蛮头目与贼将），忠诚 0 会让武将在登用、离间、褒赏、叛逃等判定里被当成
        /// "随时反水"，玩家会看到一批开局即处于异常低忠诚的在职武将。
        ///
        /// 【只修在职】口径为 state ∈ [君主, 普通]（1~4）。在野 / 俘虏 / 未发现 / 死亡，
        /// 以及没有有效势力归属的对象都不处理。
        /// 【只修非法值】只把 loyalty &lt;= 0 视为非法：120 / 150 / 250 这类高于 100 的值
        /// 是原版合法的"死忠"档位（亲爱 / 义兄弟 / 君主），必须保留。
        /// 【只在新开局执行】读档时保留存档里的真实值，避免覆盖玩家局面。
        /// </summary>
        void FixupInitialLoyalty()
        {
            if (personSet == null)
                return;

            int fixedCount = 0;
            for (int i = 0; i < personSet.Count; i++)
            {
                Person person = personSet[i];
                if (person == null || person.BelongForce == null)
                    continue;

                // 在职：君主(1) / 都督(2) / 太守(3) / 普通(4)
                if (person.state < (int)PersonStateType.Governor || person.state > (int)PersonStateType.Normal)
                    continue;

                if (person.loyalty > 0)
                    continue;

                int oldLoyalty = person.loyalty;
                person.loyalty = 100;
                fixedCount++;
                Sango.Log.Info($"[开局自检] 在职武将<{person.Name}>（{person.BelongForce.Name}）忠诚度异常({oldLoyalty})，已修正为100");
            }

            if (fixedCount > 0)
                Sango.Log.Info($"[开局自检] 共修正 {fixedCount} 名在职武将的忠诚度");
        }

        /// <summary>
        /// 加载数据阶段失败时的兜底：中止加载、回到开始页面并提示玩家。
        ///
        /// 与 <c>Player.OnLoadFailed</c> 同一条思路，区别是这里服务于协程：
        /// 协程里抛出的异常不会回传到 <c>Player.LoadFromFile</c> 的 try/catch，
        /// 若不在此收尾，游戏会带着"只加载了一半"的剧本继续跑。
        /// 每一步都单独兜一层 —— 失败时场景本身就是半成品，收尾动作自己也可能再抛。
        /// </summary>
        /// <param name="scenario">加载失败的剧本</param>
        /// <param name="e">原始异常</param>
        static void AbortLoadOnError(Scenario scenario, System.Exception e)
        {
            Sango.Log.Error(
                $"[读档失败] 数据加载中断，已中止并返回开始页面：{e.GetType().Name}: {e.Message}\n{e.StackTrace}",
                Sango.Log.LogType.World);
            LoadingProgress.Report("剧本加载失败", 1f);

            try
            {
                if (scenario != null)
                    scenario.IsAlive = false;
            }
            catch (System.Exception inner)
            {
                Sango.Log.Error("读档失败收尾：停止剧本运行出错 " + inner.Message);
            }

            try
            {
                CurSelected = null;
                ScenarioLifecycle.BeginShutdown();
            }
            catch (System.Exception inner)
            {
                Sango.Log.Error("读档失败收尾：剧本收尾出错 " + inner.Message);
            }

            try
            {
                Window.Instance.CloseAll();
                Window.Instance.DestroyAll();
                Window.Instance.Open("window_start");
            }
            catch (System.Exception inner)
            {
                Sango.Log.Error("读档失败收尾：返回开始页面出错 " + inner.Message);
            }

            try
            {
                GameDialog.Instance.Open(GameDialog.DialogStyle.Normal,
                    "剧本加载失败，已返回开始页面。请查看日志了解失败原因。", null);
            }
            catch (System.Exception inner)
            {
                Sango.Log.Error("读档失败提示弹窗打开失败: " + inner.Message);
            }

            LoadingProgress.Reset();
        }

        /// <summary>
        /// 分帧开局协程：与同步版 StartScenario(scenario, ShortScenario) 行为一致，
        /// 但把加载拆成"解析通用数据 → 解析剧本数据 → 构建开局势力 → 读取地图数据 → 初始化世界"
        /// 五个阶段，每个重阶段之间让出一帧，使 loading 界面上的进度文本能够真正渲染出来，
        /// 玩家不再只看到一张静止的"加载中"图。
        /// 仅用于"选择剧本 → 进入游戏"的新开局流程；读档等其余流程仍走同步的 StartScenario。
        /// </summary>
        /// <param name="scenario">要启动的剧本</param>
        /// <param name="addData">自建势力/自建武将数据</param>
        /// <returns>协程迭代器</returns>
        public static System.Collections.IEnumerator StartScenarioRoutine(Scenario scenario, ShortScenario addData)
        {
            var stages = LoadScenarioStages(scenario, addData);
            try
            {
                while (true)
                {
                    bool more;
                    try { more = stages.MoveNext(); }
                    catch (Exception error)
                    {
                        AbortLoadOnError(scenario, error);
                        yield break;
                    }
                    if (!more) yield break;
                    yield return stages.Current;
                    if (Cur != scenario) yield break;
                }
            }
            finally
            {
                (stages as IDisposable)?.Dispose();
                if (Cur == scenario || Cur == null) LoadingProgress.Reset();
            }
        }

        static System.Collections.IEnumerator LoadScenarioStages(Scenario scenario, ShortScenario addData)
        {
            // 开局前拍一次事件基线（与同步版 StartScenario 保持一致）
            GameEventBaseline.CaptureIfNeeded();

            GameRandom.Init();
            Cur = scenario;
            scenario.IsAlive = false;
            GameEvent.OnScenarioLoadStart?.Invoke(scenario);

            // 分阶段计时打点：用于确认各阶段实际耗时，指导后续优化方向
            System.Diagnostics.Stopwatch stopwatch = System.Diagnostics.Stopwatch.StartNew();
            long lastElapsed = 0;

            // 与 LoadBaseContent 开头保持一致的"是否加载过 base"判断，且只判断这一次
            // （阶段方法内部不再各自判断，否则读档时会跳过 Map.Load 与 OnScenarioPrepare，
            //   导致 Map.CellSet 已从存档 JSON 反序列化出来却仍有数据处理缺失）
            bool needParseContent = scenario.Map == null || scenario.Map.CellSet == null;

            if (needParseContent)
            {
                // 阶段1：解析通用数据（Data/Common 全部 JSON + 武将库实例化）
                LoadingProgress.Report("解析通用数据", 0.05f);
                scenario.LoadCommonDataStage();
                Sango.Log.Info(string.Format("加载阶段[解析通用数据]耗时:{0}毫秒", stopwatch.ElapsedMilliseconds - lastElapsed));
                lastElapsed = stopwatch.ElapsedMilliseconds;
                yield return null;

                // 阶段2：解析剧本本体 JSON
                LoadingProgress.Report("解析剧本数据", 0.25f);
                scenario.LoadScenarioDataStage();
                Sango.Log.Info(string.Format("加载阶段[解析剧本数据]耗时:{0}毫秒", stopwatch.ElapsedMilliseconds - lastElapsed));
                lastElapsed = stopwatch.ElapsedMilliseconds;
                yield return null;
            }

            // 阶段3：注册开局准备清单 + 合并自建势力/自建武将数据
            // InitLoadLists 即同步流程中 LoadContent 的后半段（prepareList/eventReciveList 注册），
            // 漏掉它会导致 Prepare()/Init() 遍历空清单、所有对象的 OnScenarioPrepare 被跳过，
            // 进游戏后武将 CurrentCity 等引用未解析而大量空引用。
            LoadingProgress.Report("构建开局势力", 0.45f);
            scenario.InitLoadLists();
            ApplyShortScenario(scenario, addData);
            Sango.Log.Info(string.Format("加载阶段[构建开局势力]耗时:{0}毫秒", stopwatch.ElapsedMilliseconds - lastElapsed));
            lastElapsed = stopwatch.ElapsedMilliseconds;
            yield return null;

            scenario.CheckPlayer();
            GameEvent.OnScenarioLoadEnd?.Invoke(Cur);
            GameEvent.OnWorldLoadStart?.Invoke(Cur);

            // 阶段4：读取地图数据
            // 先执行 LoadMapDataStage（即 Map.Load：读取逻辑层地图二进制，
            // 其中会设置 Map.FileName 与 CellSet，同步流程中由 LoadBaseContent 调用），
            // 再执行 LoadWorld 构建渲染层地图。
            // deferOnWorldLoaded 使 LoadMap 末尾触发的 OnWorldLoaded 直接返回，
            // 世界初始化被推迟到下一阶段单独执行
            LoadingProgress.Report("读取地图数据", 0.55f);
            scenario.LoadMapDataStage();
            if (scenario.Map == null || string.IsNullOrEmpty(scenario.Map.FileName))
            {
                // LoadWorld 内部也会兜底返回，但协程如果继续走 OnWorldLoaded，
                // 就会在半成品地图上初始化世界并持续空引用；这里直接走统一的读档失败收尾。
                throw new InvalidOperationException("地图缺失，无法初始化世界");
            }
            scenario.deferOnWorldLoaded = true;
            try { scenario.LoadWorld(); }
            finally { scenario.deferOnWorldLoaded = false; }
            Sango.Log.Info(string.Format("加载阶段[读取地图数据]耗时:{0}毫秒", stopwatch.ElapsedMilliseconds - lastElapsed));
            lastElapsed = stopwatch.ElapsedMilliseconds;
            yield return null;

            // 阶段5：初始化游戏世界（Map.Init → Prepare → Init → Start，含界面切换）
            LoadingProgress.Report("初始化世界", 0.8f);
            scenario.OnWorldLoaded();
            Sango.Log.Info(string.Format("加载阶段[初始化世界]耗时:{0}毫秒", stopwatch.ElapsedMilliseconds - lastElapsed));

        }

        //public override void Load(BinaryReader reader)
        //{
        //    Info.Load(reader);

        //}

        //public bool Save(string path)
        //{
        //    XmlDocument xmlDocument = new XmlDocument();
        //    xmlDocument.AppendChild(xmlDocument.CreateXmlDeclaration("1.0", "UTF-8", null));//xml文件头
        //    XmlLoader.Save(this, xmlDocument, "Scenario");
        //    using (Stream stream = System.IO.File.Open(path, FileMode.Create, FileAccess.Write))
        //    {
        //        using (XmlTextWriter writer = new XmlTextWriter(stream, new UTF8Encoding(false)))
        //        {
        //            writer.Formatting = Formatting.Indented;
        //            xmlDocument.Save(writer);
        //        }
        //    }
        //    return true;
        //}

        public static void OnModInitStart()
        {
            all_scenario_list.Clear();
            ShortScenario.all_scenario_info_list.Clear();
            string path = $"{Path.ContentRootPath}/Scenario";
            Directory.EnumFiles(path, "*.json", SearchOption.AllDirectories, (file) =>
            {
                Sango.Log.Info($"Find Scenario: {file}");
                Add(file);
                ShortScenario.Add(file);
            });

            path = $"{Path.CustomEditRootPath}/Scenario";
            Directory.EnumFiles(path, "*.json", SearchOption.AllDirectories, CustomScenarioFiles.RegisterFromDisk);

            // ---------------- 原版（三国志11 PK）剧本 ----------------
            // 约定：把 ScenXXX.S11 与同版本的 Scenario.s11 一起放进 Content/Scenario 目录，
            // 启动时自动为每个 Scen 生成一条剧本摘要，与普通剧本并列显示。
            // 真正开局时由 StartOpen311Scenario 加载骨架 JSON 再覆盖数值。
            string open311Dir = $"{Path.ContentRootPath}/Scenario";
            string open311Table = null;

            Directory.EnumFiles(open311Dir, "*.s11", SearchOption.TopDirectoryOnly, (file) =>
            {
                string fileName = System.IO.Path.GetFileName(file);
                if (fileName.StartsWith("Scenario", System.StringComparison.OrdinalIgnoreCase))
                    open311Table = file;
            });

            if (open311Table != null)
            {
                Directory.EnumFiles(open311Dir, "*.s11", SearchOption.TopDirectoryOnly, (file) =>
                {
                    string fileName = System.IO.Path.GetFileName(file);
                    if (fileName.StartsWith("Scenario", System.StringComparison.OrdinalIgnoreCase))
                        return;     // 静态表本身不是剧本

                    Sango.Log.Info($"Find Open311 Scenario: {file}");
                    ShortScenario.AddFromOpen311(file, open311Table);
                });
            }
        }

        public static void OnModInitEnd()
        {
            all_scenario_list.Sort((a, b) => CompareScenarioInfo(a?.Info, b?.Info));

            ShortScenario.all_scenario_info_list.Sort((a, b) => CompareScenarioInfo(a?.Info, b?.Info));
        }

        /// <summary>
        /// 剧本列表排序比较器。列表里可能混入 null 项或 Info 尚未解析的条目，
        /// 直接 a.Info.priority 会抛 NRE 并让 List.Sort 变成 InvalidOperationException。
        /// </summary>
        internal static int CompareScenarioInfo(ScenarioInfo a, ScenarioInfo b)
        {
            if (ReferenceEquals(a, b))
                return 0;
            if (a == null)
                return -1;
            if (b == null)
                return 1;
            if (a.priority != b.priority)
                return a.priority.CompareTo(b.priority);
            return a.id.CompareTo(b.id);
        }

        public static void StartScenario(Scenario scenario, List<int> playerList)
        {
            scenario.startPlayerList = playerList;
            StartScenario(scenario);
        }

        public static void StartScenario(Scenario scenario)
        {
            // 开局前拍一次事件基线（只在第一次真正拍，之后不再覆盖）。
            // 收尾时 ScenarioLifecycle 会按它把 GameEvent 的静态订阅整体还原回"开局前"，
            // 所以各系统不必再靠"每个类都写对称退订"来防泄漏。
            GameEventBaseline.CaptureIfNeeded();
            scenario.deferOnWorldLoaded = false;
            GameRandom.Init();
            Cur = scenario;
            scenario.IsAlive = false;
            GameEvent.OnScenarioLoadStart?.Invoke(scenario);
            Cur.LoadContent();
            Cur.CheckPlayer();
            GameEvent.OnScenarioLoadEnd?.Invoke(Cur);
            GameEvent.OnWorldLoadStart?.Invoke(Cur);
            Cur.LoadWorld();
            //Cur.OnWorldLoaded();
            //Event.OnScenarioEnd?.Invoke(Cur);
            //Cur = null;

            //var test = new DuelTestInstance(Cur.personSet.Get(3), Cur.personSet.Get(4), seed: 12345);  // 真实武将
            //test.OnLog = Debug.Log;
            //test.Run();

            // 或临时造人
            //new DuelTestInstance("吕布", 95, "赵云", 88, seed: 1).Run();

            //// 或手动组装 Param
            //var param = new Duel.Param();
            //param.person[0][0] = luBu;   // 直接塞真实 Person
            //param.person[1][0] = zhaoYun;
            //param.injuryLevel[i][j] = 0;    // 必须填 0（健康）
            //param.hp[i][j] = Duel.MaxHP;
            //var duel = new Duel(mySystem, param);
            //duel.Init();
            //while (!duel.OnPhase(0)) { }
            //duel.ResultHandler();

        }

        public static void StartScenario(Scenario scenario, ShortScenario addData)
        {
            // 同 StartScenario(Scenario)：开局前拍一次事件基线
            GameEventBaseline.CaptureIfNeeded();

            GameRandom.Init();
            Cur = scenario;
            scenario.IsAlive = false;
            GameEvent.OnScenarioLoadStart?.Invoke(scenario);
            Cur.LoadContent();

            // 合并自建势力/自建武将数据（与分帧加载协程共用同一实现）
            ApplyShortScenario(scenario, addData);

            Cur.CheckPlayer();
            GameEvent.OnScenarioLoadEnd?.Invoke(Cur);
            GameEvent.OnWorldLoadStart?.Invoke(Cur);
            scenario.deferOnWorldLoaded = false;
            Cur.LoadWorld();
        }

        /// <summary>
        /// 原版（三国志11 PK）剧本开局。
        ///
        /// 流程：加载骨架 Scenario.json（地图 / 坐标 / 通用数据）→ 解析 .s11 覆盖数值 → 走标准开局。
        /// 地图固定 DefaultMap，原版坐标按 -28 偏移居中（见 Open311ScenarioImporter.MapOffset）。
        /// </summary>
        public static void StartOpen311Scenario(ShortScenario shortScenario)
        {
            Scenario scenario = CreateFromOpen311(shortScenario);
            if (scenario != null)
                StartScenario(scenario);
        }

        /// <summary>
        /// 由原版剧本生成一个已导入数值的 <see cref="Scenario"/>（不启动）。
        ///
        /// 用于"选择剧本 → 选势力 → 开局"流程：UIScenarioSelect 选中原版剧本时调用它，
        /// 把 CurSelected 换成"骨架 + 原版数值"，后续界面与开局流程无需感知来源。
        /// </summary>
        public static Scenario CreateFromOpen311(ShortScenario shortScenario)
        {
            if (shortScenario == null || !shortScenario.IsOpen311)
            {
                Log.Error("CreateFromOpen311: 传入的不是原版剧本");
                return null;
            }

            // 1) 骨架（地图 / 坐标 / 通用数据沿用现有剧本）
            string basePath = Path.FindFile("Scenario/Scenario.json");
            if (string.IsNullOrEmpty(basePath))
            {
                Log.Error("CreateFromOpen311: 找不到骨架剧本 Scenario/Scenario.json");
                return null;
            }
            Scenario scenario = new Scenario(basePath);

            // 骨架必须先 LoadContent：集合（forceSet/citySet/personSet）由 JSON 反序列化填充，
            // 没走过这一步时 SangoObjectSet 的内部数组还是默认长度，后面按下标覆盖会越界。
            scenario.LoadContent();

            // 2) 原版数据
            Open311ScenarioData data = new Open311ScenarioData();
            string error;
            if (!Open311ScenarioParser.ParseScen(shortScenario.Open311ScenPath, data, out error))
            {
                Log.Error($"原版剧本解析失败：{error}");
                return null;
            }
            if (!string.IsNullOrEmpty(shortScenario.Open311ScenarioPath))
            {
                if (!Open311ScenarioParser.ParseScenario(shortScenario.Open311ScenarioPath, data, out error))
                    Log.Warning($"原版静态表解析失败（城市名等可能缺失）：{error}");
            }

            // 3) 覆盖内存
            if (!Open311ScenarioImporter.Apply(data, scenario, out error))
            {
                Log.Error($"原版数据导入失败：{error}");
                return null;
            }

            return scenario;
        }

        /// <summary>
        /// 把 ShortScenario（自建势力/自建武将数据）合并进已加载的剧本。
        /// 从 StartScenario(scenario, ShortScenario) 中提取出来，
        /// 供同步开局流程与分帧加载协程 StartScenarioRoutine 共用。
        /// </summary>
        /// <param name="scenario">目标剧本（调用方需保证其已通过 LoadContent 加载完毕）</param>
        /// <param name="addData">自建数据</param>
        static void ApplyShortScenario(Scenario scenario, ShortScenario addData)
        {
            if (addData == null) return;

            //准备军团
            addData.forceSet.ForEach(force =>
            {
                if (force.IsAppend)
                {
                    Force targetForce = new Force();
                    targetForce.Id = force.Id;
                    targetForce.Flag = force.Flag;
                    targetForce.Governor = force.Governor;
                    targetForce.NationId = force.Nation;
                    // 自建势力携带编辑器里设定的初始爵位；未设置(0)时由运行时按城池数自动晋升
                    targetForce.TitleId = force.TitleId;
                    // 初始科技树入口：随机同步当前剧本里某个势力的（排除异族），见 PickRandomInitTechniques。
                    // 原先这里固定给一套 {1,5,9,13,17,21,25,29,33}（全系 1 级根节点），
                    // 等于自建势力开局科技树和剧本势力完全脱节（剧本里各势力根节点并不相同）。
                    targetForce.InitTechniques.FromArray(PickRandomInitTechniques(scenario));

                    scenario.forceSet.Add(targetForce);

                    // 生成第一军团
                    Corps corps = new Corps();
                    corps.number = 1;
                    corps.BelongForceId = force.Id;
                    corps.Comander = force.Governor;
                    scenario.corpsSet.Add(corps);

                    force.CapitalCorps = corps.Id;
                }
            });

            if (addData.citySet != null)
            addData.citySet.ForEach(city =>
            {
                if (city == null) return;
                if (city.BelongForceId > 0)
                {
                    // 【防御】自建数据里缺少对应势力 / 目标城里没有这座城时直接跳过，
                    // 否则 force.IsAppend 或 c.BelongForceId 会空引用，整局读档失败。
                    ShortForce force = addData.forceSet != null ? addData.forceSet.Get(city.BelongForceId) : null;
                    if (force == null || !force.IsAppend) return;

                    City c = scenario.citySet != null ? scenario.citySet.Get(city.Id) : null;
                    if (c == null)
                    {
                        Sango.Log.Warning($"*[剧本] 自建城池 Id={city.Id} 在目标剧本中不存在，已跳过归属设置");
                        return;
                    }

                    city.BelongCorpsId = force.CapitalCorps;

                    bool isCapitalCity = city.Id == force.CapitalCity;

                    c.BelongForceId = force.Id;
                    c.BelongCorpsId = force.CapitalCorps;

                    // 准备兵装,钱粮和士兵
                    c.food = 43000 - 3000 * scenario.Variables.difficulty;
                    c.gold = 4300 - 300 * scenario.Variables.difficulty;
                    c.troops = 11000 - 1000 * scenario.Variables.difficulty + (isCapitalCity ? 10000 : 0);
                    c.security = 90 - 5 * scenario.Variables.difficulty;
                    c.morale = 85 - 5 * scenario.Variables.difficulty;
                    // 自建城池配置的特性一并带到运行期城池（Init 时按 featureIds 解析）
                    c.featureIds = city.featureIds != null ? (int[])city.featureIds.Clone() : null;
                    int k = 5500 - 500 * scenario.Variables.difficulty;
                    c.itemStore.Add(2, k);
                    c.itemStore.Add(3, k);
                    c.itemStore.Add(4, k);
                    k = 2500 - 500 * scenario.Variables.difficulty;
                    c.itemStore.Add(5, k);
                }
            });

            addData.personSet.ForEach(x =>
            {
                if (x.PersonLib != null)
                {
                    Person person = Person.FormLib2(x.PersonLib);
                    person.Id = x.Id;
                    scenario.personSet.Add(person);
                    person.BelongCityId = x.BelongCityId;
                    person.CurrentCityId = x.BelongCityId;
                    person.BelongForceId = x.BelongForceId;
                    person.state = x.state;
                    person.type = (int)PersonType.Custom;
                    // 仅在开局时调整本局副本的出生年，保留原寿命，跨年和读档仍按出生年计算年龄。
                    if (scenario.Info != null && !PersonLifeCycle.UsesCustomAppearanceYear(scenario, person))
                    {
                        int birthYear = scenario.Info.year - 16;
                        if (person.yearBorn > 0 && person.yearDead > person.yearBorn)
                            person.yearDead += birthYear - person.yearBorn;
                        person.yearBorn = birthYear;
                    }

                    if (PersonLifeCycle.ShouldDeferCustomAppearance(scenario, person))
                    {
                        person.state = (int)PersonStateType.Invalid;
                    }
                    else if (person.state == (int)PersonStateType.Normal || person.state == (int)PersonStateType.Governor)
                    {
                        person.loyalty = 100;
                        // 【防御】归属城在目标剧本 / 自建数据里都可能缺失（删城后的旧自建数据），
                        // 直接索引会 NRE / IndexOutOfRange，导致读档整体失败。
                        City city = scenario.citySet != null ? scenario.citySet.Get(x.BelongCityId) : null;
                        ShortCity shortCity = addData.citySet != null ? addData.citySet.Get(x.BelongCityId) : null;
                        if (city != null && shortCity != null)
                        {
                            person.BelongCorpsId = System.Math.Max(city.BelongCorpsId, shortCity.BelongCorpsId);
                        }
                        else
                        {
                            Sango.Log.Warning($"*[剧本] 追加武将 Id={x.Id} 的归属城 Id={x.BelongCityId} 不存在，已跳过军团归属修正");
                        }
                    }
                    else if (person.state != (int)PersonStateType.Unemployed)
                    {
                        person.state = (int)PersonStateType.Invisible;
                        person.CurrentCityId = scenario.citySet.RandomGet().Id;
                    }

                    FixReletionship(ref person.MotherId, addData.personSet);
                    FixReletionship(ref person.FatherId, addData.personSet);
                    FixReletionship(ref person.LikePersonListId, addData.personSet);
                    FixReletionship(ref person.HatePersonListId, addData.personSet);
                }
            });

            List<Person> list = new List<Person>();
            addData.personSet.ForEach(x =>
            {
                if (x.PersonLib != null && x.PersonLib.Id > 20000 && x.PersonLib.BrotherListId != null && x.PersonLib.BrotherListId.Length > 0)
                {
                    list.Clear();
                    for (int i = 0; i < x.PersonLib.BrotherListId.Length; i++)
                    {
                        int bro = x.PersonLib.BrotherListId[i];
                        FixReletionship(ref bro, addData.personSet);
                        Person person = scenario.personSet.Get(bro);
                        if (person != null)
                        {
                            list.Add(person);
                        }
                    }

                    if (list.Count > 0)
                    {
                        Person person = scenario.personSet.Get(x.Id);
                        if (person != null)
                        {
                            person.BrotherId = person.Id;
                            list.ForEach(x => { x.BrotherId = person.Id; });
                        }
                    }
                }
            });
        }

        /// <summary>
        /// 自建势力找不到可同步对象时的兜底科技树入口（全系 1 级根节点）。
        ///
        /// 与原 <c>Open311ScenarioImporter.DefaultInitTechniques</c> 同一套 Id：
        /// 每行科技树的第一个节点，保证科技树面板非空、能正常研发。
        /// </summary>
        static readonly int[] FallbackInitTechniques = { 1, 5, 9, 13, 17, 21, 25, 29, 33 };

        /// <summary>
        /// 为玩家自建势力随机挑一份"初始科技"：从当前剧本里取一个**非异族**势力的科技树入口。
        ///
        /// 【读哪个字段】<see cref="Force.InitTechniques_list"/>（JSON 里序列化的 int[]），
        /// 不是 <see cref="Force.InitTechniques"/>（对象列表）。原因：
        /// 本方法跑在 <c>LoadContent()</c> 之后、<c>Prepare()</c> 之前，
        /// 此时 <c>Force.OnScenarioPrepare</c> 还没执行，对象列表一律是空的，
        /// 只有反序列化出来的 int[] 可用。
        ///
        /// 【为什么自己判异族】同上，<c>mGovernor</c> 尚未解析，
        /// <see cref="Force.IsBarbarian"/> 只能看到剧本里的 <c>forceType</c>（多数剧本没写这个键），
        /// 因此这里按 <c>Governor</c> Id 从人物池取出君主，再查异族配置表兜底判定。
        ///
        /// 【候选筛选】除异族外，还要求该势力的科技树入口**非空**：
        /// 剧本里的空位势力 / 未配置科技的势力没有可同步内容，选中它们等于给玩家一棵空树。
        ///
        /// 【返回值】返回数组副本，不与剧本里其它势力共享同一个数组实例。
        /// </summary>
        /// <param name="scenario">当前剧本（已完成 LoadContent）</param>
        /// <returns>科技树入口 Id 数组，至少包含兜底那一套</returns>
        static int[] PickRandomInitTechniques(Scenario scenario)
        {
            if (scenario == null || scenario.forceSet == null || scenario.forceSet.Count == 0)
                return FallbackInitTechniques;

            List<Force> candidates = new List<Force>();
            // SangoObjectSet 的下标就是 Id，0 号位是"默认空对象"槽位，从 1 开始扫
            for (int i = 1; i < scenario.forceSet.Count; i++)
            {
                Force force = scenario.forceSet[i];
                if (force == null) continue;
                if (IsBarbarianForce(scenario, force)) continue;

                int[] techniques = force.InitTechniques_list;
                if (techniques == null || techniques.Length == 0) continue;
                candidates.Add(force);
            }

            if (candidates.Count == 0)
            {
                Sango.Log.Warning("[剧本] 自建势力没有可同步科技的势力（剧本里找不到非异族的科技树配置），改用兜底科技树");
                return FallbackInitTechniques;
            }

            Force source = candidates[GameRandom.Range(candidates.Count)];
            int[] picked = source.InitTechniques_list;
            int[] copy = new int[picked.Length];
            Array.Copy(picked, copy, picked.Length);

            Person governor = source.Governor > 0 ? scenario.personSet.Get(source.Governor) : null;
            string sourceName = governor != null ? governor.Name : $"势力{source.Id}";
            Sango.Log.Info($"[剧本] 自建势力初始科技：随机同步自{sourceName}（{copy.Length} 个科技树入口）");

            return copy;
        }

        /// <summary>
        /// 判断剧本中的某个势力是否为异民族势力（自建势力同步科技时排除用）。
        ///
        /// 【双判据】优先看剧本数据里的 <c>forceType</c>；剧本没写这个键时（本项目多数剧本如此），
        /// 按君主是否属于异民族部落兜底 —— 与 <see cref="Force.IsBarbarian"/> 的口径一致，
        /// 只是这里君主对象还没解析好，改成按 Id 现取 + 查 <see cref="BarbarianConfig"/>。
        /// </summary>
        /// <param name="scenario">当前剧本</param>
        /// <param name="force">待判定的势力</param>
        /// <returns>是异民族返回 true</returns>
        static bool IsBarbarianForce(Scenario scenario, Force force)
        {
            if (force.forceType == (int)ForceType.Barbarian)
                return true;

            if (scenario == null || scenario.personSet == null || force.Governor <= 0)
                return false;

            Person governor = scenario.personSet.Get(force.Governor);
            if (governor == null)
                return false;

            if (governor.barbarianTribe > 0)
                return true;

            return BarbarianConfig.IsBarbarian(governor.Id, governor.Name);
        }

        static void FixReletionship(ref int r, SangoObjectSet<ShortPerson> objectSet)
        {
            if (r == 0) return;
            if (r <= 10000) return;
            int dst = r;
            ShortPerson shortPerson = objectSet.Find(x => { return x.PersonLib != null && x.PersonLib.Id == dst; });
            if (shortPerson == null) return;
            r = shortPerson.Id;
        }

        static void FixReletionship(ref int[] r, SangoObjectSet<ShortPerson> objectSet)
        {
            if (r == null || r.Length == 0) return;
            for (int i = 0; i < r.Length; i++)
            {
                FixReletionship(ref r[i], objectSet);
            }
        }

        public override void Clear()
        {
            // 【退出卡顿修复】清场会逐个 Clear 建筑 / 部队，触发 OnBuildingDestroyed / OnTroopClear。
            // 迷雾系统若在每个事件里都做一次整图重算并上传遮罩/刷新小地图，玩家侧几十到几百个对象
            // 就要连续全图重建几十到几百次，手机端退出剧本返回主菜单会卡住几十秒。
            // 必须在下面的 prepareList 循环之前置位，本次剧本清场期间不再响应这些结构变化事件；
            // 下一次剧本世界就绪（FogSystem.OnWorldReady）会自动复位。
            FogSystem.Instance?.BeginScenarioShutdown();

            for (int i = 0; i < prepareList.Count; ++i)
            {
                prepareList[i].ForEach(o => { o.Clear(); });
            }

            GameEvent.OnGameShutdown -= OnGameShutdown;
            GameEvent.OnGamePause -= OnGamePause;
            GameEvent.OnGameResume -= OnGameResume;
            MapRender.Instance.OnMapLoaded -= OnWorldLoaded;
            IsAlive = false;
            runForces.Clear();
            CurRunForce = null;
            HasTurnStarted = HasTurnEnded = false;
            turnProgress = null;
            forceCountHistory.Clear();
            forceCountTurns.Clear();
            forceSet.Clear();
            corpsSet.Clear();
            citySet.Clear();
            personSet.Clear();
            troopsSet.Clear();
            buildingSet.Clear();
            fireSet.Clear();
            allianceSet.Clear();
            // 在途武将表是运行期派生容器，不随存档走，清场时必须一起清掉，
            // 否则会残留上一局的 Person 引用
            actors.Clear();
            actorIdSet.Clear();

            base.Clear();
            CommonData = null;
            Variables = null;
            if (Map != null)
            {
                Map.Clear();
                Map = null;
            }

           
            RelationMap = null;

            prepareList.Clear();
            eventReciveList.Clear();
        }

        public void OnGameShutdown()
        {
            // 用 finally 保证 Cur 一定被置空:
            // 读档失败时剧本只初始化了一半,End/Clear 很可能在中途抛异常,
            // 若不置空,下一次开局会拿到这个半成品,连带后续步骤全部错乱。
            try
            {
                End();
                Clear();
            }
            finally
            {
                Cur = null;
            }
        }
        public void OnGamePause()
        {
            isThreadPause = true;
        }
        public void OnGameResume()
        {
            isThreadPause = false;
        }



        // 在Prepare之后
        public override void Init(Scenario scenario)
        {
            CommonData.Init(this);

            GameEvent.OnGameShutdown += OnGameShutdown;
            GameEvent.OnGamePause += OnGamePause;
            GameEvent.OnGameResume += OnGameResume;

            SeasonType cur_season = GameDefine.SeasonInMonth[Info.month - 1];
            MapRender.Instance.ChangeSeason((int)cur_season);

            // 初始化路径缓存
            cityPathMap = new Dictionary<long, List<City>>();
            cityDirectPath = new Dictionary<string, List<Cell>>();

            for (int i = 0; i < prepareList.Count; ++i)
            {
                prepareList[i].ForEach(o => { o.Init(this); });
            }

            // 光环缓存全量刷新：读档 / 新建部队时，光环源的补挂顺序可能晚于目标部队，
            // 导致 ZOC / 移动力 / 气力上限等缓存字段还是默认值。这里按当前覆盖关系重写一遍。
            AuraManager.RefreshAllCaches(this);

            // 据点距离双表：必须在所有对象 Init 之后（此时 City.NeighborList 才填好）。
            // 与 cityPathMap 的区别：那个是"按需 BFS + 逐对缓存"，本表是"一次算全表"，
            // 对应原版 ai_.kyoten_distance，供 AI 每回合大量取城距使用。
            cityDistanceTable = new CityDistanceTable();
            cityDistanceTable.Build(this);

            if (RelationMap == null)
            {
                int forceCount = forceSet.Count;
                RelationMap = new int[forceCount][];
                for (int i = 0; i < forceCount; ++i)
                {
                    RelationMap[i] = new int[forceCount];
                }

                // 新开剧本：所有势力之间中立（原版 force_set_like(50)）
                for (int i = 0; i < forceCount; ++i)
                {
                    for (int j = i + 1; j < forceCount; ++j)
                    {
                        RelationMap[i][j] = DiplomacyRules.DefaultLike;
                        RelationMap[j][i] = DiplomacyRules.DefaultLike;
                    }
                }
            }
            else
            {
                // 【关系值尺度迁移 —— 值域探测（方案 A）】
                // 旧版本 RelationMap 存的是 raw(-5000~5000)，`like = 50 + raw/100`；
                // 现在改为与 Open311 `Force::like_` 同尺度的 0~100
                //（原版剧本文件里的 like 也是 0~100，直接加载无需转换）。
                //
                // 探测规则：
                //   a) 任一值落在 0~100 之外 → 旧格式（raw 会有几千的绝对值）；
                //   b) 非对角值**全为 0** → 旧格式的"新开局"存档。
                //      旧格式 raw=0 表示 like 50（中立），全表 0 时值域探测发现不了，
                //      若直接当新格式读会变成"全员险恶 0"，外交全线崩坏；
                //      而新格式下中立是 50，合法数据不可能出现全零表。
                // 加载原版剧本时其值天然在 0~100 内且非全零，不会误触发迁移
                // —— 这正是选择"值域探测"而非"版本号"的原因。
                int rows = RelationMap.Length;
                bool legacy = false;
                bool allZero = true;
                for (int i = 0; i < rows && !legacy; ++i)
                {
                    int[] row = RelationMap[i];
                    if (row == null) continue;
                    for (int j = 0; j < row.Length; ++j)
                    {
                        if (i != j && row[j] != 0)
                            allZero = false;

                        if (row[j] < 0 || row[j] > DiplomacyRules.MaxLike)
                        {
                            legacy = true;
                            break;
                        }
                    }
                }

                if (!legacy && allZero && rows > 1)
                    legacy = true;

                if (legacy)
                {
                    for (int i = 0; i < rows; ++i)
                    {
                        int[] row = RelationMap[i];
                        if (row == null) continue;
                        for (int j = 0; j < row.Length; ++j)
                        {
                            int like = DiplomacyRules.DefaultLike + row[j] / 100;
                            // 超范围修正（raw 可能超界，换算后同样要钳）
                            if (like < 0) like = 0;
                            else if (like > DiplomacyRules.MaxLike) like = DiplomacyRules.MaxLike;
                            row[j] = like;
                        }
                    }
                    Sango.Log.Info("[关系值]检测到旧格式关系表（raw 尺度），已迁移为 0~100");
                }
            }

            GameEvent.OnScenarioInit?.Invoke(this);
        }

        /// <summary>
        /// 在Init之前
        /// </summary>
        public void Prepare()
        {
            CommonData.Prepare(this);

            for (int i = 0; i < prepareList.Count; ++i)
            {
                prepareList[i].ForEach(o => { o.OnScenarioPrepare(this); });
            }
            // 【配属】自建 / 古代武将没有剧本指定归属时随机落地
            // （对应 Open311 Game::init_person 的 person_dispatch 兜底）。
            // 必须在 OnScenarioPrepare 之后：那时对象引用才解析完成，能判断归属是否为空。
            PersonLifeCycle.EnsureSpawned(this);

            // 【部队名单】allTroops / allAttackTroops 不参与存档，读档 / 开局后一律为空，
            // 必须在武将归属解析完（EnsureSpawned 之后）按部队池重建一次，
            // 否则一直在外的部队要等到回城才会重新出现在城市面板与 AI 统计里。
            // 运行期还有每势力回合开始的一次重建（Corps.OnForceTurnStart），两处口径一致。
            if (citySet != null)
            {
                for (int i = 0; i < citySet.Count; i++)
                {
                    City c = citySet[i];
                    if (c != null && c.IsAlive)
                        c.RebuildTroopLists();
                }
            }

            // 【生命周期】开局年份固化：老存档没有 startYear，读入为 0，
            // 这里补成当前年，否则寿终结算会永远处在"开局第一年"而永不触发。
            if (Info != null && Info.startYear <= 0)
                Info.startYear = Info.year;

            //MapRender.Instance.Update();
        }


        bool isThreadPause = false;
        public void Start()
        {
            // View 来自剧本 JSON 的 View 段；老存档 / 手工编辑过的剧本可能缺少该段，
            // 直接取 View.cameraPosition 会抛空引用并中断开局
            //（实战崩栈：OnWorldLoaded → Start）。
            if (MapRender.Instance != null && View != null)
                MapRender.Instance.SetCamera(View.cameraPosition, View.cameraRotation, View.cameraDistance, View.cameraZoomLevel, View.cameraUserPitch);

            RestoreTurnProgress();

            FormationSync.Preload(this);
            GameEvent.OnScenarioStart?.Invoke(this);

            // 界面切换前后各打一条：若只有前一条没有后一条，说明 Open("window_game") 卡住或抛异常
            Sango.Log.Info("进入游戏: 切换界面（关 start/loading、开 window_game）", Sango.Log.LogType.World);
            Window.Instance.Close("window_start");
            Window.Instance.Close("window_loading");
            Window.Instance.Close("window_game");
            Window.Instance.Open("window_game");
            Sango.Log.Info("进入游戏: 界面切换完成", Sango.Log.LogType.World);
#if SANGO_DEBUG_AI
            GameAIDebug.Instance.Init();
#endif



            GameController.Instance.Enabled = true;

            Run();

            IsAlive = true;
            if (useThreadRun)
            {
                task = Task.Run(() =>
                {
                    while (IsAlive)
                    {
                        if (!isThreadPause)
                        {
                            Run();
                            Thread.Sleep(1);
                        }
                        else
                        {
                            Thread.Sleep(100);
                        }
                    }
                });
            }
        }

        public void End()
        {
            GameEvent.OnScenarioEnd?.Invoke(this);
        }

        public void MakeForceQuene()
        {
            if (Info == null || forceSet == null)
                return;

            runForces.Clear();
            var queued = new HashSet<int>();
            // 玩家排到最前面
            if (Info.playerForceList != null)
            {
                for (int k = 0; k < Info.playerForceList.Length; k++)
                {
                    Force force = forceSet.Get(Info.playerForceList[k]);
                    if (force != null && force.IsAlive && queued.Add(force.Id))
                    {
                        force.ActionOver = false;
                        runForces.Enqueue(force);
                    }
                }

            }

            forceSet.ForEach(force =>
            {
                if (force.IsAlive)
                {
                    if (queued.Add(force.Id))
                    {
                        force.ActionOver = false;
                        runForces.Enqueue(force);
                    }
                }
            });
        }

        /// <summary>
        /// 把"本大回合还没行动"的势力提到待行动队列队首。
        ///
        /// 供控制权中途移交（玩家接管某势力）时调用：不调用的话，玩家接手的势力若已经排在队列后面，
        /// 要等前面所有势力都行动完才轮得到，手感上就像"点了参加却没反应"。
        ///
        /// 边界说明：
        ///   · 势力已行动完（不在队列里）时不做任何事 —— 控制权切换本身已经生效，
        ///     它会在下一次 <see cref="MakeForceQuene"/> 按 playerForceList 被排到大回合最前；
        ///   · 当前正在行动的势力（<see cref="CurRunForce"/>）也不在队列里，同样走上一条；
        ///   · 只做重排，不改任何回合状态，因此可以安全地在回合推进过程中调用。
        /// </summary>
        /// <param name="force">要提前行动的势力</param>
        /// <returns>是否真的调整了队列位置</returns>
        public bool PromoteForceToRunQueueHead(Force force)
        {
            if (force == null || runForces == null || runForces.Count == 0)
                return false;

            // Queue 不支持原地重排：整队取出后按"目标优先 + 其余保持原序"重建
            List<Force> pending = new List<Force>(runForces);
            int index = pending.IndexOf(force);
            if (index <= 0)
                return false;   // 不在队列中（已行动完）或本来就在队首

            pending.RemoveAt(index);
            pending.Insert(0, force);

            runForces.Clear();
            foreach (Force item in pending)
                runForces.Enqueue(item);

            return true;
        }

        public bool TurnStart()
        {
            if (HasTurnStarted) return true;
            EnsureForceCountHistory();
            for (int i = 1; i < personSet.Count; i++)
            {
                Person person = personSet[i];
                if (person != null && person.IsAlive)
                    person.OnTurnStart(this);
            }

            for (int i = 1; i < allianceSet.Count; i++)
            {
                Alliance a = allianceSet[i];
                if (a != null && a.IsAlive)
                    a.OnTurnStart(this);
            }

            // 【火焰遍历必须用**对象快照**，不能用下标范围】
            //
            // 曾经的写法是 `int fireCount = fireSet.Count; for (i = 1; i < fireCount; i++)`。
            // 这样只挡住了"新火焰分配到数组尾部"这一种情况，挡不住**空槽复用**：
            // SangoObjectSet.Add 的 Id 分配是「从 SearchingBeginIndex 起找第一个 null 槽」
            // （SangoObjectSet.cs:64-76），只要有火焰被 Clear 掉，新火焰就会拿到一个
            // **小于当前上界**的 Id，于是它在同一轮里被再次遍历 → 同回合连环蔓延，
            // 且行为会随槽位回收顺序漂移（同样的局面有时蔓延一次、有时蔓延三次）。
            //
            // 改为先把"本轮开始时活着的火焰"整体抄进 fireSnapshot，再遍历这份名单：
            // 无论新火焰拿到什么 Id，都不可能出现在本轮名单里，稳定地"每回合只蔓延一次"。
            fireSnapshot.Clear();
            fireSet.ForEach(f =>
            {
                if (f != null && f.IsAlive)
                    fireSnapshot.Add(f);
            });
            for (int i = 0; i < fireSnapshot.Count; i++)
                fireSnapshot[i].OnTurnStart(this);

            // 【逃兵】兵临城下的据点按 sqrt(troops) 逃兵 —— 对齐 Game::desertion
            // （s11_game_week.cpp:905-925）。原版按周结算，本项目一回合 = 一旬 = 原版一周。
            CityDesertion.OnTurnStart(this);

            GameEvent.OnTurnStart?.Invoke(this);

            allianceSet.RemoveAll(a => !a.IsAlive);

            // ---------- AI 性能与分层改造（方案 Phase 0 / 1） ----------
            // 每回合只构建一次世界快照，供各层决策做只读索引查询；
            // 各规划器 / 协同黑板按回合复位，避免跨回合残留。
            if (AIConfig.Instance.useWorldSnapshot)
            {
                AIWorldSnapshot.Build(this);
                if (AIConfig.Instance.useFrontPlanner)
                    FrontGraph.Build(this, AIWorldSnapshot.Current);
            }
            FrontPlanner.Clear();
            ComboPlanner.Clear();
            LogisticsPlanner.Clear();
            TacticalCoordinator.BeginTurn(Info.turnCount);
            AIThreatMap.BeginTurn(Info.turnCount);
            AIDiagnostics.BeginTurn(this);

            HasTurnStarted = true;
            return true;
        }

        // 同一帧内的回调可能新建演出。先播放完，再开始下个势力或变更日期。
        static bool PresentationPending() => ScenarioEventManager.IsPlayingNow || RenderEvent.Instance.EventCount > 0
            || Duel.DuelChallengeFlow.IsPending || Duel.DuelManager.Instance.IsDueling
            || DebateChallengeFlow.IsPending || DebateManager.Instance.IsDebating;

        public bool RunForces()
        {
            // 剧本测试模式：单势力推进时，等待玩家点击"下一势力"
            if (ScenarioTestMode.IsForceStepBlocked)
                return false;

            // 处理当前势力的逻辑
            if (CurRunForce != null && CurRunForce.IsAlive)
            {
                if (!CurRunForce.Run(this))
                    return false;
                else
                {
                    CurRunForce.OnForceTurnEnd(this);
                    GameEvent.OnForceTurnEnd?.Invoke(CurRunForce, this);
                    CurRunForce = null;

                    // 单势力模式：一个势力行动结束后挂起，等待下一次点击
                    if (ScenarioTestMode.ShouldBlockAfterForce())
                    {
                        ScenarioTestMode.NotifyForceCompleted();
                        return false;
                    }
                }
            }
            // 完成一轮
            if (PresentationPending()) return false;
            if (runForces.Count <= 0)
            {
                return true;
            }
            CurRunForce = runForces.Dequeue();
            while (!CurRunForce.IsAlive && runForces.Count > 0)
                CurRunForce = runForces.Dequeue();

            if (CurRunForce != null && CurRunForce.IsAlive)
            {
                Info.curForceId = CurRunForce.Id;
                Info.curForceName = CurRunForce.Name;
                CurRunForce.OnForceTurnStart(this);
                GameEvent.OnForceTurnStart?.Invoke(CurRunForce, this);
            }
            else
            {
                CurRunForce = null;
            }
            return false;
        }

        public bool TurnEnd()
        {
            if (HasTurnEnded) return true;

            // 1) 全池扫描：在野 / 未发现武将的随机游荡（对应 Open311 random_move 的全池遍历）。
            //    每个武将内部先做"停留回合数 + 概率"判断，绝大多数人一次比较就返回，
            //    真正的任务推进不在这里（见下面第 2 段）。
            for (int i = 1; i < personSet.Count; i++)
            {
                Person person = personSet[i];
                if (person != null && person.IsAlive)
                    person.OnTurnEnd(this);
            }

            // 2) 在途武将表：只推进"有未完成任务"的武将
            //    （对应 Open311 Game::update_person_order 只遍历 actors_）。
            //    先清理失效条目，再对快照遍历 —— 任务完成时会把武将移出表，
            //    直接遍历原表会在中途改动集合。
            UpdateActors();
            if (actors.Count > 0)
            {
                Person[] snapshot = actors.ToArray();
                for (int i = 0; i < snapshot.Length; i++)
                {
                    Person person = snapshot[i];
                    if (person != null && person.IsAlive && person.missionType != 0)
                        person.UpdateMission(this);
                }
            }

            for (int i = 1; i < allianceSet.Count; i++)
            {
                Alliance a = allianceSet[i];
                if (a != null && a.IsAlive)
                    a.OnTurnEnd(this);
            }

            // 【火焰遍历必须用对象快照】OnTurnEnd → SpreadFire 会在本轮追加新火焰，
            // 而 SangoObjectSet.Add 会**复用被 Clear 掉的空槽**（SangoObjectSet.cs:64-76），
            // 新火焰的 Id 往往小于当前上界 —— 用 `for (i = 1; i < fireSet.Count; i++)`
            // 挡不住它，本回合就会再蔓延一次，形成同回合连锁（火势指数级铺开）。
            // 详见 TurnStart 处同一问题的完整说明。
            fireSnapshot.Clear();
            fireSet.ForEach(f =>
            {
                if (f != null && f.IsAlive)
                    fireSnapshot.Add(f);
            });
            for (int i = 0; i < fireSnapshot.Count; i++)
            {
                // 快照里的火焰可能在前面几轮里被其它火焰/事件清掉，逐个确认
                Fire a = fireSnapshot[i];
                if (a != null && a.IsAlive)
                    a.OnTurnEnd(this);
            }

            HasTurnEnded = true;
            aiPlanning?.EndTurn(this);
            GameEvent.OnTurnEnd?.Invoke(this);
            return true;
        }

        public bool IncreaseDate()
        {
            SeasonType last_season = GameDefine.SeasonInMonth[Info.month - 1];
            Info.day += 10;

            bool hasYear = false;
            bool hasMonth = false;
            if (Info.day > 30)
            {
                Info.day -= 30;
                Info.month += 1;
                hasMonth = true;
                if (Info.month > 12)
                {
                    Info.month -= 12;
                    Info.year += 1;
                    hasYear = true;

                }
            }
            if (hasYear)
            {
                OnYearStart(this);
                GameEvent.OnYearUpdate?.Invoke(this);
            }
            if (hasMonth)
            {
                OnMonthStart(this);
                GameEvent.OnMonthStart?.Invoke(this);
                GameEvent.OnMonthUpdate?.Invoke(this);
            }
            OnDayStart(this);
            GameEvent.OnDayUpdate?.Invoke(this);
            OnDayEnd(this);
            if (hasMonth)
            {
                OnMonthEnd(this);
                GameEvent.OnMonthEnd?.Invoke(this);
            }
            if (hasYear)
            {
                OnYearEnd(this);
            }
            SeasonType cur_season = GameDefine.SeasonInMonth[Info.month - 1];
            if (cur_season != last_season)
            {
                OnSeasonStart(this);
                MapRender.Instance.ChangeSeason((int)cur_season);
                GameEvent.OnSeasonUpdate?.Invoke(this);
                OnSeasonEnd(this);
            }

            //if (Info.year == 500)
            //    IsAlive = false;

            return true;
        }
        float waitTime = 5;

        internal bool HasTurnStarted = false;
        internal bool HasTurnEnded = false;


        public void Run()
        {
            // 本帧是否完整推进完一个回合；摘要输出要等帧采样登记之后再执行。
            bool turnCompleted = false;

            using (AIDiagnostics.Measure(AIDiagPhase.ScenarioRun))
            {
                // 事件处理
                if (!RenderEvent.Instance.Update(this, Time.deltaTime))
                    return;

                // 剧本事件演出中：与上面的 RenderEvent 一样挡住整条回合推进。
                // 不挡的后果：事件停在"等玩家点对话框"时，本方法会继续往下跑完
                // TurnStart / RunForces / TurnEnd / IncreaseDate —— AI 势力在后台把整个回合推进完，
                // 玩家点完对话框回来时世界已经变了。
                if (PresentationPending())
                    return;

                if (!IsAlive)
                    return;
                //#if SANGO_DEBUG
                if (PauseTrunCount == Info.turnCount)
                    return;
                //#endif
                if (!TurnStart() || PresentationPending())
                    return;

                // 帧预算起点：放在 TurnStart 之后、RunForces 之前。
                // 之前放在 Run 首行会把 RenderEvent.Update / 事件演出 / 回合准备都算进 AI 预算，
                // 重帧时预算一上来就超，导致 AI 每帧只推进 1 支部队。
                AIDecisionScheduler.BeginFrame();

                if (!RunForces())
                    return;

                if (!TurnEnd() || PresentationPending())
                    return;

                Info.turnCount++;
                if (!IncreaseDate())
                    return;

                Sango.Log.Warning($"{GetDateStr()}  第{Info.turnCount}回");
                MakeForceQuene();

                // 剧本测试模式：单步回合暂停 / 达到目标回合自动结束
                if (ScenarioTestMode.Enabled)
                    ScenarioTestMode.NotifyTurnCompleted(this);

                HasTurnEnded = false;
                HasTurnStarted = false;

                waitTime = 1;

                // 整回合完成：等本帧的计时作用域结束后，再汇总本回合 AI 各层耗时并输出摘要。
                turnCompleted = true;
            }

            // 帧采样在 Scenario.Run 的计时作用域结束时才登记（含 mid-turn 让出帧），
            // 因此把摘要输出放在这里，保证完成回合的这一帧也被计入。
            if (turnCompleted)
                AIDiagnostics.EndTurn(this);
        }


        public override bool OnDayStart(Scenario scenario)
        {
            for (int i = 0; i < eventReciveList.Count; ++i)
            {
                eventReciveList[i].ForEach(o => { if (o.IsAlive) o.OnDayStart(this); });
            }
            return base.OnDayStart(scenario);
        }

        public override bool OnDayEnd(Scenario scenario)
        {
            for (int i = 0; i < eventReciveList.Count; ++i)
            {
                eventReciveList[i].ForEach(o => { if (o.IsAlive) o.OnDayEnd(this); });
            }
            return base.OnDayEnd(scenario);
        }

        public override bool OnMonthStart(Scenario scenario)
        {
            for (int i = 0; i < eventReciveList.Count; ++i)
            {
                eventReciveList[i].ForEach(o =>
                {
                    if (!o.IsAlive)
                        return;

                    // 【逐项异常隔离】原版是 C++，不存在"一次空引用打断整月"的问题；
                    // 本项目一旦某个城在 OnMonthStart 里抛出（线上实例：俘虏养不起 →
                    // SettleCaptiveFood → Person.Escape → PlayerMessage.OnPersonRelease 空引用），
                    // 整个 eventReciveList 循环就此中断，后果是：
                    //   · 后面所有城的俸禄 / 俘虏伙食 / 兵粮都不结算（玩家只看到"这个月没扣钱"）；
                    //   · 紧随其后的 PersonLifeCycle 月度寿终与伤病、灾害循环、粮价刷新
                    //     也全部被跳过 —— 一崩就是整月哑火，且没有任何提示。
                    // 这里按对象隔离：坏的跳过、其余照常，Error 里带对象名便于定位。
                    try
                    {
                        o.OnMonthStart(this);
                    }
                    catch (System.Exception e)
                    {
                        Sango.Log.Error($"*[月度]{o.Name} 月度结算异常，已跳过该项并继续：{e}");
                    }
                });
            }

            // 【关押计时】月度俘虏关押月数 +1（对应 Open311 Game::update_person_monthly_timer），
            // 必须排在寿终结算之前 —— 原版这个顺序。
            PersonLifeCycle.MonthlyPrisonTimerUpdate(this);

            // 【生命周期】月度寿终结算（对应 Open311 Game::shoubyou_death）：
            // 先处决上月标记的人，再按寿命模式抽样标记本轮。
            // 放在事件回调之后：让剧情/势力先行结算，避免"本月刚被事件救活的人又被寿终"。
            PersonLifeCycle.MonthlySettlement(this);

            // 伤病月度更新（对应 Game::update_shoubyou）：
            // 有伤者恢复一级，无伤者按超龄程度判定是否患病
            PersonLifeCycle.MonthlyInjuryUpdate(this);

            // 【灾害】月度灾害循环：自愈 → 传播 → 转正 → 感染 → 丰收（4 月抽样 / 7 月转正）。
            // 对齐 Open311 s11_game_month.cpp:337-375。
            // 必须排在粮价刷新**之前** —— 粮价要按当月的灾害状态取值。
            CityDisasterCycle.OnMonthStart(scenario);

            // 【粮价】逐城按月份预设表刷新粮价（对应 Open311 System::city_update_rate
            // 的 use_preset 分支，在每月开始时调用；月中的随机漂移由商人 AI 消费时读取当前值）。
            UpdateCityRate(scenario);

            return base.OnMonthStart(scenario);
        }

        /// <summary>
        /// 逐城刷新粮价。
        ///
        /// 对齐出处：Open311 System::city_update_rate（s11_sys_scen_city.cpp:110-179）。
        /// 月在 1~12 时走预设表（`rate = 平准 + 步长 × rand(档数)`），
        /// 得到 30~70 之间的季节价：7 月最贵（60~70），6 月最便宜（30~50）。
        /// <para>
        /// 原版另有"月中随机漂移 + 灾害修正"的非预设分支，本项目没有灾害状态系统，
        /// 该分支未接；月内粮价视为恒定，对商人 AI 的判断影响很小。
        /// </para>
        /// </summary>
        /// <param name="scenario">场景对象</param>
        static void UpdateCityRate(Scenario scenario)
        {
            if (scenario == null || scenario.citySet == null)
                return;
            int month = scenario.Info != null ? scenario.Info.month : 1;
            if (month < 1 || month > 12)
                return;

            // 【性能】原 ForEach(lambda) 捕获 month，每次调用分配一个闭包 + 一个委托。
            // 本方法由 Scenario.OnMonthStart 每月调用一次，Profiler 中这一条
            // （SangoObjectSet.ForEach → <>c__DisplayClass158_0.<UpdateCityRate>b__0）
            // 单帧占 124.5 KB GC，是月度刷新里最大的一处。
            // 改为按下标遍历底层数组（同 ForEach 的 1..Length 正序）。
            City[] cityArray = scenario.citySet.objects;
            for (int i = 1; i < cityArray.Length; i++)
            {
                City city = cityArray[i];
                if (city == null || !city.IsAlive)
                    continue;
                city.UpdateRate(month, true);
            }
        }
        public override bool OnMonthEnd(Scenario scenario)
        {
            for (int i = 0; i < eventReciveList.Count; ++i)
            {
                eventReciveList[i].ForEach(o => { if (o.IsAlive) o.OnMonthEnd(this); });
            }
            return base.OnMonthEnd(scenario);
        }
        public override bool OnYearStart(Scenario scenario)
        {
            for (int i = 0; i < eventReciveList.Count; ++i)
            {
                eventReciveList[i].ForEach(o => { if (o.IsAlive) o.OnYearStart(this); });
            }

            // 【归属巡检】年度开场统一打扫一次武将/城池/军团的归属链。
            // 背景：身份(state)、所属城、所在城、势力、军团五个字段分散在业务各处写入，
            // 漏改一处就会留下"在野却有势力""太守指向已阵亡武将""都市属A港口属B"这类脏数据，
            // 并会在后续的随机移动/登庸/内政链路里持续扩散。
            // 这里以"城为锚点"做一次全量对齐，把已经产生的脏数据修掉。
            GovernanceValidator.ValidateAll(this, true);

            // 【生命周期】关系清理（对应 Open311 Game::init_person 的关系维护段）：
            // 摘掉历史武将关系列表里指向已故武将的项。
            // 必须排在归属巡检之后：巡检可能刚把一批人判成死亡状态。
            PersonLifeCycle.AnnualRelationshipCleanup(this);

            return base.OnYearStart(scenario);
        }
        public override bool OnYearEnd(Scenario scenario)
        {
            for (int i = 0; i < eventReciveList.Count; ++i)
            {
                eventReciveList[i].ForEach(o => { if (o.IsAlive) o.OnYearEnd(this); });
            }
            return base.OnYearEnd(scenario);
        }
        public override bool OnSeasonStart(Scenario scenario)
        {
            HantuPopulation.SettleSeason(this);
            for (int i = 0; i < eventReciveList.Count; ++i)
            {
                eventReciveList[i].ForEach(o => { if (o.IsAlive) o.OnSeasonStart(this); });
            }
            return base.OnSeasonStart(scenario);
        }
        public override bool OnSeasonEnd(Scenario scenario)
        {
            for (int i = 0; i < eventReciveList.Count; ++i)
            {
                eventReciveList[i].ForEach(o => { if (o.IsAlive) o.OnSeasonEnd(this); });
            }
            return base.OnSeasonEnd(scenario);
        }

        /// <summary>
        /// 城对缓存的键：把两个城 id 打包进一个 long（高位 = 出发城，低位 = 目标城）。
        ///
        /// 用它取代 <c>"{a}_{b}"</c> 字符串插值 —— 后者每次调用都要分配字符串并重新哈希，
        /// 而"取城距"在全势力人才部署里是十万量级的调用，是明确的 GC 热点。
        /// </summary>
        public static long CityPairKey(int fromCityId, int toCityId)
        {
            return ((long)fromCityId << 32) | (uint)toCityId;
        }

        /// <summary>
        /// 获取城市之间的相隔距离
        /// </summary>
        /// <param name="a"></param>
        /// <param name="b"></param>
        /// <returns></returns>
        public int GetCityDistance(City a, City b)
        {
            // 检查参数
            if (a == null || b == null)
                return -1;

            // 检查是否是同一个城市
            if (a == b)
                return 0;

            // 使用寻路方法获取距离
            List<City> path = FindShortestPath(a, b);
            return path != null ? path.Count - 1 : -1;
        }

        public List<Cell> GetCityDirectPathToOther(City startCity, City endCity)
        {
            // 检查参数
            if (startCity == null || endCity == null)
                return null;

            // 检查是否是同一个城市
            if (startCity == endCity)
            {
                return new List<Cell>() { startCity.CenterCell };
            }

            // 兜底：同 cityPathMap，字段本身已就地初始化，这里只防被外部置空
            if (cityDirectPath == null)
                cityDirectPath = new Dictionary<string, List<Cell>>();

            // 检查缓存中是否已有路径
            string key = $"{startCity.Id}_{endCity.Id}";
            if (cityDirectPath.ContainsKey(key))
            {
                return cityDirectPath[key];
            }
            List<Cell> path = new List<Cell>();
            Map.GetDirectPath(startCity.CenterCell, endCity.CenterCell, path);

            cityDirectPath.Add(key, path);

            // 相反也保存一份
            List<Cell> path2 = new List<Cell>(path);
            path2.Reverse();

            string key2 = $"{endCity.Id}_{startCity.Id}";
            cityDirectPath.Add(key2, path2);

            return path;
        }


        /// <summary>
        /// 寻找两个城市之间的最短路径,要求自家势力内
        /// </summary>
        /// <param name="startCity">起始城市</param>
        /// <param name="endCity">目标城市</param>
        /// <returns>最短路径的城市列表</returns>
        public List<City> FindShortestPath(City startCity, City endCity)
        {
            // 检查参数
            if (startCity == null || endCity == null)
                return null;

            // 检查是否是同一个城市
            if (startCity == endCity)
            {
                return new List<City> { startCity };
            }

            // 兜底：缓存字典若被外部置空则重新建表（字段本身已就地初始化，正常不会走到这里）
            if (cityPathMap == null)
                cityPathMap = new Dictionary<long, List<City>>();

            // 检查缓存中是否已有路径（long 键，无字符串分配）
            long key = CityPairKey(startCity.Id, endCity.Id);
            List<City> cachedPath;
            if (cityPathMap.TryGetValue(key, out cachedPath))
                return cachedPath;

            // 如果缓存中没有，使用BFS算法重新计算路径
            Dictionary<City, City> parentMap = new Dictionary<City, City>();
            Queue<City> queue = new Queue<City>();
            HashSet<City> visited = new HashSet<City>();

            queue.Enqueue(startCity);
            visited.Add(startCity);
            parentMap[startCity] = null;

            bool found = false;
            while (queue.Count > 0)
            {
                City current = queue.Dequeue();

                foreach (City neighbor in current.NeighborList)
                {
                    if (!visited.Contains(neighbor))
                    {
                        queue.Enqueue(neighbor);
                        visited.Add(neighbor);
                        parentMap[neighbor] = current;

                        if (neighbor == endCity)
                        {
                            found = true;
                            break;
                        }
                    }
                }

                if (found)
                    break;
            }

            // 如果找到路径，构建路径并缓存
            if (found)
            {
                List<City> path = new List<City>();
                City current = endCity;
                while (current != null)
                {
                    path.Add(current);
                    current = parentMap[current];
                }
                path.Reverse();
                cityPathMap[key] = path;
                return path;
            }

            // 如果没有找到路径，返回null
            return null;
        }

        /// <summary>
        /// 寻找两个城市之间的最短路径
        /// </summary>
        /// <param name="startCity">起始城市</param>
        /// <param name="endCity">目标城市</param>
        /// <returns>最短路径的城市列表</returns>
        public List<City> FindShortestPathInForce(City startCity, City endCity)
        {
            // 检查参数
            if (startCity == null || endCity == null)
                return null;

            // 检查是否是同一个城市
            if (startCity == endCity)
            {
                return new List<City> { startCity };
            }

            // 如果缓存中没有，使用BFS算法重新计算路径
            Dictionary<City, City> parentMap = new Dictionary<City, City>();
            Queue<City> queue = new Queue<City>();
            HashSet<City> visited = new HashSet<City>();

            queue.Enqueue(startCity);
            visited.Add(startCity);
            parentMap[startCity] = null;

            bool found = false;
            while (queue.Count > 0)
            {
                City current = queue.Dequeue();

                foreach (City neighbor in current.NeighborList)
                {
                    if (!visited.Contains(neighbor))
                    {
                        visited.Add(neighbor);
                        if (neighbor.IsSameForce(startCity))
                        {
                            queue.Enqueue(neighbor);
                            parentMap[neighbor] = current;
                            if (neighbor == endCity)
                            {
                                found = true;
                                break;
                            }
                        }
                    }
                }

                if (found)
                    break;
            }

            // 如果找到路径，构建路径并缓存
            if (found)
            {
                List<City> path = new List<City>();
                City current = endCity;
                while (current != null)
                {
                    path.Add(current);
                    current = parentMap[current];
                }
                path.Reverse();
                return path;
            }

            // 如果没有找到路径，返回null
            return null;
        }

        public static void Pause()
        {
            Scenario.Cur.IsAlive = false;
        }
        public static void Resume()
        {
            Scenario.Cur.IsAlive = true;
            //Scenario.Cur.CurRunForce.IsPlayerControlled = false;
            Scenario.Cur.PauseTrunCount = -1;
        }

        public static void NextForce()
        {
            if (Cur != null) Cur.IsAlive = Cur.runForces.TryPeek(out var next) && next != null;
        }

        public static void NextTurn()
        {
            //Scenario.Cur.CurRunForce.IsPlayerControlled = false;
            Scenario.Cur.PauseTrunCount = Scenario.Cur.Info.turnCount + 1;
            Scenario.Cur.IsAlive = true;
        }

        // 每轮采样一次。按实际回合号截取窗口，跳过未采样的回合。
        [JsonProperty] readonly List<int> forceCountHistory = new List<int>();
        [JsonProperty] readonly List<int> forceCountTurns = new List<int>();
        const int ForceCountHistoryMax = 32;

        void EnsureForceCountHistory()
        {
            int count = forceCountTurns.Count;
            if (count != forceCountHistory.Count || (count > 0 && forceCountTurns[count - 1] > TurnCount))
            {
                forceCountHistory.Clear();
                forceCountTurns.Clear();
            }
            else if (count > 0 && forceCountTurns[count - 1] == TurnCount) return;

            int alive = 0;
            if (forceSet != null)
            {
                for (int i = 0; i < forceSet.Count; i++)
                {
                    Force f = forceSet[i];
                    if (f != null && f.IsAlive) alive++;
                }
            }

            forceCountHistory.Add(alive);
            forceCountTurns.Add(TurnCount);
            while (forceCountHistory.Count > ForceCountHistoryMax)
            {
                forceCountHistory.RemoveAt(0);
                forceCountTurns.RemoveAt(0);
            }
        }

        /// <summary>
        /// 最近 N 回合内"存活势力数"的最大偏差 —— 对应原版
        /// `ai_table_get_force_count_high_diff`（`s11_sys_scen_ai.cpp:1001-1020`）。
        ///
        /// 返回 0 表示期间势力数没有变化（没有势力灭亡 / 新势力登场）；
        /// 有变化时返回与历史最高或最低的相对偏差（绝对值较大的那个）。
        /// 劝降 AI 要求它为 0 —— 局势还在剧烈洗牌时不去劝降。
        /// </summary>
        /// <param name="turns">回看回合数</param>
        public int GetForceCountHighDiff(int turns)
        {
            EnsureForceCountHistory();

            if (turns <= 0 || forceCountHistory.Count <= 1)
                return 0;

            if (turns > forceCountHistory.Count - 1)
                turns = forceCountHistory.Count - 1;

            int cur = forceCountHistory[forceCountHistory.Count - 1];
            int max = cur;
            int min = cur;

            for (int i = 1; i <= turns; i++)
            {
                int index = forceCountHistory.Count - 1 - i;
                if (TurnCount - forceCountTurns[index] > turns) break;
                int v = forceCountHistory[index];
                if (v > max) max = v;
                if (v < min) min = v;
            }

            return cur - min >= max - cur ? cur - min : cur - max;
        }

        /// <summary>
        /// 读取两势力之间的友好度（0~100，双向对称）。对应 Open311 的 `Force::get_like`。
        ///
        /// 越界 / 未建表时返回中立值 50，而不是 0：
        /// 0 在 like 尺度里等于"险恶"，会让新势力一登场就被所有势力敌视。
        /// </summary>
        public int GetRelation(Force forceA, Force forceB)
        {
            if (forceA == null || forceB == null || forceA == forceB)
                return 0;

            if (RelationMap == null)
                return DiplomacyRules.DefaultLike;

            int idA = forceA.Id;
            int idB = forceB.Id;
            if (idA < 0 || idB < 0 || idA >= RelationMap.Length)
                return DiplomacyRules.DefaultLike;

            int[] row = RelationMap[idA];
            if (row == null || idB >= row.Length)
                return DiplomacyRules.DefaultLike;

            return row[idB];
        }

        public void AddRelation(Force forceA, Force forceB, int v)
        {
            if (forceA == null || forceB == null || forceA == forceB)
                return;

            int idA = forceA.Id;
            int idB = forceB.Id;
            if (idA < 0 || idB < 0)
                return;

            // 势力数可能多于建表时的数量（读档后模组追加势力 / 自建势力）：
            // 先扩容再写，否则写入会被静默丢弃，表现为"对新增势力外交无效"。
            EnsureRelationMap(System.Math.Max(idA, idB));

            int r = RelationMap[idA][idB] + v;

            // 【尺度已改为 0~100】与 Open311 的 Force::like_ 一致（原版剧本文件同样是 0~100），
            // 不再是 -5000~5000 的 raw 值。
            if (r < 0) r = 0;
            else if (r > DiplomacyRules.MaxLike) r = DiplomacyRules.MaxLike;

            RelationMap[idA][idB] = r;
            RelationMap[idB][idA] = r;
        }

        /// <summary>
        /// 确保关系矩阵能容纳到 <paramref name="maxId"/> 为止的势力下标（必要时按正方形重建）。
        ///
        /// 【为什么需要】RelationMap 只在 <see cref="Init"/> 里按当时的 forceSet.Count 建一次。
        /// 读档时若势力数比存档时多（模组追加 / 自建势力），旧表行列都不够：
        /// GetRelation 越界、AddRelation 静默失败。
        /// 新增区域按原版新势力登场 `force_set_like(50)`（s11_sys_scen_force.cpp:358）填中立值。
        /// </summary>
        /// <param name="maxId">需要容纳的最大势力下标</param>
        void EnsureRelationMap(int maxId)
        {
            if (maxId < 0)
                return;

            int oldSize = RelationMap == null ? 0 : RelationMap.Length;
            int size = System.Math.Max(oldSize, maxId + 1);
            for (int i = 0; i < oldSize; ++i)
            {
                int len = RelationMap[i] == null ? 0 : RelationMap[i].Length;
                if (len > size) size = len;
            }

            // 判断现有矩阵是否已经足够（行数与行长都要够）
            bool enough = RelationMap != null && RelationMap.Length >= size;
            for (int i = 0; enough && i <= maxId; ++i)
            {
                if (RelationMap[i] == null || RelationMap[i].Length < size)
                    enough = false;
            }
            if (enough)
                return;

            int[][] map = new int[size][];
            for (int i = 0; i < size; ++i)
            {
                map[i] = new int[size];
                int[] oldRow = RelationMap != null && i < RelationMap.Length ? RelationMap[i] : null;
                for (int j = 0; j < size; ++j)
                {
                    // 旧值原样保留；新增区域取中立值
                    map[i][j] = oldRow != null && j < oldRow.Length
                        ? oldRow[j]
                        : DiplomacyRules.DefaultLike;
                }
            }

            RelationMap = map;
        }

        public string GetDateStr()
        {
            return $"{Info.year}年 {Info.month}月 {Info.day}日";
        }

        public Troop CreateTroop()
        {
            return new Troop();
        }

        // ==================== 存档：内存快照 + 异步落盘 ====================
        //
        // 【为什么拆成两步】存档耗时主要有两块：把整局数据序列化成 JSON（CPU），
        // 以及把 JSON 写进磁盘（IO）。序列化必须留在主线程：
        //   · 对象图正被回合流程持续修改，后台线程边序列化边改会写出"半新半旧"的脏档；
        //   · 部分 getter 会访问 CommonData / Unity API，不能在其他线程执行。
        // 所以先在主线程把整局数据序列化成一个不可变的字节数组（内存快照），
        // 之后只剩"把字节写进文件"，交给后台线程完成，游戏可以立即继续。
        //
        // 异步存档串行提交，保证同一路径最后发起的请求最后落盘。
        static readonly object saveWriteLock = new object();
        static System.Threading.Tasks.Task<bool> saveWriteChain = System.Threading.Tasks.Task.FromResult(true);
        // 路径 -> 尚未完成的写盘任务：让 UI 能判断"这个存档文件现在还不能读"
        static readonly Dictionary<string, System.Threading.Tasks.Task<bool>> pendingSaveWrites =
            new Dictionary<string, System.Threading.Tasks.Task<bool>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 当前等待落盘的存档任务（没有时为已完成的占位任务）。
        /// 兼容需要等待整个写入队列的调用者。单槽读档使用 PendingSaveFor。
        /// </summary>
        public static System.Threading.Tasks.Task PendingSave
        {
            get { lock (saveWriteLock) return saveWriteChain; }
        }

        /// <summary>
        /// 生成一份存档内存快照（必须在主线程调用）。
        /// 返回的字节数组与运行时对象完全解耦，后续可在任意线程安全地写盘。
        /// </summary>
        public byte[] CreateSaveSnapshot()
        {
            // 【归属巡检】存档前再对齐一次归属链，避免把脏数据固化进存档。
            // 存档是"脏数据扩散"的关键节点：一旦写进文件，读档后的重建逻辑
            // 只能靠 OnScenarioPrepare 的局部兜底，很难全部捞回来。
            GovernanceValidator.ValidateAll(this, true);

            // 战争迷雾：仅在存档生成快照前把已探索位图与已发现势力列表写回存档字段。
            FogSystem.Instance?.WriteBackSaveData(this);

            for (int i = 0; i < prepareList.Count; ++i)
            {
                prepareList[i].ForEach(o => { o.OnScenarioSave(this); });
            }

            Info.isSave = true;
            Info.curForceId = CurRunForce?.Id ?? 0;
            ScenarioCommonData saveData = CommonData;
            View.cameraPosition = MapRender.Instance.mapCamera.position;
            View.cameraRotation = MapRender.Instance.mapCamera.lookRotate;
            View.cameraDistance = MapRender.Instance.mapCamera.distance;
            View.cameraZoomLevel = MapRender.Instance.mapTopView?.ZoomLevel ?? -1;
            View.cameraUserPitch = MapRender.Instance.mapTopView?.UserPitch ?? -1;
            Info.dateTime = DateTime.Now.ToFileTime();
            Info.curForceName = CurRunForce?.Name;

            // 记录存档时启用的模组列表:读档时据此与当前模组对比,
            // 不一致的存档只允许展示基础信息,并且需要玩家确认后才尝试加载
            Info.mods = Sango.Mod.ModManager.Instance.GetEnabledModIds();

            // 【性能】不缩进输出：缩进会让文件体积与序列化耗时扩大 2~3 倍。
            // 读取端全部基于 JsonTextReader 流式解析、对空白不敏感，因此新旧格式与新旧存档都可互相读入。
            JsonSerializerSettings jsonSerializerSettings = new JsonSerializerSettings();
            jsonSerializerSettings.Formatting = Formatting.None;
            jsonSerializerSettings.NullValueHandling = NullValueHandling.Ignore;
            jsonSerializerSettings.ReferenceLoopHandling = ReferenceLoopHandling.Ignore; // 忽略循环引用
            JsonSerializer serializer = JsonSerializer.CreateDefault(jsonSerializerSettings);

            // CommonData 不写进存档（读档时由 Data/Common 重新解析，见 LoadCommonData）。
            // 序列化期间临时置空，无论成功失败都必须在 finally 里还原：
            // 否则之后所有 IdRef 解析（建筑类型 / 城市规模 / 官职 / 工作 …）全部空引用，
            // 整局游戏连同存档功能一起失效。
            try
            {
                CaptureTurnProgress();
                CommonData = null;
                Stopwatch snapshotWatch = Stopwatch.StartNew();
                using (MemoryStream ms = new MemoryStream(1 << 16))
                {
                    using (StreamWriter writer = new StreamWriter(ms, Utf8NoBom, 1 << 16, true))
                    {
                        serializer.Serialize(writer, this);
                    }
                    byte[] data = ms.ToArray();
                    snapshotWatch.Stop();
                    // 仅在编辑器 / SANGO_DEBUG / SANGO_LOG 下输出（Log.Info 带 Conditional），发布包零开销
                    Sango.Log.Info($"存档内存快照：{data.Length / 1024} KB，耗时 {snapshotWatch.ElapsedMilliseconds} ms",
                        Sango.Log.LogType.Game);
                    return data;
                }
            }
            finally
            {
                turnProgress = null;
                CommonData = saveData;
            }
        }

        /// <summary>
        /// 把内存快照写入磁盘。
        /// 只用 System.IO，不访问任何 Unity API，可以安全地在后台线程运行。
        /// 先写独立临时文件，成功后替换目标档。不支持原子替换时保留可恢复的旧档备份。
        /// </summary>
        public static void WriteSaveSnapshot(byte[] snapshot, string path)
        {
            Stopwatch writeWatch = Stopwatch.StartNew();
            Sango.Directory.Create(path, false);
            WriteFileSafely(path, tempPath => System.IO.File.WriteAllBytes(tempPath, snapshot));

            writeWatch.Stop();
            Sango.Log.Info($"存档已写出：{path}（{snapshot.Length / 1024} KB，耗时 {writeWatch.ElapsedMilliseconds} ms）",
                Sango.Log.LogType.Game);
        }

        /// <summary>
        /// 异步落盘：快照生成后调用，返回的任务在写入成功/失败后完成。
        /// 所有写入串行执行，避免同一路径的 .saving 临时文件冲突。
        /// </summary>
        public static System.Threading.Tasks.Task<bool> WriteSaveSnapshotAsync(byte[] snapshot, string path)
        {
            lock (saveWriteLock)
            {
                System.Threading.Tasks.Task<bool> next = saveWriteChain.ContinueWith(
                    _ =>
                    {
                        try
                        {
                            WriteSaveSnapshot(snapshot, path);
                            return true;
                        }
                        catch (System.Exception e)
                        {
                            Sango.Log.Error($"存档写出失败：{path}\n{e.GetType().Name}: {e.Message}");
                            return false;
                        }
                    },
                    System.Threading.CancellationToken.None,
                    System.Threading.Tasks.TaskContinuationOptions.None,
                    System.Threading.Tasks.TaskScheduler.Default);
                saveWriteChain = next;
                pendingSaveWrites[path] = next;
                return next;
            }
        }

        // 等待具体槽位，避免把另一份存档的结果当成本次读档的依据。
        internal static System.Threading.Tasks.Task<bool> PendingSaveFor(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            lock (saveWriteLock)
            {
                if (!pendingSaveWrites.TryGetValue(path, out var task)) return null;
                if (!task.IsCompleted) return task;
                pendingSaveWrites.Remove(path);
                return null;
            }
        }

        public static bool IsSavePending(string path) => PendingSaveFor(path) != null;

        /// <summary>
        /// 等待所有排队中的存档写完（退出游戏时调用，避免后台写入被进程退出截断）。
        /// </summary>
        public static void FlushPendingSaves(int timeoutMilliseconds = 10000)
        {
            System.Threading.Tasks.Task<bool> pending;
            lock (saveWriteLock) pending = saveWriteChain;
            if (pending == null || pending.IsCompleted) return;
            try
            {
                if (!pending.Wait(timeoutMilliseconds))
                    Sango.Log.Warning($"退出时等待存档超时（{timeoutMilliseconds} 毫秒），写入尚未完成");
            }
            catch (System.Exception e) { Sango.Log.Error($"等待存档失败：{e}"); }
        }

        /// <summary>
        /// 同步存档（内部先做内存快照再写盘）。
        /// 需要保存后立刻读文件的旧调用方走这里；游戏内存档请用 <see cref="WriteSaveSnapshotAsync"/>。
        /// </summary>
        public void Save(string path)
        {
            WriteSaveSnapshot(CreateSaveSnapshot(), path);
        }

        /// <summary>
        /// 删除文件，失败不抛异常（用于清理存档临时文件）。
        /// </summary>
        /// <param name="path">文件完整路径</param>
        static void TryDeleteFile(string path)
        {
            try
            {
                if (System.IO.File.Exists(path))
                    System.IO.File.Delete(path);
            }
            catch (System.Exception e)
            {
                Sango.Log.Warning($"清理临时文件失败：{path} {e.Message}");
            }
        }

        public void Export(string path) => Export(path, false);

        internal void Export(string path, bool createNew)
        {
            ScenarioCommonData saveData = CommonData;
            ScenarioVariables saveVariables = Variables;
            ScenarioView tempView = View;
            Map saveMap = Map;

            // 【原子写 + 异常安全】原实现直接 File.CreateText(path) 覆盖目标文件：
            // 序列化中途抛异常 / 进程被关闭都会留下半截 JSON，下次打开剧本就报
            // "Unexpected end when deserializing object"（实测 personSet.338.ketsuen）。
            // 现在先写 .saving，全部成功后再替换；并且无论成功失败都还原被临时置空的字段。
            try
            {
                CommonData = null;
                Variables = null;
                Map = null;
                View = null;
                Sango.Directory.Create(path, false);
                JsonSerializerSettings jsonSerializerSettings = new JsonSerializerSettings();
                jsonSerializerSettings.Formatting = Newtonsoft.Json.Formatting.Indented;
                jsonSerializerSettings.NullValueHandling = NullValueHandling.Ignore;
                jsonSerializerSettings.DefaultValueHandling = DefaultValueHandling.Ignore;
                jsonSerializerSettings.ReferenceLoopHandling = ReferenceLoopHandling.Ignore; // 忽略循环引用
                JsonSerializer serializer = JsonSerializer.CreateDefault(jsonSerializerSettings);

                WriteScenarioFile(path, tempPath =>
                {
                    using (var writer = new StreamWriter(tempPath, false, Utf8NoBom, 1 << 16))
                        serializer.Serialize(writer, this);
                }, createNew);
            }
            catch (System.Exception e)
            {
                Sango.Log.Error($"剧本导出失败：{path}\n{e.GetType().Name}: {e.Message}",
                    Sango.Log.LogType.World);
                throw;
            }
            finally
            {
                CommonData = saveData;
                Variables = saveVariables;
                Map = saveMap;
                View = tempView;
            }
        }

        // 每个写入者独占同目录临时文件，写入及替换失败都只清理自己的临时文件。
        internal static void WriteFileSafely(string path, System.Action<string> write)
            => WriteScenarioFile(path, write, false);

        static void WriteScenarioFile(string path, System.Action<string> write, bool createNew)
        {
            string tempPath = path + "." + Guid.NewGuid().ToString("N") + ".saving";
            try
            {
                write(tempPath);
                // 新剧本选取空闲文件名后，另一写入者仍可能抢先创建同名文件。
                if (createNew) System.IO.File.Move(tempPath, path);
                else CommitTemporaryFile(tempPath, path);
            }
            finally { TryDeleteFile(tempPath); }
        }

        // 仅在平台明确不支持 Replace 时使用备份。IO 错误直接上报，绝不先删除旧档。
        static void CommitTemporaryFile(string tempPath, string path)
        {
            if (!System.IO.File.Exists(path))
            {
                System.IO.File.Move(tempPath, path);
                return;
            }
            try
            {
                System.IO.File.Replace(tempPath, path, null);
                return;
            }
            catch (NotSupportedException)
            {
                string backup = path + "." + Guid.NewGuid().ToString("N") + ".bak";
                System.IO.File.Move(path, backup);
                try { System.IO.File.Move(tempPath, path); }
                catch
                {
                    // 恢复也失败时，保留完整备份及其位置供恢复。
                    try { System.IO.File.Move(backup, path); }
                    catch (Exception restoreError)
                    {
                        throw new IOException($"旧存档保留在 {backup}，恢复失败", restoreError);
                    }
                    throw;
                }
                TryDeleteFile(backup);
            }
        }

        void LoadModModify()
        {
            string modifyDir = FilePath.Remove(FilePath.Length - 5);
            //Sango.Log.Error(modifyDir);
        }

        //public T Id2Object<T>(int id) where T : SangoObject, new()
        //{
        //    if (id == 0)
        //        return null;

        //    return GetObject<T>(id);
        //}
        //public T Id2Object0<T>(int id) where T : SangoObject, new()
        //{
        //    return GetObject<T>(id);
        //}

        public T Id2Object<T>(Database<T> data, int id) where T : SangoObject, new()
        {
            if (id == 0)
                return null;

            return data.Get(id);
        }
        public T Id2Object0<T>(Database<T> data, int id) where T : SangoObject, new()
        {
            return data.Get(id);
        }

        /// <summary>
        /// 把 int[] 解析成对象列表。
        ///
        /// 【参数类型是 Database&lt;T&gt; 而不是 SangoObjectSet&lt;T&gt;】
        /// 特技表已经从 Set 换成 Map（见 <see cref="ScenarioCommonData.Features"/>），
        /// 这里只需要 <c>Get(id)</c> 这一项能力，收在基类上就能同时接 Set / Map / List，
        /// 以后某张表再换容器也不用回来改本方法。
        /// </summary>
        public SangoObjectList<T> Array2ObjectList<T>(Database<T> data, int[] ids) where T : SangoObject, new()
        {
            if (ids == null) return null;
            SangoObjectList<T> sangoObjectList = new SangoObjectList<T>();
            for (int i = 0; i < ids.Length; i++)
            {
                int id = ids[i];
                T obj = data.Get(id);
                if (obj != null)
                    sangoObjectList.Add(obj);
            }
            return sangoObjectList;
        }

    }
}
