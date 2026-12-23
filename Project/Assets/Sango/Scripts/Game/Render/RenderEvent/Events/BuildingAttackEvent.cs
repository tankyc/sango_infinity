using Sango.Core;
using UnityEngine;

namespace Sango.Render
{
    public class BuildingAttackEvent : RenderEventBase
    {
        public BuildingBase building;
        public Cell targetCell;
        private bool isAction = false;
        private float time = 0;
        const float AttackDuration = 1.2f;
        bool started;
        BuildingRender firing;

        public void Init(BuildingBase building, Cell targetCell)
        {
            this.building = building;
            this.targetCell = targetCell;
            this.isAction = false;
            this.time = 0;
            started = false;
            firing = null;
            IsDone = false;
        }
        public override void Enter(Scenario scenario)
        {
            isAction = false;
            time = 0;
            started = false;
        }

        public override void Exit(Scenario scenario)
        {
            EndShot(false);
        }

        public override bool IsVisible()
        {
            return building != null && building.Render != null
                && (building.Render.IsEffectVisible() || (targetCell != null
                    && FogIntel.GetCellVisibility(targetCell.x, targetCell.y) >= FogVisibility.Visible));
        }

        public override bool Update(Scenario scenario, float deltaTime)
        {
            if (IsDone) return true;
            if (!IsVisible() || Input.GetMouseButtonDown(0))
            {
                EndShot(false);
                Action();
                IsDone = true;
                return IsDone;
            }

            SampleShot();
            if (time > AttackDuration)
            {
                Action();
                IsDone = true;
                EndShot(true);
            }
            time += deltaTime;
            return IsDone;
        }

        // 瞄准、离弦和命中共用结算时钟，暂停和快进时不会另跑一个协程。
        void SampleShot()
        {
            try
            {
                if (!started)
                {
                    started = true;
                    if (building.Render is BuildingRender render)
                    {
                        if (!render.IsEffectVisible()) return;
                        firing = render;
                        if (render.SampleAttack(targetCell.Position, 0f)) return;
                        firing = null;
                    }
                    // 旧式城防只发射一次，包括 deltaTime 为零的首帧。
                    building.Render.CastArrow(targetCell.Position);
                    return;
                }

                if (firing == null || time <= 0) return;
                if (firing != building.Render || !firing.IsEffectVisible() ||
                    !firing.SampleAttack(targetCell.Position, Mathf.Clamp01(time / AttackDuration)))
                    EndShot(false);
            }
            catch (System.Exception e)
            {
                // RenderEvent 遇到异常会直接出队，不能让表现失败吞掉本次伤害。
                EndShot(false);
                Debug.LogException(e);
            }
        }

        void EndShot(bool impact)
        {
            if (firing == null) return;
            var render = firing;
            firing = null;
            try { render.EndAttack(impact); }
            catch (System.Exception e) { Debug.LogException(e); }
        }

        public void Action()
        {
            if (isAction) return;

            Troop troop = targetCell.troop;
            // 无主据点不攻击（IsEnemy 对 null 势力返回 true，这里必须显式拦），
            // 同时避免下面日志解引用 null 的 BelongForce。
            if (troop != null && building.BelongForce != null && building.IsEnemy(troop))
            {
                int dmg = Troop.CalculateSkillDamage(building, troop, building.GetAttack());
                troop.ChangeTroops(-dmg, building, 0);
                Sango.Log.Info($"{building.BelongForce.Name}的[{building.Name}] 对 {troop.Name} 造成 {dmg} 伤害:, 目标剩余兵力: {troop.GetTroopsNum()}");
                troop.Render?.UpdateRender();
            }
            isAction = true;
        }

    }
}
