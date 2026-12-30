/*
 * 文件名：TitlePromotionEvent.cs
 * 描述：玩家势力君主受爵、劝进与即位演出。晋升本身已在
 *       TitlePromotionSystem 中结算完成，不产生任何跨回合待答状态。
 * 创建日期：2026-11-27
 */

using Sango.Core;
using Sango.Core.San11;
using System.Collections.Generic;

namespace Sango.Render
{
    /// <summary>
    /// 君主爵位晋升演出。
    ///
    /// 【为什么是 RenderEvent】GameDialog 只接管输入、不会暂停回合；
    /// 若在月结算里直接 Open，AI/回合会继续在后台推进。RenderEvent 未完成时
    /// Scenario.Run 整帧返回，玩家确认后再继续。
    ///
    /// 【兜底】没有窗口超时机制，用 IsDialogAlive 检测窗口是否真的开出来，
    /// 缺 prefab / 无 UI 上下文时按"本次放弃提示"收尾，不让回合卡死。
    /// </summary>
    public class TitlePromotionEvent : RenderEventBase
    {
        /// <summary>晋升的势力（玩家势力）</summary>
        Force force;
        Person emperor;
        bool atCourt, abdication;
        UGUIWindow.OpenSession audience;

        /// <summary>旧 / 新爵位 Id</summary>
        int oldTitleId;
        int newTitleId;

        /// <summary>旧 / 新爵位名（Enter 前解析好，避免 Update 反复查表）</summary>
        string oldTitleName;
        string newTitleName;

        /// <summary>窗口看护计时（秒）</summary>
        float guardTimer;

        /// <summary>复用的关闭回调</summary>
        readonly System.Action closeAction;

        public TitlePromotionEvent()
        {
            closeAction = OnClosed;
        }

        /// <summary>
        /// 初始化提示内容。
        /// </summary>
        /// <param name="force">晋升势力（只对玩家势力创建本事件）</param>
        /// <param name="oldTitleId">旧爵位 Id</param>
        /// <param name="newTitleId">新爵位 Id</param>
        public void Init(Force force, int oldTitleId, int newTitleId,
            Person emperor = null, bool atCourt = false, bool abdication = false)
        {
            this.emperor = emperor;
            this.atCourt = atCourt;
            this.abdication = abdication;
            audience = default;
            this.force = force;
            this.oldTitleId = oldTitleId;
            this.newTitleId = newTitleId;
            oldTitleName = null;
            newTitleName = null;
            guardTimer = 0f;
            IsDone = false;
            IsInited = false;
        }

        /// <summary>进入演出：打开爵位晋升提示。</summary>
        /// <param name="scenario">当前剧本</param>
        public override void Enter(Scenario scenario)
        {
            guardTimer = 0f;
            if (force == null || GameDialog.Instance == null)
            {
                IsDone = true;
                return;
            }

            if (scenario != null && scenario.CommonData != null && scenario.CommonData.Titles != null)
            {
                Title oldTitle = scenario.CommonData.Titles.Get(oldTitleId);
                Title newTitle = scenario.CommonData.Titles.Get(newTitleId);
                if (oldTitle != null) oldTitleName = oldTitle.Name;
                if (newTitle != null) newTitleName = newTitle.Name;
            }
            if (string.IsNullOrEmpty(oldTitleName)) oldTitleName = oldTitleId.ToString();
            if (string.IsNullOrEmpty(newTitleName)) newTitleName = newTitleId.ToString();
            if (PlayCeremony()) return;

            string governorName = force.mGovernor != null ? force.mGovernor.ColorName : force.Name;
            string text = $"【爵位晋升】\n{force.Name ?? "势力"}君主{governorName}的爵位由"
                + $"【{oldTitleName}】晋升为【{newTitleName}】。\n"
                + "君主爵位已提升，可任命的官职范围随之扩大。";

            // Our title IDs ascend to 10 (emperor), opposite the original table.
            Sango.Core.San11.San11Sound.Play(newTitleId == 10 ? 176 : 184);
            GameDialog.Instance.Open(GameDialog.DialogStyle.Normal, text,
                closeAction, closeAction, force.mGovernor);
        }

