using System.Text;
using UnityEngine;
using UnityEngine.UI;

using Sango.Core;
namespace Sango.UI
{
    public class UICityHeadbar : UIBuildingBaseHeadbar
    {
        public static bool showIndo = false;
        public Image state;
        public Image food;
        public Image bg;
        public Text number;
        public Text info;
        public UnityEngine.GameObject corpsNode;
        public Text corpsText;
        public Image corpsImg;
        public Image boder;
        public Image[] featrueImgs;

        /// <summary>
        /// 上一次写入的特性图标键。
        /// headbar 由对象池复用且 <see cref="UpdateState"/> 调用频繁，按 Id 判重后再写 <c>RawImage.texture</c>。
        /// </summary>
        readonly string[] lastFeatureIconKeys = new string[City.MaxDisplayFeatureCount];
        readonly int[] lastFeatureIconIds = new int[City.MaxDisplayFeatureCount];

        /// <summary>玩家自己边境城市的边框色 #FF5151（红）</summary>
        static readonly Color PlayerBorderColor = new Color32(0xFF, 0x51, 0x51, 0xFF);

        /// <summary>与玩家同盟 / 停战势力的城市边框色 #00E6FF（蓝）</summary>
        static readonly Color AllyBorderColor = new Color32(0x00, 0xE6, 0xFF, 0xFF);

        public override void UpdateState(BuildingBase building)
        {
            base.UpdateState(building);
            City city = (City)building;
            // 与玩家的同盟 / 停战标记：玩家自己的城不显示，判定基准与部队头顶一致
            UpdateAllianceState(state, building);
            food.enabled = false;

            // 战争迷雾：黑雾区（已探索但当前无视野）的城池只保留名称，隐藏兵力等数据。
            // fogHideDetail 由 FogSystem 通过 BuildingBaseRender.SetFogDetailHidden 写入。
            if (number != null)
            {
                number.enabled = !fogHideDetail;
                if (!fogHideDetail)
                    number.text = city.troops.ToString();
            }
            if (info != null)
                info.enabled = !fogHideDetail && showIndo;
            if (!fogHideDetail)
            {
                string cityInfo = $"(人:{city.allPersons.Count}闲:{city.freePersons.Count})俘虏:{city.captiveList.Count},建:{city.GetInteriorCellUsedCount()}/{city.InteriorCellCount}\n[商:{city.commerce},农:{city.agriculture}治:{city.security},训:{city.morale}]\n<金:{city.gold}+{city.totalGainGold}><粮:{city.food}+{city.totalGainFood}>\n枪:{city.itemStore.GetNumber(2)},刀:{city.itemStore.GetNumber(3)}驽:{city.itemStore.GetNumber(4)},马:{city.itemStore.GetNumber(5)}\n船:{city.itemStore.GetNumber(9)},冲车:{city.itemStore.GetNumber(7)}井阑:{city.itemStore.GetNumber(8)}";
                if (city.IsBorderCity)
                    cityInfo = $"*{cityInfo}";
                info.text = cityInfo;
            }

            bg.enabled = building.BelongForce != null;
            // 边框：玩家自己的边境城（红） / 同盟·停战势力的城池（蓝）
            UpdateBorder(city);

            if (building.BelongForce != null)
            {
                bg.color = building.BelongForce.Color;
            }

            // 军团编号与特性图标同属"数据面板"，黑雾区一并隐藏，仅留名称与势力色边框。
            Corps corps = building.BelongCorps;
            if (!fogHideDetail && corps != null && corps.IsPlayer && corps.Index > 1)
            {
                corpsNode.SetActive(true);
                corpsImg.color = building.BelongCorps.Color;
                corpsText.text = building.BelongCorps.Index.ToString();
            }
            else
            {
                corpsNode.SetActive(false);
            }

            if (fogHideDetail)
                HideFeatureIcons();
            else
                UpdateFeatureIcons(city);
        }

