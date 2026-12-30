/*
 * 文件名：DuelManager.cs
 * 描述：单挑管理器——单挑的唯一入口
 *
 * 职责：
 *   1. 判定能否发起单挑（相邻、敌对、双方均为战斗部队且有主将）
 *   2. 组装 Duel.Param（参战武将、部队、体力、斗志、伤病、操作方式、场地）
 *   3. 创建 DuelGameSystem（业务桥接）+ 表现层（IDuelView，可选）并驱动单挑到结束
 *   4. 单挑结束后的收尾（关闭表现层、抛出结束事件）
 *
 * 驱动方式：由 Game.Update() 每帧调用 Update()，单挑处于进行中时会阻塞剧本推进。
 * 表现层缺失（或 View=false）时，Duel.Run() 会在一次调用内瞬时跑完整场，用于 AI 推演与测试。
 */

using System;
using System.Collections.Generic;

namespace Sango.Core.Duel
{
    /// <summary>单挑管理器</summary>
    public class DuelManager : Singleton<DuelManager>
    {
        /// <summary>当前正在进行的单挑，null 表示没有单挑</summary>
        public Duel Current { get; private set; }

        /// <summary>当前单挑使用的业务层</summary>
        public DuelGameSystem System { get; private set; }

        /// <summary>当前单挑使用的表现层</summary>
        public IDuelView View { get; private set; }

        /// <summary>是否正在单挑中</summary>
        public bool IsDueling { get { return Current != null; } }

        /// <summary>创建表现层的委托。返回 null 表示本次单挑不带表现（瞬时结算）</summary>
        public static Func<Duel, IDuelView> CreateViewHandler;

        /// <summary>释放表现层的委托。由集成层负责关闭单挑窗口</summary>
        public static System.Action ReleaseViewHandler;

        /// <summary>单挑场地解析委托。默认返回草地</summary>
        public static Func<Troop, Troop, int> ResolveStageHandler;

        /// <summary>
        /// 单挑回合数（合数）上限。
        /// 界面上的合数是"十位 + 个位"两张数字图，两位即上限 99。
        /// </summary>
        public const int MaxBlowCounter = 99;

        /// <summary>
        /// 是否由 Update() 逐帧推进当前单挑。
        ///
        /// 带表现层时必须逐帧推进：Duel.Run() 是"一次跑完整场"的阻塞实现，
        /// 而表现层的动画计时器只在 MonoBehaviour.Update() 里递减，
        /// 每帧调 Run() 会既阻塞主线程又把整场单挑反复重开（表现为「单挑开始」无限刷屏）。
        /// 无表现层（AI 推演 / 跳过观战）时直接 Run() 一次跑完。
        /// </summary>
        protected bool m_stepMode;

        #region 发起

        /// <summary>
        /// 尝试发起单挑。
        /// </summary>
        /// <param name="challenger">挑战方部队</param>
        /// <param name="challenged">应战方部队</param>
        /// <param name="withView">是否带表现层（false 时瞬时结算，用于 AI 推演）</param>
        /// <param name="duelType">
        /// 单挑类型。剧本事件发起时应传 <see cref="DuelType.DuelType_Event"/>：
        /// 该类型会跳过"弓箭一击必杀"（见 Duel.CalcFtkType），因为事件单挑要的是可预期的演出。
        /// </param>
        /// <param name="outcome">
        /// 结果强制覆盖（null = 自然结算）。事件用它钉死胜负与结局，
        /// 例如"关羽斩颜良"必须颜良死、"三英战吕布"吕布必须败走但不死。
        /// </param>
        /// <returns>是否成功发起</returns>
        public virtual bool StartDuel(Troop challenger, Troop challenged, bool withView = true,
            DuelType duelType = DuelType.DuelType_2, DuelOutcomeOverride outcome = null)
        {
            if (IsDueling) return false;
            if (!CanStartDuel(challenger, challenged)) return false;

            // 【兜底 · 部队已灭亡】
            // CanStartDuel 是 virtual，子类（或测试替身）可能把它整个替换掉而不带存活校验，
            // 所以真正开打前这里再确认一次。已灭亡的部队对象仍然保留 Leader / cell 引用，
            // 若不拦，单挑会一路跑到结算，把败将重复登记成俘虏。
            if (!challenger.IsAlive || !challenged.IsAlive) return false;

            Duel.Param param = BuildParam(challenger, challenged, withView, duelType, outcome);
            if (param == null) return false;

            return Begin(param, withView, challenger, challenged);
        }

        // 登门访贤时双方各派一人，不占地图格，也不发布战场部队事件。
        internal bool StartSparring(Person challenger, Person challenged, bool withView)
        {
            if (IsDueling || challenger == null || challenged == null || challenger == challenged ||
                challenger.IsDead || challenged.IsDead) return false;

            var param = new Duel.Param
            {
                sparring = true, type = (int)DuelType.DuelType_Event, stage = (int)DuelStage.DuelStage_Grassland,
                maxBlowCounter = MaxBlowCounter, ftkTeam = -1, ftkType = -1
            };
            for (int side = 0; side < 2; side++)
            {
                Person fighter = side == 0 ? challenger : challenged;
                param.person[side][0] = fighter;
                param.injuryLevel[side][0] = Math.Max(0, fighter.injury);
                param.startChara[side] = 0;
                param.playerId[side] = side == 0 && fighter.IsPlayerControl ? 0 : -1;
                param.control[side] = (int)DuelControl.DuelControl_Auto;
            }
            return Begin(param, withView, null, null);
        }

