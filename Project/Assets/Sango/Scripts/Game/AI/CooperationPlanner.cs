/*
 * 文件名：CooperationPlanner.cs
 * 描述：部队协作层（方案：协作个体 + 作战板 OperationBoard）。
 *
 * 与已有两层的分工：
 *   · ComboPlanner  —— 组合技（火球 + 点火 / 连锁火 / 集中火力 / 器械护卫），
 *                      关注"某个动作在某个锚点附近更划算"。
 *   · TacticalCoordinator —— 同势力目标预约，抑制多支部队围殴已必死目标。
 *   · 本类        —— 跨回合的"作战计划"：谁主攻、谁收尾、谁包抄、谁阻援，
 *                      带伤害预算、集结点与阶段推进。它只产出**候选偏置**，
 *                      真正的动作仍由 TroopAIUtility.PriorityAction 择优。
 *
 * 【协作个体（actor）】
 *   · 电脑势力：以**势力**为个体（CorpsId = 0），可协调全势力部队；
 *   · 玩家势力：以**军团**为个体（CorpsId > 0），只调度本军团部队，不跨军团。
 *   规划入口因此有两个：Force.AIPrepare（AI 势力）与
 *   CorpsAIDistrict.AIDistrictCommand（玩家委任军团）。
 *
 * 【计划生命周期】
 *   Plan 生成 → Gathering（前往集结点）→ Assault（同回合进攻）→
 *   Finishing（伤害预算已够，只留收尾队）→ Done（目标死亡）。
 *   参与者阵亡 / 目标失效 / 超过 DeadlineTurn → Aborted，角色立即释放。
 *   计划跨回合保留在 OperationBoard 中，避免每回合重新洗牌导致部队来回跑。
 *
 * 【范围边界（全部有硬上限）】
 *   · 只使用本 actor 的部队切片（快照 TroopsOfForce / 按 BelongCorps 过滤）；
 *   · 每回合每 actor 只规划一次（OperationBoard.LastPlanTurn 去重）；
 *   · 目标扫描半径、单 actor 计划数、单计划参与数、扫描部队数均为配置上限；
 *   · 同一支部队同一时刻只能属于一个计划（全局 troopPlan 索引）。
 *
 * 【性能】
 *   · 关闭 useCooperationPlanner 时，Plan / ApplyActionBias / RecordAction 都只做一次配置判断；
 *   · 规划期只遍历本 actor 的部队切片 + 半径内螺旋扫描，不做全表 LINQ；
 *   · 复用静态缓冲与静态 Predicate，热路径不产生委托分配；
 *   · 候选偏置的全部 ScaleWeights 都传 sort=false，最后统一 Sort() 一次。
 */

using System;
using System.Collections.Generic;
using Sango.Tools;

namespace Sango.Core
{
    /// <summary>协作计划类型。</summary>
    public enum CooperationPlanKind
    {
        /// <summary>伤害预算集火：够伤害即停，指定收尾队。</summary>
        FocusFire = 0,
        /// <summary>夹击 / 包抄：不同来向、同回合进攻。</summary>
        Pincer = 1,
        /// <summary>攻城梯队：工程 / 护卫 / 主力分阶段。</summary>
        SiegeEchelon = 2,
        /// <summary>阻援：围点打援，拦截靠近目标城的敌军。</summary>
        Intercept = 3,
        /// <summary>断后：掩护受损部队脱离。</summary>
        Rearguard = 4,
        /// <summary>区域封锁：卡住敌军增援通道。</summary>
        Blockade = 5,
        /// <summary>掩护撤退：断后部队贴着撤退中的友军，挡住追兵。</summary>
        CoveredRetreat = 6,
        /// <summary>换防：生力军顶上前线，受损部队撤回。</summary>
        Rotation = 7,
        /// <summary>控制链：控制部队先手，突击部队同回合集火。</summary>
        ControlChain = 8,
        /// <summary>截辎重：拦截敌方运输队。</summary>
        Interdict = 9,
        /// <summary>护航：保护己方运输队。</summary>
        SupplyEscort = 10,
        /// <summary>围歼：多方向堵住退路后集火。</summary>
        Encircle = 11,
    }

    /// <summary>计划阶段。</summary>
    public enum CooperationPhase
    {
        /// <summary>前往集结点。</summary>
        Gathering = 0,
        /// <summary>按计划进攻。</summary>
        Assault = 1,
        /// <summary>伤害预算已够，只留收尾队。</summary>
        Finishing = 2,
        /// <summary>目标已完成。</summary>
        Done = 3,
        /// <summary>计划中止（参与者阵亡 / 超时 / 目标失效）。</summary>
        Aborted = 4,
    }

    /// <summary>协作角色。</summary>
    public enum CooperationRoleKind
    {
        Assault = 0,
        Finisher = 1,
        Flank = 2,
        Intercept = 3,
        Escort = 4,
        Engineer = 5,
        Rearguard = 6,
        Blockade = 7,
        /// <summary>清道：为器械 / 主力让开通道。</summary>
        PathClearer = 8,
        /// <summary>控制：用混乱 / 伪报 / 妖术先手压制目标。</summary>
        Controller = 9,
        /// <summary>换防生力军：顶替受损部队。</summary>
        Relief = 10,
        /// <summary>屏护：贴住受保护对象，清理近身敌军。</summary>
        Screen = 11,
        /// <summary>截击：专门追杀运输队 / 援军。</summary>
        Interdictor = 12,
    }

    /// <summary>一条协作计划里的角色分配（只读使用）。</summary>
    public sealed class CooperationRole
    {
        public CooperationRoleKind Kind;
        public int TroopId;
        /// <summary>集结点（Gathering 阶段朝它靠拢）。</summary>
        public Cell StagingCell;
        /// <summary>预计到位回合。</summary>
        public int EtaTurn;
        /// <summary>角色评分（诊断 / 排序用）。</summary>
        public float Score;
        /// <summary>该角色自身的攻击目标（阻援 / 断后时与计划主目标不同）。</summary>
        public int TargetTroopId;
    }

    /// <summary>一条协作计划。</summary>
    public sealed class CooperationPlan
    {
        public int Id;
        public CooperationPlanKind Kind;
        public int ForceId;
        /// <summary>0 表示势力级计划（电脑势力）；&gt;0 表示军团级计划（玩家委任军团）。</summary>
        public int CorpsId;
        public int TargetTroopId;
        public int TargetCityId;
        /// <summary>计划锚点：目标部队 / 目标城 / 被掩护部队的位置。</summary>
        public Cell Anchor;
        public int Radius;
        public int CreatedTurn;
        public int DeadlineTurn;
        /// <summary>约定的同回合进攻回合（就位后可能提前）。</summary>
        public int SyncTurn;
        public CooperationPhase Phase;
        /// <summary>伤害预算 = 目标剩余兵力 × cooperationDamageSafety。</summary>
        public int DamageBudget;
        /// <summary>已承诺的预估伤害。</summary>
        public int CommittedDamage;
        public bool RequiresSync;
        public float Confidence;
        public readonly List<CooperationRole> Roles = new List<CooperationRole>(4);

        /// <summary>诊断计数：是否已统计为"进入进攻阶段"。</summary>
        internal bool assaultCounted;
        /// <summary>诊断计数：是否已统计为"目标完成"。</summary>
        internal bool completedCounted;

        /// <summary>取某支部队在本计划中的角色；不在计划中返回 null。</summary>
        public CooperationRole FindRole(int troopId)
        {
            for (int i = 0; i < Roles.Count; i++)
            {
                if (Roles[i].TroopId == troopId)
                    return Roles[i];
            }
            return null;
        }
    }

    /// <summary>单个协作个体（势力 / 军团）的作战板，跨回合保留。</summary>
    sealed class OperationBoard
    {
        public int LastPlanTurn = -1;
        public int NextPlanId = 1;
        public readonly List<CooperationPlan> Plans = new List<CooperationPlan>(8);

        public bool HasTroopTarget(int troopId)
        {
            for (int i = 0; i < Plans.Count; i++)
            {
                if (Plans[i].TargetTroopId == troopId)
                    return true;
            }
            return false;
        }

        public bool HasCityTarget(int cityId)
        {
            for (int i = 0; i < Plans.Count; i++)
            {
                if (Plans[i].TargetCityId == cityId)
                    return true;
            }
            return false;
        }
    }

    /// <summary>协作层统计（供测试/诊断读取）。</summary>
    public sealed class CooperationStats
    {
        public int plansCreated;
        public int multiTroopPlans;
        public int assaultPlans;
        public int completedPlans;
        public int participantRoles;
        public int maxParticipants;
        public int focusFirePlans;
        public int pincerPlans;
        public int siegePlans;
        public int rearguardPlans;
        public int interceptRoles;
        public int blockadeRoles;
        public int coveredRetreatPlans;
        public int rotationPlans;
        public int controlChainPlans;
        public int interdictPlans;
        public int supplyEscortPlans;
        public int encirclePlans;

