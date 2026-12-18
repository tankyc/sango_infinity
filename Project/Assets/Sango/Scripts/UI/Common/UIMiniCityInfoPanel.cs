using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

using Sango.Core; namespace Sango.UI
{
    public class UIMiniCityInfoPanel : UIMiniInfoPanel
    {
        public Image icon;
        private int delayOneFrame = 1;
        List<ObjectSortTitle> objectSortTitles = new List<ObjectSortTitle>()
        {
            CitySortFunction.SortByLeader.Copy().SetAlignment((int)TextAnchor.MiddleCenter),
            CitySortFunction.SortByGold.Copy().SetAlignment((int)TextAnchor.MiddleRight),
            CitySortFunction.SortByFood.Copy().SetAlignment((int)TextAnchor.MiddleRight),
            CitySortFunction.SortBySecurity_SecurityLimit.Copy().SetAlignment((int)TextAnchor.MiddleRight),
            CitySortFunction.SortByDurability_DurabilityLimit.Copy().SetAlignment((int)TextAnchor.MiddleRight),
            CitySortFunction.SortByTroops.Copy().SetAlignment((int)TextAnchor.MiddleRight),
            CitySortFunction.SortByMorale.Copy().SetAlignment((int)TextAnchor.MiddleRight),
            CitySortFunction.SortByAllPersonCountInfo.Copy().SetAlignment((int)TextAnchor.MiddleRight),
        };

        public UIMiniCityInfoPanel Show(City c)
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
            GameEvent.OnInitCityMiniPanel?.Invoke(c, SortTitles);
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

    /// <summary>
    /// 城 / 关 / 港 mini 面板的“特性”展示。
    ///
    /// 【为什么挂在 GameEvent 上】三个面板各自维护默认列，通过
    /// <c>OnInitCityMiniPanel</c> / <c>OnInitPortMiniPanel</c> / <c>OnInitGateMiniPanel</c>
    /// 追加同一条特性列，既能复用现有扩展点，又不需要改三个面板的排序列定义。
    /// 多个面板实例重复调用 <see cref="Register"/> 只会订阅一次。
    /// </summary>
    public static class CityMiniPanelFeatureInfo
    {
        static bool registered;

        /// <summary>共用的特性列：名称合并到一行，没有特性时显示“无”。</summary>
        static readonly CitySortFunction.SortTitle FeatureTitle = new CitySortFunction.SortTitle()
        {
            name = "特性",
            width = 8.00f,
            valueStrGetCall = GetFeatureText,
            // 排序时只比较特色数量，避免在比较器里反复构造合并字符串
            valueSortFunc = (a, b) => (a != null ? a.DisplayFeatureCount : 0)
                .CompareTo(b != null ? b.DisplayFeatureCount : 0),
        };

        /// <summary>订阅三个据点 mini 面板的初始化事件（幂等）。</summary>
        public static void Register()
        {
            if (registered)
                return;

            registered = true;
            GameEvent.OnInitCityMiniPanel -= OnInit;
            GameEvent.OnInitCityMiniPanel += OnInit;
            GameEvent.OnInitPortMiniPanel -= OnInit;
            GameEvent.OnInitPortMiniPanel += OnInit;
            GameEvent.OnInitGateMiniPanel -= OnInit;
            GameEvent.OnInitGateMiniPanel += OnInit;
        }

        /// <summary>
        /// 三个面板共用的事件回调：把特性列追加到本次展示的列集合末尾。
        /// </summary>
        /// <param name="city">当前展示的城 / 关 / 港</param>
        /// <param name="titles">本次展示使用的列集合</param>
        static void OnInit(City city, List<ObjectSortTitle> titles)
        {
            if (city == null || titles == null)
                return;
            titles.Add(FeatureTitle);
        }

        /// <summary>
        /// 把据点自己的特性名合并成一段文本（最多 <see cref="City.MaxDisplayFeatureCount"/> 个）。
        /// 没有任何有效特性时显示“无”；缺失数据不会让面板抛异常。
        /// 城池信息面板（<see cref="UICityInfoPanel"/>）复用同一口径。
        /// </summary>
        /// <param name="city">当前展示的城 / 关 / 港</param>
        /// <returns>合并后的特性文本</returns>
        public static string GetFeatureText(City city)
        {
            if (city == null)
                return "无";

            int count = city.DisplayFeatureCount;
            if (count <= 0)
                return "无";

            StringBuilder builder = new StringBuilder();
            int added = 0;
            for (int i = 0; i < count; i++)
            {
                BuildingFeature feature = city.GetDisplayFeature(i);
                if (feature == null)
                    continue;

                if (added > 0)
                    builder.Append('、');
                builder.Append(feature.Name);
                added++;
            }

            return added > 0 ? builder.ToString() : "无";
        }
    }
}