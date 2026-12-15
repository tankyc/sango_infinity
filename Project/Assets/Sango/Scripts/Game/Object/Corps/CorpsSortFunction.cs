using Sango.Core.Player;
using System.Collections.Generic;
using System.Text;
using Unity.VisualScripting;

namespace Sango.Core
{

    public enum CorpsSortGroupType : int
    {
        //自定义,功能独有
        Custom = 0,
        //状态
        State,
        //战力
        FightPower,
        //兵装
        Item,
        //资金
        Gold,
        //兵粮
        Food,
        //灾害
        Disaster,

        Max
    }

    public class CorpsSortFunction : Singleton<CorpsSortFunction>
    {
        public delegate string CorpsValueStrGet(Corps corps);
        public delegate int CorpsValueGet(Corps corps);
        public delegate int CorpsSortFunc(Corps corps1, Corps corps2);

        /// <summary>
        /// 获取Corps对象属性值的object类型代理
        /// </summary>
        /// <param name="corps">军团对象</param>
        /// <returns>属性值</returns>
        public delegate object CorpsValueObjGet(Corps corps);

        /// <summary>
        /// 设置Corps对象属性值的代理
        /// </summary>
        /// <param name="corps">军团对象</param>
        /// <param name="value">新的属性值</param>
        public delegate void CorpsValueObjSet(Corps corps, object value);

        public Corps CurCorps;

        public class SortTitle : ObjectSortTitle
        {
            public CorpsValueStrGet valueStrGetCall;
            public CorpsSortFunc valueSortFunc;
            public CorpsValueObjGet valueObjGet;
            public CorpsValueObjSet valueObjSet;

            public override object GetValue(SangoObject obj)
            {
                return valueObjGet?.Invoke((Corps)obj);
            }

            public override void SetValue(SangoObject obj, object value)
            {
                valueObjSet?.Invoke((Corps)obj, value);
            }

            public override string GetValueStr(SangoObject obj)
            {
                return valueStrGetCall.Invoke((Corps)obj);
            }

            public override int Sort(SangoObject a, SangoObject b)
            {
                return valueSortFunc.Invoke((Corps)a, (Corps)b);
            }

            public SortTitle Copy()
            {
                return new SortTitle
                {
                    name = name,
                    alignment = alignment,
                    width = width,
                    isNameColumn = isNameColumn,
                    nameExtraChars = nameExtraChars,
                    valueStrGetCall = valueStrGetCall,
                    valueSortFunc = valueSortFunc,
                    valueObjGet = valueObjGet,
                    valueObjSet = valueObjSet,
                    editType = editType,
                    dataSetType = dataSetType,
                    minValue = minValue,
                    maxValue = maxValue,
                    customData = customData,
                };
            }
        }

        /// <summary>
        /// 生成"军团列表"各分类表卡（分页）的列定义。
        ///
        /// <para>
        /// 【第 0 列固定为军团名】列表控件把第 0 列当作行名显示（UIObjectDisplay.UpdateSortContent 的 i==0 分支），
        /// 所以每个分类都必须以 <see cref="SortByName"/> 开头。
        /// </para>
        /// <para>
        /// 【实时聚合】分类里的都市/武将/士兵/资金/兵粮列统一按 <see cref="Scenario.citySet"/> 现场汇总该军团名下都市，
        /// 不读 Corps.cityCount / personCount / gold / troop / food 这些回合缓存，避免"刚换城/刚调人后列表数字不动"。
        /// 聚合口径与 Corps.PrepareCityInfo 一致（只统计 IsCity() 的都市，不含港关）。
        /// </para>
        /// <para>
        /// 【分类口径】
        /// 状态：都督、势力、方针、方针目标、都市数、武将数；
        /// 战力：城市战力合计、士兵、兵力上限、都市数、武将数；
        /// 兵装：按剧本道具类型逐库类汇总军团各城库存；
        /// 资金：资金、上限、收入、支出、结余；
        /// 兵粮：兵粮、上限、收入、支出、结余；
        /// 灾害：火场、受灾城、灾害城、平均治安、平均耐久。
        /// </para>
        /// </summary>
        /// <param name="CorpsSortTileGroupType">分类（表卡类型）</param>
        /// <param name="titleList">输出：该分类的列定义列表</param>
        public void GetSortTitleGroup(CorpsSortGroupType CorpsSortTileGroupType, List<ObjectSortTitle> titleList)
        {
            switch (CorpsSortTileGroupType)
            {
                case CorpsSortGroupType.State:
                    {
                        titleList.Add(SortByName);
                        titleList.Add(SortByLeader);
                        titleList.Add(SortByBelongForce);
                        titleList.Add(SortByAppoint);
                        titleList.Add(SortByAppointTarget);
                        titleList.Add(SortByLiveCityCount);
                        titleList.Add(SortByLivePersonCount);
                        break;
                    }
                case CorpsSortGroupType.FightPower:
                    {
                        titleList.Add(SortByName);
                        titleList.Add(SortByFightPower);
                        titleList.Add(SortByTroopTotal);
                        titleList.Add(SortByTroopsLimit);
                        titleList.Add(SortByLiveCityCount);
                        titleList.Add(SortByLivePersonCount);
                        break;
                    }
                case CorpsSortGroupType.Item:
                    {
                        titleList.Add(SortByName);
                        // 兵装按剧本道具类型逐库类汇总（与 ForceSortFunction / CitySortFunction 同一套口径）
                        foreach (SortTitle itemTitle in CreateItemStoreColumns())
                            titleList.Add(itemTitle);
                        break;
                    }
                case CorpsSortGroupType.Gold:
                    {
                        titleList.Add(SortByName);
                        titleList.Add(SortByLiveGold);
                        titleList.Add(SortByGoldLimit);
                        titleList.Add(SortByGoldGain);
                        titleList.Add(SortByGoldCost);
                        titleList.Add(SortByGoldBalance);
                        break;
                    }
                case CorpsSortGroupType.Food:
                    {
                        titleList.Add(SortByName);
                        titleList.Add(SortByLiveFood);
                        titleList.Add(SortByFoodLimit);
                        titleList.Add(SortByFoodGain);
                        titleList.Add(SortByFoodCost);
                        titleList.Add(SortByFoodBalance);
                        break;
                    }
                case CorpsSortGroupType.Disaster:
                    {
                        titleList.Add(SortByName);
                        titleList.Add(SortByFireCount);
                        titleList.Add(SortByBurningCityCount);
                        titleList.Add(SortByDisasterCityCount);
                        titleList.Add(SortByAverageSecurity);
                        titleList.Add(SortByAverageDurability);
                        break;
                    }
            }
        }