        public void Reset()
        {
            plansCreated = 0;
            multiTroopPlans = 0;
            assaultPlans = 0;
            completedPlans = 0;
            participantRoles = 0;
            maxParticipants = 0;
            focusFirePlans = 0;
            pincerPlans = 0;
            siegePlans = 0;
            rearguardPlans = 0;
            interceptRoles = 0;
            blockadeRoles = 0;
            coveredRetreatPlans = 0;
            rotationPlans = 0;
            controlChainPlans = 0;
            interdictPlans = 0;
            supplyEscortPlans = 0;
            encirclePlans = 0;
        }

        public CooperationStats Clone()
        {
            return (CooperationStats)MemberwiseClone();
        }
    }

    /// <summary>部队协作层。</summary>
    public static class CooperationPlanner
    {
        static readonly CooperationStats stats = new CooperationStats();

        /// <summary>本剧本累计协作统计（测试报告用）。</summary>
        public static CooperationStats Stats { get { return stats; } }

        public static CooperationStats GetStatsCopy()
        {
            return stats.Clone();
        }

        public static void ResetStats()
        {
            stats.Reset();
        }

        // 与 ComboPlanner 保持同一口径（TroopType.kind 的战斗器械 / 攻城器械）
        const int KindMachine = 8;
        const int KindSiegeArtillery = 9;

        /// <summary>单次规划最多扫描的本 actor 部队数（硬上限，防大战役退化）。</summary>
        const int MaxOwnTroopsScan = 96;

        static readonly Dictionary<long, OperationBoard> boards = new Dictionary<long, OperationBoard>(16);
        /// <summary>部队 Id → 所属计划（全局，保证一支队伍同一时刻只被一个计划占用）。</summary>
        static readonly Dictionary<int, CooperationPlan> troopPlan = new Dictionary<int, CooperationPlan>(128);

        static readonly List<Troop> ownTroops = new List<Troop>(128);
        static readonly List<Troop> partnerBuffer = new List<Troop>(16);
        static readonly HashSet<int> usedTroops = new HashSet<int>();
        static readonly HashSet<int> seenTroopTargets = new HashSet<int>();
        static readonly HashSet<int> seenCityTargets = new HashSet<int>();
        /// <summary>部队 Id → 最近一次回写计划的回合（同一回合只回写一次，防止重复累计伤害）。</summary>
        static readonly Dictionary<int, int> recordTurn = new Dictionary<int, int>(128);

        // ---- 静态偏置上下文（单线程，调用前赋值，避免每次捕获分配闭包） ----
        static Troop activeSelf;
        static CooperationPlan activePlan;
        static CooperationRole activeRole;
        static Cell activeAnchor;
        static int activeRadius;
        static int activeTargetId;

        static readonly Predicate<TroopAIUtility.PriorityActionData> PredTargetsPlan = MatchTargetsPlan;
        static readonly Predicate<TroopAIUtility.PriorityActionData> PredApproachStaging = MatchApproachStaging;
        static readonly Predicate<TroopAIUtility.PriorityActionData> PredStayNearAnchor = MatchStayNearAnchor;
        static readonly Predicate<TroopAIUtility.PriorityActionData> PredEnemyNearAnchor = MatchEnemyNearAnchor;
        static readonly Predicate<TroopAIUtility.PriorityActionData> PredTargetsRoleTarget = MatchTargetsRoleTarget;

        // ---- 螺旋扫描上下文（同样复用静态字段） ----
        static Force scanForce;
        static Troop scanTroopResult;
        static City scanCityResult;
        static int scanExcludeCityId;
        static readonly Action<Cell> ScanEnemyAction = ScanEnemyCell;
        static readonly Action<Cell> ScanCityAction = ScanEnemyCityCell;

        /// <summary>剧本切换 / 读档时清空全部作战板。</summary>
        public static void Clear()
        {
            boards.Clear();
            troopPlan.Clear();
            recordTurn.Clear();
            stats.Reset();
        }

        /// <summary>
        /// 为协作个体生成 / 刷新本回合的协作计划。
        /// </summary>
        /// <param name="force">所属势力</param>
        /// <param name="corps">玩家委任军团；传 null 表示整个势力（电脑势力）</param>
        /// <param name="scenario">当前剧本</param>
        /// <param name="snapshot">世界快照，可为 null（内部自行构建）</param>
        public static void Plan(Force force, Corps corps, Scenario scenario, AIWorldSnapshot snapshot)
        {
            if (force == null || scenario == null)
                return;
            AIConfig cfg = AIConfig.Instance;
            if (cfg == null || !cfg.useCooperationPlanner)
                return;
            if (snapshot == null)
                snapshot = AIWorldSnapshot.EnsureCurrent(scenario);
            if (snapshot == null)
                return;

            int corpsId = corps != null ? corps.Id : 0;
            long key = ActorKey(force.Id, corpsId);
            OperationBoard board;
            if (!boards.TryGetValue(key, out board))
            {
                board = new OperationBoard();
                boards[key] = board;
            }

            // 每个演员每回合只规划一次：跨帧的军团命令队列会多次进入。
            if (board.LastPlanTurn == scenario.TurnCount)
                return;
            board.LastPlanTurn = scenario.TurnCount;

            using (AIDiagnostics.Measure(AIDiagPhase.CooperationPlan))
            {
                PrunePlans(board, scenario);

                // 跨回合保留的计划在本回合重登焦点目标：
                // 目标预约黑板每回合会 Reset，不重登会让计划内的集火被"重复目标降权"抵消。
                for (int i = 0; i < board.Plans.Count; i++)
                {
                    if (board.Plans[i].TargetTroopId > 0)
                        TacticalCoordinator.RegisterComboFocus(board.Plans[i].ForceId, board.Plans[i].CorpsId,
                            board.Plans[i].TargetTroopId);
                }

                int maxPlans = cfg.cooperationMaxPlansPerActor > 0 ? cfg.cooperationMaxPlansPerActor : 4;
                if (board.Plans.Count >= maxPlans)
                    return;

                int maxParts = cfg.cooperationMaxParticipants >= 2 ? cfg.cooperationMaxParticipants : 4;
                int scanRadius = cfg.cooperationScanRadius > 0 ? cfg.cooperationScanRadius : 8;

                // 硬上限：配置再大也不能让单次规划退化。
                if (maxPlans > 12) maxPlans = 12;
                if (maxParts > 8) maxParts = 8;
                if (scanRadius > 12) scanRadius = 12;

                CollectOwnTroops(force, corps, snapshot);

                usedTroops.Clear();
                for (int i = 0; i < board.Plans.Count; i++)
                {
                    CooperationPlan plan = board.Plans[i];
                    for (int j = 0; j < plan.Roles.Count; j++)
                        usedTroops.Add(plan.Roles[j].TroopId);
                }

                // 统一仲裁：先保命 / 保通道，再谈集火与攻城。
                // 顺序即优先级：掩护撤退 > 换防 > 截辎重 > 护航 > 控制链 > 围歼 >
                //               集火 / 包抄 > 攻城梯队 > 断后。
                CollectCoveredRetreatPlans(force, corps, scenario, board, cfg, maxPlans, maxParts);
                CollectRotationPlans(force, corps, scenario, board, cfg, maxPlans, maxParts);
                CollectInterdictPlans(force, corps, scenario, board, cfg, maxPlans, maxParts, scanRadius);
                CollectSupplyEscortPlans(force, corps, scenario, board, cfg, maxPlans, maxParts);
                CollectControlChainPlans(force, corps, scenario, board, cfg, maxPlans, maxParts, scanRadius);
                CollectEncirclePlans(force, corps, scenario, board, cfg, maxPlans, maxParts, scanRadius);
                CollectTroopPlans(force, corps, scenario, board, cfg, maxPlans, maxParts, scanRadius);
                CollectCityPlans(force, corps, scenario, board, cfg, maxPlans, maxParts, scanRadius);
                CollectRearguardPlans(force, corps, scenario, board, cfg, maxPlans, maxParts);
            }
        }

