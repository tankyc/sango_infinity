using Sango.Core.San11;
using UnityEngine;
using UnityEngine.UI;

namespace Sango.Core.Duel
{
    // The window is pooled. Borrow its command bindings for this match only.
    public sealed partial class San11DuelView : DuelWindowBase, IOpeningPassView
    {
        San11Stage stage;
        CardDuelView host;
        System.Action restoreControls;
        bool busy, charged, decisiveCharge;
        float cinematicTime, loadDeadline;
        const float LoadTimeout = 8;
        bool IOpeningPassView.ResolveFtkOnContact => decisiveCharge;
        bool CommandsLocked => stage != null && !m_ResultPending && (!charged || decisiveCharge || cinematicTime > 0);
        protected override bool CommandUIVisible => !CommandsLocked && base.CommandUIVisible;
        protected override bool PlayButtonVisible => !CommandsLocked && base.PlayButtonVisible;
        protected override bool SwitchBusy => stage?.Switching == true;
        protected override void BindButtons() { }

        internal void Activate(CardDuelView legacy)
        {
            host = legacy;
            host.enabled = false;
            host.OnCloseAction += Release;
            enabled = true;
            Rebind();
            // A pooled window can still show the previous match's Leave button
            // until DuelManager sends the first opening event.
            if (btnPlay) btnPlay.gameObject.SetActive(false);
            blowCounterDigits = legacy.blowCounterDigits;
            specialCellTypes = legacy.specialCellTypes;
            openingLines = legacy.openingLines;
            resultLines = legacy.resultLines;
            specialLineBothSides = legacy.specialLineBothSides;
            void Take(Button button)
            {
                if (!button) return;
                var original = button.onClick;
                restoreControls += () => { if (button) button.onClick = original; };
                button.onClick = new Button.ButtonClickedEvent();
            }
            Take(btnPlay);
            foreach (var side in new[] {leftSide, rightSide})
            {
                Take(side.btnSpecial);
                if (side.switchButtons != null) foreach (var b in side.switchButtons) Take(b);
                if (side.specialCells != null) foreach (var b in side.specialCells) Take(b);
                if (side.stanceToggles == null) continue;
                foreach (var toggle in side.stanceToggles)
                {
                    if (!toggle) continue;
                    var original = toggle.onValueChanged;
                    restoreControls += () => { if (toggle) toggle.onValueChanged = original; };
                    toggle.onValueChanged = new Toggle.ToggleEvent();
                }
            }
            base.BindButtons();
            // DuelManager opens the pooled window several frames before DuelOpening.
            ShowLoading();
        }

        void ClearScene(bool keepLoading = false)
        {
            if (!keepLoading) HideLoading();
            if (m_StampShown?.node != null)
            {
                m_StampShown.node.anchoredPosition = m_StampShown.homePos;
                m_StampShown.node.localScale = m_StampShown.homeScale;
                m_StampShown.node.localEulerAngles = Vector3.zero;
                HideResultStamp();
            }
            stage?.Dispose();
            stage = null;
            if (overlay)
            {
                if (skipHint) skipHint.text = defaultHint;
                overlay.gameObject.SetActive(false);
                San11Renderer.Free(overlay.gameObject);
            }
            overlay = null;
            foreach (var bar in hintBars) if (bar) bar.SetActive(true);
            hintBars.Clear();
            plates.Clear();
            lines.Clear();
            m_LineCount = 0;
            arranging = charged = decisiveCharge = busy = false;
            chosen[0] = chosen[1] = -1;
            fadeTime = lineTime = cinematicTime = 0;
        }

        internal void Release()
        {
            ClearScene();
            m_Duel = null;
            restoreControls?.Invoke();
            restoreControls = null;
            if (host)
            {
                host.OnCloseAction -= Release;
                host.enabled = true;
                host = null;
            }
            enabled = false;
        }

        public override void OnClose() { Release(); base.OnClose(); }
        protected override void OnDestroy() { Release(); base.OnDestroy(); }

        public override void Bind(Duel duel)
        {
            ClearScene(keepLoading: duel != null);
            if (duel != null)
                stage = San11Stage.Open(cardLeft?.root, cardRight?.root, true,
                    duel.DuelParam?.stage ?? (int)DuelStage.DuelStage_Grassland);
            if (stage != null)
            {
                BuildOverlay();
                ShowLoading();
                loadDeadline = Time.realtimeSinceStartup + LoadTimeout;
            }
            else HideLoading();
            base.Bind(duel);
        }

        protected override void RefreshCard(DuelCard card, int team)
        {
            base.RefreshCard(card, team);
            if (m_Duel != null) stage?.SetPerson(team, m_Duel.GetCurrentPerson(team));
        }