        public string GetSortTitleGroupName(CorpsSortGroupType CorpsSortTileGroupType)
        {
            switch (CorpsSortTileGroupType)
            {
                case CorpsSortGroupType.State: return "状态";
                case CorpsSortGroupType.FightPower: return "战力";
                case CorpsSortGroupType.Item: return "兵装";
                case CorpsSortGroupType.Gold: return "资金";
                case CorpsSortGroupType.Food: return "兵粮";
                case CorpsSortGroupType.Disaster: return "灾害";
            }

            return "";
        }

        public static SortTitle SortById = new SortTitle()
        {
            name = "编号",
            width = 2.5f,
            valueStrGetCall = x => x.Id.ToString(),
            valueSortFunc = (a, b) => a.Id.CompareTo(b.Id),
            valueObjGet = x => x.Id,
            valueObjSet = (x, v) => x.Id = (int)v,
        };

        public static SortTitle SortByName = new SortTitle()
        {
            // 名字列：宽度按剧本参数"名字最大支持字数"计算(1.05×字数)；
            // 军团名现显示为"编号.君主名"，额外预留 4 字作为富文本标签/长君主名的宽度余量（沿用旧值，避免列宽突变）
            isNameColumn = true,
            nameExtraChars = 4,
            name = "名字",
            width = 7.00f,
            valueStrGetCall = x => x.ForceNumberName,
            // 名称现在带军团颜色标签（<color=#RRGGBB>编号.君主名</color>），
            // 直接比较整串会先按颜色十六进制排序，看起来像乱序；改为按"编号→君主名"排序
            valueSortFunc = (a, b) =>
            {
                int byNumber = a.number.CompareTo(b.number);
                if (byNumber != 0) return byNumber;
                return string.Compare(
                    a.BelongForce?.mGovernor?.Name ?? a.BelongForce?.Name ?? "",
                    b.BelongForce?.mGovernor?.Name ?? b.BelongForce?.Name ?? "",
                    System.StringComparison.Ordinal);
            },
            valueObjGet = x => x.ForceNumberName,
        };

        /// <summary>
        /// 军团番号排序标题（显示并修改军团编号number）
        /// 军团编号范围为1~50,与Corps.numberTxt/Corps.colors支持上限保持一致
        /// </summary>
        public static SortTitle SortByNumber = new SortTitle()
        {
            name = "军团",
            width = 5.00f,
            valueStrGetCall = x => x.ColorName,
            valueSortFunc = (a, b) => a.number.CompareTo(b.number),
            valueObjGet = x => x.number,
            valueObjSet = (x, v) => x.number = (int)v,
            editType = DataEditType.IntCalculator,
            minValue = 1,
            maxValue = 50,
        };

        public static SortTitle SortByLeader = new SortTitle()
        {
            isNameColumn = true,        // 名字列：显示都督名，宽度按剧本参数"名字最大支持字数"计算(1.05×字数)
            name = "都督",
            width = 2.80f,
            valueStrGetCall = x => x.mComander?.Name ?? "---",
            valueSortFunc = (a, b) => SangoObject.Compare(a.mComander, b.mComander),
            valueObjGet = x => x.mComander,
            valueObjSet = (x, v) => x.mComander = (Person)v,
            editType = DataEditType.Object,
            dataSetType = DataSetType.Person,
        };