        /// <summary>
        /// 候选动作偏置：计划参与者优先攻击计划目标 / 前往集结点。
        /// 只在 TroopAIUtility.PriorityAction 的择优之前调用。
        /// </summary>
        public static void ApplyActionBias(Troop self, WeightList<TroopAIUtility.PriorityActionData> list)
        {
            if (self == null || list == null || list.Count == 0)
                return;
            AIConfig cfg = AIConfig.Instance;
            if (cfg == null || !cfg.useCooperationPlanner)
                return;
            if (troopPlan.Count == 0)
                return;

            CooperationPlan plan;
            if (!troopPlan.TryGetValue(self.Id, out plan) || plan == null)
                return;
            if (plan.Phase == CooperationPhase.Done || plan.Phase == CooperationPhase.Aborted)
                return;
            CooperationRole role = plan.FindRole(self.Id);
            if (role == null)
                return;

            activeSelf = self;
            activePlan = plan;
            activeRole = role;
            activeAnchor = role.StagingCell != null ? role.StagingCell : plan.Anchor;
            activeTargetId = role.TargetTroopId;

            float roleBias = cfg.cooperationRoleBias;
            if (roleBias < 1f) roleBias = 1f;
            float stagingBias = cfg.cooperationStagingBias;
            if (stagingBias < 1f) stagingBias = 1f;
            float pincerBonus = cfg.cooperationPincerBonus;
            if (pincerBonus < 1f) pincerBonus = 1f;
            float releasePenalty = cfg.cooperationReleasePenalty;
            if (releasePenalty <= 0f || releasePenalty >= 1f) releasePenalty = 0.7f;

            switch (role.Kind)
            {
                case CooperationRoleKind.Assault:
                case CooperationRoleKind.Finisher:
                case CooperationRoleKind.Flank:
                {
                    float bias = roleBias;
                    if (plan.Kind == CooperationPlanKind.Pincer && role.Kind == CooperationRoleKind.Flank)
                        bias *= pincerBonus;

                    bool finishing = plan.Phase == CooperationPhase.Finishing
                        && role.Kind != CooperationRoleKind.Finisher
                        && HasLivingFinisher(plan);

                    list.ScaleWeights(PredTargetsPlan,
                        finishing ? releasePenalty : bias, false);
                    if (plan.Phase == CooperationPhase.Gathering)
                        list.ScaleWeights(PredApproachStaging, stagingBias, false);
                    break;
                }
                case CooperationRoleKind.Engineer:
                {
                    list.ScaleWeights(PredTargetsPlan, roleBias, false);
                    if (plan.Phase == CooperationPhase.Gathering)
                        list.ScaleWeights(PredApproachStaging, stagingBias, false);
                    break;
                }
                case CooperationRoleKind.Escort:
                {
                    // 护卫：朝工程器械靠拢，并优先清理器械附近的敌军。
                    list.ScaleWeights(PredApproachStaging, stagingBias, false);
                    activeAnchor = plan.Anchor;
                    activeRadius = 3;
                    list.ScaleWeights(PredEnemyNearAnchor, roleBias, false);
                    break;
                }
                case CooperationRoleKind.Intercept:
                {
                    // 阻援：优先打被点名的援军，其次守住建制点附近的敌军。
                    activeAnchor = plan.Anchor;
                    activeRadius = 4;
                    list.ScaleWeights(PredTargetsRoleTarget, roleBias, false);
                    list.ScaleWeights(PredEnemyNearAnchor, roleBias, false);
                    list.ScaleWeights(PredApproachStaging, stagingBias, false);
                    break;
                }
                case CooperationRoleKind.Rearguard:
                {
                    // 断后：留在被掩护部队附近，优先打贴近的敌军。
                    activeAnchor = plan.Anchor;
                    activeRadius = 3;
                    list.ScaleWeights(PredStayNearAnchor, stagingBias, false);
                    activeRadius = 4;
                    list.ScaleWeights(PredEnemyNearAnchor, roleBias, false);
                    break;
                }
                case CooperationRoleKind.Blockade:
                {
                    // 封锁：抢占通道口，并清理通道附近的敌军。
                    activeAnchor = role.StagingCell != null ? role.StagingCell : plan.Anchor;
                    list.ScaleWeights(PredApproachStaging, stagingBias, false);
                    activeRadius = 3;
                    list.ScaleWeights(PredEnemyNearAnchor, roleBias, false);
                    break;
                }
                case CooperationRoleKind.PathClearer:
                {
                    // 清道：只做一件事 —— 尽快离开器械的射击通道。
                    activeAnchor = role.StagingCell != null ? role.StagingCell : plan.Anchor;
                    list.ScaleWeights(PredApproachStaging, stagingBias, false);
                    break;
                }
                case CooperationRoleKind.Controller:
                {
                    // 控制：优先对控制链目标施放混乱 / 伪报；没有控制技时也会靠近目标。
                    activeAnchor = plan.Anchor;
                    list.ScaleWeights(PredTargetsPlan, roleBias, false);
                    list.ScaleWeights(PredApproachStaging, stagingBias, false);
                    break;
                }
                case CooperationRoleKind.Relief:
                {
                    // 换防：生力军顶上受损部队的位置，并清理贴脸敌军。
                    activeAnchor = plan.Anchor;
                    activeRadius = 4;
                    list.ScaleWeights(PredStayNearAnchor, stagingBias, false);
                    list.ScaleWeights(PredEnemyNearAnchor, roleBias, false);
                    break;
                }
                case CooperationRoleKind.Screen:
                {
                    // 屏护：贴住受保护对象，优先打贴近的敌人。
                    activeAnchor = plan.Anchor;
                    activeRadius = 3;
                    list.ScaleWeights(PredStayNearAnchor, stagingBias, false);
                    activeRadius = 4;
                    list.ScaleWeights(PredEnemyNearAnchor, roleBias, false);
                    break;
                }
                case CooperationRoleKind.Interdictor:
                {
                    // 截击：锁定运输队 / 援军，并朝其当前位置推进。
                    activeAnchor = plan.Anchor;
                    activeRadius = 4;
                    list.ScaleWeights(PredTargetsRoleTarget, roleBias, false);
                    list.ScaleWeights(PredApproachStaging, stagingBias, false);
                    break;
                }
            }

            // 多次 sort=false 之后统一排序一次，避免热路径上重复 O(n log n)。
            list.Sort();

            activeSelf = null;
            activePlan = null;
            activeRole = null;
            activeAnchor = null;
        }

        /// <summary>
        /// 记录本次实际选择：累计承诺伤害、推进阶段。
        /// 由 TroopAIUtility.PriorityAction 在择优之后调用一次。
        /// </summary>
        public static void RecordAction(Troop self, TroopAIUtility.PriorityActionData data)
        {
            if (self == null || data == null)
                return;
            AIConfig cfg = AIConfig.Instance;
            if (cfg == null || !cfg.useCooperationPlanner)
                return;
            if (troopPlan.Count == 0)
                return;

            CooperationPlan plan;
            if (!troopPlan.TryGetValue(self.Id, out plan) || plan == null)
                return;
            if (plan.Phase == CooperationPhase.Done || plan.Phase == CooperationPhase.Aborted)
                return;
            CooperationRole role = plan.FindRole(self.Id);
            if (role == null)
                return;

            Scenario scenario = Scenario.Cur;
            int turn = scenario != null ? scenario.TurnCount : plan.CreatedTurn;

            // 同一支部队一回合内可能被多次评分 / 择优，只回写第一次，
            // 否则承诺伤害会被重复累计，提前触发 Finishing。
            int previousTurn;
            if (recordTurn.TryGetValue(self.Id, out previousTurn) && previousTurn == turn)
                return;
            recordTurn[self.Id] = turn;

            int damage = EstimateActionDamage(self, data, plan);
            if (damage > 0)
            {
                plan.CommittedDamage += damage;
                if (plan.DamageBudget > 0 && plan.CommittedDamage >= plan.DamageBudget
                    && (plan.Kind == CooperationPlanKind.FocusFire || plan.Kind == CooperationPlanKind.Pincer))
                {
                    plan.Phase = CooperationPhase.Finishing;
                }
            }

            // Gathering → Assault 的两个出口：
            //   1) 全部角色已到集结点；
            //   2) 超过约定回合 + 容差（避免个别部队被卡住导致整条计划空转）。
            if (plan.Phase == CooperationPhase.Gathering)
            {
                if (AllRolesInPosition(plan))
                {
                    plan.Phase = CooperationPhase.Assault;
                    MarkAssault(plan);
                }
                else if (plan.RequiresSync && turn >= plan.SyncTurn + cfg.cooperationSyncToleranceTurns)
                {
                    plan.Phase = CooperationPhase.Assault;
                    MarkAssault(plan);
                }
            }

            role.EtaTurn = turn;
        }

        // ============================ 规划：部队目标 ============================

        static void CollectTroopPlans(Force force, Corps corps, Scenario scenario, OperationBoard board,
            AIConfig cfg, int maxPlans, int maxParts, int scanRadius)
        {
            seenTroopTargets.Clear();
            int minTroops = cfg.cooperationMinTargetTroops > 0 ? cfg.cooperationMinTargetTroops : 1500;
            int scanned = 0;

            for (int i = 0; i < ownTroops.Count && board.Plans.Count < maxPlans; i++)
            {
                Troop anchor = ownTroops[i];
                if (!IsUsable(anchor))
                    continue;
                if (troopPlan.ContainsKey(anchor.Id))
                    continue;
                // 硬上限：大战役里也只扫描固定数量的锚点部队，避免 O(部队数 × 半径²)。
                if (scanned >= 32)
                    break;
                scanned++;

                Troop target = FindEnemyNear(scenario, force, anchor.cell, scanRadius);
                if (target == null || target.cell == null || !target.IsAlive)
                    continue;
                if (target.BelongForce == null || target.BelongForce == force)
                    continue;
                if (target.troops < minTroops)
                    continue;
                if (seenTroopTargets.Contains(target.Id) || board.HasTroopTarget(target.Id))
                    continue;
                seenTroopTargets.Add(target.Id);

                BuildTroopPlan(force, corps, scenario, board, cfg, target, anchor, maxParts, scanRadius);
            }
        }

