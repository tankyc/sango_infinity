using System.Collections.Generic;

namespace Sango.Core.Player
{
    /// <summary>
    /// 都市人事「授予没收」：把原「授予宝物 / 没收宝物」两个命令合并为一个装备管理入口。
    ///
    /// 【与原版的区别（需求）】
    ///   ① 左侧列表覆盖**全势力所有珍品**（国库 + 所有武将身上，含已装备），并标注持有者；
    ///   ② 可以把别人身上的宝物直接授予另一名武将：先没收原持有者，再授予新武将；
    ///   ③ 每次操作弹二次确认，并消耗 **10 点行动力**（JobTypes.json 中 28/29 的 costAP）。
    ///   技巧点成本仍沿用 <see cref="ItemGrantRules"/> 既有口径（授予/没收各按件扣除），
    ///   因此"转授"会同时产生一次没收与一次授予的技巧点消耗。
    ///
    /// 【候选口径】
    ///   · 左侧宝物：国库珍品 + 全势力在职武将背包里的珍品（装备栏是背包视图，天然包含）。
    ///   · 右侧目标武将：本城在职、未随军出征（<see cref="ItemGrantRules.IsGrantTarget"/>）。
    ///   · 原持有人可以是外城 / 出征武将，没收时走
    ///     <see cref="ItemGrantRules.CanConfiscate(City, Person, ItemType, out string, bool)"/>
    ///     的 <c>checkInCity: false</c> 分支，只校验"本势力在职"。
    ///
    /// 【操作类型】由"选中宝物的来源"与"目标武将"自动判定（见 <see cref="CurrentOperation"/>）：
    ///   · 国库 → 武将：授予
    ///   · 目标武将自己持有 → 国库：没收
    ///   · 他人持有 → 目标武将：转授（没收 + 授予）
    ///
    /// 【连续操作】确认执行后窗口不关闭（不调用 Done），玩家可继续调整，
    ///   但每次执行都会扣行动力；行动力不足时按钮置灰。
    /// </summary>
    [GameSystem]
    public class CityGrantItem : CityBaseSystem
    {
        /// <summary>本次确认要执行的操作类型</summary>
        public enum GrantOperation
        {
            /// <summary>还没选好宝物 / 武将</summary>
            None,
            /// <summary>国库 → 目标武将</summary>
            Grant,
            /// <summary>目标武将 → 国库</summary>
            Confiscate,
            /// <summary>原持有者 → 目标武将（先没收后授予）</summary>
            Transfer
        }

        /// <summary>左侧宝物列表（全势力珍品，含已装备）</summary>
        public List<ItemType> itemList = new List<ItemType>();

        /// <summary>与 <see cref="itemList"/> 下标一一对应的持有者；null = 在国库</summary>
        public List<Person> itemHolders = new List<Person>();

        /// <summary>右侧可选目标武将（本城在职、未出征）</summary>
        public List<Person> targetList = new List<Person>();

        /// <summary>当前选中的宝物</summary>
        public ItemType selectedItem;

        /// <summary>
        /// 当前选中宝物的持有者；null = 国库。
        /// 同一件宝物可能同时被多个武将持有，必须和 selectedItem 成对保存，
        /// 否则只能用 itemList.IndexOf 找到第一个持有者，转授时会错没收他人物品。
        /// </summary>
        public Person selectedHolder;

        /// <summary>不能确认时的中文原因（可确认时为空串）</summary>
        public string blockReason = ItemGrantRules.ReasonNone;

        /// <summary>软性提示（不阻止确认）</summary>
        public string hintText = "";

        /// <summary>当前选中的目标武将（personList 首元素）</summary>
        public Person TargetPerson => personList.Count > 0 ? personList[0] : null;

        /// <summary>每次操作的行动力消耗（走 JobTypes.json 的 costAP，可被 MOD 覆写）</summary>
        public int ActionCost
        {
            get
            {
                return TargetCity != null ? TargetCity.GetJobCostAP(CityJobType.GrantItem)
                    : JobType.GetJobCostAP((int)CityJobType.GrantItem);
            }
        }