        /// <summary>
        /// 刷新城市特性图标（<see cref="featrueImgs"/>）。
        ///
        /// 【显示口径】只展示城市自己配置的特性（<see cref="City.GetDisplayFeature"/>），
        /// 关 / 港同样展示自身特性，即使收益已转发给所属城市。
        /// 最多展示 <see cref="City.MaxDisplayFeatureCount"/> 个；数组里多余的图标位一律隐藏。
        /// </summary>
        /// <param name="city">当前头顶条对应的城 / 关 / 港</param>
        void UpdateFeatureIcons(City city)
        {
            if (featrueImgs == null)
                return;

            int count = city != null ? city.DisplayFeatureCount : 0;
            for (int i = 0; i < featrueImgs.Length; i++)
            {
                Image img = featrueImgs[i];
                if (img == null)
                    continue;

                bool show = i < count && i < City.MaxDisplayFeatureCount;
                UnityEngine.GameObject iconObject = img.gameObject;
                if (iconObject.activeSelf != show)
                    iconObject.SetActive(show);

                if (i >= lastFeatureIconKeys.Length)
                    continue;

                if (!show)
                {
                    // 池化复用后必须清掉旧键，否则下一次显示同一特色时会跳过贴图写入
                    lastFeatureIconKeys[i] = null;
                    lastFeatureIconIds[i] = 0;
                    continue;
                }

                BuildingFeature feature = city.GetDisplayFeature(i);
                if (feature == null)
                {
                    // 配置里残留空项时也按“没有特色”处理，避免把上一次的图标留在屏幕上
                    iconObject.SetActive(false);
                    lastFeatureIconKeys[i] = null;
                    lastFeatureIconIds[i] = 0;
                    continue;
                }

                // 最终贴图由 (icon, Id) 共同决定（icon 取不到时回退 Id 文件名），判重必须两项都比。
                // 先做无分配判重：稳态刷新不调用 ToString，避免高频 UpdateState 产生临时字符串。
                bool useIdKey = string.IsNullOrEmpty(feature.icon);
                if (lastFeatureIconIds[i] == feature.Id
                    && (useIdKey ? lastFeatureIconKeys[i] != null : lastFeatureIconKeys[i] == feature.icon))
                    continue;

                string iconKey = useIdKey ? feature.Id.ToString("00") : feature.icon;
                lastFeatureIconKeys[i] = iconKey;
                lastFeatureIconIds[i] = feature.Id;
                img.sprite = GameRenderHelper.LoadBuildingFeatureSprite(iconKey, feature.Id);
            }
        }

        /// <summary>
        /// 黑雾区隐藏全部特性图标，并清掉判重键以便重新进入视野后能正确重建。
        /// </summary>
        void HideFeatureIcons()
        {
            if (featrueImgs == null)
                return;
            for (int i = 0; i < featrueImgs.Length; i++)
            {
                Image img = featrueImgs[i];
                if (img != null && img.gameObject.activeSelf)
                    img.gameObject.SetActive(false);
            }
            System.Array.Clear(lastFeatureIconKeys, 0, lastFeatureIconKeys.Length);
            System.Array.Clear(lastFeatureIconIds, 0, lastFeatureIconIds.Length);
        }

        /// <summary>
        /// 刷新城池边框（<see cref="boder"/>）。
        ///
        /// 【口径】
        ///   · 玩家自己的边境城市 → #FF5151（红框）；
        ///   · 与玩家同盟 / 停战势力的城市 → #00E6FF（蓝框）；
        ///   · 其余势力（敌对 / 中立）以及玩家的非边境城市 → 不显示。
        ///
        /// 玩家判定基准用 <see cref="Force.IsPlayer"/>，与头顶盟约标记
        /// （<see cref="UIBuildingBaseHeadbar.UpdateAllianceState"/>）同一口径 ——
        /// 不能用 CurRunForce：AI 回合里它指向 AI，会把 AI 之间的盟约也画出来。
        /// </summary>
        /// <param name="city">当前头顶条对应的城池</param>
        void UpdateBorder(City city)
        {
            if (boder == null)
                return;

            Force force = city.BelongForce;
            bool isPlayer = force != null && force.IsPlayer;

            // 玩家：只框边境城市（原行为，颜色改为红）
            bool showPlayerBorder = isPlayer && city.IsCity() && city.IsBorderCity;

            // 同盟 / 停战势力：城池全部框出（不要求是边境）
            bool showAllyBorder = !isPlayer && force != null && city.IsCity()
                                  && FindAllianceWithAnyPlayer(force) != null;

            bool show = showPlayerBorder || showAllyBorder;
            if (boder.enabled != show)
                boder.enabled = show;

            if (!show)
                return;

            Color target = showPlayerBorder ? PlayerBorderColor : AllyBorderColor;
            // Image.color 赋值会标脏画布，值没变就不写
            if (boder.color != target)
                boder.color = target;
        }

        public void OnEnable()
        {
            GameEvent.OnCityHeadbarShowInfoChange += OnCityHeadbarShowInfoChange;
        }
        public void OnDisable()
        {
            GameEvent.OnCityHeadbarShowInfoChange -= OnCityHeadbarShowInfoChange;
        }

        void OnCityHeadbarShowInfoChange()
        {
            // 黑雾区只保留城名：即使外部切换了“显示内政信息”，也不能把详情重新打开。
            if (info != null)
                info.enabled = showIndo && !fogHideDetail;
        }
    }
}