        protected override void Update()
        {
            if (stage == null) base.Update();
            else AdvanceStage(Time.unscaledDeltaTime);
        }

        internal void AdvanceStage(float dt)
        {
            if (stage == null) return;
            if (loading && !stage.IsDisposed && !stage.Ready)
            {
                if (Time.realtimeSinceStartup < loadDeadline) return;
                stage.Dispose();
                Debug.LogWarning("San11 单挑加载超时，恢复卡牌显示。");
            }
            m_AnimTimer = Mathf.Max(0, m_AnimTimer - dt);
            TickResultStamp(dt);
            if (!stage.IsDisposed) AdvanceLines(dt);
            stage.Tick(dt);
            if (stage.IsDisposed)
            {
                ClearScene();
                CheckIntroFinished();
                CheckResultFinished();
                RefreshAll();
                return;
            }
            // Tick renders the first complete frame and assigns the scenery texture.
            HideLoading();
            if (cinematicTime > 0)
            {
                cinematicTime = Mathf.Max(0, cinematicTime - dt);
                if (cinematicTime <= 0) RefreshCommandPanel();
            }
            if (arranging) PositionPlates();
            if (busy != SwitchBusy) RefreshCommandPanel();
            if (fadeTime > 0)
            {
                fadeTime = Mathf.Max(0, fadeTime - dt);
                fade.color = new Color(0,0,0,Mathf.Clamp01(fadeTime / .18f));
                fade.enabled = fadeTime > 0;
            }
        }

        public override void DuelOpening(Duel duel)
        {
            if (m_Duel != duel) Bind(duel);
            if (stage == null) { base.DuelOpening(duel); return; }
            AppendLog("—— 单挑开始 ——");
            m_IntroDone = false;
            PlayOpeningLines();
            RefreshCommandPanel();
        }

        void BeginCinematic(float seconds, float? resolveAt = null)
        {
            cinematicTime = seconds;
            SetAnimTimer(resolveAt ?? seconds);
            RefreshCommandPanel();
        }

        public override void OnPlayClick()
        {
            if (CommandsLocked || (stage != null && !m_ResultReady && m_PlayPushed)) return;
            base.OnPlayClick();
        }

        public override bool DuelIsStopButtonPushed(Duel duel) =>
            (stage == null || duel.IsManual()) && base.DuelIsStopButtonPushed(duel);

        public override bool DuelIsPlayButtonPushed(Duel duel) =>
            stage != null && !duel.IsManual() || base.DuelIsPlayButtonPushed(duel);

        public override void DuelJoin(Duel duel, int team, int oldChara)
        {
            if (m_Duel != duel) Bind(duel);
            if (stage == null) { base.DuelJoin(duel, team, oldChara); return; }
            RefreshAll();
            Person person = duel.GetCurrentPerson(team);
            if (person != null && duel.BlowCounter > 0)
                PlayLine(person, JoinLine(person, duel.GetPerson(team, 0)));
        }

        // FtkAnim sends these queues after contact. Apply the results once without
        // scheduling a second attack or delaying the closing shot for a card animation.
        public override void DuelBlowAnim(Duel duel, Duel.BlowAnim[] queue, int count)
        {
            if (!decisiveCharge) { base.DuelBlowAnim(duel, queue, count); return; }
            ApplyBlowAnim(queue, count);
            RefreshBlowCounter();
        }

        public override void DuelHpAnim(Duel duel, Duel.HPAnim[] queue, int count)
        {
            if (!decisiveCharge) { base.DuelHpAnim(duel, queue, count); return; }
            ApplyHpAnim(queue, count);
            m_CardHits.Clear();
            RefreshCharaPanels();
        }

        public override void DuelFtk(Duel duel, int team, int chara, int ftkType, int opponentTeam, int opponentChara)
        {
            if (stage == null) { base.DuelFtk(duel, team, chara, ftkType, opponentTeam, opponentChara); return; }
            AppendLog($"【一击必杀】{duel.GetPerson(team,chara)?.Name} 一举击倒了 {duel.GetPerson(opponentTeam,opponentChara)?.Name}！");
        }

        public override void DuelDraw(Duel duel)
        {
            if (stage == null) { base.DuelDraw(duel); return; }
            San11Sound.Play(153); // 50A3F2 -> 50454D
            for (int side = 0; side < 2; side++) stage.Play(side, Cue.Draw, 1);
            SetAnimTimer(1);
        }