        /// <summary>当前势力技巧点余额（与技巧点消耗预览共用）</summary>
        public int TechniquePoint
        {
            get
            {
                Force force = TargetCity != null ? TargetCity.BelongForce : null;
                return force != null ? force.TechniquePoint : 0;
            }
        }

        /// <summary>当前军团的行动力余额（不足时不能确认）</summary>
        public int ActionPoint
        {
            get
            {
                Corps corps = TargetCity != null ? TargetCity.BelongCorps : null;
                return corps != null ? corps.ActionPoint : 0;
            }
        }

        /// <summary>当前操作类型（决定二次确认文案与实际执行路径）</summary>
        public GrantOperation CurrentOperation
        {
            get
            {
                ItemType item = selectedItem;
                Person target = TargetPerson;
                if (item == null || target == null)
                    return GrantOperation.None;

                Person holder = GetHolder(item);
                if (holder == null)
                    return GrantOperation.Grant;
                if (holder == target)
                    return GrantOperation.Confiscate;
                return GrantOperation.Transfer;
            }
        }

        /// <summary>当前是否可以点"确定"进入二次确认</summary>
        public bool CanConfirm => selectedItem != null && TargetPerson != null
            && string.IsNullOrEmpty(blockReason);

        /// <summary>菜单可用性：自家城市 + 行动力够 + 有宝物 + 有目标武将</summary>
        public override bool IsValid
        {
            get
            {
                if (!TargetCity.IsCityBase())
                    return false;

                Corps corps = TargetCity.BelongCorps;
                Force force = TargetCity.BelongForce;
                if (corps == null || force == null)
                    return false;

                if (corps.ActionPoint < ActionCost)
                    return false;

                return HasAnyItem(force) && HasTargetPerson();
            }
        }

        /// <summary>置灰原因（行动力不足优先，与 IsValid 顺序一致）</summary>
        /// <param name="city">目标城市</param>
        /// <returns>原因文案</returns>
        public override string GetInvalidReason(City city)
        {
            Corps corps = city != null ? city.BelongCorps : null;
            if (corps != null && corps.ActionPoint < ActionCost)
                return $"行动力不足（需要 {ActionCost}，当前 {corps.ActionPoint}）";
            return "没有可操作的宝物或武将";
        }

        /// <summary>全势力是否存在任意珍品（国库或武将身上）</summary>
        bool HasAnyItem(Force force)
        {
            if (force == null)
                return false;

            if (force.Treasury != null && force.Treasury.TotalNumber > 0)
                return true;

            bool found = false;
            force.ForEachPerson(person =>
            {
                if (found || !ItemGrantRules.IsForceMember(person, force))
                    return;
                List<ItemType> temp = new List<ItemType>();
                ItemGrantRules.GetConfiscatableItems(person, temp);
                if (temp.Count > 0)
                    found = true;
            });
            return found;
        }

        /// <summary>本城是否存在可作为目标 / 原持有者的武将</summary>
        bool HasTargetPerson()
        {
            for (int i = 0; i < TargetCity.allPersons.Count; i++)
            {
                if (ItemGrantRules.IsGrantTarget(TargetCity.allPersons[i], TargetCity))
                    return true;
            }
            return false;
        }

        /// <summary>进入菜单：备好目标武将候选后由基类开窗口</summary>
        public override void OnEnter()
        {
            targetList.Clear();
            for (int i = 0; i < TargetCity.allPersons.Count; i++)
            {
                Person person = TargetCity.allPersons[i];
                if (ItemGrantRules.IsGrantTarget(person, TargetCity))
                    targetList.Add(person);
            }
            targetList.Sort((a, b) => PersonSortFunction.SortByName.valueSortFunc.Invoke(a, b));

            base.OnEnter();
        }

        /// <summary>默认选中第一名武将并重建左侧宝物列表</summary>
        public override void RecommandPersonList()
        {
            personList.Clear();
            if (targetList.Count > 0)
                personList.Add(targetList[0]);

            RefreshItemList();
        }