        static void BuildTroopPlan(Force force, Corps corps, Scenario scenario, OperationBoard board,
            AIConfig cfg, Troop target, Troop anchor, int maxParts, int scanRadius)
        {
            int turn = scenario.TurnCount;

            // 先用"锚点 + 半径内伙伴"填缓冲，再决定集火还是包抄。
            partnerBuffer.Clear();
            partnerBuffer.Add(anchor);
            for (int i = 0; i < ownTroops.Count && partnerBuffer.Count < maxParts * 2; i++)
            {
                Troop t = ownTroops[i];
                if (t == anchor || !IsUsable(t))
                    continue;
                if (troopPlan.ContainsKey(t.Id) || usedTroops.Contains(t.Id))
                    continue;
                if (t.cell == null || t.cell.Distance(target.cell) > scanRadius)
                    continue;
                partnerBuffer.Add(t);
            }
            if (partnerBuffer.Count < 2)
                return;

            bool pincer = HasWideApproach(partnerBuffer, target.cell);
            CooperationPlan plan = NewPlan(board, force, corps, scenario, cfg);
            plan.Kind = pincer ? CooperationPlanKind.Pincer : CooperationPlanKind.FocusFire;
            plan.TargetTroopId = target.Id;
            plan.Anchor = target.cell;
            plan.Radius = scanRadius;
            plan.RequiresSync = pincer;
            plan.SyncTurn = turn;

            int budget = (int)(target.troops * DamageSafety(cfg));
            plan.DamageBudget = budget > 0 ? budget : target.troops;

            // 收尾队：攻击力最高者，避免"谁先到谁吃溢出"。
            int strongestIndex = 0;
            int strongestAttack = -1;
            for (int i = 0; i < partnerBuffer.Count && i < maxParts; i++)
            {
                if (partnerBuffer[i].Attack > strongestAttack)
                {
                    strongestAttack = partnerBuffer[i].Attack;
                    strongestIndex = i;
                }
            }

            int maxEta = 0;
            int count = 0;
            // 收尾队先入列，保证一定包含在参与者里。
            // 包抄时按各自当前来向取集结点（target 外 2 格），形成不同方向的合围；
            // 集火则直接以目标格为集合点，就地开打。
            Cell finisherStaging = pincer
                ? PickStaging(scenario, target.cell, partnerBuffer[strongestIndex].cell, 2)
                : target.cell;
            if (AddTroopRole(plan, CooperationRoleKind.Finisher, partnerBuffer[strongestIndex], finisherStaging,
                turn, ref maxEta) != null)
                count++;
            for (int i = 0; i < partnerBuffer.Count && count < maxParts; i++)
            {
                if (i == strongestIndex)
                    continue;
                Troop t = partnerBuffer[i];
                if (troopPlan.ContainsKey(t.Id))
                    continue;
                CooperationRoleKind kind = pincer ? CooperationRoleKind.Flank : CooperationRoleKind.Assault;
                Cell staging = pincer ? PickStaging(scenario, target.cell, t.cell, 2) : target.cell;
                if (AddTroopRole(plan, kind, t, staging, turn, ref maxEta) != null)
                    count++;
            }

            if (plan.Roles.Count < 2)
            {
                // 伙伴在填充后被其他计划占用：撤销这条半成品计划。
                RemovePlan(board, plan);
                return;
            }

            // 计划期先按"每位参与者一次普通攻击"记一个保守承诺值，供诊断与收尾判断参考。
            int committed = 0;
            for (int i = 0; i < plan.Roles.Count; i++)
            {
                Troop roleTroop = scenario.troopsSet.Get(plan.Roles[i].TroopId);
                committed += EstimateTroopDamage(roleTroop, target);
            }
            plan.CommittedDamage = committed;

            plan.Confidence = pincer ? 0.75f : 0.65f;
            if (pincer)
            {
                plan.SyncTurn = turn + maxEta;
                plan.DeadlineTurn = plan.SyncTurn + HorizonTurns(cfg);
                plan.Phase = maxEta <= 0 ? CooperationPhase.Assault : CooperationPhase.Gathering;
            }
            else
            {
                plan.Phase = CooperationPhase.Assault;
                plan.DeadlineTurn = turn + HorizonTurns(cfg);
                // 计划期估算已够伤害时直接进入收尾，避免第一轮全员集火造成溢出。
                if (plan.DamageBudget > 0 && plan.CommittedDamage >= plan.DamageBudget)
                    plan.Phase = CooperationPhase.Finishing;
            }

            // 让目标预约层跳过这条计划的目标：计划内的集中火力不应被"重复目标降权"抵消。
            // 黑板每回合 BeginTurn 会 Reset，这里登记只在当前回合有效。
            CommitPlan(board, plan);
        }

        // ============================ 规划：城市目标 ============================

        static void CollectCityPlans(Force force, Corps corps, Scenario scenario, OperationBoard board,
            AIConfig cfg, int maxPlans, int maxParts, int scanRadius)
        {
            seenCityTargets.Clear();

            for (int i = 0; i < ownTroops.Count && board.Plans.Count < maxPlans; i++)
            {
                Troop t = ownTroops[i];
                if (!IsUsable(t))
                    continue;
                if (t.missionType != (int)MissionType.TroopOccupyCity || t.missionTarget <= 0)
                    continue;

                int cityId = t.missionTarget;
                if (seenCityTargets.Contains(cityId) || board.HasCityTarget(cityId))
                    continue;
                City city = scenario.citySet.Get(cityId);
                if (city == null || !city.IsAlive || city.BelongForce == null)
                    continue;
                if (!force.IsEnemy(city.BelongForce) || city.CenterCell == null)
                    continue;
                seenCityTargets.Add(cityId);

                BuildSiegePlan(force, corps, scenario, board, cfg, city, maxParts, scanRadius);
            }
        }

        static void BuildSiegePlan(Force force, Corps corps, Scenario scenario, OperationBoard board,
            AIConfig cfg, City city, int maxParts, int scanRadius)
        {
            int turn = scenario.TurnCount;
            Cell anchor = city.CenterCell;
            if (anchor == null)
                return;

            partnerBuffer.Clear();
            for (int i = 0; i < ownTroops.Count && partnerBuffer.Count < maxParts * 2; i++)
            {
                Troop t = ownTroops[i];
                if (!IsUsable(t) || troopPlan.ContainsKey(t.Id) || usedTroops.Contains(t.Id))
                    continue;
                if (t.missionTarget != city.Id && (t.cell == null || t.cell.Distance(anchor) > scanRadius))
                    continue;
                partnerBuffer.Add(t);
            }
            if (partnerBuffer.Count < 2)
                return;

            CooperationPlan plan = NewPlan(board, force, corps, scenario, cfg);
            plan.Kind = CooperationPlanKind.SiegeEchelon;
            plan.TargetCityId = city.Id;
            plan.Anchor = anchor;
            plan.Radius = scanRadius;
            plan.RequiresSync = true;
            plan.SyncTurn = turn;
            plan.Phase = CooperationPhase.Gathering;

            int garrison = city.troops > 0 ? city.troops : 500;
            int budget = (int)(garrison * DamageSafety(cfg));
            plan.DamageBudget = budget > 0 ? budget : garrison;

            // 工程 / 护卫 / 主力：有攻城器械就优先分工程角色。
            int engineerIndex = -1;
            for (int i = 0; i < partnerBuffer.Count; i++)
            {
                TroopType type = partnerBuffer[i].LandTroopType;
                if (type != null && (type.kind == KindMachine || type.kind == KindSiegeArtillery))
                {
                    engineerIndex = i;
                    break;
                }
            }

            int maxEta = 0;
            int count = 0;
            Cell escortStaging = anchor;
            bool escortAssigned = false;
            if (engineerIndex >= 0
                && AddTroopRole(plan, CooperationRoleKind.Engineer, partnerBuffer[engineerIndex], anchor,
                    turn, ref maxEta) != null)
            {
                escortStaging = partnerBuffer[engineerIndex].cell;
                count++;
            }
            for (int i = 0; i < partnerBuffer.Count && count < maxParts; i++)
            {
                if (i == engineerIndex)
                    continue;
                Troop t = partnerBuffer[i];
                if (troopPlan.ContainsKey(t.Id))
                    continue;
                // 第一支非工程部队做护卫，尽量贴身跟在器械旁边；其余是主力。
                CooperationRoleKind kind = escortAssigned
                    ? CooperationRoleKind.Assault
                    : CooperationRoleKind.Escort;
                Cell staging = escortAssigned ? anchor : escortStaging;
                if (AddTroopRole(plan, kind, t, staging, turn, ref maxEta) == null)
                    continue;
                escortAssigned = true;
                count++;
            }

            if (plan.Roles.Count < 2)
            {
                RemovePlan(board, plan);
                return;
            }

            plan.Confidence = 0.6f;

            // 围点打援：附近有敌军援兵 → 派一支闲置部队拦截。
            Troop relief = FindEnemyNear(scenario, force, anchor, InterceptRadius(cfg, scanRadius));
            if (relief != null && relief.cell != null && plan.Roles.Count < maxParts)
            {
                Troop spare = FindSpareTroop(force, relief.cell, scanRadius);
                if (spare != null)
                {
                    CooperationRole role = AddTroopRole(plan, CooperationRoleKind.Intercept, spare, relief.cell,
                        turn, ref maxEta);
                    if (role != null)
                        role.TargetTroopId = relief.Id;
                }
            }

            // 区域封锁：目标城与另一座敌城相邻时，卡住两城之间的通道。
            City other = FindEnemyCityNear(scenario, force, anchor, scanRadius, city.Id);
            if (other != null && other.CenterCell != null && plan.Roles.Count < maxParts)
            {
                Cell chokepoint = MidCell(scenario, anchor, other.CenterCell);
                if (chokepoint != null)
                {
                    Troop spare = FindSpareTroop(force, chokepoint, scanRadius);
                    if (spare != null)
                        AddTroopRole(plan, CooperationRoleKind.Blockade, spare, chokepoint, turn, ref maxEta);
                }
            }

            // 阶段与时限放在全部角色（含阻援 / 封锁）确定之后计算，
            // 避免外挂角色因计划已封闭而拿不到足够的执行窗口。
            plan.SyncTurn = turn + maxEta;
            plan.DeadlineTurn = plan.SyncTurn + HorizonTurns(cfg);
            if (maxEta <= 0)
                plan.Phase = CooperationPhase.Assault;

            CommitPlan(board, plan);
        }