        /// <summary>
        /// 军团委任方针下拉选项(与Corps.AppointType枚举语义一一对应:0无方针/1攻略势力/2攻略都市/3委任)
        /// </summary>
        static readonly List<DataEditOption> CorpsAppointOptions = new List<DataEditOption>
        {
            new DataEditOption("无方针", (int)Corps.AppointType.None),
            new DataEditOption("攻略势力", (int)Corps.AppointType.DestroyForce),
            new DataEditOption("攻略都市", (int)Corps.AppointType.OccupyCity),
            new DataEditOption("委任", (int)Corps.AppointType.Auto),
        };

        /// <summary>
        /// 委任方针排序标题（显示并修改军团委任方针appoint）
        /// appoint取值对应Corps.AppointType:None=0无方针/DestroyForce=1攻略势力/OccupyCity=2攻略都市/Auto=3委任
        /// </summary>
        public static SortTitle SortByAppoint = new SortTitle()
        {
            name = "方针",
            width = 4.00f,
            valueStrGetCall = GetAppointName,
            valueSortFunc = (a, b) => a.appoint.CompareTo(b.appoint),
            valueObjGet = x => x.appoint,
            valueObjSet = (x, v) => x.appoint = (int)v,
            editType = DataEditType.IntDropdown,
            dataSetType = DataSetType.Custom,
            customData = CorpsAppointOptions,
        };

        /// <summary>
        /// 方针目标排序标题（攻略势力显示势力名,攻略都市显示城池名,只读展示）
        /// 方针目标类型随appoint变化(攻略势力为势力ID/攻占城池为城池ID),无法用固定下拉数据集表达,
        /// 需要修改目标时请先通过方针列切换方针,再在军团方针窗口(UICorpsSetting)中选择目标
        /// </summary>
        public static SortTitle SortByAppointTarget = new SortTitle()
        {
            name = "方针目标",
            width = 6.00f,
            valueStrGetCall = GetAppointTargetName,
            valueSortFunc = (a, b) => SangoObject.Compare(GetAppointTargetObj(a), GetAppointTargetObj(b)),
            valueObjGet = GetAppointTargetObj,
            valueObjSet = null,
        };

        // ==================== 排序标题辅助方法 ====================

        /// <summary>
        /// 获取军团委任方针显示文本(与Corps.AppointType语义一致)
        /// </summary>
        /// <param name="corps">军团对象</param>
        /// <returns>方针文本</returns>
        static string GetAppointName(Corps corps)
        {
            switch (corps.appoint)
            {
                case (int)Corps.AppointType.DestroyForce: return "攻略势力";
                case (int)Corps.AppointType.OccupyCity: return "攻略都市";
                case (int)Corps.AppointType.Auto: return "委任";
                default: return "无方针";
            }
        }

        /// <summary>
        /// 获取军团方针目标对象(攻略势力为势力对象,攻略都市为城池对象,其余方针返回null)
        /// </summary>
        /// <param name="corps">军团对象</param>
        /// <returns>目标对象,无目标时返回null</returns>
        static SangoObject GetAppointTargetObj(Corps corps)
        {
            if (corps == null || corps.appoint_target <= 0) return null;
            Scenario scenario = Scenario.Cur;
            if (scenario == null) return null;
            switch (corps.appoint)
            {
                case (int)Corps.AppointType.DestroyForce:
                    return scenario.forceSet.Get(corps.appoint_target);
                case (int)Corps.AppointType.OccupyCity:
                    return scenario.citySet.Get(corps.appoint_target);
                default:
                    return null;
            }
        }

        /// <summary>
        /// 获取军团方针目标显示文本(攻略势力显示势力名,攻略都市显示城池名)
        /// 无方针或目标ID未指定时显示"—",指定了ID但取不到对象(如目标势力已消亡)时显示"未指定"
        /// </summary>
        /// <param name="corps">军团对象</param>
        /// <returns>目标显示文本</returns>
        static string GetAppointTargetName(Corps corps)
        {
            SangoObject target = GetAppointTargetObj(corps);
            if (target != null) return target.Name;
            if (corps == null || corps.appoint_target <= 0) return "—";
            return "未指定";
        }

        public static SortTitle SortByBelongForce = new SortTitle()
        {
            isNameColumn = true,        // 名字列：显示势力名，宽度按剧本参数"名字最大支持字数"计算(1.05×字数)
            name = "势力",
            width = 4.20f,
            valueStrGetCall = x => x.BelongForce?.Name ?? "",
            valueSortFunc = (a, b) => SangoObject.Compare(a.BelongForce, b.BelongForce),
            valueObjGet = x => x.BelongForce,
            valueObjSet = (x, v) => x.BelongForce = (Force)v,
            editType = DataEditType.IntDropdown,
            dataSetType = DataSetType.Force,
        };