        /// <summary>
        /// 重建左侧宝物列表：国库珍品 + 全势力武将身上珍品，按品级 / Id 排序。
        /// 命中同一件珍品时以武将持有为准（国库与背包理论互斥，仅防脏数据重复）。
        /// </summary>
        public void RefreshItemList()
        {
            itemList.Clear();
            itemHolders.Clear();

            Force force = TargetCity != null ? TargetCity.BelongForce : null;
            if (force != null)
            {
                // ① 国库（持有者 null）
                List<ItemType> treasury = new List<ItemType>();
                ItemGrantRules.GetGrantItemList(force, treasury);
                for (int i = 0; i < treasury.Count; i++)
                {
                    itemList.Add(treasury[i]);
                    itemHolders.Add(null);
                }

                // ② 全势力在职武将身上（含已装备）
                force.ForEachPerson(person =>
                {
                    if (!ItemGrantRules.IsForceMember(person, force))
                        return;

                    List<ItemType> owned = new List<ItemType>();
                    ItemGrantRules.GetConfiscatableItems(person, owned);
                    for (int i = 0; i < owned.Count; i++)
                    {
                        if (itemList.Contains(owned[i]))
                            continue;
                        itemList.Add(owned[i]);
                        itemHolders.Add(person);
                    }
                });
            }

            // ③ 两个平行表一起排序，保证下标对应
            List<int> order = new List<int>();
            for (int i = 0; i < itemList.Count; i++)
                order.Add(i);
            order.Sort((a, b) =>
            {
                ItemType ia = itemList[a];
                ItemType ib = itemList[b];
                if (ia.grade != ib.grade)
                    return ib.grade.CompareTo(ia.grade);
                return ia.Id.CompareTo(ib.Id);
            });

            List<ItemType> sortedItems = new List<ItemType>();
            List<Person> sortedHolders = new List<Person>();
            for (int i = 0; i < order.Count; i++)
            {
                sortedItems.Add(itemList[order[i]]);
                sortedHolders.Add(itemHolders[order[i]]);
            }
            itemList.Clear();
            itemList.AddRange(sortedItems);
            itemHolders.Clear();
            itemHolders.AddRange(sortedHolders);

            selectedItem = itemList.Count > 0 ? itemList[0] : null;
            selectedHolder = itemList.Count > 0 && itemList.Count == itemHolders.Count
                ? itemHolders[0] : null;
            RefreshPreview();
        }

        /// <summary>
        /// 取宝物当前持有者；null = 国库。
        /// 优先返回本窗口刚选中的 <see cref="selectedHolder"/>，因为同一件宝物可能
        /// 同时出现在多个武将身上，列表下标不能区分“当前选的是哪一位”。
        /// </summary>
        /// <param name="item">宝物</param>
        /// <returns>持有武将或 null</returns>
        public Person GetHolder(ItemType item)
        {
            if (item == null)
                return null;

            if (item == selectedItem)
                return selectedHolder;

            return FindHolderInList(item);
        }

        /// <summary>仅按旧平行列表查持有者（新选择路径不用它判定来源）</summary>
        /// <param name="item">宝物</param>
        /// <returns>列表中第一个匹配项的持有者；没找到返回 null</returns>
        Person FindHolderInList(ItemType item)
        {
            if (item == null)
                return null;

            int index = itemList.IndexOf(item);
            return index >= 0 && index < itemHolders.Count ? itemHolders[index] : null;
        }

        /// <summary>选择宝物（持有者沿用旧列表口径，供兼容调用）</summary>
        /// <param name="item">选中的宝物</param>
        public void SetItem(ItemType item)
        {
            // 选中同一件时保留显式传入的持有者；换件时才回退到列表里的第一处来源
            Person holder = item != null && item == selectedItem
                ? selectedHolder
                : FindHolderInList(item);
            SetItem(item, holder);
        }

        /// <summary>
        /// 选择宝物并显式指定持有者。道具选择器给每一行都做了独立副本，
        /// 回调时必须把“真实道具 + 该行持有者”一起传回来，才能正确区分授予 / 没收 / 转授。
        /// </summary>
        /// <param name="item">真实道具（不是选择器的临时副本）</param>
        /// <param name="holder">持有者；null = 国库</param>
        public void SetItem(ItemType item, Person holder)
        {
            selectedItem = item;
            selectedHolder = item != null ? holder : null;
            RefreshPreview();
        }