        // ============================ 规划：断后 ============================

        static void CollectRearguardPlans(Force force, Corps corps, Scenario scenario, OperationBoard board,
            AIConfig cfg, int maxPlans, int maxParts)
        {
            if (board.Plans.Count >= maxPlans)
                return;
            // 每回合最多一条断后计划，避免把小规模接触也编排成"撤退戏"。
            for (int i = 0; i < board.Plans.Count; i++)
            {
                if (board.Plans[i].Kind == CooperationPlanKind.Rearguard)
                    return;
            }

            for (int i = 0; i < ownTroops.Count; i++)
            {
                // 断后是被动保护策略：只检查前若干支部队，避免为少数弱队扫全势力。
                if (i >= 24)
                    return;

                Troop weak = ownTroops[i];
                if (!IsUsable(weak) || troopPlan.ContainsKey(weak.Id))
                    continue;
                bool lowTroops = weak.MaxTroops > 0 && weak.troops < weak.MaxTroops * 0.45f;
                bool lowMorale = weak.morale < 40;
                if (!lowTroops && !lowMorale)
                    continue;

                Troop enemy = FindEnemyNear(scenario, force, weak.cell, 4);
                if (enemy == null)
                    continue;

                Troop guard = FindHealthyTroop(force, weak.cell, 5, weak);
                if (guard == null)
                    continue;

                CooperationPlan plan = NewPlan(board, force, corps, scenario, cfg);
                plan.Kind = CooperationPlanKind.Rearguard;
                plan.TargetTroopId = enemy.Id;
                plan.Anchor = weak.cell;
                plan.Radius = 3;
                plan.RequiresSync = false;
                plan.Phase = CooperationPhase.Assault;
                plan.Confidence = 0.5f;
                plan.DeadlineTurn = scenario.TurnCount + 2;
                plan.DamageBudget = EstimateTroopDamage(guard, enemy);

                CooperationRole role = AddTroopRole(plan, CooperationRoleKind.Rearguard, guard, weak.cell,
                    scenario.TurnCount, ref plan.SyncTurn);
                if (role == null)
                {
                    RemovePlan(board, plan);
                    return;
                }
                CommitPlan(board, plan);
                return;
            }
        }

        // ============================ 规划：掩护撤退 ============================

        static void CollectCoveredRetreatPlans(Force force, Corps corps, Scenario scenario, OperationBoard board,
            AIConfig cfg, int maxPlans, int maxParts)
        {
            if (board.Plans.Count >= maxPlans)
                return;

            // 每回合最多一条：避免把普通回城也编排成撤退戏。
            for (int i = 0; i < board.Plans.Count; i++)
            {
                if (board.Plans[i].Kind == CooperationPlanKind.CoveredRetreat)
                    return;
            }

            for (int i = 0; i < ownTroops.Count && i < 32; i++)
            {
                Troop weak = ownTroops[i];
                if (!IsUsable(weak) || troopPlan.ContainsKey(weak.Id))
                    continue;
                if (!FieldTempoPlanner.IsRetreating(weak))
                    continue;

                Troop enemy = FindEnemyNear(scenario, force, weak.cell, 4);
                if (enemy == null)
                    continue;

                Troop guard = FindHealthyTroop(force, weak.cell, 5, weak);
                if (guard == null)
                    continue;

                CooperationPlan plan = NewPlan(board, force, corps, scenario, cfg);
                plan.Kind = CooperationPlanKind.CoveredRetreat;
                plan.TargetTroopId = enemy.Id;
                plan.Anchor = weak.cell;
                plan.Radius = 3;
                plan.RequiresSync = false;
                plan.Phase = CooperationPhase.Assault;
                plan.Confidence = 0.6f;
                plan.DeadlineTurn = scenario.TurnCount + 2;
                plan.DamageBudget = EstimateTroopDamage(guard, enemy);

                if (AddTroopRole(plan, CooperationRoleKind.Rearguard, guard, weak.cell,
                    scenario.TurnCount, ref plan.SyncTurn) == null)
                {
                    RemovePlan(board, plan);
                    return;
                }
                CommitPlan(board, plan);
                return;
            }
        }

        // ============================ 规划：换防 ============================

        static void CollectRotationPlans(Force force, Corps corps, Scenario scenario, OperationBoard board,
            AIConfig cfg, int maxPlans, int maxParts)
        {
            if (board.Plans.Count >= maxPlans)
                return;
            for (int i = 0; i < board.Plans.Count; i++)
            {
                if (board.Plans[i].Kind == CooperationPlanKind.Rotation)
                    return;
            }

            for (int i = 0; i < ownTroops.Count && i < 32; i++)
            {
                Troop hurt = ownTroops[i];
                if (!IsUsable(hurt) || troopPlan.ContainsKey(hurt.Id))
                    continue;
                if (FieldTempoPlanner.IsRetreating(hurt))
                    continue;                   // 已在撤退：走掩护撤退，不重复编排

                bool lowTroops = hurt.MaxTroops > 0 && hurt.troops < hurt.MaxTroops * 0.4f;
                bool lowMorale = hurt.morale < 40;
                if (!lowTroops && !lowMorale)
                    continue;

                Troop enemy = FindEnemyNear(scenario, force, hurt.cell, 5);
                if (enemy == null)
                    continue;

                Troop relief = FindHealthyTroop(force, hurt.cell, 6, hurt);
                if (relief == null)
                    continue;

                CooperationPlan plan = NewPlan(board, force, corps, scenario, cfg);
                plan.Kind = CooperationPlanKind.Rotation;
                plan.TargetTroopId = enemy.Id;
                plan.Anchor = hurt.cell;
                plan.Radius = 3;
                plan.RequiresSync = false;
                plan.Phase = CooperationPhase.Assault;
                plan.Confidence = 0.55f;
                plan.DeadlineTurn = scenario.TurnCount + 2;
                plan.DamageBudget = EstimateTroopDamage(relief, enemy);

                if (AddTroopRole(plan, CooperationRoleKind.Relief, relief, hurt.cell,
                    scenario.TurnCount, ref plan.SyncTurn) == null)
                {
                    RemovePlan(board, plan);
                    return;
                }
                CommitPlan(board, plan);
                return;
            }
        }

        // ============================ 规划：截辎重 ============================

        static void CollectInterdictPlans(Force force, Corps corps, Scenario scenario, OperationBoard board,
            AIConfig cfg, int maxPlans, int maxParts, int scanRadius)
        {
            if (board.Plans.Count >= maxPlans)
                return;

            seenTroopTargets.Clear();
            int found = 0;
            for (int i = 0; i < scenario.troopsSet.Count && board.Plans.Count < maxPlans && found < 2; i++)
            {
                Troop transport = scenario.troopsSet[i];
                if (transport == null || !transport.IsAlive || !transport.IsTransport
                    || transport.cell == null || transport.BelongForce == null)
                    continue;
                if (!force.IsEnemy(transport.BelongForce))
                    continue;
                if (seenTroopTargets.Contains(transport.Id) || board.HasTroopTarget(transport.Id))
                    continue;

                Troop hunter = FindSpareTroop(force, transport.cell, scanRadius);
                if (hunter == null)
                    continue;
                if (hunter.cell.Distance(transport.cell) > scanRadius)
                    continue;

                seenTroopTargets.Add(transport.Id);
                CooperationPlan plan = NewPlan(board, force, corps, scenario, cfg);
                plan.Kind = CooperationPlanKind.Interdict;
                plan.TargetTroopId = transport.Id;
                plan.Anchor = transport.cell;
                plan.Radius = 4;
                plan.RequiresSync = false;
                plan.Phase = CooperationPhase.Assault;
                plan.Confidence = 0.7f;
                plan.DeadlineTurn = scenario.TurnCount + 2;
                plan.DamageBudget = EstimateTroopDamage(hunter, transport);

                CooperationRole role = AddTroopRole(plan, CooperationRoleKind.Interdictor, hunter,
                    transport.cell, scenario.TurnCount, ref plan.SyncTurn);
                if (role == null)
                {
                    RemovePlan(board, plan);
                    continue;
                }
                role.TargetTroopId = transport.Id;
                CommitPlan(board, plan);
                found++;
            }
        }