        public static SortTitle SortByCityCount = new SortTitle()
        {
            name = "都市",
            width = 2.00f,
            valueStrGetCall = x => x.cityCount.ToString(),
            valueSortFunc = (a, b) => a.cityCount.CompareTo(b.cityCount),
            valueObjGet = x => x.cityCount,
            valueObjSet = null,
        };

        public static SortTitle SortByPersonCount = new SortTitle()
        {
            name = "武将",
            width = 2.00f,
            valueStrGetCall = x => x.personCount.ToString(),
            valueSortFunc = (a, b) => a.personCount.CompareTo(b.personCount),
            valueObjGet = x => x.personCount,
            valueObjSet = null,
        };

        public static SortTitle SortByGold = new SortTitle()
        {
            name = "资金",
            width = 4.00f,
            valueStrGetCall = x => x.gold.ToString(),
            valueSortFunc = (a, b) => a.gold.CompareTo(b.gold),
            valueObjGet = x => x.gold,
            valueObjSet = (x, v) => x.gold = (int)v,
            editType = DataEditType.IntCalculator,
            minValue = 0,
        };

        public static SortTitle SortByFood = new SortTitle()
        {
            name = "粮食",
            width = 4.00f,
            valueStrGetCall = x => x.food.ToString(),
            valueSortFunc = (a, b) => a.food.CompareTo(b.food),
            valueObjGet = x => x.food,
            valueObjSet = (x, v) => x.food = (int)v,
            editType = DataEditType.IntCalculator,
            minValue = 0,
        };

        public static SortTitle SortByTroop = new SortTitle()
        {
            name = "士兵",
            width = 4.00f,
            valueStrGetCall = x => x.troops.ToString(),
            valueSortFunc = (a, b) => a.troops.CompareTo(b.troops),
            valueObjGet = x => x.troops,
            valueObjSet = (x, v) => x.troops = (int)v,
            editType = DataEditType.IntCalculator,
            minValue = 0,
        };

        // ==================== 分类表卡新增展示列（实时聚合） ====================

        /// <summary>
        /// 军团都市数量排序标题（实时统计军团名下存活的都市数，只统计 IsCity()，不含港关）。
        /// </summary>
        public static SortTitle SortByLiveCityCount = new SortTitle()
        {
            name = "都市",
            width = 2.00f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => CountCorpsCity(x).ToString(),
            valueSortFunc = (a, b) => CountCorpsCity(a).CompareTo(CountCorpsCity(b)),
            valueObjGet = x => CountCorpsCity(x),
            valueObjSet = null,
        };

        /// <summary>
        /// 军团武将数量排序标题（实时汇总军团名下各都市的 allPersons 数量，只展示）。
        /// </summary>
        public static SortTitle SortByLivePersonCount = new SortTitle()
        {
            name = "武将",
            width = 2.00f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => SumCorpsCityValue(x, city => city.allPersons != null ? city.allPersons.Count : 0).ToString(),
            valueSortFunc = (a, b) => SumCorpsCityValue(a, city => city.allPersons != null ? city.allPersons.Count : 0)
                .CompareTo(SumCorpsCityValue(b, city => city.allPersons != null ? city.allPersons.Count : 0)),
            valueObjGet = x => SumCorpsCityValue(x, city => city.allPersons != null ? city.allPersons.Count : 0),
            valueObjSet = null,
        };

        /// <summary>
        /// 军团战力排序标题（军团名下各都市 City.FightPower 之和，只展示）。
        /// 与 ForceSortFunction.SortByFightPower 的"国力"同一口径，只是筛选范围改为 BelongCorps。
        /// </summary>
        public static SortTitle SortByFightPower = new SortTitle()
        {
            name = "战力",
            width = 3.20f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => SumCorpsCityValue(x, city => city.FightPower).ToString(),
            valueSortFunc = (a, b) => SumCorpsCityValue(a, city => city.FightPower)
                .CompareTo(SumCorpsCityValue(b, city => city.FightPower)),
            valueObjGet = x => SumCorpsCityValue(x, city => city.FightPower),
            valueObjSet = null,
        };

        /// <summary>
        /// 军团士兵总数排序标题（军团名下各都市驻军合计，只展示）。
        /// </summary>
        public static SortTitle SortByTroopTotal = new SortTitle()
        {
            name = "士兵",
            width = 2.40f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => SumCorpsCityValue(x, city => city.troops).ToString(),
            valueSortFunc = (a, b) => SumCorpsCityValue(a, city => city.troops)
                .CompareTo(SumCorpsCityValue(b, city => city.troops)),
            valueObjGet = x => SumCorpsCityValue(x, city => city.troops),
            valueObjSet = null,
        };

