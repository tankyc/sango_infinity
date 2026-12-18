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

        public void Init(BuildingBase building, Cell targetCell)
        {
            this.building = building;
            this.targetCell = targetCell;
            this.isAction = false;
            this.time = 0;
            IsDone = false;
        }
        public override void Enter(Scenario scenario)
        {
            isAction = false;
            time = 0;
            if (IsVisible())
            {
                //troop.Render.SetSmokeShow(true);
            }
        }

        public override void Exit(Scenario scenario)
        {
            if (IsVisible())
            {
                //troop.Render.SetSmokeShow(false);
            }
        }

        public override bool IsVisible()
        {
            return building != null && building.Render != null
                && (building.Render.IsEffectVisible() || (targetCell != null
                    && FogIntel.GetCellVisibility(targetCell.x, targetCell.y) >= FogVisibility.Visible));
        }

        public override bool Update(Scenario scenario, float deltaTime)
        {
            if (!IsVisible() || Input.GetMouseButtonDown(0))
            {
                Action();
                IsDone = true;
                return IsDone;
            }

            if (time <= 0f)
            {
                building.Render.CastArrow(targetCell.Position);
            }
            if (time > 1.2f)
            {
                Action();
                IsDone = true;
            }
            time += deltaTime;
            return IsDone;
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
                troop.Render.UpdateRender();
            }
            isAction = true;
        }

    }
}
