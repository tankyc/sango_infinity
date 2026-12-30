using Sango.Core;
using Sango.Core.San11;
using UnityEngine;


namespace Sango.Render
{
    public class FireDamageEvent : RenderEventBase
    {
        public Fire fire;
        public int damage;
        public Troop targetTroop;
        public BuildingBase targetBuilding;
        public float actTime = 0.1f;
        private float time = 0;

        bool schemeIgnition;
        Troop presenter;
        Cell originalCell;
        Cell ignitionCell;
        int garrisonDamageBase;
        bool wasAlive;
        [System.ThreadStatic] static FireDamageEvent activeHit;
        Vector3 point;
        float destructionDuration;

        // OnHit receives the fire as damage source. Only the synchronous hit on
        // this facility may borrow the igniting officer for the trap cut-in.
        internal static Troop IgnitionPresenter(SangoObject source, BuildingBase facility) =>
            activeHit != null && source is Fire && ReferenceEquals(source, activeHit.fire) &&
            ReferenceEquals(facility, activeHit.targetBuilding) ? activeHit.presenter : null;

        // 同一格可在伤害出队前再次点燃。原来源为空时也要保留，不能回退到后来那次点火。
        internal static Cell IgnitionSource(Fire fire, Cell trapCell) =>
            activeHit != null && ReferenceEquals(activeHit.fire, fire) &&
            ReferenceEquals(activeHit.originalCell, trapCell) ? activeHit.ignitionCell : fire.srcCell;

        public void Init(Fire fire, int damage, Troop targetTroop, BuildingBase targetBuilding, float actTime = 0.1f,
            SkillInstance ignition = null)
        {
            this.fire = fire;
            this.damage = System.Math.Max(0, damage);
            this.targetTroop = targetTroop;
            this.targetBuilding = targetBuilding;
            originalCell = targetBuilding?.CenterCell;
            ignitionCell = targetBuilding is Building ? fire?.srcCell : null;
            // 只冻结基数，随机数仍在命中时取，保持战役的随机数顺序。
            garrisonDamageBase = targetBuilding is City && fire != null
                ? Fire.LimitDamage(fire.damage + fire.intelligence * 2L) : 0;
            wasAlive = targetBuilding?.IsAlive == true;
            this.actTime = actTime;
            this.time = 0;
            destructionDuration = 0;
            schemeIgnition = ignition != null && ignition.timeline == null && TroopSchemePresentation.Supports(ignition.skill) &&
                (StrategyType)ignition.skill.strategyType is StrategyType.Fire or StrategyType.Rakurai;
            presenter = schemeIgnition ? ignition.master : null;
            IsDone = false;
        }
        public override void Enter(Scenario scenario)
        {
            time = 0;
            if (targetTroop != null)
            {
                targetTroop.ChangeTroops(-damage, fire, 0);
            }
            else if (targetBuilding != null)
            {
                // An earlier hit in this area may have detonated the facility.
                if (targetBuilding is Building && wasAlive &&
                    (!targetBuilding.IsAlive || targetBuilding.CenterCell != originalCell))
                {
                    (fire?.Render as FireRender)?.Reveal(this);
                    IsDone = true;
                    return;
                }
                // Fire.Action queues this hit after the spell's settlement
                // callback. Capture the location before the facility is cleared.
                bool show = schemeIgnition && targetBuilding is Building facility &&
                    facility.IsAlive && facility.CenterCell != null && !facility.IsCityBase() &&
                    !BuildingTrapEffect.CanTrigger(facility) && facility.Render?.IsEffectVisible() == true;
                if (show) point = targetBuilding.CenterCell.Position;
                bool destroyed;
                var previousHit = activeHit;
                activeHit = this;
                try { destroyed = targetBuilding.ChangeDurability(-damage, fire); }
                finally
                {
                    activeHit = previousHit;
                    (fire?.Render as FireRender)?.Reveal(this);
                }
                if (destroyed && show)
                {
                    destructionDuration = SchemeEffects.Shared.Duration(92);
                    San11Sound.Play(59);
                }

                // 【类型严检】IsCityBase() 是按 BuildingType 的 kind 数据判的，
                // 普通 Building 完全可能挂着"城 / 关 / 港"的 kind —— 此时硬转会抛
                // InvalidCastException。这里必须用 as 翻译一次再判空。
                City city = targetBuilding as City;
                if (city != null)
                {
                    int dmg = GameRandom.Random(garrisonDamageBase, 0.2f);
                    city.ChangeTroops(-dmg, fire);
                }
            }
        }

        public override void Exit(Scenario scenario)
        {

        }

        public override bool IsVisible()
        {
            if (destructionDuration > 0) return FogIntel.IsWorldPosVisible(point);
            if (targetTroop != null && targetTroop.IsAlive)
                return targetTroop.Render != null && targetTroop.Render.IsEffectVisible();

            if (targetBuilding != null && targetBuilding.IsAlive)
                return targetBuilding.Render != null && targetBuilding.Render.IsEffectVisible();

            return false;
        }

        public override bool Update(Scenario scenario, float deltaTime)
        {
            if (IsDone || !IsVisible() || Input.GetMouseButtonDown(0))
            {
                IsDone = true;
                return IsDone;
            }

            if (destructionDuration > 0)
            {
                var camera = Camera.main;
                if (camera)
                {
                    var fx = SchemeEffects.Shared;
                    fx.Draw(92, time, point, (scenario?.Map?.GridSize ?? 20f) / 20f, camera, 0);
                    fx.Flush(camera, 0);
                }
                time += deltaTime;
                IsDone = time >= destructionDuration;
                return IsDone;
            }

            time += deltaTime;

            if (time < actTime)
                return false;

            //if (targetTroop != null)
            //{
            //    targetTroop.Render.ShowInfo(damage, (int)InfoTyoe.Troop);
            //}

            //if (targetBuilding != null)
            //{
            //    targetBuilding.Render.ShowInfo(damage, (int)InfoTyoe.Durability);
            //}

            IsDone = true;
            return IsDone;
        }
    }
}