        /// <summary>
        /// 军团兵力上限排序标题（军团名下各都市 City.TroopsLimit 合计，只展示）。
        /// </summary>
        public static SortTitle SortByTroopsLimit = new SortTitle()
        {
            name = "兵力上限",
            width = 4.00f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => SumCorpsCityValue(x, city => city.TroopsLimit).ToString(),
            valueSortFunc = (a, b) => SumCorpsCityValue(a, city => city.TroopsLimit)
                .CompareTo(SumCorpsCityValue(b, city => city.TroopsLimit)),
            valueObjGet = x => SumCorpsCityValue(x, city => city.TroopsLimit),
            valueObjSet = null,
        };

        /// <summary>
        /// 军团资金总额排序标题（军团名下各都市资金合计，只展示）。
        /// </summary>
        public static SortTitle SortByLiveGold = new SortTitle()
        {
            name = "资金",
            width = 2.80f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => SumCorpsCityValue(x, city => city.gold).ToString(),
            valueSortFunc = (a, b) => SumCorpsCityValue(a, city => city.gold)
                .CompareTo(SumCorpsCityValue(b, city => city.gold)),
            valueObjGet = x => SumCorpsCityValue(x, city => city.gold),
            valueObjSet = null,
        };

        /// <summary>
        /// 军团资金上限排序标题（军团名下各都市 City.GoldLimit 合计，只展示）。
        /// </summary>
        public static SortTitle SortByGoldLimit = new SortTitle()
        {
            name = "资金上限",
            width = 4.00f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => SumCorpsCityValue(x, city => city.GoldLimit).ToString(),
            valueSortFunc = (a, b) => SumCorpsCityValue(a, city => city.GoldLimit)
                .CompareTo(SumCorpsCityValue(b, city => city.GoldLimit)),
            valueObjGet = x => SumCorpsCityValue(x, city => city.GoldLimit),
            valueObjSet = null,
        };

        /// <summary>
        /// 军团资金收入排序标题（军团名下各都市 totalGainGold 合计，只展示）。
        /// </summary>
        public static SortTitle SortByGoldGain = new SortTitle()
        {
            name = "资金收入",
            width = 2.40f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => SumCorpsCityValue(x, city => city.totalGainGold).ToString(),
            valueSortFunc = (a, b) => SumCorpsCityValue(a, city => city.totalGainGold)
                .CompareTo(SumCorpsCityValue(b, city => city.totalGainGold)),
            valueObjGet = x => SumCorpsCityValue(x, city => city.totalGainGold),
            valueObjSet = null,
        };

        /// <summary>
        /// 军团资金支出排序标题（军团名下各都市 City.GoldCost 合计，只展示）。
        /// </summary>
        public static SortTitle SortByGoldCost = new SortTitle()
        {
            name = "资金支出",
            width = 2.40f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => SumCorpsCityValue(x, GetCityGoldCost).ToString(),
            valueSortFunc = (a, b) => SumCorpsCityValue(a, GetCityGoldCost)
                .CompareTo(SumCorpsCityValue(b, GetCityGoldCost)),
            valueObjGet = x => SumCorpsCityValue(x, GetCityGoldCost),
            valueObjSet = null,
        };

        /// <summary>
        /// 军团资金结余排序标题（军团名下各都市资金收入 - 资金支出合计，只展示）。
        /// </summary>
        public static SortTitle SortByGoldBalance = new SortTitle()
        {
            name = "资金结余",
            width = 2.40f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => SumCorpsCityValue(x, GetCityGoldBalance).ToString(),
            valueSortFunc = (a, b) => SumCorpsCityValue(a, GetCityGoldBalance)
                .CompareTo(SumCorpsCityValue(b, GetCityGoldBalance)),
            valueObjGet = x => SumCorpsCityValue(x, GetCityGoldBalance),
            valueObjSet = null,
        };

        /// <summary>
        /// 军团兵粮总额排序标题（军团名下各都市兵粮合计，只展示）。
        /// </summary>
        public static SortTitle SortByLiveFood = new SortTitle()
        {
            name = "兵粮",
            width = 2.80f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => SumCorpsCityValue(x, city => city.food).ToString(),
            valueSortFunc = (a, b) => SumCorpsCityValue(a, city => city.food)
                .CompareTo(SumCorpsCityValue(b, city => city.food)),
            valueObjGet = x => SumCorpsCityValue(x, city => city.food),
            valueObjSet = null,
        };

        /// <summary>
        /// 军团兵粮上限排序标题（军团名下各都市 City.FoodLimit 合计，只展示）。
        /// </summary>
        public static SortTitle SortByFoodLimit = new SortTitle()
        {
            name = "兵粮上限",
            width = 4.00f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => SumCorpsCityValue(x, city => city.FoodLimit).ToString(),
            valueSortFunc = (a, b) => SumCorpsCityValue(a, city => city.FoodLimit)
                .CompareTo(SumCorpsCityValue(b, city => city.FoodLimit)),
            valueObjGet = x => SumCorpsCityValue(x, city => city.FoodLimit),
            valueObjSet = null,
        };