        /// <summary>选择目标武将（右侧列表）</summary>
        /// <param name="person">目标武将</param>
        public void SetTargetPerson(Person person)
        {
            personList.Clear();
            if (person != null)
                personList.Add(person);
            RefreshPreview();
        }

        /// <summary>
        /// 重新计算拒绝原因与提示。转授只预校验"没收原持有者 + 目标武将合法 + 技巧点够一次"，
        /// 真正的授予校验在没收执行后再做一次（此时宝物已回国库）。
        /// </summary>
        public void RefreshPreview()
        {
            blockReason = ItemGrantRules.ReasonNone;
            hintText = "";

            City city = TargetCity;
            if (selectedItem == null)
            {
                blockReason = "没有可操作的宝物";
                return;
            }
            if (TargetPerson == null)
            {
                blockReason = "没有可作为对象的武将";
                return;
            }
            if (city == null || city.BelongCorps == null || city.BelongForce == null)
            {
                blockReason = "当前城市不能执行人事工作";
                return;
            }
            if (city.BelongCorps.ActionPoint < ActionCost)
            {
                blockReason = $"行动力不足（需要 {ActionCost}，当前 {city.BelongCorps.ActionPoint}）";
                return;
            }

            string reason;
            switch (CurrentOperation)
            {
                case GrantOperation.Grant:
                    if (!ItemGrantRules.CanGrant(city, TargetPerson, selectedItem, out reason))
                    {
                        blockReason = reason;
                        return;
                    }
                    break;

                case GrantOperation.Confiscate:
                    if (!ItemGrantRules.CanConfiscate(city, TargetPerson, selectedItem, out reason, false))
                    {
                        blockReason = reason;
                        return;
                    }
                    break;

                case GrantOperation.Transfer:
                    Person holder = GetHolder(selectedItem);
                    if (holder == null)
                    {
                        blockReason = "宝物来源异常，请重新选择";
                        return;
                    }
                    if (!ItemGrantRules.CanConfiscate(city, holder, selectedItem, out reason, false))
                    {
                        blockReason = reason;
                        return;
                    }
                    if (!ItemGrantRules.IsGrantTarget(TargetPerson, city))
                    {
                        blockReason = TargetPerson.BelongCity != city
                            ? ItemGrantRules.ReasonNotInCity : ItemGrantRules.ReasonNotBelong;
                        return;
                    }
                    if (!ItemGrantRules.CanPayTechnique(city.BelongForce))
                    {
                        blockReason = ItemGrantRules.ReasonNotEnoughTechnique;
                        return;
                    }
                    break;

                default:
                    blockReason = "请选择一件宝物";
                    return;
            }

            hintText = $"本次消耗行动力 {ActionCost}（余 {ActionPoint}）；" +
                       $"技巧点每次变更 {ItemGrantRules.GetTechniqueCost()}（余 {TechniquePoint}）";
        }

        /// <summary>
        /// 生成二次确认文案，交给 GameDialog 显示。
        /// </summary>
        /// <returns>形如"确定把 X 授予 Y？"的中文描述</returns>
        public string BuildConfirmText()
        {
            if (selectedItem == null || TargetPerson == null)
                return "";

            string itemName = selectedItem.Name;
            string targetName = TargetPerson.Name;
            string actionText;
            switch (CurrentOperation)
            {
                case GrantOperation.Grant:
                    actionText = $"把「{itemName}」授予 {targetName}";
                    break;
                case GrantOperation.Confiscate:
                    actionText = $"把 {targetName} 的「{itemName}」没收回国库";
                    break;
                case GrantOperation.Transfer:
                    Person holder = GetHolder(selectedItem);
                    string holderName = holder != null ? holder.Name : "原持有者";
                    actionText = $"把 {holderName} 的「{itemName}」转授给 {targetName}（先没收再授予）";
                    break;
                default:
                    return "";
            }

            return $"确定{actionText}？\n本次消耗行动力 {ActionCost}。";
        }

