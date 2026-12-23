/*
 * 文件名：Duel.cs
 * 描述：单挑(Duel)系统主体，由 s11_sys_duel.h + s11_sys_duel.cpp 翻译而来
 *
 * 翻译约定：
 *   1. C++ 的 typedef int xxx_t 统一使用 int，使 -1 表示无效值的语义得以保留
 *   2. 成员方法由 snake_case 改为 PascalCase；枚举/常量保留原始 C++ 命名以便对照
 *   3. C++ 的 std::array 改为 C# 数组；嵌套 struct 改为 class（引用类型，避免值拷贝语义差异）
 *   4. 原 blow_anim / hp_anim / spirit_anim 三个方法与同名嵌套类型冲突，重命名为 PlayBlowAnim 等
 *   5. 原 C++ 的 *this = Duel(...) 整体重置改为 Reset()
 */

using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Sango.Core.Duel
{
    /// <summary>
    /// 单挑系统。对应 C++ Duel 类。
    /// 该类为 partial：AI 决策在 DuelAI.cs，阶段状态机在 DuelPhase.cs。
    /// </summary>
    public partial class Duel
    {
        #region 常量

        /// <summary>每队最多武将数。对应 C++ Unit::MaxMemberCount，与 Sango.Core.Troop 的主将+2 副将一致</summary>
        public const int MaxTeamCharaCount = 3;

        /// <summary>队伍数</summary>
        public const int MaxTeamCount = (int)DuelTeam.DuelTeam_Max;

        /// <summary>体力上限</summary>
        public const int MaxHP = 100;

        /// <summary>斗志上限</summary>
        public const int MaxSpirit = 300;

        /// <summary>动画队列长度</summary>
        public const int MaxAnimQueueSize = 11;

        /// <summary>武力下限。对应 C++ Person::MinStat</summary>
        public const int MinStat = 1;

        #endregion

        #region 嵌套类型

        /// <summary>单挑启动参数 / 结算结果。对应 Duel::Param</summary>
        public class Param
        {
            /// <summary>参战武将 [队伍][序号]</summary>
            public Person[][] person;
            /// <summary>参战部队</summary>
            public Troop[] unit;
            /// <summary>起始武将</summary>
            public int[] startChara;
            /// <summary>玩家 ID</summary>
            public int[] playerId;
            /// <summary>返回场景</summary>
            public Scene retScene = Scene.Scene_Max;
            /// <summary>单挑类型（台词相关）</summary>
            public int type = -1;
            /// <summary>操作方式</summary>
            public int[] control;
            /// <summary>最大合数</summary>
            public int maxBlowCounter = 50;
            /// <summary>场地</summary>
            public int stage = (int)DuelStage.DuelStage_Grassland;
            /// <summary>是否教程</summary>
            public bool tutorial = false;
            /// <summary>一击必杀类型</summary>
            public int ftkType = -1;
            /// <summary>一击必杀队伍</summary>
            public int ftkTeam = -1;
            /// <summary>胜利队伍</summary>
            public int winnerTeam = -1;
            /// <summary>失败队伍</summary>
            public int loserTeam = -1;
            /// <summary>胜利武将</summary>
            public int winnerChara = -1;
            /// <summary>失败武将</summary>
            public int loserChara = -1;
            /// <summary>武将结局 [队伍][序号]</summary>
            public int[][] result;
            /// <summary>体力 [队伍][序号]</summary>
            public int[][] hp;
            /// <summary>斗志 [队伍][序号]</summary>
            public int[][] spirit;
            /// <summary>伤病 [队伍][序号]</summary>
            public int[][] injuryLevel;
            /// <summary>结束时合数</summary>
            public int endBlowCounter = 0;
            /// <summary>状态标记</summary>
            public int flags = 0;
            /// <summary>
            /// 事件单挑的结果强制覆盖（null = 不干预，走自然结算）。
            /// 由 DuelManager.BuildParam 填入，在 ResultHandler 入口被消费。
            /// </summary>
            public DuelOutcomeOverride outcome = null;

            public Param()
            {
                person = NewArray2D<Person>(MaxTeamCount, MaxTeamCharaCount);
                unit = new Troop[MaxTeamCount];
                startChara = new int[] { -1, -1 };
                playerId = new int[] { -1, -1 };
                control = new int[] { -1, -1 };
                result = NewArray2D<int>(MaxTeamCount, MaxTeamCharaCount);
                hp = NewArray2D<int>(MaxTeamCount, MaxTeamCharaCount);
                spirit = NewArray2D<int>(MaxTeamCount, MaxTeamCharaCount);
                injuryLevel = NewArray2D<int>(MaxTeamCount, MaxTeamCharaCount);

                Fill(result, 0);
                Fill(hp, MaxHP);
                Fill(spirit, 0);
                Fill(injuryLevel, -1);
            }
        }

        /// <summary>单挑中的武将数据。对应 Duel::Character</summary>
        public class Character
        {
            public Person person = null;
            public int hp = 0;
            public int spirit = 0;
            public int injuryLevel = -1;
            public int stance = -1;
            public int state = -1;
            public int number = -1;
            public Bitset32 item = Bitset32.Empty;
            public int[] specialRemainingCount = new int[(int)DuelSpecial.DuelSpecial_Max];
        }

        /// <summary>单挑中的队伍数据。对应 Duel::Team</summary>
        public class Team
        {
            public Character[] chara = NewCharacterArray();
            public int charaCount = 0;
            public int currentChara = -1;
            public int playerId = -1;
            /// <summary>登场禁止计时器</summary>
            public int appearingTimer = 0;
            /// <summary>交替禁止计时器</summary>
            public int switchingTimer = 0;
            /// <summary>无敌计时器</summary>
            public int invulnerableTimer = 0;
            public int control = -1;
            /// <summary>增益状态计时器</summary>
            public int[] buffTimer = new int[(int)DuelBuffType.DuelBuffType_Max];
            /// <summary>行动方针持续回合</summary>
            public int stanceTimer = 0;

            internal static Character[] NewCharacterArray()
            {
                Character[] array = new Character[MaxTeamCharaCount];
                for (int i = 0; i < array.Length; i++)
                    array[i] = new Character();
                return array;
            }
        }

        /// <summary>AI 上下文。对应 Duel::AI</summary>
        public class AI
        {
            /// <summary>AI 决策表行。对应 Duel::AI::Row</summary>
            public class Row
            {
                public int chance = 0;
                public int id = (int)DuelAIRow.DuelAIRow_Max;
                public int param1 = 0;
                public int param2 = 0;

                public Row() { }
                public Row(int chance, int id, int param1, int param2)
                {
                    this.chance = chance;
                    this.id = id;
                    this.param1 = param1;
                    this.param2 = param2;
                }
            }

            public bool initialized = false;
            public Duel parent = null;
            public int team = -1;
            public int opponentTeam = -1;
            public int chara = -1;
            public int opponentChara = -1;
        }

        /// <summary>合数动画数据。对应 Duel::BlowAnim</summary>
        public class BlowAnim
        {
            public int value = -1;
        }

        /// <summary>体力动画数据。对应 Duel::HPAnim</summary>
        public class HPAnim
        {
            // Preserve the decision for presentation after the action queue advances.
            public int actionType = -1, actionResult = -1, specialType = -1;
            public int damage = 0;
            public int atkTeam = -1;
            public int defTeam = -1;
            public int atkChara = -1;
            public int defChara = -1;
            public int injuryDamage = 0;
        }

        /// <summary>斗志动画数据。对应 Duel::SpiritAnim</summary>
        public class SpiritAnim
        {
            public int atkValue = 0;
            public int atkTeam = -1;
            public int atkChara = -1;
            public int defValue = 0;
            public int defTeam = -1;
            public int defChara = -1;
        }

        /// <summary>普通行动。对应 Duel::Action</summary>
        public class Action
        {
            public int team = -1;
            public int chara = -1;
            public int type = -1;
            public int result = -1;
        }

        /// <summary>必杀行动。对应 Duel::SpecialAction</summary>
        public class SpecialAction
        {
            public int team = -1;
            public int chara = -1;
            public int type = -1;
            public int result = -1;
        }

        #endregion

        #region 静态表

        /// <summary>行动方针系数。对应 Stance 结构体（8b1750 StanceCoef）</summary>
        private class Stance
        {
            public int speed;      // 速度
            public int hit;        // 命中
            public int attack;     // 攻击力
            public int block;      // 防御
            public int _10;
            public int _14;
            public int attackSub;  // 攻击力（副）
            public int spiritGain; // 被击时斗志回复

            public Stance(int speed, int hit, int attack, int block, int _10, int _14, int attackSub, int spiritGain)
            {
                this.speed = speed;
                this.hit = hit;
                this.attack = attack;
                this.block = block;
                this._10 = _10;
                this._14 = _14;
                this.attackSub = attackSub;
                this.spiritGain = spiritGain;
            }
        }

        /// <summary>必杀斗志消耗（837398 SpecialSpiritCost）</summary>
        private static readonly int[] SpecialSpiritCost = new int[(int)DuelSpecial.DuelSpecial_Max]
        {
            100, 100, 100, 100, 200, 300, 0, 0,
        };

        /// <summary>行动方针系数表（8b1750）</summary>
        private static readonly Stance[] StanceCoef = new Stance[(int)DuelStance.DuelStance_Max]
        {
            new Stance(42,  71, 16, 12,  5, 25, 3,  4), // 攻击重视
            new Stance(10, 200, 14, 90, 32,  5, 2,  8), // 防御重视
            new Stance(15, 125, 14, 55, 12, 12, 3, 10), // 斗志重视
            new Stance( 5,  71, 16, 22, 12, 12, 3,  7), // 一发重视
        };

        /// <summary>一击必杀的合数（8373b8）</summary>
        private static readonly int[] FtkBlowCount = new int[(int)DuelFtkType.DuelFtkType_Max] { 1, 1, 1 };

        #endregion

        #region 字段

        protected int phase = -1;
        protected int nextPhase = -1;
        protected int step = -1;
        /// <summary>合数</summary>
        protected int blowCounter = 0;
        protected DuelState state = DuelState.DuelState_Play;
        /// <summary>最大合数</summary>
        protected int maxBlowCounter = 0;
        /// <summary>是否反转队伍（使用时 Param 的队伍也需反转）</summary>
        protected bool reverse = false;
        /// <summary>单挑类型（台词相关）</summary>
        protected int type = -1;
        protected Team[] team = NewTeamArray();
        /// <summary>攻击比例 [挑战方武将][应战方武将]</summary>
        protected int[][] actionRatio = NewArray2D<int>(MaxTeamCharaCount, MaxTeamCharaCount);
        /// <summary>
        /// 消息框（武将对白）弹出时中断。
        /// 单挑里凡是有对话框都应该停下来等玩家点完，所以默认开启；
        /// 打开后由 DuelPhase.IsIdle() 每帧询问 IDuelView.DuelIsMessageBoxVisible。
        /// </summary>
        protected bool messageboxBlocking = true;
        /// <summary>
        /// 本回合的必杀台词是否已经报过。
        /// 释放前先报一句（DuelSpecialBegin），报完等对话框关掉再结算，所以只能报一次；
        /// 每个回合结束的 ResetAction 会把它清掉。
        /// </summary>
        protected bool specialLineDone = false;
        protected object scene = null;
        protected object ui = null;
        protected object uiStance = null;
        protected object uiSpecial = null;
        protected object uiResult = null;
        protected AI[] ai = NewAIArray();
        protected int ftkTeam = -1;
        protected int ftkType = -1;
        /// <summary>即将登场的武将</summary>
        protected int[] appearingChara = new int[] { -1, -1 };
        /// <summary>即将交替的武将</summary>
        protected int[] switchingChara = new int[] { -1, -1 };
        /// <summary>即将退却的武将？（原代码未命名）</summary>
        protected int[] retreatChara = new int[] { -1, -1 };
        protected BlowAnim[] blowAnimQueue = NewBlowAnimArray();
        protected HPAnim[] hpAnimQueue = NewHPAnimArray();
        protected SpiritAnim[] spiritAnimQueue = NewSpiritAnimArray();
        protected int actionCount = 0;
        protected Action[] actionQueue = NewActionArray();
        protected SpecialAction specialAction = new SpecialAction();
        protected int winnerTeam = -1;
        protected int loserTeam = -1;
        protected int result = -1;
        protected int flags = 0;
        /// <summary>下回合将进入必杀阶段的队伍</summary>
        protected int specialTryTeam = -1;

        protected DuelGameSystem system = null;
        protected IDuelView engine = null;
        protected Param param = null;
        protected bool view = false;

        #endregion

        #region 对外只读访问器

        /// <summary>当前阶段</summary>
        public int Phase { get { return phase; } }
        /// <summary>当前步骤</summary>
        public int Step { get { return step; } }
        /// <summary>当前运行状态</summary>
        public DuelState State { get { return state; } }
        /// <summary>当前合数</summary>
        public int BlowCounter { get { return blowCounter; } }
        /// <summary>最大合数</summary>
        public int MaxBlowCounter { get { return maxBlowCounter; } }
        /// <summary>单挑结果（结算后有效）</summary>
        public int Result { get { return result; } }
        /// <summary>胜利队伍</summary>
        public int WinnerTeam { get { return winnerTeam; } }
        /// <summary>失败队伍</summary>
        public int LoserTeam { get { return loserTeam; } }
        /// <summary>状态标记</summary>
        public int Flags { get { return flags; } }
        /// <summary>是否启用表现层（false 时为纯逻辑推演，数值立即结算）</summary>
        public bool View { get { return view; } set { view = value; } }
        /// <summary>启动参数 / 结算结果</summary>
        public Param DuelParam { get { return param; } }
        /// <summary>是否已结束</summary>
        public bool IsFinished { get { return result >= 0 && phase == (int)DuelPhase.DuelPhase_Closing; } }

        #endregion

        #region 构造 / 初始化

        public Duel(DuelGameSystem system, Param param)
        {
            this.system = system;
            this.engine = system != null ? system.GetEngine() : null;
            this.param = param;
        }

        /// <summary>重置到初始状态。对应 C++ 中 init() 里的 *this = Duel(system_, param_)</summary>
        protected virtual void Reset()
        {
            phase = -1;
            nextPhase = -1;
            step = -1;
            blowCounter = 0;
            state = DuelState.DuelState_Play;
            maxBlowCounter = 0;
            reverse = false;
            type = -1;
            team = NewTeamArray();
            actionRatio = NewArray2D<int>(MaxTeamCharaCount, MaxTeamCharaCount);
            // 单挑中任何对白弹出都要暂停推进，等玩家点掉再继续
            messageboxBlocking = true;
            scene = null;
            ui = null;
            uiStance = null;
            uiSpecial = null;
            uiResult = null;
            ai = NewAIArray();
            ftkTeam = -1;
            ftkType = -1;
            appearingChara = new int[] { -1, -1 };
            switchingChara = new int[] { -1, -1 };
            retreatChara = new int[] { -1, -1 };
            blowAnimQueue = NewBlowAnimArray();
            hpAnimQueue = NewHPAnimArray();
            spiritAnimQueue = NewSpiritAnimArray();
            actionCount = 0;
            actionQueue = NewActionArray();
            specialAction = new SpecialAction();
            winnerTeam = -1;
            loserTeam = -1;
            result = -1;
            flags = 0;
            specialTryTeam = -1;
        }

        internal static T[][] NewArray2D<T>(int a, int b)
        {
            T[][] array = new T[a][];
            for (int i = 0; i < a; i++)
                array[i] = new T[b];
            return array;
        }

        internal static void Fill(int[][] array, int value)
        {
            for (int i = 0; i < array.Length; i++)
            {
                for (int j = 0; j < array[i].Length; j++)
                    array[i][j] = value;
            }
        }

        private static Team[] NewTeamArray()
        {
            Team[] array = new Team[MaxTeamCount];
            for (int i = 0; i < array.Length; i++)
                array[i] = new Team();
            return array;
        }

        private static AI[] NewAIArray()
        {
            AI[] array = new AI[MaxTeamCount];
            for (int i = 0; i < array.Length; i++)
                array[i] = new AI();
            return array;
        }

        private static BlowAnim[] NewBlowAnimArray()
        {
            BlowAnim[] array = new BlowAnim[MaxAnimQueueSize];
            for (int i = 0; i < array.Length; i++)
                array[i] = new BlowAnim();
            return array;
        }

        private static HPAnim[] NewHPAnimArray()
        {
            HPAnim[] array = new HPAnim[MaxAnimQueueSize];
            for (int i = 0; i < array.Length; i++)
                array[i] = new HPAnim();
            return array;
        }

        private static SpiritAnim[] NewSpiritAnimArray()
        {
            SpiritAnim[] array = new SpiritAnim[MaxAnimQueueSize];
            for (int i = 0; i < array.Length; i++)
                array[i] = new SpiritAnim();
            return array;
        }

        private static Action[] NewActionArray()
        {
            Action[] array = new Action[MaxAnimQueueSize];
            for (int i = 0; i < array.Length; i++)
                array[i] = new Action();
            return array;
        }

        private static Bitset32 ItemFlags(DuelItemType type)
        {
            return new Bitset32((int)type);
        }

        /// <summary>
        /// 输出单挑过程日志。挂了日志器（测试用例）就先走它，否则直接走项目的 Sango.Log。
        /// 标 [Conditional]：无 SANGO_DEBUG 的构建里，调用与实参求值一起被编译器删除（零开销）。
        /// </summary>
        [Conditional("SANGO_DEBUG")]
        private void LogDebug(string text)
        {
            Logger logger = system != null ? system.GetLogger() : null;
            if (logger != null)
                logger.Debug(text);
            else
                Sango.Log.Info(text, Sango.Log.LogType.Game);
        }

        #endregion

        #region 结算（4d3940 - 4d43c0）

        /// <summary>负伤报告</summary>
        public void ResultInjuryReport(Troop unit, Person person, bool last)
        {
            if (!Utils.IsAlive(unit))
                return;
            if (!Utils.IsAlive(person))
                return;
            if (last)
                system.Ping(unit, (int)PingType.Repeat, unchecked((int)0x80808080));
            Message msg = new Message();
            msg.SetObj0Str0(DuelMessageId.LD_WAR_DUEL_INJURY, person, system.GetInjuryLevelName(person.GetInjuryLevel()));
            system.HistoryLog(msg, unit, true, person.GetColor());
            if (person.IsPlayerPerson())
            {
                msg.SetObj0(DuelMessageId.N_WAR_DUEL_INJURY, person);
                system.Message(system.GetMessage(msg), null, null, true);
            }
        }

        /// <summary>应用伤病与体力</summary>
        public void ResultInjury()
        {
            int[] injured = new int[MaxTeamCount];
            for (int i = 0; i < MaxTeamCount; i++)
            {
                for (int j = 0; j < MaxTeamCharaCount; j++)
                {
                    Person person = ParamGetPerson(param, i, j);
                    if (!Utils.IsAlive(person))
                        continue;
                    int injuryLevel = ParamGetInjuryLevel(param, i, j);
                    if (person.GetInjuryLevel() < injuryLevel)
                        injured[i]++;
                    system.PersonSetInjuryLevel(person, injuryLevel);
                    int hp = ParamGetHp(param, i, j);
                    hp = Math.Max(hp, 1);
                    system.PersonAddHp(person, hp - person.GetHp());
                }
            }
            for (int i = 0; i < MaxTeamCount; i++)
            {
                for (int j = 0; j < MaxTeamCharaCount; j++)
                {
                    if (injured[i] == 0)
                        continue;
                    injured[i]--;
                    Troop unit = ParamGetUnit(param, i, j);
                    Person person = ParamGetPerson(param, i, j);
                    if (!Utils.IsAlive(unit))
                        continue;
                    if (!Utils.IsAlive(person))
                        continue;
                    ResultInjuryReport(unit, person, injured[i] == 0);
                }
            }
        }

        /// <summary>平局结算</summary>
        public void ResultDraw()
        {
            Person challenger = ParamGetChallenger(param);
            Person challenged = ParamGetChallenged(param);
            if (!Utils.IsAlive(challenger))
                return;
            if (!Utils.IsAlive(challenged))
                return;
            if (ParamIsManual(param))
            {
                Message msg = new Message();
                msg.SetObj0Obj1(DuelMessageId.F_WAR_DUEL_DRAW_A, challenger, challenged);
                system.Message(system.GetMessage(msg), challenger, null, true);
            }
            ResultInjury();
            system.PersonAddExp(challenger, PersonStatType.Strength, -1, GainValueConfig.Exp(GainPlace.DuelDrawExp));
            system.PersonAddExp(challenged, PersonStatType.Strength, -1, GainValueConfig.Exp(GainPlace.DuelDrawExp));
            system.PersonAddKouseki(challenger, GainValueConfig.Merit(GainPlace.DuelDraw));
            system.PersonAddKouseki(challenged, GainValueConfig.Merit(GainPlace.DuelDraw));
        }

        /// <summary>胜负结算</summary>
        public void ResultNormal()
        {
            Person challenger = ParamGetChallenger(param);
            Person challenged = ParamGetChallenged(param);
            if (!Utils.IsAlive(challenger))
                return;
            if (!Utils.IsAlive(challenged))
                return;
            if (!Utils.InRange(param.winnerTeam, 0, MaxTeamCount - 1))
                return;
            if (!Utils.InRange(param.winnerChara, 0, MaxTeamCharaCount - 1))
                return;
            if (!Utils.InRange(param.loserTeam, 0, MaxTeamCount - 1))
                return;
            if (!Utils.InRange(param.loserChara, 0, MaxTeamCharaCount - 1))
                return;
            Person winnerPerson = ParamGetWinnerPerson(param);
            Person loserPerson = ParamGetLoserPerson(param);
            Troop winnerUnit = ParamGetWinnerUnit(param);
            Troop loserUnit = ParamGetLoserUnit(param);
            Troop challengerUnit = param.unit[(int)DuelTeam.DuelTeam_Challenger];
            Troop challengedUnit = param.unit[(int)DuelTeam.DuelTeam_Challenged];
            if (!Utils.IsAlive(winnerPerson))
                return;
            if (!Utils.IsAlive(loserPerson))
                return;
            if (!Utils.IsAlive(winnerUnit))
                return;
            if (!Utils.IsAlive(loserUnit))
                return;
            if (!Utils.IsAlive(challengerUnit))
                return;
            if (!Utils.IsAlive(challengedUnit))
                return;
            bool playerControlled = winnerUnit.IsPlayerControlled() || loserUnit.IsPlayerControlled();
            Force winnerForce = system.GetForce(winnerPerson.GetForceId());
            Force loserForce = system.GetForce(loserPerson.GetForceId());
            Force challengerForce = system.GetForce(challenger.GetForceId());
            if (!Utils.IsAlive(winnerForce))
                return;
            if (!Utils.IsAlive(loserForce))
                return;
            if (!Utils.IsAlive(challengerForce))
                return;
            system.GetEvents().OnDuelFinished();
            DuelOutcomeOverride outcome = param.outcome;
            int loserResult = ParamGetCharaResult(param, param.loserTeam, param.loserChara);
            // 事件强制结局：史实桥段需要确定的结果（"斩颜良""骂死王朗"），
            // 不指定（Max）时保持自然结算。
            if (outcome != null && outcome.loserResult != DuelCharaResult.DuelCharaResult_Max)
                loserResult = (int)outcome.loserResult;
            // 一方不是普通势力时不发生俘虏或死亡（事件可用 ignoreForceKind 强制覆盖）
            if (!(outcome != null && outcome.ignoreForceKind)
                && (!winnerForce.IsNormal() || !loserForce.IsNormal()))
                loserResult = (int)DuelCharaResult.DuelCharaResult_Escaped;
            // 【君主：可战死，但不可被俘】
            //
            // 战死这部分已经完全放开（上一版删掉了 CalcKillChance 的豁免）：
            // Force.SelectSuccessor + Force.Succeed 已接入 Person.Dead()，君主战死会正常继承，
            // 无继任者则 Force.Ruin，与原版 force_succeed 一致。
            //
            // 被俘这部分仍然是"改判释放"，对齐原版 horyo_shoguu 的判定顺序：
            //     shodan1 → betrayal_chance → shodan2 → is_kunshu? → Kaihou → hobaku
            // `is_kunshu` 的检查排在 `hobaku`（收押）之前，所以君主永远不会被收押。
            //
            // 与原版的唯一差异：原版允许对君主走 betrayal_chance（招降），
            // 本项目按设计收紧为"君主不可招降"，因此这里连 Captured 一并改判。
            // 事件可用 ignoreGovernorImmunity 绕过（白门楼斩吕布这类桥段要处斩而非释放）。
            if (!(outcome != null && outcome.ignoreGovernorImmunity)
                && loserPerson.IsActiveGovernor
                && loserResult == (int)DuelCharaResult.DuelCharaResult_Captured)
            {
                loserResult = (int)DuelCharaResult.DuelCharaResult_Escaped;
            }
            Message msg = new Message();
            bool captured = false;
            bool dead = false;
            switch (loserResult)
            {
                case (int)DuelCharaResult.DuelCharaResult_Escaped:
                    if (playerControlled)
                    {
                        msg.SetObj0Obj1(DuelMessageId.F_WAR_DUEL_ESCAPE_A, winnerPerson, loserPerson);
                        system.Message(system.GetMessage(msg), winnerPerson, null, true);
                        msg.SetObj0Obj1(DuelMessageId.F_WAR_DUEL_ESCAPE_B, loserPerson, winnerPerson);
                        system.Message(system.GetMessage(msg), loserPerson, null, true);
                    }
                    break;
                case (int)DuelCharaResult.DuelCharaResult_Captured:
                    if (playerControlled)
                    {
                        msg.SetObj0Obj1(DuelMessageId.F_WAR_DUEL_CAPTURE_A, winnerPerson, loserPerson);
                        system.Message(system.GetMessage(msg), winnerPerson, null, true);
                        msg.SetObj0Obj1(DuelMessageId.F_WAR_DUEL_CAPTURE_B, loserPerson, winnerPerson);
                        system.Message(system.GetMessage(msg), loserPerson, null, true);
                    }
                    captured = true;
                    break;
                case (int)DuelCharaResult.DuelCharaResult_Dead:
                    if (playerControlled)
                    {
                        msg.SetObj0Obj1(DuelMessageId.F_WAR_DUEL_DEATH, winnerPerson, loserPerson);
                        system.Message(system.GetMessage(msg), winnerPerson, null, true);
                    }
                    dead = true;
                    break;
            }
            if (winnerForce.IsPlayerForce())
            {
                msg.SetObj0Obj1(DuelMessageId.LB_WAR_DUEL_WIN, winnerPerson, loserPerson);
                system.HistoryLog(msg, winnerUnit, true, winnerUnit.GetColor());
            }
            else if (loserForce.IsPlayerForce())
            {
                msg.SetObj0Obj1(DuelMessageId.LD_WAR_DUEL_LOST, loserPerson, winnerPerson);
                system.HistoryLog(msg, loserUnit, true, loserUnit.GetColor());
            }
            system.Ping(challengerUnit.GetPos(), 0, unchecked((int)0x80808080));
            ResultInjury();
            if (captured)
            {
                City district = system.GetDistrict(loserPerson.GetDistrictId());
                List<Person> all = new List<Person>();
                List<Person> capturedList = new List<Person>();
                all.Add(loserPerson);
                capturedList.Add(loserPerson);
                // 顺序不能反：先摘除败将，再登记俘虏。
                // 登记俘虏(AddCaptive)会把 person.mBelongTroop 改成捕获方部队、并清空其 BelongCity；
                // 若先登记，败方部队就会一直挂着这个"已被俘的主将"引用（BelongCity 已是 null），
                // 该部队日后被歼灭时 Troop.Clear 取 BelongCity 会空引用崩溃。
                if (loserUnit.HasMember(loserPerson.Id))
                    system.PersonDetach(loserPerson, winnerPerson, winnerUnit, loserUnit);
                system.TakeCaptives(all, capturedList, loserUnit, winnerUnit);
                if (Utils.IsAlive(district))
                    system.AppointDistrictCommander(district, winnerForce);
                if (!Utils.IsAlive(loserUnit) && Utils.IsAlive(loserForce) && winnerForce.IsNormal())
                {
                    if (loserForce.GetLike(winnerForce.GetId()) > 15)
                        system.ForceSetLike(loserForce.GetId(), winnerForce.GetId(), 15);
                    else
                        system.ForceAddLike(loserForce.GetId(), winnerForce.GetId(), -1);
                }
            }
            else if (dead)
            {
                system.PersonDie(loserPerson, winnerPerson, null, null, DeathType.Natural, false);
            }
            int troopsDamage = 0;
            if (Utils.IsAlive(loserUnit))
                troopsDamage = Math.Min(loserUnit.GetTroops() * 30 / 100, 2000 + system.RandInt(50));
            int energyChange = winnerUnit.AddEnergy(15);
            system.FloatingDamage(energyChange, FloatingCounterType.Energy, winnerUnit);
            if (Utils.IsAlive(loserUnit))
            {
                energyChange = loserUnit.AddEnergy(-15);
                system.FloatingDamage(energyChange, FloatingCounterType.Energy, loserUnit);
                int troopsChange = system.TroopAddTroops(loserUnit, -troopsDamage);
                loserUnit.SyncEquipmentQuantity();
                system.FloatingDamage(troopsChange, FloatingCounterType.Troops, loserUnit);
            }
            system.PersonAddExp(winnerPerson, PersonStatType.Strength, -1, GainValueConfig.Exp(GainPlace.DuelWinExp));
            if (Utils.IsAlive(loserPerson))
                system.PersonAddExp(loserPerson, PersonStatType.Strength, -1, GainValueConfig.Exp(GainPlace.DuelLoseExp));
            system.PersonAddKouseki(winnerPerson, loserResult == (int)DuelCharaResult.DuelCharaResult_Captured
                ? GainValueConfig.Merit(GainPlace.DuelCapture)
                : GainValueConfig.Merit(GainPlace.DuelWin));
            if (Utils.IsAlive(loserPerson))
                system.PersonAddKouseki(loserPerson, GainValueConfig.Merit(GainPlace.DuelLose));
            if (Utils.IsAlive(winnerForce))
                system.ForceAddTechPoint(winnerForce, GainValueConfig.TechniquePoint(GainPlace.DuelWinTechniquePoint), null);
        }

        /// <summary>结算入口</summary>
        public void ResultHandler()
        {
            // 事件单挑的强制结果必须**在判定分支之前**写进 param：
            // 否则胜负仍由逻辑层随机决出，"关羽斩颜良"就会变成看运气。
            ApplyOutcomeOverride();

            if (Utils.InRange(param.winnerTeam, 0, MaxTeamCount - 1) && Utils.InRange(param.winnerChara, 0, MaxTeamCharaCount - 1))
                ResultNormal();
            else
                ResultDraw();
        }

        /// <summary>
        /// 把外部指定的强制结果写进 param（事件单挑专用）。
        ///
        /// 只覆盖胜负双方，不碰体力 / 伤病 / 过程数据——
        /// 过程仍由单挑逻辑正常演出，只是"最后谁赢"被钉死。
        /// 未指定（param.outcome 为 null 或 winnerTeam &lt; 0）时直接返回，等价于不干预。
        /// </summary>
        public void ApplyOutcomeOverride()
        {
            DuelOutcomeOverride outcome = param != null ? param.outcome : null;
            if (outcome == null || outcome.winnerTeam < 0)
                return;

            int winnerTeam = outcome.winnerTeam;
            if (!Utils.InRange(winnerTeam, 0, MaxTeamCount - 1))
                return;

            int loserTeam = GetOpponentTeam(winnerTeam);
            if (!Utils.InRange(loserTeam, 0, MaxTeamCount - 1))
                return;

            int winnerChara = FirstAliveCharaIndex(winnerTeam);
            int loserChara = FirstAliveCharaIndex(loserTeam);
            if (winnerChara < 0 || loserChara < 0)
                return;

            param.winnerTeam = winnerTeam;
            param.winnerChara = winnerChara;
            param.loserTeam = loserTeam;
            param.loserChara = loserChara;

            LogDebug($"事件单挑强制结果：胜方队伍={winnerTeam} 武将序号={winnerChara}，败方队伍={loserTeam} 武将序号={loserChara}");
        }

        /// <summary>
        /// 取队伍中第一个存活的参战武将序号，找不到返回 -1。
        /// 用于把"强制胜方队伍"落到具体武将上（结算需要 winnerChara / loserChara）。
        /// </summary>
        /// <param name="team">队伍编号</param>
        /// <returns>武将序号；无存活武将时返回 -1</returns>
        public int FirstAliveCharaIndex(int team)
        {
            if (!Utils.InRange(team, 0, MaxTeamCount - 1))
                return -1;

            for (int i = 0; i < MaxTeamCharaCount; i++)
            {
                Person person = ParamGetPerson(param, team, i);
                if (Utils.IsAlive(person))
                    return i;
            }

            return -1;
        }

        #endregion

        #region 有效性 / 基础查询（4fc940 - 506ec0）

        /// <summary>该行动数据是否有效（队伍、武将、卡牌、方针都在合法范围内）</summary>
        public bool IsValid(Action action)
        {
            if (!Utils.InRange(action.team, 0, MaxTeamCount - 1))
                return false;
            if (!Utils.InRange(action.chara, 0, MaxTeamCharaCount - 1))
                return false;
            if (!Utils.InRange(action.type, 0, (int)DuelAction.DuelAction_Max - 1))
                return false;
            if (!Utils.InRange(action.result, 0, (int)DuelActionResult.DuelActionResult_Max - 1))
                return false;
            return true;
        }

        /// <summary>该必杀数据是否有效（队伍与必杀编号合法）</summary>
        public bool IsValid(SpecialAction special)
        {
            if (!Utils.InRange(special.team, 0, MaxTeamCount - 1))
                return false;
            if (!Utils.InRange(special.chara, 0, MaxTeamCharaCount - 1))
                return false;
            if (!Utils.InRange(special.type, 0, (int)DuelSpecial.DuelSpecial_Max - 1))
                return false;
            if (!Utils.InRange(special.result, 0, (int)DuelSpecialResult.DuelSpecialResult_Max - 1))
                return false;
            return true;
        }

        /// <summary>按钮是否可用（教程用）</summary>
        public virtual bool IsButtonEnabled(int button)
        {
            return true;
        }

        /// <summary>退出回调（基类为空实现，供表现层派生扩展）</summary>
        public virtual void Exit()
        {
        }

        /// <summary>该队是否由玩家操作（playerId 落在玩家槽位内）</summary>
        public bool IsPlayer(int team)
        {
            return Utils.InRange(this.team[team].playerId, 0, DuelPlayer.Max - 1);
        }

        /// <summary>该队是否手动出招</summary>
        public bool IsManual(int team)
        {
            return this.team[team].control == (int)DuelControl.DuelControl_Manual;
        }

        /// <summary>取该队当前出战武将的序号</summary>
        public int GetCurrentChara(int team)
        {
            return this.team[team].currentChara;
        }

        /// <summary>获取队伍数据（供 UI 展示与测试读取）</summary>
        public Team GetTeam(int team)
        {
            return this.team[team];
        }

        /// <summary>取对手队伍编号（入参非法时返回 -1）</summary>
        public int GetOpponentTeam(int team)
        {
            if (Utils.InRange(team, 0, MaxTeamCount - 1))
                return team == (int)DuelTeam.DuelTeam_Challenger ? (int)DuelTeam.DuelTeam_Challenged : (int)DuelTeam.DuelTeam_Challenger;
            return -1;
        }

        /// <summary>取指定位置的武将</summary>
        public Person GetPerson(int team, int chara)
        {
            return TeamGetPerson(this.team[team], chara);
        }

        /// <summary>取当前出战武将（序号非法时返回 null）</summary>
        public Person GetCurrentPerson(int team)
        {
            if (!Utils.InRange(this.team[team].currentChara, 0, MaxTeamCharaCount - 1))
                return null;
            return TeamGetPerson(this.team[team], this.team[team].currentChara);
        }

        /// <summary>取行动方针</summary>
        public int GetStance(int team, int chara)
        {
            return TeamGetStance(this.team[team], chara);
        }

        /// <summary>取体力</summary>
        public int GetHp(int team, int chara)
        {
            return TeamGetHp(this.team[team], chara);
        }

        /// <summary>设置体力</summary>
        public void SetHp(int team, int chara, int value)
        {
            TeamSetHp(this.team[team], chara, value);
        }

        /// <summary>增减体力（返回实际变化量）</summary>
        public int AddHp(int team, int chara, int value)
        {
            if (value < 0)
            {
                if (team == (reverse ? (int)DuelTeam.DuelTeam_Challenged : (int)DuelTeam.DuelTeam_Challenger))
                    Utils.SetBits(ref flags, (int)DuelStatus.DuelStatus_ChallengerHPDamaged);
                else
                    Utils.SetBits(ref flags, (int)DuelStatus.DuelStatus_ChallengedHPDamaged);
            }
            return TeamAddHp(this.team[team], chara, value);
        }

        /// <summary>取当前出战武将的体力</summary>
        public int GetCurrentHp(int team)
        {
            if (!Utils.InRange(this.team[team].currentChara, 0, MaxTeamCharaCount - 1))
                return 0;
            return TeamGetHp(this.team[team], this.team[team].currentChara);
        }

        /// <summary>取武力（revised = 是否按伤病折算）</summary>
        public int GetStrength(int team, int chara, bool revised)
        {
            return TeamGetStrength(this.team[team], chara, revised);
        }

        /// <summary>取当前出战武将的武力</summary>
        public int GetCurrentStrength(int team, bool revised)
        {
            if (!Utils.InRange(this.team[team].currentChara, 0, MaxTeamCharaCount - 1))
                return MinStat;
            return TeamGetStrength(this.team[team], this.team[team].currentChara, revised);
        }

        /// <summary>取斗志</summary>
        public int GetSpirit(int team, int chara)
        {
            return TeamGetSpirit(this.team[team], chara);
        }

        /// <summary>设置斗志</summary>
        public void SetSpirit(int team, int chara, int value)
        {
            TeamSetSpirit(this.team[team], chara, value);
        }

        /// <summary>增减斗志</summary>
        public int AddSpirit(int team, int chara, int value)
        {
            return TeamAddSpirit(this.team[team], chara, value);
        }

        /// <summary>取当前出战武将的斗志</summary>
        public int GetCurrentSpirit(int team, int chara)
        {
            if (!Utils.InRange(this.team[team].currentChara, 0, MaxTeamCharaCount - 1))
                return 0;
            return TeamGetSpirit(this.team[team], this.team[team].currentChara);
        }

        /// <summary>取交替武将的冷却计时器</summary>
        public int GetSwitchingTimer(int team)
        {
            return this.team[team].switchingTimer;
        }

        /// <summary>该武将是否负伤（伤病等级非健康）</summary>
        public bool IsInjured(int team, int chara)
        {
            return TeamGetInjuryLevel(this.team[team], chara) != (int)InjuryLevel.Healthy;
        }

        /// <summary>该队是否带有指定增益</summary>
        public bool HasBuff(int team, int type)
        {
            return TeamHasBuff(this.team[team], type);
        }

        /// <summary>该武将的宝物是否命中指定的类目位</summary>
        public bool HasItem(int team, int chara, Bitset32 flags)
        {
            return TeamHasItem(this.team[team], chara, flags);
        }

        /// <summary>该武将是否处于无敌状态</summary>
        public bool IsInvulnerable(int team, int chara)
        {
            return this.team[team].invulnerableTimer > 0;
        }

        /// <summary>取行动方针的剩余回合数</summary>
        public int GetStanceTimer(int team)
        {
            return this.team[team].stanceTimer;
        }

        /// <summary>设置界面对象（原版为空实现）</summary>
        public void SetUi(object ui)
        {
        }

        /// <summary>判断武将状态（未参战时只要存活就算命中）</summary>
        public bool CheckState(int team, int chara, int state)
        {
            bool active = TeamIsActive(this.team[team], chara);
            if (active && Utils.InRange(state, 0, (int)DuelCharaState.DuelCharaState_Max - 1))
                return TeamGetState(this.team[team], chara) == state;
            return active;
        }

        /// <summary>该武将是否已登场</summary>
        public bool IsJoined(int team, int chara)
        {
            for (int i = 0; i < (int)DuelCharaState.DuelCharaState_Max; i++)
            {
                if (i == (int)DuelCharaState.DuelCharaState_NotJoined)
                    continue;
                if (CheckState(team, chara, i))
                    return true;
            }
            return false;
        }

        /// <summary>是否有任意一队由玩家手动操作</summary>
        public bool IsManual()
        {
            for (int i = 0; i < MaxTeamCount; i++)
            {
                if (team[i].control == (int)DuelControl.DuelControl_Manual)
                    return true;
            }
            return false;
        }

        #endregion

        #region 必杀相关（506ec0 - 5074b0）

        /// <summary>是否有可用的必杀</summary>
        public bool CanSpecial(int team, int chara)
        {
            for (int i = 0; i < (int)DuelSpecial.DuelSpecial_Max; i++)
            {
                if (IsSpecialEnabled(team, chara, i))
                    return true;
            }
            return false;
        }

        /// <summary>必杀剩余次数是否还有</summary>
        public bool IsSpecialAvailable(int team, int chara, int special)
        {
            if (!Utils.InRange(special, 0, (int)DuelSpecial.DuelSpecial_Max - 1))
                return false;
            return TeamGetSpecialRemainingCount(this.team[team], chara, special) != 0;
        }

        /// <summary>必杀斗志消耗</summary>
        public int GetSpecialSpiritCost(int special)
        {
            return SpecialSpiritCost[special];
        }

        /// <summary>设置行动方针（方针变更时重置持续回合）</summary>
        public void SetStance(int team, int chara, int stance)
        {
            if (TeamIsActive(this.team[team], chara) && GetStance(team, chara) != stance)
                this.team[team].stanceTimer = 0;
            TeamSetStance(this.team[team], chara, stance);
            LogDebug($"Duel::set_stance {team}-{chara} {stance} 0x{system.GetSeed():x}");
        }

        /// <summary>生成交替武将的冷却回合（4~6）</summary>
        public int CreateCooldownTimer(int team, int chara)
        {
            return 4 + system.RandInt(3);
        }

        /// <summary>取某必杀的剩余可用次数</summary>
        public int GetSpecialRemainingCount(int team, int chara, int special)
        {
            return TeamGetSpecialRemainingCount(this.team[team], chara, special);
        }

        /// <summary>设置某必杀的剩余可用次数</summary>
        public void SetSpecialRemainingCount(int team, int chara, int special, int value)
        {
            TeamSetSpecialRemainingCount(this.team[team], chara, special, value);
        }

        /// <summary>查表获取攻击比例</summary>
        public int GetActionRatio(int aTeam, int aChara, int bTeam, int bChara)
        {
            if (aTeam == bTeam)
                return 0;
            if (aTeam == (int)DuelTeam.DuelTeam_Challenger)
                return actionRatio[aChara][bChara];
            else
                return 100 - actionRatio[bChara][aChara];
        }

        /// <summary>必杀命中次数</summary>
        public int GetSpecialHitCount(SpecialAction special)
        {
            switch (special.type)
            {
                case (int)DuelSpecial.DuelSpecial_DeadlyMove:
                // case DuelSpecial_FightingSpirit:
                // case DuelSpecial_Steadfast:
                // case DuelSpecial_Retreat:
                case (int)DuelSpecial.DuelSpecial_WeakPoint:
                case (int)DuelSpecial.DuelSpecial_Peerless:
                case (int)DuelSpecial.DuelSpecial_HiddenWeapon:
                case (int)DuelSpecial.DuelSpecial_FeintRetreat:
                    return 1;
            }
            return 0;
        }

        /// <summary>退却成功概率</summary>
        public bool CalcRetreatChance(int team, int chara)
        {
            Person person = GetPerson(team, chara);
            if (Utils.IsActive(person) && person.HasSkill(SkillId.Lucky))
                return true;
            int opponentTeam = GetOpponentTeam(team);
            int opponentChara = this.team[opponentTeam].currentChara;
            if (Utils.InRange(opponentChara, 0, MaxTeamCharaCount - 1))
            {
                bool horse = TeamHasItem(this.team[team], chara, ItemFlags(DuelItemType.DuelItemType_EliteHorse));
                bool opponentHorse = TeamHasItem(this.team[opponentTeam], opponentChara, ItemFlags(DuelItemType.DuelItemType_EliteHorse));
                if (horse)
                {
                    if (!opponentHorse)
                        return true;
                }
                else
                {
                    if (opponentHorse)
                        return false;
                }
            }
            // 【性格】单挑脱战倾向：正值提高退却成功率（胆小 +15），
            // 负值降低（莽撞 −10，宁可死战）
            int retreatAdd = GetDuelRetreatAdd(person);

            if (blowCounter > 10)
            {
                int n = blowCounter;                    // 10 ..
                n += GetHp(team, chara) / 2;            // 0 .. 50
                n += GetStrength(team, chara, true);    // 1 .. 110
                n += retreatAdd;
                return n > system.RandInt(100);
            }
            else
            {
                int n = 0;
                n += GetHp(team, chara) / 2;            // 0 .. 50
                n += GetStrength(team, chara, true);    // 1 .. 110
                n += retreatAdd;
                return n > system.RandInt(250);
            }
        }

        /// <summary>
        /// 领队性格的单挑脱战倾向（%）。性格数据缺失时返回 0（不修正）。
        /// </summary>
        /// <param name="person">武将</param>
        /// <returns>脱战倾向修正</returns>
        static int GetDuelRetreatAdd(Person person)
        {
            if (person == null || person.mPersonality == null)
                return 0;
            return person.mPersonality.duelRetreatAdd;
        }

        /// <summary>暴击发生概率</summary>
        public bool CalcCriticalChance(int team, int chara)
        {
            int chance = 0;
            int stance = GetStance(team, chara);
            int t = GetStanceTimer(team);
            switch (stance)
            {
                case (int)DuelStance.DuelStance_Attack:
                    chance = 2 * t + (system.RandBool(5) ? 1 : 0);
                    break;
                case (int)DuelStance.DuelStance_Defense:
                    chance = 5 + 4 * t + (system.RandBool(5) ? 1 : 0);
                    break;
                case (int)DuelStance.DuelStance_Spirit:
                    chance = 5 + 3 * t + (system.RandBool(5) ? 1 : 0);
                    break;
                case (int)DuelStance.DuelStance_Fury:
                    chance = 100;
                    break;
                default:
                    return false;
            }
            Person person = GetPerson(team, chara);
            if (Utils.IsActive(person))
            {
                // 会心(暴击)概率的武将个体差异改由"武将单挑行为"数据驱动
                chance = DuelPersonBehaviours.Get(person).ModifyCriticalChance(person, null, chance, true);
            }
            if (HasItem(team, chara, ItemFlags(DuelItemType.DuelItemType_SerpentBlade)))
                chance += 3;
            if (HasBuff(team, (int)DuelBuffType.DuelBuffType_CriticalChance))
                chance += 5;
            if (t <= 5 && stance != (int)DuelStance.DuelStance_Fury)
                chance = 0;
            return system.RandBool(chance);
        }

        #endregion

        #region 计时器 / 状态更新（507660 - 5083e0）

        /// <summary>生成无敌状态持续回合（5~9）</summary>
        public int CreateInvulnerableTimer(int team, int chara)
        {
            return 5 + system.RandInt(5);
        }

        /// <summary>重置增益计时器，并通知表现层</summary>
        public void ResetBuffTimer(int team, int chara, int buff)
        {
            if (view && engine != null)
                engine.DuelResetBuff(this, team, buff);
            TeamSetBuffTimer(this.team[team], buff, 0);
        }

        /// <summary>对方是否为血亲或义兄弟</summary>
        public bool IsFamily(int aTeam, int aChara, int bTeam, int bChara)
        {
            if (!Utils.InRange(aTeam, 0, MaxTeamCount - 1))
                return false;
            if (!Utils.InRange(bTeam, 0, MaxTeamCount - 1))
                return false;
            if (!Utils.InRange(aChara, 0, MaxTeamCharaCount - 1))
                return false;
            if (!Utils.InRange(bChara, 0, MaxTeamCharaCount - 1))
                return false;
            Person src = GetPerson(aTeam, aChara);
            Person target = GetPerson(bTeam, bChara);
            if (!Utils.IsActive(src))
                return false;
            if (!Utils.IsActive(target))
                return false;
            return src.IsFamily(target) || src.IsSpouse(target);
        }

        /// <summary>播放合数动画（无表现层时立即结算）</summary>
        public bool PlayBlowAnim(int count)
        {
            if (!Utils.InRange(count, 0, MaxAnimQueueSize - 1))
                return false;
            if (view && engine != null)
            {
                engine.DuelBlowAnim(this, blowAnimQueue, count);
            }
            else
            {
                for (int i = 0; i < count; i++)
                {
                    BlowAnim anim = blowAnimQueue[i];
                    if (anim.value < 0)
                        continue;
                    AddBlowCounter(anim.value);
                    // calc_result 函数中可能会用到，因此初始化
                    blowAnimQueue[i] = new BlowAnim();
                }
            }
            return true;
        }

        /// <summary>播放体力动画（无表现层时立即结算）</summary>
        public bool PlayHpAnim(int count)
        {
            if (!Utils.InRange(count, 0, MaxAnimQueueSize - 1))
                return false;
            if (view && engine != null)
            {
                engine.DuelHpAnim(this, hpAnimQueue, count);
            }
            else
            {
                for (int i = 0; i < count; i++)
                {
                    HPAnim anim = hpAnimQueue[i];
                    if (!Utils.InRange(anim.defTeam, 0, MaxTeamCount - 1))
                        continue;
                    AddHp(anim.defTeam, anim.defChara, -anim.damage);
                    AddInjuryLevel(anim.defTeam, anim.defChara, anim.injuryDamage);
                    if (anim.injuryDamage > 0)
                        CalcActionRatio();
                    // calc_result 函数中可能会用到，因此初始化
                    hpAnimQueue[i] = new HPAnim();
                }
            }
            return true;
        }

        /// <summary>播放斗志动画（无表现层时立即结算）</summary>
        public bool PlaySpiritAnim(int count)
        {
            if (!Utils.InRange(count, 0, MaxAnimQueueSize - 1))
                return false;
            if (view && engine != null)
            {
                engine.DuelSpiritAnim(this, spiritAnimQueue, count);
            }
            else
            {
                for (int i = 0; i < count; i++)
                {
                    SpiritAnim anim = spiritAnimQueue[i];
                    if (!Utils.InRange(anim.atkTeam, 0, MaxTeamCount - 1))
                        continue;
                    AddSpirit(anim.atkTeam, anim.atkChara, anim.atkValue);
                    AddSpirit(anim.defTeam, anim.defChara, anim.defValue);
                    // calc_result 函数中可能会用到，因此初始化
                    spiritAnimQueue[i] = new SpiritAnim();
                }
            }
            return true;
        }

        /// <summary>把结果写回 Param</summary>
        public void UpdateParamResult()
        {
            if (Utils.InRange(winnerTeam, 0, MaxTeamCount - 1) && Utils.InRange(loserTeam, 0, MaxTeamCount - 1))
            {
                param.winnerTeam = reverse ? GetOpponentTeam(winnerTeam) : winnerTeam;
                param.loserTeam = reverse ? GetOpponentTeam(loserTeam) : loserTeam;
                param.winnerChara = GetCurrentChara(param.winnerTeam);
                param.loserChara = GetCurrentChara(param.loserTeam);
            }
            param.flags = flags;
            for (int i = 0; i < MaxTeamCount; i++)
            {
                int t = reverse ? GetOpponentTeam(i) : i;
                for (int j = 0; j < MaxTeamCharaCount; j++)
                {
                    param.hp[t][j] = TeamGetHp(this.team[t], j);
                    param.injuryLevel[t][j] = TeamGetInjuryLevel(this.team[t], j);
                }
            }
            param.endBlowCounter = blowCounter;
            Sango.Log.Info($"Duel::result {ftkType} {ftkTeam} {param.winnerTeam}-{param.winnerChara} {param.endBlowCounter} 0x{param.flags:x} 0x{system.GetSeed():x}", Sango.Log.LogType.Game);
                for (int i = 0; i < (int)DuelTeam.DuelTeam_Max; i++)
            {
                    for (int j = 0; j < team[i].charaCount; j++)
                {
                    Sango.Log.Info($"{i}-{j} {param.result[i][j]} {param.hp[i][j]} {param.spirit[i][j]} {param.injuryLevel[i][j]}", Sango.Log.LogType.Game);
                }
            }
        }

        /// <summary>更新行动方针</summary>
        public void UpdateStance(bool player = false)
        {
            if (player)
            {
                if (!view)
                    return;
                for (int i = 0; i < MaxTeamCount; i++)
                {
                    if (team[i].control != (int)DuelControl.DuelControl_Manual)
                        continue;
                    if (engine == null)
                        return;
                    int stance = engine.DuelGetStance(this, i);
                    if (!Utils.InRange(stance, 0, (int)DuelStance.DuelStance_Max - 1))
                        continue;
                    SetStance(i, team[i].currentChara, stance);
                }
            }
            else
            {
                for (int i = 0; i < MaxTeamCount; i++)
                {
                    if (team[i].control == (int)DuelControl.DuelControl_Manual
                        && Utils.InRange(team[i].currentChara, 0, MaxTeamCharaCount - 1)
                        && Utils.InRange(TeamGetStance(team[i], team[i].currentChara), 0, (int)DuelStance.DuelStance_Max - 1))
                        continue;
                    int stance = AiCalcStance(ai[i]);
                    if (!Utils.InRange(stance, 0, (int)DuelStance.DuelStance_Max - 1))
                        continue;
                    SetStance(i, team[i].currentChara, stance);
                }
            }
        }

        /// <summary>确定要使用的必杀</summary>
        public bool UpdateSpecialAction()
        {
            if (!Utils.InRange(specialTryTeam, 0, MaxTeamCount - 1))
                return false;
            specialAction.team = specialTryTeam;
            specialAction.chara = GetCurrentChara(specialTryTeam);
            if (IsManual(specialTryTeam))
            {
                if (!view || engine == null)
                    return false;
                int sp = engine.DuelGetSpecial(this, specialTryTeam);
                if (!Utils.InRange(sp, 0, (int)DuelSpecial.DuelSpecial_Max - 1))
                    return false;
                specialAction.type = sp;
            }
            else
            {
                specialAction.type = AiCalcSpecial(ai[specialTryTeam]);
            }
            return true;
        }

        /// <summary>更新交替武将</summary>
        public void UpdateSwitching()
        {
            for (int i = 0; i < MaxTeamCount; i++)
            {
                if (team[i].control == (int)DuelControl.DuelControl_Manual)
                {
                    if (view && engine != null)
                        switchingChara[i] = engine.DuelGetSwitchingChara(this, i);
                }
                else
                {
                    switchingChara[i] = AiCalcSwitch(ai[i]);
                }
            }
        }

        /// <summary>退却胜负判定</summary>
        public bool UpdateRetreatResult()
        {
            int opponentTeam = GetOpponentTeam(specialAction.team);
            if (!IsValid(specialAction))
                return false;
            winnerTeam = opponentTeam;
            loserTeam = specialAction.team;
            return true;
        }

        /// <summary>推进各类计时器</summary>
        public void UpdateTimer()
        {
            for (int i = 0; i < MaxTeamCount; i++)
            {
                team[i].stanceTimer++;
                if (team[i].appearingTimer > 0)
                    team[i].appearingTimer--;
                if (team[i].switchingTimer > 0)
                    team[i].switchingTimer--;
                if (team[i].invulnerableTimer > 0)
                {
                    team[i].invulnerableTimer--;
                    if (team[i].invulnerableTimer == 0 && view && engine != null)
                        engine.DuelResetInvulnerable(this, i);
                    team[i].stanceTimer = 0;
                }
                for (int j = 0; j < (int)DuelBuffType.DuelBuffType_Max; j++)
                {
                    int timer = TeamGetBuffTimer(team[i], j);
                    if (timer > 0)
                    {
                        timer--;
                        TeamSetBuffTimer(team[i], j, timer);
                    }
                    if (timer == 0 && view && engine != null)
                        engine.DuelResetBuff(this, i, j);
                }
            }
        }

        /// <summary>清空行动队列</summary>
        public void ResetAction()
        {
            for (int i = 0; i < MaxAnimQueueSize; i++)
            {
                blowAnimQueue[i] = new BlowAnim();
                hpAnimQueue[i] = new HPAnim();
                spiritAnimQueue[i] = new SpiritAnim();
                actionQueue[i] = new Action();
            }
            specialAction = new SpecialAction();
            specialTryTeam = -1;
            specialLineDone = false;
            if (view && engine != null)
                engine.DuelResetAnim(this);
        }

        /// <summary>
        /// 最低体力（低于此值不再参战）。
        ///
        /// 原版按性格 胆小 80 / 冷静 70 / 刚胆 60 / 莽撞 50 写死 switch，
        /// 现由性格字段 <c>duelMinHp</c> 直接给出 —— 新增性格无需改这里。
        /// </summary>
        public static int GetDuelMinHp(Person self)
        {
            if (self == null || !Utils.IsActive(self))
                return 50;

            Sango.Core.Personality p = self.mPersonality;
            return p != null ? p.duelMinHp : 50;
        }

        /// <summary>统计该队武将数（joined = true 时只数已登场的）</summary>
        public int GetCharaCount(int team, bool joined)
        {
            int n = 0;
            for (int i = 0; i < MaxTeamCharaCount; i++)
            {
                if (joined)
                {
                    if (IsJoined(team, i))
                        n++;
                }
                else
                {
                    if (TeamIsActive(this.team[team], i))
                        n++;
                }
            }
            return n;
        }

        /// <summary>合数增减</summary>
        public int AddBlowCounter(int value)
        {
            int n = blowCounter;
            blowCounter += value;
            if (blowCounter < 0)
                blowCounter = 0;
            if (blowCounter != n)
            {
                if (view && engine != null)
                    engine.DuelUpdateBlowCounter(this);
            }
            return blowCounter - n;
        }

        /// <summary>取该位置武将的真实 Id（无效返回 -1）</summary>
        public int GetPersonId(int team, int chara)
        {
            Person person = TeamGetPerson(this.team[team], chara);
            if (Utils.IsActive(person))
                return person.Id;
            return -1;
        }

        #endregion

        #region 伤病 / 必杀判定（508440 - 5088b0）

        /// <summary>按交替序号查找武将</summary>
        public int GetChara(int team, int number)
        {
            for (int i = 0; i < MaxTeamCharaCount; i++)
            {
                if (TeamGetNumber(this.team[team], i) == number)
                    return i;
            }
            return -1;
        }

        /// <summary>改变伤病</summary>
        public void ChangeInjuryLevel(int team, int chara, int injuryLevel)
        {
            int oldInjuryLevel = TeamGetInjuryLevel(this.team[team], chara);
            if (!Utils.InRange(oldInjuryLevel, 0, (int)InjuryLevel.Max - 2))
                return;
            injuryLevel = Utils.Clamp(injuryLevel, 0, (int)InjuryLevel.Max - 2);
            TeamSetInjuryLevel(this.team[team], chara, injuryLevel);
            if (oldInjuryLevel < injuryLevel)
            {
                if (team == (reverse ? (int)DuelTeam.DuelTeam_Challenged : (int)DuelTeam.DuelTeam_Challenger))
                    Utils.SetBits(ref flags, (int)DuelStatus.DuelStatus_ChallengerInjuryDamaged);
                else
                    Utils.SetBits(ref flags, (int)DuelStatus.DuelStatus_ChallengedInjuryDamaged);
            }
        }

        /// <summary>伤病增减</summary>
        public int AddInjuryLevel(int team, int chara, int value)
        {
            int injuryLevel = TeamGetInjuryLevel(this.team[team], chara);
            if (!Utils.InRange(injuryLevel, 0, (int)InjuryLevel.Max - 2))
                return -1;
            injuryLevel = Utils.Clamp(injuryLevel + value, 0, (int)InjuryLevel.Max - 2);
            ChangeInjuryLevel(team, chara, injuryLevel);
            return injuryLevel;
        }

        /// <summary>必杀是否可用</summary>
        public virtual bool IsSpecialEnabled(int team, int chara, int special)
        {
            if (system.IsFeatDisabled(Feature.DuelAIRetreat) && special == (int)DuelSpecial.DuelSpecial_Retreat && !IsPlayer(team))
                return false;
            if (!IsSpecialAvailable(team, chara, special))
                return false;
            if (GetSpirit(team, chara) < GetSpecialSpiritCost(special))
                return false;
            if (special == (int)DuelSpecial.DuelSpecial_FeintRetreat)
                return blowCounter >= 15;
            return true;
        }

        /// <summary>必杀结果</summary>
        public int CalcSpecialResult(SpecialAction special)
        {
            if (!Utils.InRange(special.type, 0, (int)DuelSpecial.DuelSpecial_Max - 1))
                return -1;
            switch (special.type)
            {
                case (int)DuelSpecial.DuelSpecial_Retreat:
                    if (CalcRetreatChance(special.team, special.chara))
                        return (int)DuelSpecialResult.DuelSpecialResult_Hit;
                    return (int)DuelSpecialResult.DuelSpecialResult_Miss;
            }
            return (int)DuelSpecialResult.DuelSpecialResult_Hit;
        }

        /// <summary>一合取胜的队伍</summary>
        public static int CalcDuelFtkTeam(Person a, Person b, bool aBow, bool bBow, int aInjuryLevel, int bInjuryLevel, out int chance)
        {
            chance = 0;
            if (DuelRules.IsFeatDisabled(Feature.DuelFirstTurnKill))
                return -1;
            if (!Utils.IsAlive(a))
                return -1;
            if (!Utils.IsAlive(b))
                return -1;
            int aStr = GetDuelStrength(a, aInjuryLevel, true);
            int bStr = GetDuelStrength(b, bInjuryLevel, true);
            Person atk;
            Person def;
            int atkStr;
            int defStr;
            int atkTeam;
            if (aStr > bStr || (aStr == bStr && DuelRandom.Chance(70)))
            {
                atk = a;
                def = b;
                atkStr = aStr;
                defStr = bStr;
                atkTeam = (int)DuelTeam.DuelTeam_Challenger;
            }
            else
            {
                atk = b;
                def = a;
                atkStr = bStr;
                defStr = aStr;
                atkTeam = (int)DuelTeam.DuelTeam_Challenged;
            }
            int defStrRev = Math.Max(defStr, atkStr / 2);
            // 防御：双方武力均为 0（伤病值非法）时原代码会除零，此处直接判定为不发生一击必杀
            if (defStrRev <= 0)
                return -1;
            int n = (atkStr * atkStr) / (defStrRev * defStrRev); // 1 .. 4
            n *= 37 - (74 * defStrRev * defStrRev) / (defStrRev * defStrRev + atkStr * atkStr); // 0 .. 23
            n = Utils.Clamp(n, 0, 100); // 0 .. 92
            if (aBow)
                n += 5;
            if (!atk.IsPlayerPerson() && def.IsPlayerPerson())
            {
                switch (DuelRules.GetDifficulty())
                {
                    case Difficulty.Normal:
                        n = n * 4 / 3; // 1.333...
                        break;
                    case Difficulty.Hard:
                        n = n * 3 / 2; // 1.5
                        break;
                }
            }
            else if (atk.IsPlayerPerson() && !def.IsPlayerPerson())
            {
                switch (DuelRules.GetDifficulty())
                {
                    case Difficulty.Normal:
                        n = n * 4 / 5; // 0.8
                        break;
                    case Difficulty.Hard:
                        n = n / 2; // 0.5
                        break;
                }
            }
            // 一击必杀概率的武将个体差异（含黄忠年龄档）改由"武将单挑行为"数据驱动
            n = DuelPersonBehaviours.Get(atk).ModifyFtkChance(atk, def, n, true);
            // 武力 70 以上才会发生
            if (atk.GetStat(PersonStatType.Strength) < 70)
                n = 0;
            // 武力差不足 5 时，必须有弓才会发生
            if (!aBow && atkStr - defStrRev < 5)
                n = 0;
            // 对手免疫一击必杀（名单由"武将单挑行为"数据驱动）
            if (DuelPersonBehaviours.Get(def).IsFtkImmune(def, atk))
                n = 0;
            chance = n;
            if (DuelRandom.Chance(n))
                return atkTeam;
            return -1;
        }

        /// <summary>计算胜负</summary>
        /// <param name="predict">是否参照 hpAnimArray 预先计算（异步表现层时使用）</param>
        public int CalcResult(bool predict, HPAnim[] hpAnimArray)
        {
            int[] hp = new int[MaxTeamCount];
            // 异步进行时体力由 scene 更新
            if (predict && hpAnimArray != null)
            {
                for (int i = 0; i < actionCount; i++)
                {
                    if (!Utils.InRange(hpAnimArray[i].defTeam, 0, MaxTeamCount - 1))
                        continue;
                    hp[hpAnimArray[i].defTeam] += hpAnimArray[i].damage;
                }
            }
            for (int i = 0; i < MaxTeamCount; i++)
                hp[i] = GetCurrentHp(i) - hp[i];
            if (hp[(int)DuelTeam.DuelTeam_Challenger] > 0)
            {
                if (hp[(int)DuelTeam.DuelTeam_Challenged] > 0)
                {
                    return -1;
                }
                else
                {
                    winnerTeam = (int)DuelTeam.DuelTeam_Challenger;
                    loserTeam = (int)DuelTeam.DuelTeam_Challenged;
                    return reverse ? (int)DuelResult.DuelResult_ChallengedWin : (int)DuelResult.DuelResult_ChallengerWin;
                }
            }
            else
            {
                if (hp[(int)DuelTeam.DuelTeam_Challenged] > 0)
                {
                    winnerTeam = (int)DuelTeam.DuelTeam_Challenged;
                    loserTeam = (int)DuelTeam.DuelTeam_Challenger;
                    return reverse ? (int)DuelResult.DuelResult_ChallengerWin : (int)DuelResult.DuelResult_ChallengedWin;
                }
                else
                {
                    return (int)DuelResult.DuelResult_Draw;
                }
            }
        }

        #endregion

        #region 伤害 / 登场 / 行动（508cc0 - 50c490）

        /// <summary>普通攻击伤害</summary>
        public int CalcAttackDamage(int team, int chara)
        {
            int opponentTeam = GetOpponentTeam(team);
            int opponentChara = GetCurrentChara(opponentTeam);
            int n = TeamGetStanceAttack(this.team[team], chara);     // 14 .. 16
            n = n * GetActionRatio(team, chara, opponentTeam, opponentChara) / 50; // 0 .. 2
            n = n * TeamGetStanceAttackSub(this.team[team], chara) * 7 / 27;       // 0.26 * attack_sub
            // = 0 .. 24
            if (n < 3)
                n = 3;
            return n;
        }

        /// <summary>必杀伤害</summary>
        public int CalcSpecialDamage(SpecialAction special)
        {
            int team = special.team;
            int chara = special.chara;
            int opponentTeam = GetOpponentTeam(special.team);
            int opponentChara = GetCurrentChara(opponentTeam);
            if (!IsValid(special))
                return 0;
            if (!Utils.InRange(opponentTeam, 0, MaxTeamCount - 1))
                return 0;
            if (!Utils.InRange(opponentChara, 0, MaxTeamCharaCount - 1))
                return 0;

            int n = GetActionRatio(team, chara, opponentTeam, opponentChara); // 1 .. 99
            n = n * 20 / 55; // 0.36

            if (HasBuff(team, (int)DuelBuffType.DuelBuffType_Attack))
                n = n * 5 / 4; // 1.25
            if (HasBuff(opponentTeam, (int)DuelBuffType.DuelBuffType_Defense))
                n = n * 3 / 4; // 0.75

            if (HasItem(team, chara, ItemFlags(DuelItemType.DuelItemType_CrescentHalberd)))
                n = n * 9 / 8; // 1.125
            else if (HasItem(team, chara, ItemFlags(DuelItemType.DuelItemType_LongSpear)))
                n = n * 10 / 9; // 1.1...

            // 必杀威力的武将个体差异改由"武将单挑行为"数据驱动
            Person specialPerson = GetPerson(team, chara);
            n = DuelPersonBehaviours.Get(specialPerson).ModifySpecialDamage(specialPerson, null, special.type, n);

            switch (special.type)
            {
                case (int)DuelSpecial.DuelSpecial_DeadlyMove:
                    n = n * 6 / 5; // 1.2
                    break;
                case (int)DuelSpecial.DuelSpecial_Peerless:
                    n = n * 3;
                    break;
                case (int)DuelSpecial.DuelSpecial_HiddenWeapon:
                    n = n * 6 / 5; // 1.2
                    break;
                case (int)DuelSpecial.DuelSpecial_FeintRetreat:
                    n = n * 3 / 2; // 1.5
                    break;
                case (int)DuelSpecial.DuelSpecial_FightingSpirit:
                case (int)DuelSpecial.DuelSpecial_Steadfast:
                    n = 0;
                    break;
            }

            switch (system.GetDifficulty())
            {
                case Difficulty.Easy:
                    if (IsPlayer(team))
                    {
                        if (!IsPlayer(opponentTeam))
                            n = n * 11 / 10; // 1.1
                    }
                    else
                    {
                        if (IsPlayer(opponentTeam))
                            n = n * 4 / 5; // 0.8
                    }
                    break;
            }

            if (GetStance(opponentTeam, opponentChara) == (int)DuelStance.DuelStance_Defense)
                n = n * 3 / 4; // 0.75

            n = Math.Min(n, 80);
            return n;
        }

        /// <summary>是否可以参战</summary>
        public bool CanJoin(int team, int chara)
        {
            int hp = GetHp(team, chara);
            Person person = GetPerson(team, chara);
            if (!Utils.IsActive(person))
                return false;
            if (hp < GetDuelMinHp(person))
                return false;
            return true;
        }

        /// <summary>是否加入战斗</summary>
        public bool CalcJoin(int team, int chara)
        {
            Person person = GetPerson(team, chara);
            Person curPerson = GetCurrentPerson(team);
            Person opponentCurPerson = GetCurrentPerson(GetOpponentTeam(team));
            if (!Utils.IsActive(person))
                return false;
            if (!Utils.IsActive(curPerson))
                return false;
            if (!Utils.IsActive(opponentCurPerson))
                return false;
            if (person.Id < 0)
                return false;
            if (curPerson.Id < 0)
                return false;
            if (opponentCurPerson.Id < 0)
                return false;

            if (person.IsBrother(curPerson) || person.IsSpouse(curPerson))
            {
                if (blowCounter < 3)
                    return false;
                return system.RandBool(80);
            }

            if (person.IsHate(opponentCurPerson))
            {
                if (blowCounter < 4)
                    return false;
                return system.RandBool(60);
            }

            if (person.IsHate(curPerson))
            {
                if (!curPerson.IsGovernor)
                    return false;
                int curForceId = curPerson.GetForceId();
                if (curForceId >= 0 && person.GetForceId() != curForceId)
                    return false;
                if (blowCounter < 4)
                    return false;
                return system.RandBool(person.GetLoyalty() / 4);
            }

            if (person.IsLike(curPerson) || person.IsBloodKin(curPerson))
            {
                if (blowCounter < 6)
                    return false;
                return system.RandBool(50);
            }

            if (person.GetBirthplaceId() == curPerson.GetBirthplaceId())
            {
                if (blowCounter < 6)
                    return false;
                int n = 10 + (75 - person.GetCompatibilityDistance(curPerson)) / 2; // 10 .. 47
                return system.RandBool(n);
            }

            if (blowCounter < 6)
                return false;
            int n2 = (75 - person.GetCompatibilityDistance(curPerson)) / 2; // 0 .. 37
            if (n2 < 1)
                n2 = 1;
            return system.RandBool(n2);
        }

        /// <summary>本回合先攻的队伍</summary>
        public int CalcActorTeam()
        {
            int aTeam = reverse ? (int)DuelTeam.DuelTeam_Challenged : (int)DuelTeam.DuelTeam_Challenger;
            int bTeam = reverse ? (int)DuelTeam.DuelTeam_Challenger : (int)DuelTeam.DuelTeam_Challenged;
            int aSpeed = TeamGetStanceSpeed(team[aTeam], team[aTeam].currentChara);
            int bSpeed = TeamGetStanceSpeed(team[bTeam], team[bTeam].currentChara);
            int sum = Math.Max(bSpeed + aSpeed, 1);
            if (aSpeed < bSpeed)
            {
                int tmpTeam = aTeam; aTeam = bTeam; bTeam = tmpTeam;
                int tmpSpeed = aSpeed; aSpeed = bSpeed; bSpeed = tmpSpeed;
            }
            int n = aSpeed * 100 / sum;
            n += (GetActionRatio(aTeam, team[aTeam].currentChara, bTeam, team[bTeam].currentChara) - 50) / 2;
            if (HasItem(aTeam, team[aTeam].currentChara, ItemFlags(DuelItemType.DuelItemType_BlueDragon)))
                n += 2;
            if (HasItem(bTeam, team[bTeam].currentChara, ItemFlags(DuelItemType.DuelItemType_BlueDragon)))
                n -= 2;
            // 先攻概率的武将个体差异（关羽 +2 / 对面是关羽 −2）改由"武将单挑行为"数据驱动
            Person firstA = GetPerson(aTeam, team[aTeam].currentChara);
            Person firstB = GetPerson(bTeam, team[bTeam].currentChara);
            n = DuelPersonBehaviours.Get(firstA).ModifyFirstChance(firstA, firstB, n);
            n = DuelPersonBehaviours.Get(firstB).ModifyOpponentFirstChance(firstB, firstA, n);
            n = Utils.Clamp(n, 1, 99);
            if (system.RandBool(n))
                return aTeam;
            return bTeam;
        }

        /// <summary>决定行动</summary>
        public int CalcAction(int team, int chara)
        {
            int action = -1;
            if (CalcCriticalChance(team, chara))
            {
                switch (GetStance(team, chara))
                {
                    case (int)DuelStance.DuelStance_Attack:
                        action = (int)DuelAction.DuelAction_AttackCritical;
                        break;
                    case (int)DuelStance.DuelStance_Defense:
                        if (!IsInvulnerable(team, chara))
                            action = (int)DuelAction.DuelAction_DefenseCritical;
                        break;
                    case (int)DuelStance.DuelStance_Spirit:
                        action = (int)DuelAction.DuelAction_SpiritCritical;
                        break;
                    case (int)DuelStance.DuelStance_Fury:
                        if (!IsInvulnerable(team, chara) && system.RandBool(10))
                        {
                            action = (int)DuelAction.DuelAction_DefenseCritical;
                            break;
                        }
                        action = system.RandBool(20) ? (int)DuelAction.DuelAction_SpiritCritical : (int)DuelAction.DuelAction_AttackCritical;
                        break;
                }
                // 这里需要初始化吗？
                this.team[team].stanceTimer = 0;
                if (action == (int)DuelAction.DuelAction_DefenseCritical)
                    this.team[team].invulnerableTimer = CreateInvulnerableTimer(team, chara);
            }
            if (action < 0)
                return system.RandInt((int)DuelAction.DuelAction_AttackMax);
            return action;
        }

        /// <summary>判定一击必杀由哪一队发动（不发生返回 -1）</summary>
        public int CalcFtkTeam()
        {
            Person a = GetCurrentPerson((int)DuelTeam.DuelTeam_Challenger);
            Person b = GetCurrentPerson((int)DuelTeam.DuelTeam_Challenged);
            if (!Utils.IsActive(a))
                return -1;
            if (!Utils.IsActive(b))
                return -1;
            bool aBow = HasItem((int)DuelTeam.DuelTeam_Challenger, team[(int)DuelTeam.DuelTeam_Challenger].currentChara, ItemFlags(DuelItemType.DuelItemType_Bow));
            bool bBow = HasItem((int)DuelTeam.DuelTeam_Challenged, team[(int)DuelTeam.DuelTeam_Challenged].currentChara, ItemFlags(DuelItemType.DuelItemType_Bow));
            int aInjuryLevel = TeamGetInjuryLevel(team[(int)DuelTeam.DuelTeam_Challenger], team[(int)DuelTeam.DuelTeam_Challenger].currentChara);
            int bInjuryLevel = TeamGetInjuryLevel(team[(int)DuelTeam.DuelTeam_Challenged], team[(int)DuelTeam.DuelTeam_Challenged].currentChara);
            int chance;
            return CalcDuelFtkTeam(a, b, aBow, bBow, aInjuryLevel, bInjuryLevel, out chance);
        }

        /// <summary>判定一击必杀的类型</summary>
        public int CalcFtkType()
        {
            int aTeam = ftkTeam;
            if (!Utils.InRange(ftkTeam, 0, MaxTeamCount - 1))
                return -1;
            int bTeam = GetOpponentTeam(aTeam);
            int aChara = team[aTeam].currentChara;
            int bChara = team[bTeam].currentChara;
            if (IsFamily(aTeam, aChara, bTeam, bChara))
                return (int)DuelFtkType.DuelFtkType_Normal;
            if (type == (int)DuelType.DuelType_Event)
                return (int)DuelFtkType.DuelFtkType_Normal;
            if (!HasItem(aTeam, aChara, ItemFlags(DuelItemType.DuelItemType_Bow)))
                return (int)DuelFtkType.DuelFtkType_Normal;
            if (system.RandBool(80))
            {
                if (system.RandBool(50))
                    return (int)DuelFtkType.DuelFtkType_BowA;
                return (int)DuelFtkType.DuelFtkType_BowB;
            }
            return (int)DuelFtkType.DuelFtkType_Normal;
        }

        /// <summary>死亡概率</summary>
        /// <param name="team">失败方队伍</param>
        public bool CalcKillChance(int team)
        {
            if (!Utils.InRange(team, 0, MaxTeamCount - 1))
                return false;
            int chara = GetCurrentChara(team);
            Debug.Assert(Utils.InRange(chara, 0, MaxTeamCharaCount - 1));
            Person person = GetPerson(team, chara);
            if (Utils.IsActive(person) && person.HasSkill(SkillId.Lucky))
                return false;
            // 【已移除"君主不会战死"的临时豁免】
            // 继承功能（Force.SelectSuccessor / Succeed）已接入 Person.Dead()，
            // 君主战死会正常走继承或势力灭亡，与原版一致。
            if (specialAction.type == (int)DuelSpecial.DuelSpecial_Retreat)
                return false;
            int opponentTeam = GetOpponentTeam(team);
            int opponentChara = GetCurrentChara(opponentTeam);
            if (IsFamily(opponentTeam, opponentChara, team, chara))
                return false;
            int chance = 0;
            switch (system.GetBattleDeathMode())
            {
                case BattleDeathMode.Normal:
                    chance = 2;
                    break;
                case BattleDeathMode.High:
                    chance = 5;
                    break;
            }
            return system.RandBool(chance);
        }

        /// <summary>
        /// 509b40。俘虏概率。
        ///
        /// 与"部队溃灭时的抓捕"（Troop.OnDestroy）同一套口径，但**多一项单挑获胜的基础抓捕率**：
        ///     抓捕概率 = clamp(基础抓捕率 + 胜方部队的抓捕率 − 败方武将自身的逃跑系数, 0, 100)
        ///   其中
        ///     基础抓捕率 = 剧本参数 captureChangceWhenDuelWin
        ///                  （这一项原先是硬编码的 80；因为部队那一项现在也加进来了，已下调到 70，
        ///                   设成 0 即退化为"只看部队抓捕率 − 逃跑系数"）
        ///     部队抓捕率 = 胜方部队.GetCaptureChangce()
        ///                  （基础值来自剧本参数 captureChangceWhenTroopFall，可由特技 / 宝物的修改型 Action 调整）
        ///     逃跑系数   = 败方"当前出战武将"的 person.escapeFactorWhenTroopDestroy
        ///                  （由 TroopChangeEscapeFactor / TroopChangePersonEscapeFactor 这类 Action 给）
        ///
        /// 与部队溃灭抓捕的两点差别：
        ///   1) 多了上面那项"单挑获胜的基础抓捕率"（部队溃灭只有部队自己的抓捕率）；
        ///   2) 这里只判败方**当前出战**的那一位（部队溃灭是队里三人各判一次）。
        /// 保留单挑自己的三条豁免——捕缚总开关关闭 / 本合用了退却 / 双方为血亲·配偶·义兄弟。
        /// 特技 ID 在本方法里不再特判（强运的免俘改由逃跑系数表达）。
        /// </summary>
        /// <param name="team">失败方队伍</param>
        public bool CalcCaptureChance(int team)
        {
            if (system.IsFeatDisabled(Feature.Capture))
                return false;
            if (!Utils.InRange(team, 0, MaxTeamCount - 1))
                return false;
            if (specialAction.type == (int)DuelSpecial.DuelSpecial_Retreat)
                return false;
            int chara = GetCurrentChara(team);
            int opponentTeam = GetOpponentTeam(team);
            int opponentChara = GetCurrentChara(opponentTeam);
            if (IsFamily(opponentTeam, opponentChara, team, chara))
                return false;

            // 单挑获胜的基础抓捕率（剧本参数）+ 胜方部队的抓捕率 − 败方武将自身的逃跑系数
            //
            // 注意这里读的是 Troop.IsAlive 属性本身，而不是 Utils.IsAlive：
            // SangoObject 没有实现 IAlive 接口，Utils.IsAlive 对部队会一路落到最后的 return true，
            // 恒为"存活"，那个守卫等于没写（武将不受影响 —— Utils.IsAlive 对 Person 有专门分支）。
            Person loserPerson = GetPerson(team, chara);
            Troop winnerUnit = ParamGetUnit(param, opponentTeam, opponentChara);
            int baseChance = system.GetDuelWinCaptureChance();
            int capture = (winnerUnit != null && winnerUnit.IsAlive) ? winnerUnit.GetCaptureChangce() : 0;
            int flee = Utils.IsActive(loserPerson) ? loserPerson.escapeFactorWhenTroopDestroy : 0;

            // 【免疫俘虏】名马 / 特技「强运」/ 部队级位码（PathFlag.IgnoreCapture）：
            // 单挑落败也不会被俘，与部队溃灭路径（Troop.OnDestroy）保持同一口径。
            if (Utils.IsActive(loserPerson))
            {
                Troop loserUnit = ParamGetUnit(param, team, chara);
                if (loserPerson.IsCaptureImmune || (loserUnit != null && loserUnit.ignoreCapture))
                    return false;
            }

            int chance = Math.Min(100, Math.Max(0, baseChance + capture - flee));
            return system.RandBool(chance);
        }

        /// <summary>一击必杀的表现：排入挥砍与扣血动画（放不出来时清掉必杀状态）</summary>
        public bool FtkAnim()
        {
            int opponentTeam = GetOpponentTeam(ftkTeam);
            if (opponentTeam >= 0)
            {
                blowAnimQueue[0].value = Utils.InRange(ftkType, 0, (int)DuelFtkType.DuelFtkType_Max - 1) ? FtkBlowCount[ftkType] : 0;
                if (PlayBlowAnim(1))
                {
                    HPAnim anim = new HPAnim();
                    anim.damage = MaxHP;
                    anim.atkTeam = ftkTeam;
                    anim.atkChara = team[ftkTeam].currentChara;
                    anim.defTeam = opponentTeam;
                    anim.defChara = team[opponentTeam].currentChara;
                    hpAnimQueue[0] = anim;
                    if (PlayHpAnim(1))
                    {
                        // 【修复】队列里排了 1 条体力动画，必须同步 actionCount。
                        // CalcResult(predict:true, hpAnimQueue) 是按 actionCount 遍历队列"预判"胜负的，
                        // 而这里是一击必杀阶段——此前的 actionCount 仍为 0（Clear 置 0，且没经过任何行动），
                        // 于是预判时一条都没算 → 判定"无人胜出" → FtkPhase 落到 default 分支继续打，
                        // 表现上就是"一击必杀播了却没结算，还能继续点开始推进回合"。
                        // （无表现层时体力在 PlayHpAnim 里立即结算，所以纯逻辑测试看不到这个问题。）
                        actionCount = 1;
                        Utils.SetBits(ref flags, (int)DuelStatus.DuelStatus_Ftk);
                        return true;
                    }
                }
            }
            winnerTeam = -1;
            loserTeam = -1;
            ftkTeam = -1;
            ftkType = -1;
            return false;
        }

        /// <summary>交替出战武将：换人并重置方针/登场/交替/无敌计时与增益</summary>
        public bool ChangeCurrentChara(int team, int chara)
        {
            if (!TeamChangeCurrentChara(this.team[team], chara))
                return false;
            this.team[team].stanceTimer = 0;
            this.team[team].appearingTimer = CreateCooldownTimer(team, chara);
            this.team[team].switchingTimer = CreateCooldownTimer(team, chara);
            this.team[team].invulnerableTimer = 0;
            if (view && engine != null)
                engine.DuelChangeCurrentChara(this, team);
            for (int i = 0; i < (int)DuelBuffType.DuelBuffType_Max; i++)
            {
                TeamSetBuffTimer(this.team[team], i, 0);
                ResetBuffTimer(team, chara, i);
            }
            if (ai[team].initialized)
                AiUpdateChara(ai[team]);
            return true;
        }

        /// <summary>计算攻击比例</summary>
        public int CalcActionRatio(int aTeam, int aChara, int bTeam, int bChara)
        {
            if (!CheckState(aTeam, aChara, -1) || !CheckState(bTeam, bChara, -1))
                return 0;

            int aStr = GetStrength(aTeam, aChara, true); // 1 .. 110
            int bStr = GetStrength(bTeam, bChara, true);

            int maxStr = Math.Max(aStr, bStr);
            int minStr = Math.Min(aStr, bStr);
            int a, b, c, d;
            int x, y, z;

            a = Math.Max(maxStr - 5, 0); // 0 .. 105
            a = a * a / 1500;            // 0 .. 7

            x = maxStr / 10;             // 0 .. 11
            y = minStr / 10;
            b = Math.Max(x - y, 1);      // 1 .. 11

            x = aStr - minStr;           // 0 .. 109
            y = x + b - a - 1;           // 0 .. 112
            c = Math.Max(y, 0) * b;      // 0 .. 1232

            y = Math.Min(x, a);          // 0 .. 7
            z = y + b - a;               // 1 .. 11
            d = 0;
            d += y * (a - y);            // 0
            d += y * (y + 1) / 2;        // 0 .. 28
            d += Math.Max(z, 0) * Math.Max(z - 1, 0) / 2; // 0 .. 55
            int aScore = 180 + c + d;    // 180 .. 1495

            x = bStr - minStr;
            y = x + b - a - 1;
            c = Math.Max(y, 0) * b;

            y = Math.Min(x, a);
            z = y + b - a;
            d = 0;
            d += y * (a - y);
            d += y * (y + 1) / 2;
            d += Math.Max(z, 0) * Math.Max(z - 1, 0) / 2;
            int bScore = 180 + c + d;

            aScore *= aScore; // 32400 .. 2235025
            bScore *= bScore;

            int sum = aScore + bScore;

            if (aScore >= bScore)
                return Math.Min(aScore * 100 / sum, 99); // 1 .. 99
            else
                return 100 - Math.Min(bScore * 100 / sum, 99);
        }

        /// <summary>斗志获取量</summary>
        /// <param name="attack">true 为攻击时，false 为被击时</param>
        public int CalcSpiritGain(int team, int chara, bool attack, int value)
        {
            if (value <= 0)
                return 0;

            int n = value;
            int min = 3;
            // 被击时若处于防御重视/斗志重视则最少 5
            if (!attack)
            {
                switch (GetStance(team, chara))
                {
                    case (int)DuelStance.DuelStance_Defense:
                    case (int)DuelStance.DuelStance_Spirit:
                        min = 5;
                        break;
                }
            }
            if (n < min)
                n = min;

            n = n * TeamGetStanceSpiritGain(this.team[team], chara) / 7;

            if (!attack)
                n = n * 5 / 4;

            int hp = GetHp(team, chara);
            if (hp < 30)
                n = n * 2;             // 2
            else if (hp < 50)
                n = n * 3 / 2;         // 1.5

            switch (system.GetDifficulty())
            {
                case Difficulty.Easy:
                    if (IsPlayer(team))
                        n = n * 6 / 5; // 1.2
                    break;
                case Difficulty.Hard:
                    if (IsPlayer(team))
                        n = n * 4 / 5; // 0.8
                    else
                        n = n * 6 / 5; // 1.2
                    break;
            }

            if (HasItem(team, chara, ItemFlags(DuelItemType.DuelItemType_Sword)))
                n = n * 3 / 2;         // 1.5

            if (n < 1)
                n = 1;
            return n;
        }

        /// <summary>判定本回合由哪一队尝试发动必杀（都没发动返回 -1）</summary>
        public int CalcSpecialTry()
        {
            for (int i = 0; i < MaxTeamCount; i++)
            {
                if (team[i].control == (int)DuelControl.DuelControl_Manual)
                {
                    if (view && engine != null && engine.DuelIsSpecialButtonPushed(this, i))
                        return i;
                }
            }
            bool[] special = new bool[MaxTeamCount];
            for (int i = 0; i < MaxTeamCount; i++)
            {
                if (team[i].control != (int)DuelControl.DuelControl_Manual)
                    special[i] = AiCalcSpecialTry(ai[i]);
            }
            if (special[0] && special[1])
                special[system.RandBool(50) ? 0 : 1] = false;
            for (int i = 0; i < MaxTeamCount; i++)
            {
                if (special[i])
                    return i;
            }
            return -1;
        }

        /// <summary>按当前必杀算出命中结果</summary>
        public void UpdateSpecialActionResult()
        {
            specialAction.result = CalcSpecialResult(specialAction);
        }

        /// <summary>闪避概率</summary>
        public bool CalcDodgeChance(int team, int chara)
        {
            int opponentTeam = GetOpponentTeam(team);
            int opponentChara = GetCurrentChara(opponentTeam);
            int strength = GetStrength(team, chara, true);                 // 1 .. 110
            int opponentStrength = GetStrength(opponentTeam, opponentChara, true);
            int n = 10 + (strength - opponentStrength) / 3;
            n = Utils.Clamp(n, 5, 30);
            if (GetStance(team, chara) == (int)DuelStance.DuelStance_Defense)
                n += 25;
            return system.RandBool(n);
        }

        /// <summary>必杀致伤概率</summary>
        public bool CalcWoundChance(SpecialAction special)
        {
            int team = special.team;
            int chara = special.chara;
            int opponentTeam = GetOpponentTeam(team);
            int opponentChara = GetCurrentChara(opponentTeam);

            int n = GetActionRatio(team, chara, opponentTeam, opponentChara); // 1 .. 99
            n = n * n / 50; // 0 .. 196
            n = Utils.Clamp(n, 1, 90);

            if (IsManual(opponentTeam))
            {
                switch (system.GetDifficulty())
                {
                    case Difficulty.Normal:
                        n = n * 6 / 5; // 1.2
                        break;
                    case Difficulty.Hard:
                        n = n * 3 / 2; // 1.5
                        break;
                }
            }

            Person person = GetPerson(team, chara);
            Person opponentPerson = GetPerson(opponentTeam, opponentChara);

            // 必杀命中伤害的武将个体差异（对特定对手 ×11/10、否则必定命中）改由"武将单挑行为"数据驱动
            n = DuelPersonBehaviours.Get(person).ModifySpecialHitDamage(person, opponentPerson, specialAction.type, n);

            if (Utils.IsActive(opponentPerson) && opponentPerson.HasSkill(SkillId.Lucky))
                n = 0;

            return system.RandBool(n);
        }

        /// <summary>登场</summary>
        public bool JoinAnim()
        {
            for (int i = 0; i < MaxTeamCount; i++)
            {
                if (!Utils.InRange(appearingChara[i], 0, MaxTeamCharaCount - 1))
                    continue;
                int oldChara = GetCurrentChara(i);
                if (appearingChara[i] == oldChara)
                    continue;
                if (!ChangeCurrentChara(i, appearingChara[i]))
                    continue;
                int number = -1;
                for (int j = 0; j < MaxTeamCharaCount; j++)
                    number = Math.Max(number, TeamGetNumber(team[i], j));
                TeamSetNumber(team[i], appearingChara[i], number + 1);
                if (view && engine != null)
                    engine.DuelJoin(this, i, oldChara);
                return false;
            }
            return true;
        }

        /// <summary>交替</summary>
        public bool SwitchAnim()
        {
            for (int i = 0; i < MaxTeamCount; i++)
            {
                if (!Utils.InRange(switchingChara[i], 0, MaxTeamCharaCount - 1))
                    continue;
                int oldChara = GetCurrentChara(i);
                if (switchingChara[i] == oldChara)
                    continue;
                if (!ChangeCurrentChara(i, switchingChara[i]))
                    continue;
                if (view && engine != null)
                    engine.DuelSwitch(this, i, oldChara);
                return false;
            }
            return true;
        }

        /// <summary>必杀执行</summary>
        public bool SpecialActionAnim()
        {
            int team = specialAction.team;
            int chara = specialAction.chara;
            int opponentTeam = GetOpponentTeam(team);
            int opponentChara = GetCurrentChara(opponentTeam);

            actionCount = GetSpecialHitCount(specialAction);

            for (int i = 0; i < actionCount; i++)
            {
                int hpDamage = CalcSpecialDamage(specialAction);
                hpAnimQueue[i].specialType = specialAction.type;
                hpAnimQueue[i].actionResult = specialAction.result == (int)DuelSpecialResult.DuelSpecialResult_Miss
                    ? (int)DuelActionResult.DuelActionResult_Dodged : (int)DuelActionResult.DuelActionResult_Hit;
                blowAnimQueue[i].value = actionQueue[i].result != (int)DuelActionResult.DuelActionResult_Dodged ? 1 : 0;

                hpAnimQueue[i].damage = hpDamage;
                hpAnimQueue[i].atkTeam = team;
                hpAnimQueue[i].atkChara = chara;
                hpAnimQueue[i].defTeam = opponentTeam;
                hpAnimQueue[i].defChara = opponentChara;

                spiritAnimQueue[i].atkValue = 0;
                spiritAnimQueue[i].atkTeam = team;
                spiritAnimQueue[i].atkChara = chara;
                spiritAnimQueue[i].defValue = CalcSpiritGain(opponentTeam, opponentChara, false, hpDamage);
                spiritAnimQueue[i].defTeam = opponentTeam;
                spiritAnimQueue[i].defChara = opponentChara;

                LogDebug($"Duel::special_action_anim {specialAction.type} {team}-{chara} {hpDamage} {spiritAnimQueue[i].atkValue} {spiritAnimQueue[i].defValue}");
            }

            AddSpirit(team, chara, -GetSpecialSpiritCost(specialAction.type));

            int remainingCount = GetSpecialRemainingCount(team, chara, specialAction.type);
            if (remainingCount > 0)
                SetSpecialRemainingCount(team, chara, specialAction.type, remainingCount - 1);

            bool wound = false;
            switch (specialAction.type)
            {
                case (int)DuelSpecial.DuelSpecial_FightingSpirit:
                    TeamSetBuffTimer(this.team[team], (int)DuelBuffType.DuelBuffType_Attack, -1);
                    break;
                case (int)DuelSpecial.DuelSpecial_Steadfast:
                    TeamSetBuffTimer(this.team[team], (int)DuelBuffType.DuelBuffType_Defense, -1);
                    break;
                case (int)DuelSpecial.DuelSpecial_WeakPoint:
                case (int)DuelSpecial.DuelSpecial_FeintRetreat:
                    wound = CalcWoundChance(specialAction);
                    break;
                case (int)DuelSpecial.DuelSpecial_Peerless:
                    wound = CalcWoundChance(specialAction);
                    goto case (int)DuelSpecial.DuelSpecial_HiddenWeapon;
                case (int)DuelSpecial.DuelSpecial_HiddenWeapon:
                    for (int i = 0; i < (int)DuelBuffType.DuelBuffType_Max; i++)
                        TeamSetBuffTimer(this.team[opponentTeam], i, 0);
                    break;
            }
            if (wound)
                hpAnimQueue[actionCount - 1].injuryDamage = 1;

            PlayBlowAnim(actionCount);
            PlayHpAnim(actionCount);
            PlaySpiritAnim(actionCount);
            return true;
        }

        /// <summary>重算攻击比例表</summary>
        public void CalcActionRatio()
        {
            for (int i = 0; i < MaxTeamCharaCount; i++)
            {
                for (int j = 0; j < MaxTeamCharaCount; j++)
                    actionRatio[i][j] = CalcActionRatio((int)DuelTeam.DuelTeam_Challenger, i, (int)DuelTeam.DuelTeam_Challenged, j);
            }
            for (int i = 0; i < MaxTeamCharaCount; i++)
            {
                for (int j = 0; j < MaxTeamCharaCount; j++)
                    Sango.Log.Info($"calc_action_ratio {i}-{j} {actionRatio[i][j]}", Sango.Log.LogType.Game);
            }
        }

        /// <summary>初始化一队：从启动参数取参战武将、组建队伍数据（无人参战则不建队）</summary>
        public bool InitTeam(int team)
        {
            if (reverse)
                team = GetOpponentTeam(team);
            int count = 0;
            Person[] personArray = new Person[MaxTeamCharaCount];
            int[] hpArray = new int[MaxTeamCharaCount];
            int[] spiritArray = new int[MaxTeamCharaCount];
            int[] injuryLevelArray = new int[MaxTeamCharaCount];
            for (int i = 0; i < MaxTeamCharaCount; i++)
            {
                Person person = param.person[team][i];
                if (!Utils.IsActive(person))
                    continue;
                personArray[i] = person;
                hpArray[i] = param.hp[team][i];
                spiritArray[i] = param.spirit[team][i];
                injuryLevelArray[i] = param.injuryLevel[team][i];
                count++;
            }
            if (count == 0)
            {
                // 打日志是为了定位上游：正常流程下 BuildParam 已经挡掉空队伍，
                // 走到这里说明 param 是别处构造的（事件单挑 / 测试替身），
                // 或者传入时成员还活着、构造后又死亡。
                LogDebug($"Duel::init_team {team} 无可参战武将（person 全空或全部已死亡）");
                return false;
            }

            int startChara = param.startChara[team];
            if (!Utils.InRange(startChara, 0, MaxTeamCharaCount - 1))
            {
                LogDebug($"Duel::init_team {team} startChara 非法({startChara})");
                return false;
            }
            TeamInit(this.team[team], personArray, hpArray, spiritArray, injuryLevelArray, count, startChara, param.control[team], param.playerId[team]);
            ChangeCurrentChara(team, startChara);
            TeamSetNumber(this.team[team], startChara, 0);
            for (int i = 0; i < MaxTeamCharaCount; i++)
                SetStance(team, i, (int)DuelStance.DuelStance_Spirit);

                for (int i = 0; i < this.team[team].charaCount; i++)
            {
                Sango.Log.Info($"{team}-{i} {this.team[team].chara[i].person.Id}{this.team[team].chara[i].person.GetName()} {this.team[team].chara[i].hp} {this.team[team].chara[i].spirit} {this.team[team].chara[i].state} 0x{this.team[team].chara[i].item.Value:x}", Sango.Log.LogType.Game);
            }
            return true;
        }

        /// <summary>计算伤害</summary>
        public int CalcDamage(out int atkSpirit, out int defSpirit, int team, int chara, int action, int result)
        {
            atkSpirit = 0;
            defSpirit = 0;

            Debug.Assert(Utils.InRange(team, 0, MaxTeamCount - 1));
            Debug.Assert(Utils.InRange(chara, 0, MaxTeamCharaCount - 1));
            Debug.Assert(Utils.InRange(action, 0, (int)DuelAction.DuelAction_Max - 1));
            Debug.Assert(Utils.InRange(result, 0, (int)DuelActionResult.DuelActionResult_Max - 1));

            int opponentTeam = GetOpponentTeam(team);
            int opponentChara = GetCurrentChara(opponentTeam);

            int n = CalcAttackDamage(team, chara);

            switch (system.GetDifficulty())
            {
                case Difficulty.Easy:
                    if (IsPlayer(team))
                    {
                        if (!IsPlayer(opponentTeam))
                            n = n * 11 / 10; // 1.1
                    }
                    else
                    {
                        if (IsPlayer(opponentTeam))
                            n = n * 4 / 5;  // 0.8
                    }
                    break;
            }

            if (HasItem(team, chara, ItemFlags(DuelItemType.DuelItemType_CrescentHalberd)))
                n = n * 9 / 8; // 1.125
            else if (HasItem(team, chara, ItemFlags(DuelItemType.DuelItemType_LongSpear)))
                n = n * 10 / 9; // 1.1...

            // 普通攻击的武将个体差异改由"武将单挑行为"数据驱动
            Person behaviourPerson = GetPerson(team, chara);
            n = DuelPersonBehaviours.Get(behaviourPerson).ModifyAttackDamage(behaviourPerson, null, n);

            if (HasBuff(team, (int)DuelBuffType.DuelBuffType_Attack))
                n = n * 5 / 4; // 1.25
            if (HasBuff(opponentTeam, (int)DuelBuffType.DuelBuffType_Defense))
                n = n * 3 / 4; // 0.75

            switch (action)
            {
                case (int)DuelAction.DuelAction_AttackCritical:
                    n = n * 3 / 4; // 0.75
                    break;
                case (int)DuelAction.DuelAction_DefenseCritical:
                case (int)DuelAction.DuelAction_SpiritCritical:
                    atkSpirit = 0;
                    defSpirit = 0;
                    return 0;
            }

            atkSpirit = n;
            defSpirit = n;

            bool incDefSpirit = false;
            int opponentStance = GetStance(opponentTeam, opponentChara);

            // 被击时若处于防御重视/斗志重视则斗志上升增加
            switch (opponentStance)
            {
                case (int)DuelStance.DuelStance_Defense:
                case (int)DuelStance.DuelStance_Spirit:
                    incDefSpirit = true;
                    break;
            }

            if (IsInvulnerable(opponentTeam, opponentChara))
            {
                atkSpirit = 0;
                if (incDefSpirit)
                    defSpirit = Math.Max(n / 2, 1);
                else
                    defSpirit = 0;
                return 0;
            }

            switch (result)
            {
                case (int)DuelActionResult.DuelActionResult_Blocked:
                    if (opponentStance == (int)DuelStance.DuelStance_Defense)
                        n = Math.Max(n * 3 / 10, 1); // 0.3
                    else
                        n = n / 2;                   // 0.5
                    atkSpirit = atkSpirit * 3 / 4;   // 0.75
                    defSpirit = Math.Max(defSpirit / 2, 1); // 0.5
                    return n;
                case (int)DuelActionResult.DuelActionResult_Dodged:
                    atkSpirit = 0;
                    if (opponentStance == (int)DuelStance.DuelStance_Defense)
                        return 0;
                    if (incDefSpirit)
                        defSpirit = Math.Max(defSpirit / 2, 1); // 0.5
                    else
                        defSpirit = 0;
                    return 0;
            }

            return n;
        }

        /// <summary>判定该队本回合是否有武将可登场（返回登场序号，无则 -1）</summary>
        public int CalcAppearingChara(int team)
        {
            if (!TeamHasSubChara(this.team[team], (int)DuelCharaState.DuelCharaState_NotJoined))
                return -1;
            if (this.team[team].appearingTimer > 0)
                return -1;
            if (TeamGetHp(this.team[team], this.team[team].currentChara) >= 33)
            {
                for (int i = 0; i < (int)DuelBuffType.DuelBuffType_Max; i++)
                {
                    if (TeamHasBuff(this.team[team], i))
                        return -1;
                }
            }
            if (this.team[team].invulnerableTimer > 0)
                return -1;
            for (int i = 0; i < MaxTeamCharaCount; i++)
            {
                if (!TeamIsActive(this.team[team], i))
                    continue;
                if (TeamGetState(this.team[team], i) != (int)DuelCharaState.DuelCharaState_NotJoined)
                    continue;
                if (!CanJoin(team, i))
                    continue;
                if (!CalcJoin(team, i))
                    continue;
                return i;
            }
            return -1;
        }

        /// <summary>行动判定</summary>
        public int CalcActionResult(int team, int chara, int action)
        {
            int opponentTeam = GetOpponentTeam(team);
            Debug.Assert(Utils.InRange(opponentTeam, 0, MaxTeamCount - 1));
            int opponentChara = GetCurrentChara(opponentTeam);
            Debug.Assert(Utils.InRange(opponentChara, 0, MaxTeamCharaCount - 1));

            if (IsInvulnerable(opponentTeam, opponentChara))
                return (int)DuelActionResult.DuelActionResult_Blocked;

            Person person = GetPerson(team, chara);
            Debug.Assert(Utils.IsActive(person));
            Person opponentPerson = GetPerson(opponentTeam, opponentChara);
            Debug.Assert(Utils.IsActive(opponentPerson));

            // 必定格挡的组合改由"武将单挑行为"数据驱动
            if (DuelPersonBehaviours.Get(person).IsAlwaysBlock(this, person, opponentPerson) && system.RandBool(50))
                return (int)DuelActionResult.DuelActionResult_Blocked;

            int ratio = GetActionRatio(team, chara, opponentTeam, opponentChara);
            int hit = TeamGetStanceHit(this.team[team], chara);
            int block = TeamGetStanceBlock(this.team[opponentTeam], opponentChara);
            int n = hit;
            n = n * (100 - block) / 80; // 1 .. 1.25
            n = n * ratio / 50;          // 0 .. 1
            n = n + system.RandInt(10);  // 实际范围 1 .. 435
            n = Utils.Clamp(n, 10, 99);
            if (system.RandBool(n))
                return (int)DuelActionResult.DuelActionResult_Hit;

            if (CalcDodgeChance(opponentTeam, opponentChara))
                return (int)DuelActionResult.DuelActionResult_Dodged;
            return (int)DuelActionResult.DuelActionResult_Blocked;
        }

        /// <summary>刷新双方的登场候选武将</summary>
        public void CalcAppearing()
        {
            for (int i = 0; i < MaxTeamCount; i++)
                appearingChara[i] = CalcAppearingChara(i);
        }

        /// <summary>生成本回合的行动队列（会心连击时排 3~4 次）</summary>
        public void UpdateAction()
        {
            for (int i = 0; i < MaxAnimQueueSize; i++)
                actionQueue[i] = new Action();
            int team = CalcActorTeam();
            Debug.Assert(Utils.InRange(team, 0, MaxTeamCount - 1));
            int chara = GetCurrentChara(team);
            Debug.Assert(Utils.InRange(chara, 0, MaxTeamCharaCount - 1));
            int action = CalcAction(team, chara);
            Debug.Assert(Utils.InRange(action, 0, (int)DuelAction.DuelAction_Max - 1));
            actionCount = 1;
            if (action == (int)DuelAction.DuelAction_AttackCritical)
                actionCount = 3 + system.RandInt(2);
            for (int i = 0; i < actionCount; i++)
            {
                actionQueue[i].team = team;
                actionQueue[i].chara = chara;
                actionQueue[i].type = action;
                actionQueue[i].result = CalcActionResult(team, chara, action);
            }
        }

        /// <summary>普通攻击执行</summary>
        public bool ActionAnim()
        {
            if (actionCount <= 0)
                return false;
            for (int i = 0; i < actionCount; i++)
            {
                int team = actionQueue[i].team;
                int chara = actionQueue[i].chara;
                int opponentTeam = GetOpponentTeam(team);
                int opponentChara = GetCurrentChara(opponentTeam);
                int atkSpirit = 0;
                int defSpirit = 0;
                int hpDamage = CalcDamage(out atkSpirit, out defSpirit, team, chara, actionQueue[i].type, actionQueue[i].result);
                hpAnimQueue[i].actionType = actionQueue[i].type;
                hpAnimQueue[i].actionResult = actionQueue[i].result;

                hpAnimQueue[i].damage = hpDamage;
                hpAnimQueue[i].atkTeam = team;
                hpAnimQueue[i].atkChara = chara;
                hpAnimQueue[i].defTeam = opponentTeam;
                hpAnimQueue[i].defChara = opponentChara;

                spiritAnimQueue[i].atkValue = CalcSpiritGain(team, chara, true, atkSpirit);
                spiritAnimQueue[i].atkTeam = team;
                spiritAnimQueue[i].atkChara = chara;
                spiritAnimQueue[i].defValue = CalcSpiritGain(opponentTeam, opponentChara, false, defSpirit);
                spiritAnimQueue[i].defTeam = opponentTeam;
                spiritAnimQueue[i].defChara = opponentChara;

                switch (actionQueue[i].type)
                {
                    case (int)DuelAction.DuelAction_DefenseCritical:
                        blowAnimQueue[i].value = 0;
                        break;
                    case (int)DuelAction.DuelAction_SpiritCritical:
                        spiritAnimQueue[i].atkValue = 100;
                        blowAnimQueue[i].value = 0;
                        break;
                    default:
                        blowAnimQueue[i].value = actionQueue[i].result != (int)DuelActionResult.DuelActionResult_Dodged ? 1 : 0;
                        break;
                }

                LogDebug($"Duel::action_anim {team}-{chara} {actionQueue[i].type} {actionQueue[i].result} {hpDamage} {spiritAnimQueue[i].atkValue} {spiritAnimQueue[i].defValue}");
            }

            PlayBlowAnim(actionCount);
            PlayHpAnim(actionCount);
            PlaySpiritAnim(actionCount);
            return true;
        }

        /// <summary>一合取胜的队伍（自动判定是否持弓）</summary>
        public static int CalcDuelFtkTeam(Person a, Person b, out int chance)
        {
            chance = 0;
            if (DuelRules.IsFeatDisabled(Feature.DuelFirstTurnKill))
                return -1;
            if (!Utils.IsAlive(a))
                return -1;
            if (!Utils.IsAlive(b))
                return -1;
            int aInjuryLevel = a.GetInjuryLevel();
            int bInjuryLevel = b.GetInjuryLevel();
            bool aBow = false;
            bool bBow = false;
            List<Sango.Core.ItemType> aItems = DuelSettings.GetPersonItemList(a);
            if (aItems != null)
            {
                foreach (Sango.Core.ItemType item in aItems)
                {
                    if (Utils.IsAlive(item) && item.GetTypeValue() == ItemType.Bow)
                    {
                        aBow = true;
                        break;
                    }
                }
            }
            List<Sango.Core.ItemType> bItems = DuelSettings.GetPersonItemList(b);
            if (bItems != null)
            {
                foreach (Sango.Core.ItemType item in bItems)
                {
                    if (Utils.IsAlive(item) && item.GetTypeValue() == ItemType.Bow)
                    {
                        bBow = true;
                        break;
                    }
                }
            }
            return CalcDuelFtkTeam(a, b, aBow, bBow, aInjuryLevel, bInjuryLevel, out chance);
        }

        #endregion

        #region 初始化（50c930 - 50d780）

        /// <summary>初始化单挑：读入启动参数、建队、初始化 AI，并进入首阶段</summary>
        public virtual void Init()
        {
            LogDebug($"Duel::init 0x{system.GetSeed():x}");

            Reset();

            maxBlowCounter = param.maxBlowCounter;
            ftkType = param.ftkType;
            ftkTeam = param.ftkTeam;

            type = param.type;
            if (!Utils.InRange(type, 0, (int)DuelType.DuelType_Max - 1))
                type = (int)DuelType.DuelType_2;
            // 【健壮性】InitTeam 返回 false 表示该队没有可参战武将（param.person 全空
            // 或 startChara 非法）。原实现忽略返回值，对没建队的队伍照样 AiInit ——
            // 而 AiInit 里 GetCurrentChara 对空队伍返回 -1，AiCalcSpecialTry 拿着 -1
            // 走进 TeamIsActive 就是越界异常。
            //
            // 正常流程下 DuelManager.BuildParam 会挡住空队伍（startChara < 0 → return null），
            // 但 Param 是 public 类，事件单挑 / 测试替身都可能直接构造，
            // 这里必须自己保证"没建队就不进 AI、不进行回合推进"。
            bool[] teamReady = new bool[MaxTeamCount];
            for (int i = 0; i < MaxTeamCount; i++)
                teamReady[i] = InitTeam(i);

            for (int i = 0; i < MaxTeamCount; i++)
            {
                if (teamReady[i])
                    AiInit(ai[i], i);
                else
                    LogDebug($"Duel::init 队伍 {i} 无参战武将，跳过 AI 初始化");
            }

            CalcActionRatio();

            // 任一方没有参战武将：单挑没有意义，直接进收尾阶段。
            // Closing 阶段在 winnerTeam 非法时会走 ResultDraw（无俘虏、无伤害），
            // 比继续推进阶段机更安全。
            if (!teamReady[0] || !teamReady[1])
            {
                LogDebug($"Duel::init 参战状态异常（challenger={teamReady[0]}, challenged={teamReady[1]}），直接收尾");
                SetNextPhase((int)DuelPhase.DuelPhase_Closing);
                return;
            }

            SetNextPhase((int)DuelPhase.DuelPhase_Init);
        }

        /// <summary>初始化武将的必杀可用次数（暗器 / 伪退却各 1 次）</summary>
        public void CharaInitSpecial(Character self, Person person)
        {
            if (!Utils.IsActive(person))
                return;
            for (int i = 0; i < self.specialRemainingCount.Length; i++)
                self.specialRemainingCount[i] = -1;
            self.specialRemainingCount[(int)DuelSpecial.DuelSpecial_HiddenWeapon] = self.item[(int)DuelItemType.DuelItemType_ThrowingKnife] ? 1 : 0;
            self.specialRemainingCount[(int)DuelSpecial.DuelSpecial_FeintRetreat] = self.item[(int)DuelItemType.DuelItemType_Bow] ? 1 : 0;
        }

        /// <summary>取队内武将（未参战返回 null）</summary>
        public Person TeamGetPerson(Team self, int chara)
        {
            // 索引保护：语义同 TeamIsActive（chara 可能是 AI 的 -1 默认值）
            if (self == null || !Utils.InRange(chara, 0, MaxTeamCharaCount - 1))
                return null;

            Person person = self.chara[chara].person;
            if (Utils.IsActive(person))
                return person;
            return null;
        }

        /// <summary>该位置是否已参战</summary>
        public bool TeamIsActive(Team self, int chara)
        {
            // 【防御】chara 可能来自 AI.chara，而 AI 初始化时若 team/opponentTeam
            // 越界会提前 return，chara 保持默认值 -1；GetCurrentChara 也可能返回 -1。
            // 这里做兜底，避免所有 TeamGetXxx 系列都踩负索引。
            if (self == null || !Utils.InRange(chara, 0, MaxTeamCharaCount - 1))
                return false;

            Person person = self.chara[chara].person;
            return Utils.IsActive(person);
        }

        /// <summary>设置增益计时器</summary>
        public void TeamSetBuffTimer(Team self, int type, int timer)
        {
            self.buffTimer[type] = timer;
        }

        /// <summary>取增益计时器</summary>
        public int TeamGetBuffTimer(Team self, int type)
        {
            return self.buffTimer[type];
        }

        /// <summary>取该武将的行动方针（未参战返回 -1）</summary>
        public int TeamGetStance(Team self, int chara)
        {
            if (TeamIsActive(self, chara))
                return self.chara[chara].stance;
            return -1;
        }

        /// <summary>设置全队行动方针（只改已参战的武将）</summary>
        public void TeamSetStance(Team self, int chara, int stance)
        {
            for (int i = 0; i < MaxTeamCharaCount; i++)
            {
                if (TeamIsActive(self, i))
                    self.chara[i].stance = stance;
            }
        }

        /// <summary>取该武将的状态（未参战返回 -1）</summary>
        public int TeamGetState(Team self, int chara)
        {
            if (TeamIsActive(self, chara))
                return self.chara[chara].state;
            return -1;
        }

        /// <summary>取体力（未参战返回满值）</summary>
        public int TeamGetHp(Team self, int chara)
        {
            if (TeamIsActive(self, chara))
                return self.chara[chara].hp;
            return MaxHP;
        }

        /// <summary>设置体力</summary>
        public void TeamSetHp(Team self, int chara, int value)
        {
            if (TeamIsActive(self, chara))
                self.chara[chara].hp = value;
        }

        /// <summary>取斗志（未参战返回满值）</summary>
        public int TeamGetSpirit(Team self, int chara)
        {
            if (TeamIsActive(self, chara))
                return self.chara[chara].spirit;
            return MaxSpirit;
        }

        /// <summary>设置全队斗志（只改已参战的武将）</summary>
        public void TeamSetSpirit(Team self, int chara, int value)
        {
            for (int i = 0; i < MaxTeamCharaCount; i++)
            {
                if (TeamIsActive(self, i))
                    self.chara[i].spirit = value;
            }
        }

        /// <summary>取伤病等级（未参战返回 -1）</summary>
        public int TeamGetInjuryLevel(Team self, int chara)
        {
            if (TeamIsActive(self, chara))
                return self.chara[chara].injuryLevel;
            return -1;
        }

        /// <summary>设置伤病等级</summary>
        public void TeamSetInjuryLevel(Team self, int chara, int injuryLevel)
        {
            if (TeamIsActive(self, chara))
                self.chara[chara].injuryLevel = injuryLevel;
        }

        /// <summary>取队内序号</summary>
        public int TeamGetNumber(Team self, int chara)
        {
            if (TeamIsActive(self, chara))
                return self.chara[chara].number;
            return -1;
        }

        /// <summary>设置队内序号</summary>
        public void TeamSetNumber(Team self, int chara, int value)
        {
            if (TeamIsActive(self, chara))
                self.chara[chara].number = value;
        }

        /// <summary>取某必杀的剩余可用次数</summary>
        public int TeamGetSpecialRemainingCount(Team self, int chara, int special)
        {
            if (TeamIsActive(self, chara))
                return self.chara[chara].specialRemainingCount[special];
            return 0;
        }

        /// <summary>设置某必杀的剩余可用次数</summary>
        public void TeamSetSpecialRemainingCount(Team self, int chara, int special, int value)
        {
            if (TeamIsActive(self, chara))
                self.chara[chara].specialRemainingCount[special] = value;
        }

        /// <summary>该武将的宝物是否命中指定类目位</summary>
        public bool TeamHasItem(Team self, int chara, Bitset32 flags)
        {
            if (TeamIsActive(self, chara))
                return self.chara[chara].item.Intersects(flags);
            return false;
        }

        /// <summary>武力</summary>
        public static int GetDuelStrength(Person self, int injuryLevel, bool revised)
        {
            if (!Utils.IsActive(self))
                return 0;
            if (!Utils.InRange(injuryLevel, 0, (int)InjuryLevel.NearDeath))
                return 0;
            int n = self.CalcStat(PersonStatType.Strength, injuryLevel);
            if (!revised)
                return n;
            // 武力修正（吕布/张飞/关羽…、黄忠年龄档）改由"武将单挑行为"数据驱动
            return DuelPersonBehaviours.Get(self).ModifyDuelStrength(self, null, n, true);
        }

        /// <summary>取当前方针的速度系数</summary>
        public int TeamGetStanceSpeed(Team self, int chara)
        {
            int stance = TeamGetStance(self, chara);
            Debug.Assert(Utils.InRange(stance, 0, (int)DuelStance.DuelStance_Max - 1));
            return StanceCoef[stance].speed;
        }

        /// <summary>取当前方针的命中系数</summary>
        public int TeamGetStanceHit(Team self, int chara)
        {
            int stance = TeamGetStance(self, chara);
            Debug.Assert(Utils.InRange(stance, 0, (int)DuelStance.DuelStance_Max - 1));
            return StanceCoef[stance].hit;
        }

        /// <summary>取当前方针的攻击系数</summary>
        public int TeamGetStanceAttack(Team self, int chara)
        {
            int stance = TeamGetStance(self, chara);
            Debug.Assert(Utils.InRange(stance, 0, (int)DuelStance.DuelStance_Max - 1));
            return StanceCoef[stance].attack;
        }

        /// <summary>取当前方针的格挡系数</summary>
        public int TeamGetStanceBlock(Team self, int chara)
        {
            int stance = TeamGetStance(self, chara);
            Debug.Assert(Utils.InRange(stance, 0, (int)DuelStance.DuelStance_Max - 1));
            return StanceCoef[stance].block;
        }

        /// <summary>取当前方针的被击减伤系数</summary>
        public int TeamGetStanceAttackSub(Team self, int chara)
        {
            int stance = TeamGetStance(self, chara);
            Debug.Assert(Utils.InRange(stance, 0, (int)DuelStance.DuelStance_Max - 1));
            return StanceCoef[stance].attackSub;
        }

        /// <summary>取当前方针的斗志获取系数</summary>
        public int TeamGetStanceSpiritGain(Team self, int chara)
        {
            int stance = TeamGetStance(self, chara);
            Debug.Assert(Utils.InRange(stance, 0, (int)DuelStance.DuelStance_Max - 1));
            return StanceCoef[stance].spiritGain;
        }

        /// <summary>除当前出战者外，队内是否还有处于指定状态的武将</summary>
        public bool TeamHasSubChara(Team self, int state)
        {
            for (int i = 0; i < MaxTeamCharaCount; i++)
            {
                if (self.currentChara == i)
                    continue;
                if (!TeamIsActive(self, i))
                    continue;
                if (TeamGetState(self, i) == state)
                    return true;
            }
            return false;
        }

        /// <summary>该队是否带有指定增益（-1 视为常驻）</summary>
        public bool TeamHasBuff(Team self, int type)
        {
            int timer = self.buffTimer[type];
            return timer == -1 || timer > 0;
        }

        /// <summary>切换出战武将，并把双方状态与增益计时重置</summary>
        public bool TeamChangeCurrentChara(Team self, int chara)
        {
            int oldChara = self.currentChara;
            self.currentChara = chara;
            if (TeamIsActive(self, oldChara))
                self.chara[oldChara].state = (int)DuelCharaState.DuelCharaState_Waiting;
            if (TeamIsActive(self, chara))
                self.chara[chara].state = (int)DuelCharaState.DuelCharaState_Active;
            for (int i = 0; i < (int)DuelBuffType.DuelBuffType_Max; i++)
                self.buffTimer[i] = 0;
            return true;
        }

        /// <summary>取队内武将的武力（未参战返回最小值）</summary>
        public int TeamGetStrength(Team self, int chara, bool revised)
        {
            if (TeamIsActive(self, chara))
                return GetDuelStrength(TeamGetPerson(self, chara), TeamGetInjuryLevel(self, chara), revised);
            return MinStat;
        }

        /// <summary>增减体力（夹在 0~满值之间，返回实际变化量）</summary>
        public int TeamAddHp(Team self, int chara, int value)
        {
            int diff = MaxHP;
            if (TeamIsActive(self, chara))
            {
                int n = self.chara[chara].hp;
                int max = MaxHP;
                diff = Utils.Clamp(n + value, 0, max) - n;
                self.chara[chara].hp += diff;
            }
            return diff;
        }

        /// <summary>增减全队斗志（夹在 0~满值之间，返回实际变化量）</summary>
        public int TeamAddSpirit(Team self, int chara, int value)
        {
            int diff = MaxSpirit;
            for (int i = 0; i < MaxTeamCharaCount; i++)
            {
                if (TeamIsActive(self, i))
                {
                    int n = self.chara[i].spirit;
                    int max = MaxSpirit;
                    diff = Utils.Clamp(n + value, 0, max) - n;
                    self.chara[i].spirit += diff;
                }
            }
            return diff;
        }

        /// <summary>按武将装备初始化宝物位（马 / 剑 / 长兵器 / 暗器 / 弓）</summary>
        public void CharaInitItem(Character self, Person person)
        {
            self.item = Bitset32.Empty;
            if (!Utils.IsActive(person))
                return;
            // 宝物统一从 DuelSettings.GetPersonItemList 获取（单一配置点）
            List<Sango.Core.ItemType> items = DuelSettings.GetPersonItemList(person);
            if (items == null)
                return;
            foreach (Sango.Core.ItemType item in items)
            {
                if (!Utils.IsAlive(item))
                    continue;
                switch (item.GetTypeValue())
                {
                    case ItemType.EliteHorse:
                        self.item[(int)DuelItemType.DuelItemType_EliteHorse] = true;
                        break;
                    case ItemType.Sword:
                        self.item[(int)DuelItemType.DuelItemType_Sword] = true;
                        break;
                    case ItemType.LongSpear:
                        self.item[(int)DuelItemType.DuelItemType_LongSpear] = true;
                        switch (item.GetItemId())
                        {
                            case ItemId.SerpentBlade:
                                self.item[(int)DuelItemType.DuelItemType_SerpentBlade] = true;
                                break;
                            case ItemId.BlueDragon:
                                self.item[(int)DuelItemType.DuelItemType_BlueDragon] = true;
                                break;
                            case ItemId.CrescentHalberd:
                                self.item[(int)DuelItemType.DuelItemType_CrescentHalberd] = true;
                                break;
                        }
                        break;
                    case ItemType.ThrowingKnife:
                        self.item[(int)DuelItemType.DuelItemType_ThrowingKnife] = true;
                        break;
                    case ItemType.Bow:
                        self.item[(int)DuelItemType.DuelItemType_Bow] = true;
                        break;
                }
            }
        }

        /// <summary>初始化武将运行时数据（体力、斗志、伤病、宝物与必杀次数）</summary>
        public void CharaInit(Character self, Person person, int hp, int spirit, int injuryLevel)
        {
            Character fresh = new Character();
            self.person = fresh.person;
            self.hp = fresh.hp;
            self.spirit = fresh.spirit;
            self.injuryLevel = fresh.injuryLevel;
            self.stance = fresh.stance;
            self.state = fresh.state;
            self.number = fresh.number;
            self.item = fresh.item;
            self.specialRemainingCount = fresh.specialRemainingCount;

            if (!Utils.IsActive(person))
                return;
            self.person = person;
            self.hp = hp;
            self.spirit = spirit;
            self.injuryLevel = injuryLevel;
            CharaInitItem(self, person);
            CharaInitSpecial(self, person);
        }

        /// <summary>初始化队伍：建武将数组、设出战者与控制方，再逐个初始化武将</summary>
        public void TeamInit(Team self, Person[] personArray, int[] hpArray, int[] spiritArray, int[] injuryLevelArray, int count, int currentChara, int control, int playerId)
        {
            Debug.Assert(personArray != null);
            Debug.Assert(hpArray != null);
            Debug.Assert(spiritArray != null);
            Debug.Assert(injuryLevelArray != null);
            Debug.Assert(Utils.InRange(count, 1, MaxTeamCharaCount));

            self.chara = Team.NewCharacterArray();
            self.charaCount = 0;
            self.appearingTimer = 0;
            self.switchingTimer = 0;
            self.invulnerableTimer = 0;
            self.stanceTimer = 0;
            self.buffTimer = new int[(int)DuelBuffType.DuelBuffType_Max];

            self.currentChara = currentChara;
            if (!Utils.InRange(self.currentChara, 0, MaxTeamCharaCount - 1))
                self.currentChara = 0;
            self.charaCount = count;
            self.control = control;
            self.playerId = playerId;
            for (int i = 0; i < count; i++)
            {
                Person person = personArray[i];
                if (!Utils.IsActive(person))
                    continue;
                CharaInit(self.chara[i], person, hpArray[i], spiritArray[i], injuryLevelArray[i]);
                self.chara[i].state = self.currentChara == i
                    ? (int)DuelCharaState.DuelCharaState_Active
                    : (int)DuelCharaState.DuelCharaState_NotJoined;
            }
        }

        #endregion

        #region Param 访问（50dac0 - 50e2b0）

        /// <summary>取胜方部队</summary>
        public Troop ParamGetWinnerUnit(Param self)
        {
            if (!Utils.InRange(self.winnerTeam, 0, MaxTeamCount - 1))
                return null;
            return self.unit[self.winnerTeam];
        }

        /// <summary>取败方部队</summary>
        public Troop ParamGetLoserUnit(Param self)
        {
            if (!Utils.InRange(self.loserTeam, 0, MaxTeamCount - 1))
                return null;
            return self.unit[self.loserTeam];
        }

        /// <summary>取某武将的判定结果</summary>
        public int ParamGetCharaResult(Param self, int team, int chara)
        {
            if (!Utils.InRange(team, 0, MaxTeamCount - 1))
                return -1;
            if (!Utils.InRange(chara, 0, MaxTeamCharaCount - 1))
                return -1;
            return self.result[team][chara];
        }

        /// <summary>取该队所属部队（队伍与武将序号都需合法）</summary>
        public Troop ParamGetUnit(Param self, int team, int chara)
        {
            if (!Utils.InRange(team, 0, MaxTeamCount - 1))
                return null;
            if (!Utils.InRange(chara, 0, MaxTeamCharaCount - 1))
                return null;
            return self.unit[team];
        }

        /// <summary>取启动参数里的体力</summary>
        public int ParamGetHp(Param self, int team, int chara)
        {
            if (!Utils.InRange(team, 0, MaxTeamCount - 1))
                return 0;
            if (!Utils.InRange(chara, 0, MaxTeamCharaCount - 1))
                return 0;
            return self.hp[team][chara];
        }

        /// <summary>取启动参数里的斗志</summary>
        public int ParamGetSpirit(Param self, int team, int chara)
        {
            if (!Utils.InRange(team, 0, MaxTeamCount - 1))
                return 0;
            if (!Utils.InRange(chara, 0, MaxTeamCharaCount - 1))
                return 0;
            return self.spirit[team][chara];
        }

        /// <summary>取启动参数里的伤病等级</summary>
        public int ParamGetInjuryLevel(Param self, int team, int chara)
        {
            if (!Utils.InRange(team, 0, MaxTeamCount - 1))
                return -1;
            if (!Utils.InRange(chara, 0, MaxTeamCharaCount - 1))
                return -1;
            return self.injuryLevel[team][chara];
        }

        /// <summary>取启动参数里的武将</summary>
        public Person ParamGetPerson(Param self, int team, int chara)
        {
            if (!Utils.InRange(team, 0, MaxTeamCount - 1))
                return null;
            if (!Utils.InRange(chara, 0, MaxTeamCharaCount - 1))
                return null;
            return self.person[team][chara];
        }

        /// <summary>取胜方武将</summary>
        public Person ParamGetWinnerPerson(Param self)
        {
            return ParamGetPerson(self, self.winnerTeam, self.winnerChara);
        }

        /// <summary>取败方武将</summary>
        public Person ParamGetLoserPerson(Param self)
        {
            return ParamGetPerson(self, self.loserTeam, self.loserChara);
        }

        /// <summary>取该队的首发武将序号</summary>
        public int ParamGetStartChara(Param self, int team)
        {
            if (!Utils.InRange(team, 0, MaxTeamCount - 1))
                return -1;
            return self.startChara[team];
        }

        /// <summary>取该队的玩家编号（-1 = 非玩家）</summary>
        public int ParamGetPlayerId(Param self, int team)
        {
            if (!Utils.InRange(team, 0, MaxTeamCount - 1))
                return -1;
            return self.playerId[team];
        }

        /// <summary>取该队的操作方式（手动 / 自动）</summary>
        public int ParamGetControl(Param self, int team)
        {
            if (!Utils.InRange(team, 0, MaxTeamCount - 1))
                return -1;
            return self.control[team];
        }

        /// <summary>是否有一方为手动操作</summary>
        public bool ParamIsManual(Param self)
        {
            return self.control[0] == (int)DuelControl.DuelControl_Manual || self.control[1] == (int)DuelControl.DuelControl_Manual;
        }

        /// <summary>取挑战方首发武将</summary>
        public Person ParamGetChallenger(Param self)
        {
            int chara = self.startChara[(int)DuelTeam.DuelTeam_Challenger];
            if (Utils.InRange(chara, 0, MaxTeamCharaCount - 1))
                return self.person[(int)DuelTeam.DuelTeam_Challenger][chara];
            return null;
        }

        /// <summary>取应战方首发武将</summary>
        public Person ParamGetChallenged(Param self)
        {
            int chara = self.startChara[(int)DuelTeam.DuelTeam_Challenged];
            if (Utils.InRange(chara, 0, MaxTeamCharaCount - 1))
                return self.person[(int)DuelTeam.DuelTeam_Challenged][chara];
            return null;
        }

        #endregion

        #region 运行（50ed00）

        /// <summary>运行单挑直到结束</summary>
        /// <returns>是否走了表现层（即玩家确认进入单挑）</returns>
        public bool Run()
        {
            bool useView = false;
            if (!param.tutorial)
            {
                if (param.control[0] == (int)DuelControl.DuelControl_Manual || param.control[1] == (int)DuelControl.DuelControl_Manual)
                {
                    int challengerCount = 0;
                    int challengedCount = 0;
                    for (int i = 0; i < MaxTeamCharaCount; i++)
                    {
                        if (Utils.IsAlive(param.person[0][i]))
                            challengerCount++;
                        if (Utils.IsAlive(param.person[1][i]))
                            challengedCount++;
                    }
                    Message msg = new Message();
                    msg.SetObj0Obj1Obj2Obj3Obj4Obj5Num0Num1(
                        DuelMessageId.N_WAR_DUEL_CONFIRM,
                        param.person[0][0], param.person[0][1], param.person[0][2],
                        param.person[1][0], param.person[1][1], param.person[1][2],
                        challengerCount, challengedCount);
                    useView = engine != null && engine.YesNo(system.GetMessage(msg));
                    if (!useView)
                        engine = null;
                }
            }

            Init();

            // 原代码为阻塞式死循环；此处加入上限保护，避免阶段卡死导致 Unity 主线程冻结
            int guard = 0;
            while (!OnPhase(0))
            {
                if (++guard > 1000000)
                    break;
            }
            Exit();
            return useView;
        }

        /// <summary>是否教学模式的单挑（派生类可覆盖）</summary>
        public virtual bool IsTutorial()
        {
            return false;
        }

        #endregion
    }
}
