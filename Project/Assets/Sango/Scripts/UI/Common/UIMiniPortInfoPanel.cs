using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

using Sango.Core; namespace Sango.UI
{
    public class UIMiniPortInfoPanel : UIMiniInfoPanel
    {
        private int delayOneFrame = 1;
        List<ObjectSortTitle> objectSortTitles = new List<ObjectSortTitle>()
        {
            CitySortFunction.SortByLeader.Copy().SetAlignment((int)TextAnchor.MiddleCenter),
            CitySortFunction.SortByGold.Copy().SetAlignment((int)TextAnchor.MiddleRight),
            CitySortFunction.SortByFood.Copy().SetAlignment((int)TextAnchor.MiddleRight),
            CitySortFunction.SortByDurability_DurabilityLimit.Copy().SetAlignment((int)TextAnchor.MiddleRight),
            CitySortFunction.SortByTroops.Copy().SetAlignment((int)TextAnchor.MiddleRight),
            CitySortFunction.SortByAllPersonCountInfo.Copy().SetAlignment((int)TextAnchor.MiddleRight),
        };

        public UIMiniPortInfoPanel Show(City c)
        {
            nameLabel.text = c.Name;
            SetCorps(c.BelongCorps);
            ResetPool();
            if (!FogIntel.CanSeeCityDetail(c))
            {
                AddInfo("情报", "迷雾中（需视野侦察）", (int)TextAnchor.MiddleCenter);
                AddInfo("特性", CityMiniPanelFeatureInfo.GetFeatureText(c), (int)TextAnchor.MiddleLeft);
                delayOneFrame = 1;
                return this;
            }
            List<ObjectSortTitle> SortTitles = new List<ObjectSortTitle>(objectSortTitles);
            CityMiniPanelFeatureInfo.Register();
            GameEvent.OnInitPortMiniPanel?.Invoke(c as Port, SortTitles);
            for (int i = 0; i < SortTitles.Count; i++)
            {
                ObjectSortTitle title = SortTitles[i];
                AddInfo(title.name, title.GetValueStr(c), title.alignment);
            }
            delayOneFrame = 1;
            return this;
        }
        void Update()
        {
            if (delayOneFrame > 0)
            {
                delayOneFrame--;
            }
            else if (delayOneFrame == 0)
            {
                delayOneFrame = -1;
                LayoutRebuilder.ForceRebuildLayoutImmediate(GetComponent<RectTransform>());
            }
        }
    }
}