        /// <summary>
        /// 二次确认通过后真正执行：按操作类型派发，成功后扣行动力并重建列表。
        /// 转授时若"没收后授予"意外失败，宝物留在国库（不会丢失），并写警告日志。
        /// </summary>
        /// <returns>执行成功返回 true</returns>
        public bool ConfirmAndExecute()
        {
            RefreshPreview();
            if (!CanConfirm)
                return false;

            City city = TargetCity;
            string reason;
            switch (CurrentOperation)
            {
                case GrantOperation.Grant:
                    if (!city.JobGrantItem(TargetPerson, selectedItem))
                        return false;
                    break;

                case GrantOperation.Confiscate:
                    if (!city.JobConfiscateItem(TargetPerson, selectedItem))
                        return false;
                    break;

                case GrantOperation.Transfer:
                    {
                        Person holder = GetHolder(selectedItem);
                        if (holder == null)
                            return false;

                        // ① 从原持有者（可能是外城 / 出征武将）取回，checkInCity = false
                        ItemType taken = ItemGrantRules.Confiscate(city, holder, selectedItem, out reason, false);
                        if (taken == null)
                        {
                            Sango.Log.Warning($"[授予没收]没收{holder.Name}的{selectedItem.Name}失败：{reason}");
                            return false;
                        }

                        // ② 授予新武将：此时宝物已回国库，CanGrant 会重新校验
                        if (!city.JobGrantItem(TargetPerson, selectedItem))
                        {
                            // 失败不回滚到原持有者：宝物已在国库，至少不会丢
                            Sango.Log.Warning($"[授予没收]{holder.Name}→{TargetPerson.Name} 转授失败，宝物已留在国库。");
                            RefreshItemList();
                            return false;
                        }
                        Sango.Log.Info($"@内政@[{city.BelongForce.Name}]<{city.Name}>从{holder.Name}没收" +
                                       $"{selectedItem.Name}并授予{TargetPerson.Name}，消耗行动力 {ActionCost}");
                    }
                    break;

                default:
                    return false;
            }

            city.BelongCorps.ReduceActionPoint(ActionCost);
            GameMedia.Instance.PlayDoAcitonSfx();

            // 列表来源变化（国库 / 持有者）后整表重建，选中项回到首件
            RefreshItemList();
            return true;
        }

        /// <summary>
        /// 由窗口"确定"按钮调用：只用做二次确认前的门禁，不在这里扣费。
        /// 基类 DoJob 默认会 Done() 关窗，本功能是连续管理面板，故覆盖为空。
        /// </summary>
        public override void DoJob()
        {
            // 实际执行在 ConfirmAndExecute()，由确认弹窗的回调触发
        }

        public CityGrantItem()
        {
            customTitleName = "授予没收";

            // 授予没收的默认武将列固定为：名字 / 忠诚 / 武器 / 铠甲 / 坐骑 / 宝物 /
            // 军团 / 所在 / 身份 / 功绩。名字与坐骑用副本改表头，避免影响其他界面的
            // “武将”“马匹”列名；其余列直接复用 PersonSortFunction 的统一口径。
            PersonSortFunction.SortTitle nameTitle = PersonSortFunction.SortByName.Copy();
            nameTitle.name = "名字";
            PersonSortFunction.SortTitle mountTitle = PersonSortFunction.SortByEquippedHorse.Copy();
            mountTitle.name = "坐骑";

            customTitleList = new List<ObjectSortTitle>()
            {
                nameTitle,
                PersonSortFunction.SortByLoyalty,
                PersonSortFunction.SortByEquippedWeapon,
                PersonSortFunction.SortByEquippedArmor,
                mountTitle,
                PersonSortFunction.SortByEquippedTreasure,
                PersonSortFunction.SortByBelongCorps,
                PersonSortFunction.SortByCurrentCity,
                PersonSortFunction.SortByState,
                PersonSortFunction.SortByMerit,
            };
            // 一个入口取代原来的两个：授予宝物(2600) / 没收宝物(2610)
            customMenuName = "人事/授予没收";
            customMenuOrder = 2600;
            windowName = "window_item_grant";
        }
    }
}