        // 5842D0. The lower ranks use an envoy even when the emperor is
        // under this force's protection. 5819A0 never opens scene 25.
        internal enum Ceremony { Decree, Court, SelfAppointment, Acclamation, Abdication, Usurpation, Accession }
        internal static Ceremony SelectCeremony(int oldRank, bool hasEmperor, bool protects, bool willing)
        {
            if (oldRank <= 6) return hasEmperor ? Ceremony.Decree : Ceremony.SelfAppointment;
            if (oldRank < 9) return !hasEmperor ? Ceremony.Acclamation : protects ? Ceremony.Court : Ceremony.Decree;
            if (!hasEmperor || !protects) return Ceremony.Accession;
            return willing ? Ceremony.Abdication : Ceremony.Usurpation;
        }

        bool PlayCeremony()
        {
            var governor = force.mGovernor;
            if (governor == null || !Core.Event.EventRunner.CanOpenUI()) return false;
            Person clerk = GameCustomEdit.Instance.FindPersonLib(San11Audience.CivilOfficer);
            Person minister = San11Audience.Adviser(force, null);
            if (minister == null || minister == clerk)
                force.ForEachPerson(p =>
                {
                    if ((minister == null || minister == clerk) && p != null && p != governor &&
                        p.IsAlive && !p.IsPrisoner && p.BelongCity == governor.BelongCity) minister = p;
                });
            // 583870: 0x2E6 is the imperial messenger, 0x2CB the civil officer.
            var ceremony = SelectCeremony(oldTitleId, emperor != null, atCourt, abdication);
            bool accession = newTitleId == 10;
            bool imperial = ceremony is Ceremony.Court or Ceremony.Abdication or Ceremony.Usurpation;
            Person host = imperial ? emperor : governor;
            Person visitor = ceremony switch
            {
                Ceremony.Court or Ceremony.Abdication => governor,
                Ceremony.Decree => GameCustomEdit.Instance.FindPersonLib(743),
                _ => minister
            };
            if (host == null || visitor == null) return false;
            var companion = imperial || visitor == minister ? clerk : minister;
            if (companion == visitor) companion = null;
            var cues = new AudienceCues();
            if (ceremony != Ceremony.SelfAppointment)
            {
                var window = Window.Instance.Open("window_city_diplomacy_scene")?.ugui_instance;
                if (!window) return false;
                audience = new UGUIWindow.OpenSession(window);
                var stage = window.GetComponent<San11Audience>() ?? window.gameObject.AddComponent<San11Audience>();
                stage.Show(Sango.Path.FindFileExact("Assets/san11pkres.bin"), host, companion, visitor, cues);
            }
            var lines = new List<GameDialog.TalkData>();
            void Line(Person who, string text, int command, float delay = 0) => lines.Add(new GameDialog.TalkData
            {
                person = who, text = text, onShown = head => cues.Say(who == host ? 0 : 2, command, head, delay)
            });

            if (!accession && emperor != null)
            {
                // 581430 / 5816D0. The person reading the decree stands at a different place in court.
                Line(imperial ? host : visitor, imperial
                    ? $"{governor.Name}，朕今日封你为{newTitleName}。望卿尽心辅佐汉室。"
                    : $"奉天子诏命，授{governor.Name}为{newTitleName}。望将军不负朝廷重托。", 55,
                    !imperial && oldTitleId > 6 ? 0 : .4f);
                Line(governor, "臣领旨谢恩。定当尽心竭力，报效朝廷。", 91);
            }
            else if (!accession)
            {
                Line(visitor, $"主公，军民同心，愿尊您为{newTitleName}。还望主公应允。", 55, .4f);
                Line(host, $"既是众望所归，我便领受{newTitleName}之位。请传告各郡。", 55);
            }
            else if (ceremony == Ceremony.Abdication)
            {
                // 581E80: refusal, renewed appeal, bow.
                Line(host, "卿可愿替朕接下这天下的重担？", 55, .4f);
                Line(visitor, "陛下！臣不敢有此非分之想。", 130);
                Line(host, "眼下百姓需要一位能平定天下的君主。卿莫再辞了。", 0);
                Line(visitor, "臣才德浅薄，恐怕担不起这样的重任。", 0);
                Line(host, "卿的德望天下皆知。朕只愿百姓早日脱离战乱。", 0);
                Line(visitor, "臣谨遵圣意，必不负陛下所托。", 91);
                Line(host, "朕今日将帝位禅让于卿，望卿善待天下百姓。", 0);
            }
            else if (ceremony == Ceremony.Usurpation)
            {
                // 583C50: the minister confronts the emperor on behalf of the new ruler.
                Line(host, "卿特地求见，有何要事？", 0);
                Line(visitor, $"天下人心已归{governor.Name}，请陛下顺应天命，让出帝位。", 55);
                Line(host, "放肆！汉室四百年基业，岂可断送在朕手里！", 0);
                Line(visitor, "若执意不从，恐怕陛下自身也难保全。", 0);
                Line(host, "……事已至此，朕让位便是。", 129);
                Line(visitor, "陛下圣明。臣这就去传诏。", 91);
                Line(host, "想不到大汉四百年基业，竟断送在朕的手里……", 0);
            }
            else
            {
                Line(visitor, "臣奉百官之请，恳请主公登基，安定天下。", 55, .4f);
                Line(host, "帝位事关天下，怎可轻许……", 79);
                Line(visitor, "四方归心，正当此时。还望主公以苍生为念。", 0);
                Line(host, "也罢。今日即位，与诸卿共安天下。", 129);
            }
            string nation = accession ? force.Nation?.Name : null;
            string proclamation = ceremony switch
            {
                Ceremony.Abdication => $"{governor.Name}接受禅让，登基即位。",
                Ceremony.Usurpation => $"{governor.Name}取代汉帝，登基即位。",
                Ceremony.Accession => $"{governor.Name}宣布登基即位。",
                Ceremony.SelfAppointment or Ceremony.Acclamation => $"{governor.Name}自称【{newTitleName}】。",
                _ => $"{governor.Name}由【{oldTitleName}】晋升为【{newTitleName}】。"
            };
            lines.Add(new GameDialog.TalkData
            {
                text = proclamation + (string.IsNullOrEmpty(nation) ? "" : $"国号为【{nation}】。"),
                onShown = head => { cues.Listen(); San11Sound.Play(accession ? 176 : 184); }
            });
            GameDialog.Instance.OpenAudienceTalk(lines, closeAction, closeAction);
            return true;
        }

        public override void Exit(Scenario scenario)
        {
            if (audience.IsOpen) Window.Instance.Close("window_city_diplomacy_scene");
            audience = default;
        }

        /// <summary>窗口关闭（确定 / 取消都视为已知晓）。</summary>
        void OnClosed()
        {
            IsDone = true;
        }

        /// <summary>每帧看护：窗口没能打开时直接放弃本次提示，避免回合卡死。</summary>
        /// <param name="scenario">当前剧本</param>
        /// <param name="deltaTime">帧间隔</param>
        /// <returns>是否完成</returns>
        public override bool Update(Scenario scenario, float deltaTime)
        {
            if (!IsDone)
            {
                guardTimer += deltaTime;
                if (guardTimer > 1f
                    && (GameDialog.Instance == null || !GameDialog.Instance.IsDialogAlive()))
                {
                    Sango.Log.Warning("*[爵位] 晋升提示窗口未能显示，本次仅记录日志");
                    IsDone = true;
                }
            }
            return IsDone;
        }
    }
}