        bool Begin(Duel.Param param, bool withView, Troop challenger, Troop challenged)
        {
            View = withView ? CreateViewHandler?.Invoke(null) : null;
            if (param.sparring && View != null && param.playerId[0] == 0)
                param.control[0] = (int)DuelControl.DuelControl_Manual;
            System = new DuelGameSystem(View);
            Current = new Duel(System, param);
            Current.View = View != null;
            System.CurrentDuel = Current;

            if (!param.sparring) GameEvent.OnDuelStart?.Invoke(challenger, challenged);

            // 表现层在首次被逻辑层调用时会自行绑定单挑本体，这里无需额外处理。
            // 逐帧推进模式下先做一次初始化；瞬时结算模式由 Run() 内部自行 Init，
            // 避免重复初始化影响随机数种子。
            m_stepMode = View != null;
            if (m_stepMode)
                Current.Init();
            return true;
        }

        /// <summary>
        /// 双方是否符合单挑资格（只判属性，不判距离）。
        /// 部队指令需要在"移动过去叫阵"之前预判目标，此时部队还没走过去，
        /// 距离校验必然不成立，所以把资格判定单独拆出来复用。
        /// </summary>
        public virtual bool CanDuelEligible(Troop challenger, Troop challenged)
        {
            if (challenger == null || challenged == null) return false;
            if (challenger == challenged) return false;

            // 双方必须都还活着。
            // 注意必须读部队自己的 IsAlive 属性，不能用 Duel.Utils.IsAlive ——
            // 后者只对 Person 有专门分支，SangoObject 未实现 IAlive，对部队会一路 return true，
            // 等于没有判断（同一个坑见 Duel.cs 里“取抓捕率”处改用 winnerUnit.IsAlive 的注释）。
            if (!challenger.IsAlive || !challenged.IsAlive) return false;

            // 双方必须敌对
            if (!challenger.IsEnemy(challenged)) return false;

            // 双方必须都是战斗部队（运输队、器械不可单挑）
            if (!challenger.IsFight || !challenged.IsFight) return false;

            // 双方都要有主将
            if (challenger.Leader == null || challenged.Leader == null) return false;

            return true;
        }

        /// <summary>单挑是否满足发起条件（资格 + 相邻）</summary>
        public virtual bool CanStartDuel(Troop challenger, Troop challenged)
        {
            if (!CanDuelEligible(challenger, challenged)) return false;

            // 双方距离为 1（相邻）
            if (challenger.cell == null || challenged.cell == null) return false;
            if (Scenario.Cur == null || Scenario.Cur.Map == null) return false;

            // 光有 cell 不够：部队收尾（Troop.ClearWithBelongCity）只清 cell.troop、不清 troop.cell，
            // 已灭亡的部队仍会带着旧格子通过下面的距离校验。
            // 所以反过来确认"格子还在自己手里"，格子被别的部队接手 / 已空出来都视为不合格。
            if (challenger.cell.troop != challenger || challenged.cell.troop != challenged) return false;

            if (Scenario.Cur.Map.Distance(challenger.cell, challenged.cell) > 1) return false;

            return true;
        }

        /// <summary>
        /// 组装单挑启动参数。
        /// </summary>
        /// <param name="challenger">挑战方部队</param>
        /// <param name="challenged">应战方部队</param>
        /// <param name="withView">是否带表现层</param>
        /// <param name="duelType">单挑类型（事件单挑传 DuelType_Event）</param>
        /// <param name="outcome">结果强制覆盖（null = 自然结算）</param>
        protected virtual Duel.Param BuildParam(Troop challenger, Troop challenged, bool withView,
            DuelType duelType = DuelType.DuelType_2, DuelOutcomeOverride outcome = null)
        {
            Duel.Param param = new Duel.Param();
            param.unit[(int)DuelTeam.DuelTeam_Challenger] = challenger;
            param.unit[(int)DuelTeam.DuelTeam_Challenged] = challenged;

            Troop[] troops = { challenger, challenged };
            for (int t = 0; t < Duel.MaxTeamCount; t++)
            {
                Troop troop = troops[t];
                Person[] members = { troop.Leader, troop.Member1, troop.Member2 };

                int count = 0;
                for (int i = 0; i < Duel.MaxTeamCharaCount; i++)
                {
                    Person person = i < members.Length ? members[i] : null;
                    if (person == null || person.IsDead) continue;

                    param.person[t][count] = person;
                    param.hp[t][count] = Duel.MaxHP;
                    param.spirit[t][count] = 0;
                    // 伤病直接沿用武将当前状态；-1 表示不参战
                    param.injuryLevel[t][count] = Math.Max(0, person.injury);
                    count++;
                }

                param.startChara[t] = count > 0 ? 0 : -1;
                // 只有"玩家亲自操作"的部队才算玩家（玩家势力里被 AI 托管的部队不算）
                bool playerControl = troop.IsPlayerControl;
                param.playerId[t] = playerControl ? 0 : -1;
                // 玩家亲自操作的部队手动出招，其余交给 AI；无表现层时一律自动
                bool manual = withView && playerControl;
                param.control[t] = manual ? (int)DuelControl.DuelControl_Manual : (int)DuelControl.DuelControl_Auto;
            }

            // 参战武将为空的队伍无法单挑
            if (param.startChara[0] < 0 || param.startChara[1] < 0) return null;

            // 单挑类型：事件单挑传 DuelType_Event，会跳过弓箭一击必杀（见 Duel.CalcFtkType）
            param.type = (int)duelType;
            // 事件结果强制覆盖（null = 自然结算）
            param.outcome = outcome;
            // 单挑回合数（合数）上限
            param.maxBlowCounter = MaxBlowCounter;
            param.stage = ResolveStageHandler != null
                ? ResolveStageHandler(challenger, challenged)
                : (int)DuelStage.DuelStage_Grassland;
            param.ftkType = -1;
            param.ftkTeam = -1;
            return param;
        }