        // ============================ 规划：护航 ============================

        static void CollectSupplyEscortPlans(Force force, Corps corps, Scenario scenario, OperationBoard board,
            AIConfig cfg, int maxPlans, int maxParts)
        {
            if (board.Plans.Count >= maxPlans)
                return;

            for (int i = 0; i < scenario.troopsSet.Count && board.Plans.Count < maxPlans; i++)
            {
                Troop transport = scenario.troopsSet[i];
                if (transport == null || !transport.IsAlive || !transport.IsTransport
                    || transport.cell == null || transport.BelongForce != force)
                    continue;
                if (corps != null && transport.BelongCorps != corps)
                    continue;
                if (troopPlan.ContainsKey(transport.Id))
                    continue;

                Troop enemy = FindEnemyNear(scenario, force, transport.cell, 4);
                if (enemy == null)
                    continue;

                Troop guard = FindHealthyTroop(force, transport.cell, 4, transport);
                if (guard == null)
                    continue;

                CooperationPlan plan = NewPlan(board, force, corps, scenario, cfg);
                plan.Kind = CooperationPlanKind.SupplyEscort;
                plan.TargetTroopId = enemy.Id;
                plan.Anchor = transport.cell;
                plan.Radius = 3;
                plan.RequiresSync = false;
                plan.Phase = CooperationPhase.Assault;
                plan.Confidence = 0.6f;
                plan.DeadlineTurn = scenario.TurnCount + 2;
                plan.DamageBudget = EstimateTroopDamage(guard, enemy);

                if (AddTroopRole(plan, CooperationRoleKind.Escort, guard, transport.cell,
                    scenario.TurnCount, ref plan.SyncTurn) == null)
                {
                    RemovePlan(board, plan);
                    return;
                }
                CommitPlan(board, plan);
                return;                          // 每回合最多一条护航
            }
        }

        // ============================ 规划：控制链 ============================

        static void CollectControlChainPlans(Force force, Corps corps, Scenario scenario, OperationBoard board,
            AIConfig cfg, int maxPlans, int maxParts, int scanRadius)
        {
            if (board.Plans.Count >= maxPlans)
                return;

            for (int i = 0; i < ownTroops.Count && board.Plans.Count < maxPlans; i++)
            {
                Troop controller = ownTroops[i];
                if (!IsUsable(controller) || troopPlan.ContainsKey(controller.Id))
                    continue;
                if (controller.isSilence || !IsControlTroop(controller))
                    continue;

                Troop target = FindEnemyNear(scenario, force, controller.cell, scanRadius);
                if (target == null || target.cell == null)
                    continue;
                if (troopPlan.ContainsKey(target.Id) || board.HasTroopTarget(target.Id))
                    continue;
                if (target.troops < cfg.cooperationMinTargetTroops)
                    continue;

                Troop striker = FindSpareTroop(force, target.cell, scanRadius);
                if (striker == null || striker == controller)
                    continue;

                CooperationPlan plan = NewPlan(board, force, corps, scenario, cfg);
                plan.Kind = CooperationPlanKind.ControlChain;
                plan.TargetTroopId = target.Id;
                plan.Anchor = target.cell;
                plan.Radius = 3;
                plan.RequiresSync = true;
                plan.SyncTurn = scenario.TurnCount;
                plan.Phase = CooperationPhase.Assault;
                plan.Confidence = 0.65f;
                plan.DeadlineTurn = scenario.TurnCount + 2;
                plan.DamageBudget = EstimateTroopDamage(striker, target);

                if (AddTroopRole(plan, CooperationRoleKind.Controller, controller, target.cell,
                    scenario.TurnCount, ref plan.SyncTurn) == null)
                {
                    RemovePlan(board, plan);
                    continue;
                }
                AddTroopRole(plan, CooperationRoleKind.Assault, striker, target.cell,
                    scenario.TurnCount, ref plan.SyncTurn);

                if (plan.Roles.Count < 2)
                {
                    RemovePlan(board, plan);
                    continue;
                }
                CommitPlan(board, plan);
            }
        }

        static bool IsControlTroop(Troop troop)
        {
            if (HasControlSkill(troop.skills))
                return true;
            return HasControlSkill(troop.StrategySkills);
        }

        static bool HasControlSkill(List<SkillInstance> skills)
        {
            if (skills == null)
                return false;
            for (int i = 0; i < skills.Count; i++)
            {
                SkillInstance skill = skills[i];
                if (skill == null)
                    continue;
                int st = skill.strategyType;
                if (st == (int)StrategyType.Gihou
                    || st == (int)StrategyType.Kakuran
                    || st == (int)StrategyType.Yojutsu)
                    return true;
            }
            return false;
        }

        // ============================ 规划：围歼 ============================

        static void CollectEncirclePlans(Force force, Corps corps, Scenario scenario, OperationBoard board,
            AIConfig cfg, int maxPlans, int maxParts, int scanRadius)
        {
            if (board.Plans.Count >= maxPlans)
                return;
            for (int i = 0; i < board.Plans.Count; i++)
            {
                if (board.Plans[i].Kind == CooperationPlanKind.Encircle)
                    return;
            }

            for (int i = 0; i < ownTroops.Count && i < 32; i++)
            {
                Troop anchor = ownTroops[i];
                if (!IsUsable(anchor) || troopPlan.ContainsKey(anchor.Id))
                    continue;

                Troop target = FindEnemyNear(scenario, force, anchor.cell, 5);
                if (target == null || target.cell == null || troopPlan.ContainsKey(target.Id))
                    continue;
                if (board.HasTroopTarget(target.Id) || target.troops < cfg.cooperationMinTargetTroops)
                    continue;

                // 必须已有足够的己方部队围在附近，否则不叫"围歼"。
                int nearby = 0;
                for (int j = 0; j < ownTroops.Count; j++)
                {
                    Troop t = ownTroops[j];
                    if (t == null || !IsUsable(t) || t.cell == null || troopPlan.ContainsKey(t.Id))
                        continue;
                    if (t.cell.Distance(target.cell) <= 4)
                        nearby++;
                }
                if (nearby < 3)
                    continue;

                CooperationPlan plan = NewPlan(board, force, corps, scenario, cfg);
                plan.Kind = CooperationPlanKind.Encircle;
                plan.TargetTroopId = target.Id;
                plan.Anchor = target.cell;
                plan.Radius = 4;
                plan.RequiresSync = true;
                plan.SyncTurn = scenario.TurnCount;
                plan.Phase = CooperationPhase.Assault;
                plan.Confidence = 0.7f;
                plan.DeadlineTurn = scenario.TurnCount + 2;
                plan.DamageBudget = (int)(target.troops * DamageSafety(cfg));

                int maxEta = plan.SyncTurn;
                int assigned = 0;
                for (int j = 0; j < ownTroops.Count && assigned < maxParts; j++)
                {
                    Troop t = ownTroops[j];
                    if (t == null || !IsUsable(t) || t.cell == null || troopPlan.ContainsKey(t.Id))
                        continue;
                    if (t.cell.Distance(target.cell) > 5)
                        continue;

                    CooperationRoleKind kind = assigned < 2
                        ? CooperationRoleKind.Assault
                        : CooperationRoleKind.Blockade;
                    Cell staging = kind == CooperationRoleKind.Assault
                        ? target.cell
                        : PickStaging(scenario, target.cell, t.cell, 2);
                    if (AddTroopRole(plan, kind, t, staging, scenario.TurnCount, ref maxEta) != null)
                        assigned++;
                }

                if (plan.Roles.Count < 3)
                {
                    RemovePlan(board, plan);
                    continue;
                }
                plan.SyncTurn = maxEta;
                CommitPlan(board, plan);
                return;
            }
        }

        // ============================ 计划维护 ============================

        /// <summary>把计划登记进作战板，并累计诊断统计。</summary>
        static void CommitPlan(OperationBoard board, CooperationPlan plan)
        {
            if (board == null || plan == null)
                return;
            board.Plans.Add(plan);

            stats.plansCreated++;
            if (plan.Roles.Count >= 2)
                stats.multiTroopPlans++;
            stats.participantRoles += plan.Roles.Count;
            if (plan.Roles.Count > stats.maxParticipants)
                stats.maxParticipants = plan.Roles.Count;

            switch (plan.Kind)
            {
                case CooperationPlanKind.FocusFire: stats.focusFirePlans++; break;
                case CooperationPlanKind.Pincer: stats.pincerPlans++; break;
                case CooperationPlanKind.SiegeEchelon: stats.siegePlans++; break;
                case CooperationPlanKind.Rearguard: stats.rearguardPlans++; break;
                case CooperationPlanKind.CoveredRetreat: stats.coveredRetreatPlans++; break;
                case CooperationPlanKind.Rotation: stats.rotationPlans++; break;
                case CooperationPlanKind.ControlChain: stats.controlChainPlans++; break;
                case CooperationPlanKind.Interdict: stats.interdictPlans++; break;
                case CooperationPlanKind.SupplyEscort: stats.supplyEscortPlans++; break;
                case CooperationPlanKind.Encircle: stats.encirclePlans++; break;
            }

            for (int i = 0; i < plan.Roles.Count; i++)
            {
                if (plan.Roles[i].Kind == CooperationRoleKind.Intercept)
                    stats.interceptRoles++;
                else if (plan.Roles[i].Kind == CooperationRoleKind.Blockade)
                    stats.blockadeRoles++;
            }

            if (plan.Phase == CooperationPhase.Assault)
                MarkAssault(plan);
        }

