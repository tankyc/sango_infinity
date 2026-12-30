using System;
using System.Collections.Generic;
using Sango.Render;
using Sango.UI;

namespace Sango.Core.Event
{
    public partial class EventRunner
    {
        TroopSpellSkillEvent strike;
        EventWeatherGraphic weather;

        // The scenario event owns the update loop. Enqueuing and waiting for
        // RenderEvent here would make the two queues wait for each other.
        void OpBattle(EventStage stage)
        {
            Troop from = Context.GetSlot<Troop>(stage.GetString("Slot", "ActionTroop"));
            Troop to = Context.GetSlot<Troop>(stage.GetString("TargetSlot", "TargetTroop"));
            if (from?.cell == null || to?.cell == null || !from.IsAlive || !to.IsAlive ||
                to.cell.troop != to || from.cell.troop != from || !from.IsEnemy(to)) return;

            var skill = stage.GetBool("Range") ? from.NormalRangeSkill : from.NormalSkill;
            if (skill == null || !skill.CanBeSpell(from) || !skill.CanSpellToHere(from, to.cell)) return;
            var range = new List<Cell>();
            skill.GetSpellRange(from, from.cell, range);
            if (!range.Contains(to.cell)) return;

            skill.assistAttackFlag = false;
            skill.ResetStrategyTechniquePointFlag();
            skill.BeginNewCast();
            skill.tempCriticalFactor = 100;
            var action = new TroopSpellSkillEvent();
            action.Init(skill, to.cell, 100);
            if (skipPresentation || from.Render == null)
            {
                action.Action();
                action.Exit(Scenario.Cur);
                return;
            }
            strike = action;
            SetWaiting(true);
            action.Enter(Scenario.Cur);
        }

        void UpdateBattle()
        {
            try
            {
                if (!strike.Update(Scenario.Cur, StageDeltaTime)) return;
                EndBattle();
                SetWaiting(false);
            }
            catch (Exception ex)
            {
                Log.Error($"事件交战中止：{ex}");
                EndBattle(cancelled: true);
                Abort("交战异常");
            }
        }

        void EndBattle(bool cancelled = false)
        {
            var action = strike;
            strike = null;
            if (action == null) return;
            if (!cancelled) action.Exit(Scenario.Cur);
            else action.CancelPlayback();
        }

        void OpFire(EventStage stage)
        {
            int turns = stage.GetInt("Turns");
            var scenario = Scenario.Cur;
            if (scenario == null || turns < 1) return;
            var cell = ResolveCellOfSlot(stage.GetString("Slot", "TargetCell"));
            if (cell == null && stage.Params?["X"] != null && stage.Params["Y"] != null)
                cell = scenario.Map?.GetCell(stage.GetInt("X"), stage.GetInt("Y"));
            if (cell == null) return;

            var from = Context.GetSlot<Troop>(stage.GetString("SourceSlot", "ActionTroop"));
            var fire = cell.fire;
            if (fire == null)
            {
                fire = new Fire { cell = cell, damage = scenario.Variables.baseFireDamage };
                scenario.Add(fire);
                fire.Init(scenario);
            }
            fire.srcCell = from?.cell;
            fire.intelligence = from?.Intelligence ?? stage.GetInt("Intelligence");
            fire.generation = 0;
            fire.counter = turns;
            if (!skipPresentation && fire.Render?.IsEffectVisible() == true) GameMedia.Instance.PlaySfx(86);
            GameEvent.OnFireAdd?.Invoke(null, fire);
            fire.Action();
        }

        void OpWeather(EventStage stage)
        {
            if (skipPresentation) return;
            string kind = stage.GetString("Kind");
            if (kind == "Clear")
            {
                ClearWeather();
                return;
            }
            if (kind != "Rain" && kind != "Snow" && kind != "Wind")
            {
                Log.Warning($"未知事件天气 {kind}");
                return;
            }
            if (weather == null) weather = EventWeatherGraphic.Create(Game.Instance.UIRoot);
            weather.Show(kind, stage.GetInt("Wind", 0), stage.GetInt("Intensity", 60));
        }

        void ClearWeather()
        {
            if (weather == null) return;
            weather.gameObject.SetActive(false);
            EventArtwork.Release(weather.gameObject);
            weather = null;
        }
    }
}
