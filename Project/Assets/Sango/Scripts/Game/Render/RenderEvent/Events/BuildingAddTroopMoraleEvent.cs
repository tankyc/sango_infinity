using Sango.Core;
using UnityEngine;

namespace Sango.Render
{
    /// <summary>
    /// 建筑回气演出：只负责特效，数值由 BuildingAddTroopMorale 在回合结束触发时立即结算。
    ///
    /// 【为什么不再由演出改气力】旧实现在 Update 里等 1.2 秒（或建筑不可见 / 点击）才调用
    /// ChangeMorale。一旦演出队列被别的演出挡住、特效路径加载失败抛异常，或者快速 AI 跳帧，
    /// 数值就永远不会落地，表现为"军乐台每回合回气没效果"。
    /// </summary>
    public class BuildingAddTroopMoraleEvent : RenderEventBase
    {
        public Building building;
        private float time = 0;
        private GameObject effect;
        private bool started;

        public void Init(Building building)
        {
            this.building = building;
            this.time = 0;
            started = false;
            IsDone = false;
        }

        public override void Enter(Scenario scenario)
        {
            time = 0;
            started = false;
        }

        public override void Exit(Scenario scenario)
        {
            if (effect != null)
            {
                PoolManager.Recycle(effect);
                effect = null;
            }
        }

        public override bool IsVisible()
        {
            return building != null && building.Render != null && building.Render.IsEffectVisible();
        }

        public override bool Update(Scenario scenario, float deltaTime)
        {
            if (!IsVisible())
            {
                IsDone = true;
                return IsDone;
            }

            if (!started)
            {
                started = true;
                if (building.BuildingType?.kind == (int)BuildingKindType.BandTower)
                {
                    (building.Render as BuildingRender)?.PlaySupport();
                    Sango.Core.San11.San11Sound.Play(110);
                }
                effect = building.Render.PlayEffect("Assets/Effect/Prefab/ef_denglu_ms_shenti.prefab");
            }
            if (time > 1.2f)
            {
                IsDone = true;
            }
            time += deltaTime;
            return IsDone;
        }
    }
}