        static void MarkAssault(CooperationPlan plan)
        {
            if (plan == null || plan.assaultCounted)
                return;
            plan.assaultCounted = true;
            stats.assaultPlans++;
        }

        static void MarkCompleted(CooperationPlan plan)
        {
            if (plan == null || plan.completedCounted || plan.Roles.Count < 2)
                return;
            plan.completedCounted = true;
            stats.completedPlans++;
        }

        static CooperationPlan NewPlan(OperationBoard board, Force force, Corps corps, Scenario scenario, AIConfig cfg)
        {
            CooperationPlan plan = new CooperationPlan();
            plan.Id = board.NextPlanId++;
            plan.ForceId = force.Id;
            plan.CorpsId = corps != null ? corps.Id : 0;
            plan.CreatedTurn = scenario.TurnCount;
            plan.DeadlineTurn = scenario.TurnCount + HorizonTurns(cfg);
            plan.Phase = CooperationPhase.Gathering;
            return plan;
        }

        static CooperationRole AddTroopRole(CooperationPlan plan, CooperationRoleKind kind, Troop troop,
            Cell staging, int turn, ref int maxEta)
        {
            if (troop == null || troop.cell == null)
                return null;
            // 全局占用检查：同一支部队同一时刻只能属于一个计划。
            if (troopPlan.ContainsKey(troop.Id))
                return null;
            if (staging == null)
                staging = troop.cell;

            int distance = troop.cell.Distance(staging);
            int eta = Math.Max(0, distance / 3);
            if (eta > maxEta)
                maxEta = eta;

            CooperationRole role = new CooperationRole();
            role.Kind = kind;
            role.TroopId = troop.Id;
            role.StagingCell = staging;
            role.EtaTurn = turn + eta;
            role.Score = troop.Attack;

            plan.Roles.Add(role);
            troopPlan[troop.Id] = plan;
            usedTroops.Add(troop.Id);
            return role;
        }

        static void RemovePlan(OperationBoard board, CooperationPlan plan)
        {
            Unindex(plan);
            board.Plans.Remove(plan);
        }

        static void Unindex(CooperationPlan plan)
        {
            if (plan == null)
                return;
            for (int i = 0; i < plan.Roles.Count; i++)
            {
                int troopId = plan.Roles[i].TroopId;
                CooperationPlan mapped;
                if (troopPlan.TryGetValue(troopId, out mapped) && mapped == plan)
                    troopPlan.Remove(troopId);
                usedTroops.Remove(troopId);
            }
        }

        static void PrunePlans(OperationBoard board, Scenario scenario)
        {
            for (int i = board.Plans.Count - 1; i >= 0; i--)
            {
                CooperationPlan plan = board.Plans[i];
                if (IsPlanValid(plan, scenario))
                    continue;
                Unindex(plan);
                board.Plans.RemoveAt(i);
            }
        }

        static bool IsPlanValid(CooperationPlan plan, Scenario scenario)
        {
            if (plan == null)
                return false;
            if (scenario.TurnCount > plan.DeadlineTurn)
            {
                plan.Phase = CooperationPhase.Aborted;
                return false;
            }

            if (plan.TargetTroopId > 0)
            {
                Troop target = scenario.troopsSet.Get(plan.TargetTroopId);
                if (target == null || !target.IsAlive)
                {
                    plan.Phase = CooperationPhase.Done;
                    MarkCompleted(plan);
                    return false;
                }
            }

            if (plan.TargetCityId > 0)
            {
                City city = scenario.citySet.Get(plan.TargetCityId);
                if (city == null || !city.IsAlive)
                {
                    plan.Phase = CooperationPhase.Done;
                    MarkCompleted(plan);
                    return false;
                }
                Force owner = city.BelongForce;
                Force self = scenario.forceSet.Get(plan.ForceId);
                if (owner == null || self == null || !self.IsEnemy(owner))
                {
                    plan.Phase = CooperationPhase.Done;
                    MarkCompleted(plan);
                    return false;
                }
            }

            // 清掉阵亡 / 已脱离本协作个体的参与者；角色全灭则整条计划失效。
            for (int i = plan.Roles.Count - 1; i >= 0; i--)
            {
                int troopId = plan.Roles[i].TroopId;
                Troop troop = scenario.troopsSet.Get(troopId);
                if (troop != null && troop.IsAlive && BelongsToActor(troop, plan))
                    continue;
                CooperationPlan mapped;
                if (troopPlan.TryGetValue(troopId, out mapped) && mapped == plan)
                    troopPlan.Remove(troopId);
                usedTroops.Remove(troopId);
                plan.Roles.RemoveAt(i);
            }
            return plan.Roles.Count > 0;
        }

        // ============================ 候选偏置谓词 ============================

        static bool MatchTargetsPlan(TroopAIUtility.PriorityActionData data)
        {
            if (activePlan == null || data.targets == null)
                return false;
            if (activePlan.TargetTroopId > 0)
            {
                for (int i = 0; i < data.targets.Length; i++)
                {
                    Troop t = data.targets[i] as Troop;
                    if (t != null && t.Id == activePlan.TargetTroopId)
                        return true;
                }
            }
            if (activePlan.TargetCityId > 0)
            {
                for (int i = 0; i < data.targets.Length; i++)
                {
                    City city = data.targets[i] as City;
                    if (city != null && city.Id == activePlan.TargetCityId)
                        return true;
                }
            }
            return false;
        }

        static bool MatchTargetsRoleTarget(TroopAIUtility.PriorityActionData data)
        {
            if (activeTargetId <= 0 || data.targets == null)
                return false;
            for (int i = 0; i < data.targets.Length; i++)
            {
                Troop t = data.targets[i] as Troop;
                if (t != null && t.Id == activeTargetId)
                    return true;
            }
            return false;
        }

        static bool MatchApproachStaging(TroopAIUtility.PriorityActionData data)
        {
            if (activeSelf == null || activeSelf.cell == null || activeRole == null)
                return false;
            if (activeRole.StagingCell == null || data.movetoCell == null)
                return false;
            if (data.targets != null && data.targets.Length > 0)
                return false;
            int oldDistance = activeSelf.cell.Distance(activeRole.StagingCell);
            int newDistance = data.movetoCell.Distance(activeRole.StagingCell);
            return newDistance < oldDistance;
        }

        static bool MatchStayNearAnchor(TroopAIUtility.PriorityActionData data)
        {
            if (activeAnchor == null || data.movetoCell == null)
                return false;
            if (data.targets != null && data.targets.Length > 0)
                return false;
            return data.movetoCell.Distance(activeAnchor) <= activeRadius;
        }

        static bool MatchEnemyNearAnchor(TroopAIUtility.PriorityActionData data)
        {
            if (activeAnchor == null || data.targets == null || activeSelf == null)
                return false;
            if (activeSelf.BelongForce == null)
                return false;
            for (int i = 0; i < data.targets.Length; i++)
            {
                Troop t = data.targets[i] as Troop;
                if (t == null || !t.IsAlive || t.cell == null)
                    continue;
                if (t.BelongForce == activeSelf.BelongForce)
                    continue;
                if (t.cell.Distance(activeAnchor) <= activeRadius)
                    return true;
            }
            return false;
        }

        // ============================ 小工具 ============================

        /// <summary>协作个体键：玩家按军团，电脑势力按势力（corpsId = 0）。</summary>
        public static long ActorKey(int forceId, int corpsId)
        {
            return ((long)forceId << 32) | (uint)corpsId;
        }

        /// <summary>部队所属协作个体的键：玩家 = 部队所在军团；电脑势力 = 整个势力。</summary>
        public static long ActorKeyOf(Troop troop)
        {
            if (troop == null || troop.BelongForce == null)
                return 0;
            int corpsId = 0;
            if (troop.BelongForce.IsPlayer && troop.BelongCorps != null)
                corpsId = troop.BelongCorps.Id;
            return ActorKey(troop.BelongForce.Id, corpsId);
        }

        /// <summary>计划存活回合数：限制在 [1, 10]，防止非法配置让计划永不超时。</summary>
        static int HorizonTurns(AIConfig cfg)
        {
            int h = cfg != null ? cfg.cooperationHorizonTurns : 3;
            if (h < 1) h = 1;
            if (h > 10) h = 10;
            return h;
        }

        /// <summary>伤害预算系数：限制在 [1.0, 2.0]。</summary>
        static float DamageSafety(AIConfig cfg)
        {
            float s = cfg != null ? cfg.cooperationDamageSafety : 1.2f;
            if (s < 1f) s = 1f;
            if (s > 2f) s = 2f;
            return s;
        }