        #endregion

        #region 驱动

        /// <summary>
        /// 每帧驱动单挑。返回 true 表示本帧发生了推进。
        /// </summary>
        public virtual bool Update()
        {
            if (Current == null) return false;

            // 无表现层：一次跑完整场（AI 推演、玩家选了"跳过观战"）
            if (!m_stepMode)
            {
                Current.Run();
                if (Current.IsFinished || Current.DuelParam.sparring)
                    Finish();
                return false;
            }

            if (Current.DuelParam.sparring && View is UnityEngine.Behaviour window &&
                (!window || !window.isActiveAndEnabled))
            {
                Abort();
                return false;
            }

            // 带表现层：每帧推进一个 step。
            // OnPhase 内部通过 IsIdle() 检查表现层是否还在播动画，
            // 动画未播完就不推进，等下一帧再来——这正是表现层驱动的本意。
            bool finished = Current.OnPhase(0);
            if (finished)
            {
                // 单挑已分胜负，但**不自动退场**：
                // 表现层还要播胜利者台词，播完把底部按钮变成「离开」，
                // 玩家点了才收场（关窗口）。没有表现层时 View 为 null，照旧立即结束。
                if (View != null && !View.DuelIsLeavePushed(Current))
                    return true;

                Finish();
            }
            return true;
        }

        /// <summary>结束并清理当前单挑</summary>
        protected virtual void Finish()
        {
            Duel finished = Current;
            if (finished == null) return;

            Current = null;
            m_stepMode = false;

            if (!finished.DuelParam.sparring) ResolveBattle(finished);

            finished.Exit();
            ReleaseView();
            System = null;
        }

        static void ResolveBattle(Duel finished)
        {
            // 结算：把胜负奖惩真正落到游戏世界上（气力 / 兵力 / 伤病写回 / 俘虏流程 / 经验功绩）。
            // 逻辑层只把结果写进 Param，落地的动作全在 ResultHandler 里，而它此前没有任何调用点，
            // 所以单挑打完除了动画什么都没有发生。这里统一收口——逐帧推进与瞬时结算都会走到 Finish()。
            finished.ResultHandler();

            GameEvent.OnDuelEnd?.Invoke(finished);

            // 统一战斗上下文：单挑结算（无订阅者时不分配）
            if (GameEvent.OnCombatDuelFinished != null)
            {
                int winnerTeam = finished.WinnerTeam;
                int loserTeam = finished.LoserTeam;
                Troop[] units = finished.DuelParam != null ? finished.DuelParam.unit : null;
                if (units != null && winnerTeam >= 0 && loserTeam >= 0
                    && winnerTeam < units.Length && loserTeam < units.Length)
                {
                    CombatContext combat = CombatContext.Rent();
                    combat.isDuel = true;
                    combat.duelResult = 1;               // 相对 caster（胜方）
                    combat.caster = units[winnerTeam];
                    combat.targetTroop = units[loserTeam];
                    combat.casterPerson = combat.caster != null ? combat.caster.Leader : null;
                    combat.targetPerson = combat.targetTroop != null ? combat.targetTroop.Leader : null;
                    combat.targetCell = combat.targetTroop != null ? combat.targetTroop.cell : null;
                    GameEvent.OnCombatDuelFinished(combat);
                    CombatContext.Return(combat);
                }
            }
        }

        /// <summary>强制中断当前单挑（例如退出游戏、读档）</summary>
        public virtual void Abort()
        {
            if (Current == null) return;
            Current.Exit();
            Current = null;
            m_stepMode = false;
            ReleaseView();
            System = null;
        }

        /// <summary>释放表现层资源</summary>
        protected virtual void ReleaseView()
        {
            View = null;
            ReleaseViewHandler?.Invoke();
        }

        #endregion
    }
}
