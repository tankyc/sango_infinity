using System;
using System.Collections.Generic;

namespace Sango.Core.Player
{
    /// <summary>
    /// 国号选择系统：在通用对象选择窗口（window_object_selector）中选择一个国号。
    ///
    /// 【为什么单独建系统】项目里只有 <see cref="TitleSelectSystem"/>（爵位），
    /// 国号（Nation）没有对应的选择系统。势力编辑界面需要"点爵位后按需选国号"，
    /// 因此按 TitleSelectSystem 的同构写法补一个，避免在 UI 里直接拼选择窗口逻辑。
    ///
    /// 【与通用选择器的关系】本类只负责「候选集 + 列定义 + 单选回调」，
    /// 列表渲染、搜索、滚动、确定/返回全部复用 ObjectSelectSystem / UIObjectSelector。
    /// </summary>
    [GameSystem]
    public class NationSelectSystem : ObjectSelectSystem, IObjectSelectSystem<Nation>
    {
        /// <summary>通用对象选择接口实现（供 UIDataEdit 等按数据集类型统一调用）</summary>
        void IObjectSelectSystem<Nation>.Start(List<Nation> candidates, List<Nation> resultList, int limit,
            Action<List<Nation>> action, List<ObjectSortTitle> customSortTitles, string cutomSortTitleName)
        {
            Start(candidates, resultList, limit, action, customSortTitles, cutomSortTitleName);
        }

        /// <summary>选择完成后的回调（参数为选中的国号列表）</summary>
        Action<List<Nation>> finishAction;

        /// <summary>默认排序组名称（窗口左上角的分组标签）</summary>
        public string defualtTitleName = "国号";

        /// <summary>默认列定义：名称 / 说明，见 <see cref="NationSortFunction"/></summary>
        public List<ObjectSortTitle> defualtTitleList = NationSortFunction.DefaultSortList;

        /// <summary>
        /// 启动国号选择系统。
        /// </summary>
        /// <param name="nations">候选国号列表</param>
        /// <param name="resultList">初始已选列表（单选时传当前国号）</param>
        /// <param name="limit">选择数量上限（1 = 单选并点一行即确认）</param>
        /// <param name="action">选择完成回调</param>
        /// <param name="customSortTitles">自定义列定义；为空时用默认的两列</param>
        /// <param name="cutomSortTitleName">自定义分组名；为空时用「国号」</param>
        /// <param name="sortIndex">初始排序列下标；负数表示不排序，由调用方预先排好</param>
        public void Start(List<Nation> nations, List<Nation> resultList, int limit, Action<List<Nation>> action,
            List<ObjectSortTitle> customSortTitles, string cutomSortTitleName, int sortIndex = 0)
        {
            donotFinishThisSystem = false;
            selectLimit = Math.Min(limit, nations.Count);
            Objects = new List<SangoObject>(nations);
            finishAction = action;
            sureAction = OnBaseSure;
            selected = new List<SangoObject>(resultList);
            selected.RemoveAll(x => x == null);

            if (customSortTitles == null)
                customSortTitles = defualtTitleList;
            customSortItems = customSortTitles;
            this.customSortTitleName = cutomSortTitleName != null ? cutomSortTitleName : defualtTitleName;

            // 单选：点一行即确认。国号不需要「一并选择/解除」按钮。
            ClickMode = limit == 1;
            buttonDatas = null;

            if (customSortTitles.Count > sortIndex && sortIndex >= 0)
                Objects.Sort(customSortItems[sortIndex].Sort);

            GameSystemManager.Instance.Push(this);
        }

        /// <summary>
        /// 确认回调：把通用对象列表转换为国号列表后交给调用方。
        /// </summary>
        /// <param name="objects">已选中的通用对象列表</param>
        public void OnBaseSure(List<SangoObject> objects)
        {
            List<Nation> result = new List<Nation>();
            if (objects != null)
            {
                for (int i = 0; i < objects.Count; i++)
                {
                    Nation nation = objects[i] as Nation;
                    if (nation != null)
                        result.Add(nation);
                }
            }
            finishAction?.Invoke(result);
        }

        /// <summary>选择窗口第 0 组列定义</summary>
        public override List<ObjectSortTitle> GetSortTitleGroup(int index)
        {
            if (index == 0) return customSortItems;
            return defualtTitleList;
        }

        /// <summary>选择窗口第 0 组标签名</summary>
        public override string GetSortTitleGroupName(int index)
        {
            return defualtTitleName;
        }
    }
}