        /// <summary>
        /// 军团兵粮收入排序标题（军团名下各都市 totalGainFood 合计，只展示）。
        /// </summary>
        public static SortTitle SortByFoodGain = new SortTitle()
        {
            name = "兵粮收入",
            width = 2.40f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => SumCorpsCityValue(x, city => city.totalGainFood).ToString(),
            valueSortFunc = (a, b) => SumCorpsCityValue(a, city => city.totalGainFood)
                .CompareTo(SumCorpsCityValue(b, city => city.totalGainFood)),
            valueObjGet = x => SumCorpsCityValue(x, city => city.totalGainFood),
            valueObjSet = null,
        };

        /// <summary>
        /// 军团兵粮支出排序标题（军团名下各都市 City.FoodCost 合计，只展示）。
        /// </summary>
        public static SortTitle SortByFoodCost = new SortTitle()
        {
            name = "兵粮支出",
            width = 2.40f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => SumCorpsCityValue(x, GetCityFoodCost).ToString(),
            valueSortFunc = (a, b) => SumCorpsCityValue(a, GetCityFoodCost)
                .CompareTo(SumCorpsCityValue(b, GetCityFoodCost)),
            valueObjGet = x => SumCorpsCityValue(x, GetCityFoodCost),
            valueObjSet = null,
        };

        /// <summary>
        /// 军团兵粮结余排序标题（军团名下各都市兵粮收入 - 兵粮支出合计，只展示）。
        /// </summary>
        public static SortTitle SortByFoodBalance = new SortTitle()
        {
            name = "兵粮结余",
            width = 2.40f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => SumCorpsCityValue(x, GetCityFoodBalance).ToString(),
            valueSortFunc = (a, b) => SumCorpsCityValue(a, GetCityFoodBalance)
                .CompareTo(SumCorpsCityValue(b, GetCityFoodBalance)),
            valueObjGet = x => SumCorpsCityValue(x, GetCityFoodBalance),
            valueObjSet = null,
        };

        /// <summary>
        /// 军团火场排序标题（落在军团所属城池领地格上的火焰数量，只展示）。
        /// </summary>
        public static SortTitle SortByFireCount = new SortTitle()
        {
            name = "火场",
            width = 2.00f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => CountCorpsFires(x, false).ToString(),
            valueSortFunc = (a, b) => CountCorpsFires(a, false).CompareTo(CountCorpsFires(b, false)),
            valueObjGet = x => CountCorpsFires(x, false),
            valueObjSet = null,
        };

        /// <summary>
        /// 军团受灾城排序标题（有火焰的城池数量，同一座城多团火只算一座，只展示）。
        /// </summary>
        public static SortTitle SortByBurningCityCount = new SortTitle()
        {
            name = "受灾城",
            width = 2.40f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => CountCorpsFires(x, true).ToString(),
            valueSortFunc = (a, b) => CountCorpsFires(a, true).CompareTo(CountCorpsFires(b, true)),
            valueObjGet = x => CountCorpsFires(x, true),
            valueObjSet = null,
        };

        /// <summary>
        /// 军团灾害城排序标题（当前处于疫病/蝗灾/丰收任一灾害中的城池数量，只展示）。
        /// </summary>
        public static SortTitle SortByDisasterCityCount = new SortTitle()
        {
            name = "灾害城",
            width = 2.40f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => CountCorpsDisasterCities(x).ToString(),
            valueSortFunc = (a, b) => CountCorpsDisasterCities(a).CompareTo(CountCorpsDisasterCities(b)),
            valueObjGet = x => CountCorpsDisasterCities(x),
            valueObjSet = null,
        };

        /// <summary>
        /// 军团平均治安排序标题（各都市治安均值，无城显示"—"）。
        /// </summary>
        public static SortTitle SortByAverageSecurity = new SortTitle()
        {
            name = "平均治安",
            width = 3.20f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => FormatAverageCityValue(x, city => city.security),
            valueSortFunc = (a, b) =>
            {
                int aCount;
                int bCount;
                return AverageCityValue(a, city => city.security, out aCount)
                    .CompareTo(AverageCityValue(b, city => city.security, out bCount));
            },
            valueObjGet = x =>
            {
                int count;
                return AverageCityValue(x, city => city.security, out count);
            },
            valueObjSet = null,
        };