        protected override void PlayCardHitFx()
        {
            if (stage == null) { base.PlayCardHitFx(); return; }
            try
            {
                for (int i = 0; i < m_CardHits.Count; i++)
                {
                    var hit = m_CardHits[i];
                    float delay = i * .72f;
                    if (hit.actionType == (int)DuelAction.DuelAction_DefenseCritical ||
                        hit.actionType == (int)DuelAction.DuelAction_SpiritCritical)
                    {
                        stage.Schedule(hit.atkTeam, hit.actionType == (int)DuelAction.DuelAction_DefenseCritical ?
                            Cue.Guard : Cue.Spirit, .7f, delay);
                    }
                    else
                    {
                        var (attack, reaction) = CardCues(hit, i);
                        if (hit.specialType < 0) stage.Schedule(hit.atkTeam, attack, .72f, delay);
                        float contact = delay + (hit.specialType >= 0 ? 0 : .25f);
                        if (reaction == Cue.Knockdown)
                        {
                            var fall = San11DuelMotion.KnockdownFor(hit.specialType >= 0 ? SpecialCue(hit.specialType) : attack);
                            float duration = stage.KnockdownDuration(hit.defTeam, fall);
                            stage.Schedule(hit.defTeam, fall, duration, contact);
                            // Hold replacement and closing until the rider has cleared the saddle.
                            BeginCinematic(contact + duration);
                            continue;
                        }
                        stage.Schedule(hit.defTeam, reaction, .47f, contact);
                    }
                    SetAnimTimer(delay + .72f);
                }
            }
            finally
            {
                m_CardHits.Clear();
                for (int i = 0; i < m_BlowValues.Length; i++) m_BlowValues[i] = -1;
            }
        }

        public override void DuelFtkJudge(Duel duel, int ftkTeam, int ftkType)
        {
            if (m_Duel != duel) Bind(duel);
            if (stage == null) { base.DuelFtkJudge(duel, ftkTeam, ftkType); return; }
            if (charged) return;
            charged = true;
            decisiveCharge = (uint)ftkTeam < Duel.MaxTeamCount && (uint)ftkType < (int)DuelFtkType.DuelFtkType_Max;
            stage.Charge(decisiveCharge ? ftkTeam : -1);
            BeginCinematic(decisiveCharge ? San11Camera.ChargeEnd : San11Camera.ChargeDuration);
        }

        public override void OnSpecialClick(DuelCommandSide side)
        {
            base.OnSpecialClick(side);
            if (m_SpecialSelecting) stage?.SpecialMenu(true);
        }

        public override void OnSpecialCancelClick()
        {
            stage?.SpecialMenu(false);
            base.OnSpecialCancelClick();
        }

        public override void DuelSpecialBegin(Duel duel, int team, int chara, int special)
        {
            if (duel == null) return;
            if (m_Duel != duel) Bind(duel);
            if (stage == null) { base.DuelSpecialBegin(duel, team, chara, special); return; }
            if (m_Paused)
            {
                m_StopPushed = false;
                m_Paused = false;
            }
            if (specialLineBothSides || duel.IsManual(team))
                PlayLine(duel.GetPerson(team, chara), SpecialLine(special));
            Cue cue = SpecialCue(special);
            float duration = stage.SpecialDuration(team, cue);
            stage.Play(team, cue, duration);
            if (cue != Cue.Retreat && cue != Cue.Feint)
            {
                stage.Blackout(duration);
                // The stage hides the scenery. An opaque UI fade would also
                // hide the flash and the first frames of the charging effect.
                if (cue != Cue.Special) FadeIn();
            }
            // Let SpecialPhase deliver the HP queue at contact. The shot, black
            // backdrop and command lock still run through the follow-through.
            BeginCinematic(duration, cue == Cue.Special ? Mathf.Min(duration,San11DuelMotion.DeadlyContact) : duration);
        }

        public override void DuelRetreat(Duel duel)
        {
            if (stage == null) { base.DuelRetreat(duel); return; }
            if ((uint)duel.WinnerTeam < 2)
            {
                stage.Play(1-duel.WinnerTeam, Cue.Retreat, 1.4f);
                BeginCinematic(1.4f);
            }
        }

        public override void DuelClosing(Duel duel)
        {
            if (stage == null) { base.DuelClosing(duel); return; }
            stage.Blackout(0);
            if (fade) fade.enabled = false;
            cinematicTime = fadeTime = 0;
            m_ResultPending = true;
            decisiveCharge = false;
            m_LeavePushed = m_ResultReady = false;
            int winner = duel.WinnerTeam;
            if ((uint)winner < 2)
            {
                San11Sound.DuelResult(duel.IsPlayer(winner));
                stage.Play(1 - winner, Cue.Lose, 1);
                stage.Play(winner, Cue.Win, 1.5f);
                PlayResultStamp(winner == PlayerTeam());
            }
            else HideResultStamp();
            if (PlayResultLines() == 0) FinishResult();
            RefreshAll();
        }
    }
}
