using Sango.Core;
using Sango.Core.Action;
using System.Collections.Generic;

namespace Sango.Render
{
    public class CityRecruitPersonEvent : RenderEventBase
    {
        public Person person;
        public Person target;
        static List<ActionBase> sJobActions = new List<ActionBase>();

        /// <summary>
        /// 【没有超时兜底】演出层没有"超时强制完成"机制（原 IRenderEventBase.MaxDuration
        /// 从未被 RenderEvent 计时，已移除）。因此 Enter 里两层"点击推进"的对话，
        /// 必须在玩家点确定、点取消、以及窗口被外部关闭这三条路径上都把 IsDone 置位；
        /// 已知会丢回调的路径只剩"窗口创建失败"（GameDialog.TryAdvance 会丢弃该对话且不回调），
        /// 那属于 UI 资源缺失，只能靠窗口预制体本身可用。
        /// 登用数据在 Enter 里已一次性结算完（JobRecruitPerson 调用即出结果）。
        /// </summary>
        public void Init(Person person, Person target)
        {
            this.person = person;
            this.target = target;
            IsDone = false;
        }

        List<Feature> temp_FeatureList = new List<Feature>();

        /// <summary>城市生产环境接收的特技 kind 位掩码</summary>
        static readonly int CityProduceFeatureKindMask = Feature.KindMask(FeatureKindType.CityProduce);

        /// <summary>特技展开的复用缓冲</summary>
        List<Feature> tempCollectFeature = new List<Feature>(8);

        void InitJobFeature(Person person)
        {
            sJobActions.Clear();
            temp_FeatureList.Clear();
            // 用 HasAnyFeature 而不是判 FeatureList：装备 / 官职附加的特技也算有特技
            if (person == null || !person.HasAnyFeature)
                return;

            // 混合组按子特技 kind 展开；装备附加特技不占生效名额（与 GameUtility 同口径）
            tempCollectFeature.Clear();
            person.CollectEffectiveFeatures(CityProduceFeatureKindMask, tempCollectFeature);

            for (int j = 0; j < tempCollectFeature.Count; j++)
            {
                Feature feature = tempCollectFeature[j];
                if (!feature.only)
                {
                    temp_FeatureList.Add(feature);
                    feature.InitActions(sJobActions, person.BelongCity, person);
                }
                else if (!Feature.ContainsById(temp_FeatureList, feature.Id))
                {
                    temp_FeatureList.Add(feature);
                    feature.InitActions(sJobActions, person.BelongCity, person);
                }
            }
        }

        void ClearJobFeature()
        {
            for (int i = 0; i < sJobActions.Count; i++)
                sJobActions[i].Clear();
            sJobActions.Clear();
        }

        public override void Enter(Scenario scenario)
        {
            // 【必须判空】出使途中执行武将可能已经变节 / 下野 / 阵亡，BelongCorps 被清空。
            // 旧写法第一行就解引用 person.BelongCorps，一旦为空就抛 NullReferenceException；
            // 异常从 RenderEvent.Update 的 while 循环里冒出去，CurEvent 不会被推进，
            // **整个演出队列就此卡死** —— 之后的移动、战斗、对话框全部不再播放，
            // 玩家看到的正是"既没有成功提示、也没有失败提示"。
            if (person == null || target == null)
            {
                IsDone = true;
                return;
            }

            InitJobFeature(person);

            // 俘虏必须走俘虏口径（OnCityFall / OnForceFall）：城市登庸列表 / 一键登庸
            // 的候选里同时包含在野武将和自家俘虏，统一按 Normal 结算会把俘虏当成
            // "敌方在职武将"来掷骰，失败后还会给他挂 6 个月禁仕官（自家俘虏反而登不了）。
            int recruitType = Person.ResolveRecruitType(target);

            // 判据用 IsPlayerControl（玩家势力 && 第一军团）而不是 IsPlayer：
            // 玩家势力委任军团的 IsPlayer 同样为真，但它由 AI 代管，
            // 走玩家分支会弹出"成功/失败"对话框并让回合卡在等待点击上。
            if (person.BelongCorps == null || !person.BelongCorps.IsPlayerControl)
            {
                IsDone = true;
                // 已无势力（下野 / 灭亡）的人不再结算登用，直接结束本事件
                if (person.BelongForce != null)
                {
                    bool joined = person.JobRecruitPerson(target, recruitType);

                    // 委任军团 / 工作模式下的自动登用走的是这条无对话框分支，玩家此前
                    // 完全看不到结果（一键登庸、人材府自动登用都受影响）。
                    // 只要结算方是玩家势力，就补一条左下角消息，保证成功 / 失败都有反馈。
                    // 舌战接管时不播失败：真正的结论由 DebateConsequence 在舌战结束时播报。
                    if (person.BelongForce.IsPlayer
                        && (joined || !Sango.Core.Debate.DebateConsequence.HasPending))
                    {
                        City anchor = person.BelongCity ?? target.CurrentCity;
                        Sango.Core.Player.PlayerMessage.AddTextMessage(
                            joined
                                ? $"登用成功：{target.ColorName} 加入了{person.BelongForce.Name}"
                                : $"登用失败：{target.ColorName} 拒绝了{person.BelongForce.Name}的登用",
                            person.BelongForce,
                            anchor != null ? anchor.x : 0,
                            anchor != null ? anchor.y : 0);
                    }
                }
                IsDone = true;
                ClearJobFeature();
                return;
            }

            if (person.JobRecruitPerson(target, recruitType))
            {
                // 两层对话都要同时挂 sure / cancel：玩家点取消、或窗口被外部关闭时走的是 cancelAction，
                // 过去只挂 sureAction，取消一次 IsDone 就永远停在 false，串行演出队列从此卡死。
                // 登用结果在 JobRecruitPerson 里已经落库，这里回调只负责"演出收尾"，两条路等价。
                System.Action finish = () => IsDone = true;
                GameDialog.Instance.Open(GameDialog.DialogStyle.ClickPersonSay, $"成功招募了{target.ColorName}", () =>
                {
                    GameDialog.Instance.Open(GameDialog.DialogStyle.ClickPersonSay, $"{target.ColorName}愿为主公献犬马之劳",
                        finish, finish, target);
                }, finish, person);

            }
            else if (!Sango.Core.Debate.DebateConsequence.HasPending)
            {
                GameDialog.Instance.Open(GameDialog.DialogStyle.ClickPersonSay, $"很遗憾，\n未能招募到{target.ColorName}",
                    () => IsDone = true, () => IsDone = true, person);
            }
            else
            {
                IsDone = true;
            }
            // 登用失败被舌战接管时不播"很遗憾"：这时候舌战还没打（甚至还没确认是否观战），
            // 先播失败会误导玩家；真正的成败由 DebateConsequence 在舌战结束时统一播报。
            ClearJobFeature();
        }

        public override void Exit(Scenario scenario)
        {

        }

        public override bool IsVisible()
        {
            // 与 Enter 的判据保持一致：委任军团不参与玩家侧演出
            // 判空同 Enter：BelongCorps 可能因变节 / 下野被清空
            if (person == null || person.BelongCorps == null)
                return false;
            return person.BelongCorps.IsPlayerControl;
        }

        public override bool Update(Scenario scenario, float deltaTime)
        {
            return IsDone;
        }
    }
}
