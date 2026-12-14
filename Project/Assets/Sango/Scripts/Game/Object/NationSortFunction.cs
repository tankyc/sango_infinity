using Sango.Core.Player;
using System.Collections.Generic;

namespace Sango.Core
{
    /// <summary>
    /// 国号（Nation）排序功能类。
    ///
    /// 【用途】势力编辑界面的「国号选择器」复用通用对象选择窗口（window_object_selector），
    /// 由本类提供列定义：名称（爵位/国号名）与说明（desc）。
    /// 结构对齐 <see cref="TitleSortFunction"/>，避免每个选择器各写一套 ObjectSortTitle 子类。
    /// </summary>
    public class NationSortFunction : Singleton<NationSortFunction>
    {
        /// <summary>获取国号显示字符串的代理</summary>
        public delegate string NationValueStrGet(Nation nation);

        /// <summary>国号排序比较的代理</summary>
        public delegate int NationSortFunc(Nation a, Nation b);

        /// <summary>获取国号属性值的代理</summary>
        public delegate object NationValueObjGet(Nation nation);

        /// <summary>设置国号属性值的代理</summary>
        public delegate void NationValueObjSet(Nation nation, object value);

        /// <summary>
        /// 单个国号列的显示 / 排序 / 取值封装。
        /// 与 <see cref="TitleSortFunction.SortTitle"/> 同构，泛型参数换成 Nation。
        /// </summary>
        public class SortTitle : ObjectSortTitle
        {
            public NationValueStrGet valueStrGetCall;
            public NationSortFunc valueSortFunc;
            public NationValueObjGet valueObjGet;
            public NationValueObjSet valueObjSet;

            public override object GetValue(SangoObject obj)
            {
                return valueObjGet?.Invoke((Nation)obj);
            }

            public override void SetValue(SangoObject obj, object value)
            {
                valueObjSet?.Invoke((Nation)obj, value);
            }

            public override string GetValueStr(SangoObject obj)
            {
                return valueStrGetCall.Invoke((Nation)obj);
            }

            public override int Sort(SangoObject a, SangoObject b)
            {
                return valueSortFunc.Invoke((Nation)a, (Nation)b);
            }

            /// <summary>复制一份列定义（选择窗口切换排序组时会缓存自定义列）</summary>
            public SortTitle Copy()
            {
                return new SortTitle
                {
                    name = name,
                    alignment = alignment,
                    width = width,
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

        /// <summary>按名称排序（列名「名称」，对应界面示意图第一列）</summary>
        public static SortTitle SortByName = new SortTitle()
        {
            name = "名称",
            width = 4.00f,
            valueStrGetCall = x => x.Name,
            valueSortFunc = (a, b) => string.CompareOrdinal(a.Name, b.Name),
            valueObjGet = x => x.Name,
            valueObjSet = (x, v) => x.Name = (string)v,
            editType = DataEditType.Text,
        };

        /// <summary>按说明排序（列名「说明」，对应界面示意图第二列）</summary>
        public static SortTitle SortByDesc = new SortTitle()
        {
            name = "说明",
            width = 14.00f,
            valueStrGetCall = x => x.desc,
            valueSortFunc = (a, b) => string.CompareOrdinal(a.desc, b.desc),
            valueObjGet = x => x.desc,
            valueObjSet = (x, v) => x.desc = (string)v,
            editType = DataEditType.Text,
        };

        /// <summary>按显赫度排序（仅用于调用方自定义排序，不进入默认列表）</summary>
        public static SortTitle SortByFame = new SortTitle()
        {
            name = "显赫度",
            width = 2.00f,
            valueStrGetCall = x => x.fame.ToString(),
            valueSortFunc = (a, b) => a.fame.CompareTo(b.fame),
            valueObjGet = x => x.fame,
            valueObjSet = (x, v) => x.fame = (int)v,
            editType = DataEditType.IntCalculator,
            minValue = 0,
        };

        /// <summary>
        /// 默认列定义：名称 + 说明。
        /// 与「选择国号」界面示意图的两列一致。
        /// </summary>
        public static List<ObjectSortTitle> DefaultSortList = new List<ObjectSortTitle>
        {
            SortByName,
            SortByDesc,
        };
    }
}