        /// <summary>阻援搜索半径：非正回落 6，且不超过本次规划扫描半径。</summary>
        static int InterceptRadius(AIConfig cfg, int scanRadius)
        {
            int r = cfg != null ? cfg.cooperationInterceptRadius : 6;
            if (r <= 0) r = 6;
            if (r > scanRadius) r = scanRadius;
            return r;
        }

        static bool IsUsable(Troop troop)
        {
            return troop != null && troop.IsAlive && !troop.ActionOver
                && !troop.IsTransport && troop.cell != null;
        }

        /// <summary>收集本 actor 的部队切片（玩家军团按 BelongCorps 过滤）。</summary>
        static void CollectOwnTroops(Force force, Corps corps, AIWorldSnapshot snapshot)
        {
            ownTroops.Clear();
            List<Troop> all = snapshot.TroopsOfForce(force.Id);
            if (all == null)
                return;
            int limit = all.Count < MaxOwnTroopsScan ? all.Count : MaxOwnTroopsScan;
            for (int i = 0; i < limit; i++)
            {
                Troop t = all[i];
                if (t == null || !t.IsAlive || t.BelongForce != force)
                    continue;
                if (corps != null && t.BelongCorps != corps)
                    continue;
                ownTroops.Add(t);
            }
        }

        /// <summary>目标是否被多支友军从不同方向接近（用于区分包抄 / 集火）。</summary>
        static bool HasWideApproach(List<Troop> partners, Cell target)
        {
            if (partners == null || target == null || partners.Count < 2)
                return false;
            float minAngle = float.MaxValue;
            float maxAngle = float.MinValue;
            for (int i = 0; i < partners.Count; i++)
            {
                Troop t = partners[i];
                if (t == null || t.cell == null)
                    continue;
                float angle = (float)Math.Atan2(t.cell.y - target.y, t.cell.x - target.x);
                if (angle < minAngle) minAngle = angle;
                if (angle > maxAngle) maxAngle = angle;
            }
            if (minAngle == float.MaxValue)
                return false;
            float spread = maxAngle - minAngle;
            const float Pi2 = (float)(Math.PI * 2);
            if (spread > Math.PI)
                spread = Pi2 - spread;
            return spread >= 2.0f;
        }

        static Troop FindSpareTroop(Force force, Cell near, int scanRadius)
        {
            Troop best = null;
            int bestDistance = int.MaxValue;
            for (int i = 0; i < ownTroops.Count; i++)
            {
                Troop t = ownTroops[i];
                if (!IsUsable(t) || troopPlan.ContainsKey(t.Id))
                    continue;
                if (t.cell.Distance(near) > scanRadius)
                    continue;
                int d = t.cell.Distance(near);
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = t;
                }
            }
            return best;
        }

        static Troop FindHealthyTroop(Force force, Cell near, int radius, Troop exclude)
        {
            Troop best = null;
            int bestDistance = int.MaxValue;
            for (int i = 0; i < ownTroops.Count; i++)
            {
                Troop t = ownTroops[i];
                if (t == null || t == exclude || !IsUsable(t) || troopPlan.ContainsKey(t.Id))
                    continue;
                if (t.MaxTroops > 0 && t.troops < t.MaxTroops * 0.6f)
                    continue;
                if (t.morale < 40)
                    continue;
                int d = t.cell.Distance(near);
                if (d > radius || d >= bestDistance)
                    continue;
                bestDistance = d;
                best = t;
            }
            return best;
        }

        static bool BelongsToActor(Troop troop, CooperationPlan plan)
        {
            if (troop == null || plan == null)
                return false;
            if (plan.CorpsId > 0)
            {
                Corps corps = troop.BelongCorps;
                return corps != null && corps.Id == plan.CorpsId;
            }
            Force force = troop.BelongForce;
            return force != null && force.Id == plan.ForceId;
        }

        /// <summary>
        /// 取"从目标朝来向退 distance 格"的集结点；非法 / 有建筑时退回部队当前位置。
        /// 包抄用它把不同方向的部队留在各自一侧，避免全员挤到同一格。
        /// </summary>
        static Cell PickStaging(Scenario scenario, Cell target, Cell from, int distance)
        {
            if (scenario == null || scenario.Map == null || target == null || from == null)
                return target;
            int dx = from.x - target.x;
            int dy = from.y - target.y;
            int sx = dx > 0 ? 1 : (dx < 0 ? -1 : 0);
            int sy = dy > 0 ? 1 : (dy < 0 ? -1 : 0);
            if (sx == 0 && sy == 0)
                return from;
            Cell cell = scenario.Map.GetCell(target.x + sx * distance, target.y + sy * distance);
            if (cell == null || cell.building != null)
                return from;
            return cell;
        }

        static Cell MidCell(Scenario scenario, Cell a, Cell b)
        {
            if (scenario == null || scenario.Map == null || a == null || b == null)
                return null;
            int x = (a.x + b.x) / 2;
            int y = (a.y + b.y) / 2;
            Cell cell = scenario.Map.GetCell(x, y);
            return cell != null ? cell : a;
        }

        static Troop FindEnemyNear(Scenario scenario, Force force, Cell center, int radius)
        {
            if (scenario == null || scenario.Map == null || force == null || center == null)
                return null;
            scanForce = force;
            scanTroopResult = null;
            scenario.Map.SpiralAction(center, radius, ScanEnemyAction);
            return scanTroopResult;
        }

        static void ScanEnemyCell(Cell c)
        {
            if (scanTroopResult != null || c == null || c.troop == null)
                return;
            Troop t = c.troop;
            if (t.IsAlive && t.BelongForce != null && scanForce != null && scanForce.IsEnemy(t.BelongForce))
                scanTroopResult = t;
        }

        static City FindEnemyCityNear(Scenario scenario, Force force, Cell center, int radius, int excludeCityId)
        {
            if (scenario == null || scenario.Map == null || force == null || center == null)
                return null;
            scanForce = force;
            scanCityResult = null;
            scanExcludeCityId = excludeCityId;
            scenario.Map.SpiralAction(center, radius, ScanCityAction);
            return scanCityResult;
        }

        static void ScanEnemyCityCell(Cell c)
        {
            if (scanCityResult != null || c == null)
                return;
            City city = c.BelongCity;
            if (city == null || city.Id == scanExcludeCityId || !city.IsAlive)
                return;
            if (city.BelongForce != null && scanForce != null && scanForce.IsEnemy(city.BelongForce))
                scanCityResult = city;
        }

        /// <summary>单次普通攻击的伤害预估（用于伤害预算，不追求精确）。</summary>
        static int EstimateTroopDamage(Troop attacker, Troop target)
        {
            if (attacker == null)
                return 0;
            int troops = attacker.troops > 0 ? attacker.troops : 0;
            if (troops <= 0)
                return 0;
            int atk = attacker.Attack > 0 ? attacker.Attack : 1;
            int def = target != null && target.Defence > 0 ? target.Defence : 50;
            return (int)(troops * (0.08f + 0.12f * (float)atk / (atk + def)));
        }

        /// <summary>本次选择对计划目标造成的预估伤害（0 表示未打计划目标）。</summary>
        static int EstimateActionDamage(Troop self, TroopAIUtility.PriorityActionData data, CooperationPlan plan)
        {
            if (data.targets == null)
                return 0;
            Scenario scenario = Scenario.Cur;

            if (plan.TargetTroopId > 0)
            {
                for (int i = 0; i < data.targets.Length; i++)
                {
                    Troop t = data.targets[i] as Troop;
                    if (t != null && t.Id == plan.TargetTroopId)
                        return EstimateTroopDamage(self, t);
                }
            }

            if (plan.TargetCityId > 0 && scenario != null)
            {
                for (int i = 0; i < data.targets.Length; i++)
                {
                    City city = data.targets[i] as City;
                    if (city == null || city.Id != plan.TargetCityId)
                        continue;
                    int troops = self.troops > 0 ? self.troops : 0;
                    // 攻城按守军伤害的六成估算（另一部分打在城防耐久上）。
                    return (int)(troops * 0.1f);
                }
            }
            return 0;
        }

        static bool HasLivingFinisher(CooperationPlan plan)
        {
            Scenario scenario = Scenario.Cur;
            if (scenario == null || plan == null)
                return false;
            for (int i = 0; i < plan.Roles.Count; i++)
            {
                CooperationRole role = plan.Roles[i];
                if (role.Kind != CooperationRoleKind.Finisher)
                    continue;
                Troop t = scenario.troopsSet.Get(role.TroopId);
                if (t != null && t.IsAlive)
                    return true;
            }
            return false;
        }

        static bool AllRolesInPosition(CooperationPlan plan)
        {
            Scenario scenario = Scenario.Cur;
            if (scenario == null || plan == null)
                return false;
            for (int i = 0; i < plan.Roles.Count; i++)
            {
                CooperationRole role = plan.Roles[i];
                Troop t = scenario.troopsSet.Get(role.TroopId);
                if (t == null || !t.IsAlive || t.cell == null)
                    return false;
                if (role.StagingCell != null && t.cell.Distance(role.StagingCell) > 2)
                    return false;
            }
            return plan.Roles.Count > 0;
        }
    }
}