        /// <summary>
        /// 军团平均耐久排序标题（各都市耐久均值，无城显示"—"）。
        /// </summary>
        public static SortTitle SortByAverageDurability = new SortTitle()
        {
            name = "平均耐久",
            width = 3.20f,
            alignment = (int)UnityEngine.TextAnchor.MiddleRight,
            valueStrGetCall = x => FormatAverageCityValue(x, city => city.durability),
            valueSortFunc = (a, b) =>
            {
                int aCount;
                int bCount;
                return AverageCityValue(a, city => city.durability, out aCount)
                    .CompareTo(AverageCityValue(b, city => city.durability, out bCount));
            },
            valueObjGet = x =>
            {
                int count;
                return AverageCityValue(x, city => city.durability, out count);
            },
            valueObjSet = null,
        };

        // ==================== 分类表卡辅助方法 ====================

        /// <summary>
        /// 实时统计军团名下的存活都市数量（口径同 Corps.PrepareCityInfo：只数 IsCity()）。
        /// </summary>
        /// <param name="corps">军团对象</param>
        /// <returns>都市数量</returns>
        static int CountCorpsCity(Corps corps)
        {
            Scenario scenario = Scenario.Cur;
            if (corps == null || scenario == null || scenario.citySet == null) return 0;

            int total = 0;
            for (int i = 0; i < scenario.citySet.Count; i++)
            {
                City city = scenario.citySet[i];
                if (city == null || !city.IsAlive || city.BelongCorps != corps || !city.IsCity()) continue;
                total++;
            }
            return total;
        }

        /// <summary>
        /// 汇总军团名下所有存活都市的某个数值（表卡数值列的统一聚合入口）。
        /// </summary>
        /// <param name="corps">军团对象</param>
        /// <param name="valueOf">取单城数值的委托</param>
        /// <returns>合计值；军团、剧本或城池集合为空时返回 0</returns>
        static int SumCorpsCityValue(Corps corps, System.Func<City, int> valueOf)
        {
            Scenario scenario = Scenario.Cur;
            if (corps == null || scenario == null || scenario.citySet == null) return 0;

            int total = 0;
            for (int i = 0; i < scenario.citySet.Count; i++)
            {
                City city = scenario.citySet[i];
                if (city == null || !city.IsAlive || city.BelongCorps != corps || !city.IsCity()) continue;
                total += valueOf(city);
            }
            return total;
        }

        /// <summary>
        /// 求军团名下都市某个数值的平均值（四舍五入到整数），一次遍历同时累加总和与个数。
        /// </summary>
        /// <param name="corps">军团对象</param>
        /// <param name="valueOf">取单城数值的委托</param>
        /// <param name="count">输出：参与平均的都市数，0 表示无城</param>
        /// <returns>平均值；无城时为 0</returns>
        static int AverageCityValue(Corps corps, System.Func<City, int> valueOf, out int count)
        {
            count = 0;
            Scenario scenario = Scenario.Cur;
            if (corps == null || scenario == null || scenario.citySet == null) return 0;

            int total = 0;
            for (int i = 0; i < scenario.citySet.Count; i++)
            {
                City city = scenario.citySet[i];
                if (city == null || !city.IsAlive || city.BelongCorps != corps || !city.IsCity()) continue;
                total += valueOf(city);
                count++;
            }

            if (count <= 0) return 0;
            return (int)System.Math.Round((double)total / count);
        }

        /// <summary>
        /// 平均值列的显示文本：无城时显示"—"，避免把"没有城池"读成"数值为 0"。
        /// </summary>
        /// <param name="corps">军团对象</param>
        /// <param name="valueOf">取单城数值的委托</param>
        /// <returns>显示文本</returns>
        static string FormatAverageCityValue(Corps corps, System.Func<City, int> valueOf)
        {
            int count;
            int average = AverageCityValue(corps, valueOf, out count);
            return count <= 0 ? "—" : average.ToString();
        }

        /// <summary>
        /// 单城每月资金支出（City.GoldCost；城池为空返回 0）。
        /// </summary>
        /// <param name="city">城池对象</param>
        /// <returns>资金支出</returns>
        static int GetCityGoldCost(City city)
        {
            if (city == null) return 0;
            return city.GoldCost(Scenario.Cur);
        }

        /// <summary>
        /// 单城每回合资金结余（资金收入 - 资金支出）。
        /// </summary>
        /// <param name="city">城池对象</param>
        /// <returns>资金结余</returns>
        static int GetCityGoldBalance(City city)
        {
            if (city == null) return 0;
            return city.totalGainGold - GetCityGoldCost(city);
        }

        /// <summary>
        /// 单城每月兵粮支出（City.FoodCost；剧本为空时无法取消耗参数，返回 0 兜底）。
        /// </summary>
        /// <param name="city">城池对象</param>
        /// <returns>兵粮支出</returns>
        static int GetCityFoodCost(City city)
        {
            if (city == null) return 0;
            Scenario scenario = Scenario.Cur;
            if (scenario == null) return 0;
            return city.FoodCost(scenario);
        }

