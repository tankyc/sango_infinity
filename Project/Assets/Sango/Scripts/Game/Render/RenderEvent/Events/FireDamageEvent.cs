using Sango.Core;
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

        public void Init(Fire fire, int damage, Troop targetTroop, BuildingBase targetBuilding, float actTime = 0.1f)
        {
            this.fire = fire;
            this.damage = damage;
            this.targetTroop = targetTroop;
            this.targetBuilding = targetBuilding;
            this.actTime = actTime;
            this.time = 0;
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
                targetBuilding.ChangeDurability(-damage, fire);

                // 【类型严检】IsCityBase() 是按 BuildingType 的 kind 数据判的，
                // 普通 Building 完全可能挂着"城 / 关 / 港"的 kind —— 此时硬转会抛
                // InvalidCastException。这里必须用 as 翻译一次再判空。
                City city = targetBuilding as City;
                if (city != null)
                {
                    int dmg = GameRandom.Random(fire.damage + fire.intelligence * 2, 0.2f);
                    city.ChangeTroops(-dmg, fire);
                }
            }
        }

        public override void Exit(Scenario scenario)
        {

        }

        public override bool IsVisible()
        {
            if (targetTroop != null && targetTroop.IsAlive)
                return targetTroop.Render != null && targetTroop.Render.IsEffectVisible();

            if (targetBuilding != null && targetBuilding.IsAlive)
                return targetBuilding.Render != null && targetBuilding.Render.IsEffectVisible();

            return false;
        }

        public override bool Update(Scenario scenario, float deltaTime)
        {
            if (!IsVisible() || Input.GetMouseButtonDown(0))
            {
                IsDone = true;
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
