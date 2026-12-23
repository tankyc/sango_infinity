using Sango.Core;
using Sango.Render;
using UnityEngine;

namespace Sango.UI
{
    /// <summary>附在战场 HUD 上。只听演出通知，不暂停游戏，也不往演出队列里排等待。</summary>
    public sealed class UITroopSpeech : MonoBehaviour
    {
        const float Lifetime = 2.5f;
        const float ReplyLifetime = 2f;

        // 溃灭通知发出后同一次调用就会 Clear，只有仍在场的说话者需要跟随。
        sealed class Speech
        {
            public TroopRemark cue;
            public Troop follow;
            public Person leader;
            public Vector3 position;
            public string name, words;
            public int face;
            public bool player;
        }

        TroopSpeechBook book;
        TroopSpeechBubble bubble;
        Speech current, reply;
        float started;
        bool needsLayout;

        void OnEnable()
        {
            book = TroopSpeechBook.Load();
            GameEvent.OnTroopSkillFailed += OnSkillFailed;
            GameEvent.OnTroopAssistAttack += OnAssist;
            GameEvent.OnTroopDestroyed += OnDestroyed;
            GameEvent.OnScenarioEnd += Clear;
            GameEvent.OnScenarioLoadEnd += Clear;
        }

        void OnDisable()
        {
            GameEvent.OnTroopSkillFailed -= OnSkillFailed;
            GameEvent.OnTroopAssistAttack -= OnAssist;
            GameEvent.OnTroopDestroyed -= OnDestroyed;
            GameEvent.OnScenarioEnd -= Clear;
            GameEvent.OnScenarioLoadEnd -= Clear;
            Clear(null);
            book = null;
        }

        void Clear(Scenario scenario)
        {
            current = reply = null;
            bubble?.Hide();
        }

        static bool InView(Troop troop, bool routed = false)
        {
            if (troop?.Render == null || !troop.Render.IsEffectVisible()) return false;
            // 此时溃军已置 IsAlive=false，不能再用 CanSeeTroop。IsEffectVisible 已核对迷雾格。
            if (!routed && !FogIntel.CanSeeTroop(troop)) return false;
            Camera view = MapRender.Instance.mapCamera?.camera;
            if (!view) return false;
            Vector3 screen = view.WorldToScreenPoint(troop.Render.GetPosition());
            return screen.z > 0 && view.pixelRect.Contains(screen);
        }

        static bool Enemies(Troop a, Troop b)
        {
            // IsEnemy 对无主势力也返回 true，不能让清理中的部队互相叫阵。
            return a?.BelongForce != null && b?.BelongForce != null && a.IsEnemy(b);
        }

        Speech Capture(TroopRemark cue, Troop speaker, Person opponent)
        {
            Person leader = speaker.Leader;
            if (leader == null || leader.IsDead || string.IsNullOrWhiteSpace(leader.Name)) return null;
            return new Speech
            {
                cue = cue,
                follow = cue == TroopRemark.Rout ? null : speaker,
                leader = leader,
                position = speaker.Render.GetPosition(),
                name = leader.Name,
                face = leader.headIconID,
                player = speaker.IsPlayer,
                words = book.Select(cue, leader, opponent)
            };
        }

        void Show(Speech line)
        {
            current = line;
            reply = null;
            started = Time.unscaledTime;
            needsLayout = true;
        }

        void OnSkillFailed(Troop caster, Troop target, bool strategy)
        {
            if (!InView(target) || !InView(caster) || !Enemies(target, caster) || target.HasControlBuff()) return;
            if (current != null && current.cue != TroopRemark.Assist && current.cue != TroopRemark.Victory
                && Time.unscaledTime - started < 1.6f) return;

            var line = Capture(strategy ? TroopRemark.StrategyMiss : TroopRemark.TacticMiss, target, caster.Leader);
            if (line != null) Show(line);
        }

        void OnAssist(Troop helper, Troop target)
        {
            if (current != null || !InView(helper) || !InView(target) || !Enemies(helper, target)) return;
            var line = Capture(TroopRemark.Assist, helper, target.Leader);
            if (line != null) Show(line);
        }

        void OnDestroyed(Troop fallen, SangoObject source, AttackBackInfo back, Scenario scenario)
        {
            if (!InView(fallen, true)) return;
            // 同一轮范围伤害只保留一场对话，优先听玩家部队的撤退令。
            if (current?.cue == TroopRemark.Rout && Time.unscaledTime - started < 1.6f
                && (current.player || !fallen.IsPlayer)) return;

            Troop winner = source?.AsTroop();
            bool canAnswer = InView(winner) && Enemies(winner, fallen) && !winner.HasControlBuff();
            var line = Capture(TroopRemark.Rout, fallen, canAnswer ? winner.Leader : null);
            if (line == null) return;
            Show(line);
            if (canAnswer)
                reply = Capture(TroopRemark.Victory, winner, fallen.Leader);
        }

        void LateUpdate()
        {
            if (current == null) return;
            float age = Time.unscaledTime - started;
            float duration = current.cue == TroopRemark.Victory ? ReplyLifetime : Lifetime;
            if (age >= duration)
            {
                if (reply == null)
                {
                    Clear(null);
                    return;
                }
                Show(reply);
                age = 0;
                duration = ReplyLifetime;
            }

            var map = MapRender.Instance;
            Camera view = map?.mapCamera?.camera;
            Troop follow = current.follow;
            if (!view || map.IsTopView ||
                (follow != null && (!InView(follow) || follow.Leader != current.leader || current.leader.IsDead)))
            {
                Clear(null);
                return;
            }
            Vector3 pos = follow != null ? follow.Render.GetPosition() : current.position;
            Vector3 screen = view.WorldToScreenPoint(pos);
            var root = (RectTransform)transform;
            if (screen.z <= 0 || !view.pixelRect.Contains(screen) || !FogIntel.IsWorldPosVisible(pos)
                || !RectTransformUtility.ScreenPointToLocalPointInRectangle(root, screen, Game.Instance.UICamera, out var local))
            {
                Clear(null);
                return;
            }

            if (needsLayout)
            {
                needsLayout = false;
                bubble ??= new TroopSpeechBubble(root);
                var settings = GameSetting.Instance;
                bubble.Set(current.cue, current.name, current.words, GameRenderHelper.LoadHeadIcon(current.face),
                    settings.Font, settings.IsLargeFontEnabled ? settings.LargeFontScaleFactor : 0);
            }
            float alpha = Mathf.Min(Mathf.Clamp01(age / .12f), Mathf.Clamp01((duration - age) / .25f));
            bubble.Place(local, alpha);
        }
    }
}