        /// <summary>
        /// 单城每回合兵粮结余（兵粮收入 - 兵粮支出）。
        /// </summary>
        /// <param name="city">城池对象</param>
        /// <returns>兵粮结余</returns>
        static int GetCityFoodBalance(City city)
        {
            if (city == null) return 0;
            return city.totalGainFood - GetCityFoodCost(city);
        }

        /// <summary>
        /// 汇总军团名下各都市在某一库类（ItemType.storeKind）上的兵装库存。
        /// </summary>
        /// <param name="corps">军团对象</param>
        /// <param name="storeKind">道具库类</param>
        /// <returns>库存数量</returns>
        static int SumCorpsStoreItemCount(Corps corps, int storeKind)
        {
            return SumCorpsCityValue(corps, city => city.itemStore == null ? 0 : city.itemStore.GetNumber(storeKind));
        }

        /// <summary>
        /// 生成"兵装"表卡的逐库类列（一类一列）。
        /// 列取自剧本 CommonData.ItemTypeList，按 storeKind 去重，同一库类只开一列，
        /// 列名取最小 Id 的道具名；与 ForceSortFunction / CitySortFunction 同一套口径。
        /// </summary>
        /// <returns>兵装列列表；剧本或道具数据缺失时返回空列表</returns>
        static List<SortTitle> CreateItemStoreColumns()
        {
            List<SortTitle> columns = new List<SortTitle>();
            Scenario scenario = Scenario.Cur;
            if (scenario == null || scenario.CommonData == null || scenario.CommonData.ItemTypeList == null)
                return columns;

            List<ItemType> itemTypes = scenario.CommonData.ItemTypeList;
            List<int> usedStoreKinds = new List<int>();
            for (int i = 0; i < itemTypes.Count; i++)
            {
                ItemType itemType = itemTypes[i];
                if (itemType == null) continue;
                if (usedStoreKinds.Contains(itemType.storeKind)) continue;
                usedStoreKinds.Add(itemType.storeKind);

                // 闭包捕获每轮局部副本，避免所有列读到循环变量最后的值
                int storeKind = itemType.storeKind;
                columns.Add(new SortTitle()
                {
                    name = itemType.Name,
                    width = 2.00f,
                    alignment = (int)UnityEngine.TextAnchor.MiddleRight,
                    valueStrGetCall = x => SumCorpsStoreItemCount(x, storeKind).ToString(),
                    valueSortFunc = (a, b) => SumCorpsStoreItemCount(a, storeKind)
                        .CompareTo(SumCorpsStoreItemCount(b, storeKind)),
                    valueObjGet = x => SumCorpsStoreItemCount(x, storeKind),
                    valueObjSet = null,
                });
            }
            return columns;
        }

        /// <summary>
        /// 统计落在军团名下城池上的火焰数量。
        /// </summary>
        /// <param name="corps">军团对象</param>
        /// <param name="distinctCity">true = 统计受灾城池数（同城多团火只算一座）；false = 统计着火格数</param>
        /// <returns>数量</returns>
        static int CountCorpsFires(Corps corps, bool distinctCity)
        {
            Scenario scenario = Scenario.Cur;
            if (corps == null || scenario == null || scenario.fireSet == null) return 0;

            int total = 0;
            List<City> countedCities = distinctCity ? new List<City>() : null;
            for (int i = 0; i < scenario.fireSet.Count; i++)
            {
                Fire fire = scenario.fireSet[i];
                if (fire == null || !fire.IsAlive) continue;

                Cell cell = fire.cell;
                City city = cell == null ? null : cell.BelongCity;
                if (city == null || !city.IsAlive || city.BelongCorps != corps) continue;

                if (distinctCity)
                {
                    if (countedCities.Contains(city)) continue;
                    countedCities.Add(city);
                }
                total++;
            }
            return total;
        }

        /// <summary>
        /// 统计军团名下当前正在发生灾害（疫病/蝗灾/丰收任一）的都市数量。
        /// </summary>
        /// <param name="corps">军团对象</param>
        /// <returns>灾害都市数</returns>
        static int CountCorpsDisasterCities(Corps corps)
        {
            Scenario scenario = Scenario.Cur;
            if (corps == null || scenario == null || scenario.citySet == null) return 0;

            int total = 0;
            for (int i = 0; i < scenario.citySet.Count; i++)
            {
                City city = scenario.citySet[i];
                if (city == null || !city.IsAlive || city.BelongCorps != corps || !city.IsCity()) continue;
                for (int d = 0; d < (int)City.DisasterType.Max; d++)
                {
                    if (city.HasDisaster((City.DisasterType)d))
                    {
                        total++;
                        break;
                    }
                }
            }
            return total;
        }

        public static List<ObjectSortTitle> DefaultSortList = new List<ObjectSortTitle>()
        {
            SortByNumber,
            SortByLeader,
            SortByCityCount,
            SortByPersonCount,
            SortByTroop,
            SortByGold,
            SortByFood,
        };
    }
}
