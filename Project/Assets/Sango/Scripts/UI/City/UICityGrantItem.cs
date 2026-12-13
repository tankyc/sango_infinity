using Sango.Core.Player;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

using Sango.Core; namespace Sango.UI
{
    /// <summary>
    /// 都市人事「授予没收」窗口（prefab：<c>Assets/UI/Prefab/window_item_grant.prefab</c>）。
    ///
    /// 【布局（沿用原授予/没收窗口的三栏）】
    ///   左：不再铺开全量道具；只保留“选择宝物”入口，点开通用道具选择器
    ///   中：选中珍品的详情（图标 / 品级 / 五维加成 / 特效 / 说明）+ 操作预览
    ///   右：目标武将（头像、姓名、忠诚、当前装备），点"选择武将"走既有的 PersonSelectSystem
    ///   底：行动力 / 技巧点消耗、拒绝原因 / 软提示、确定 / 取消
    ///
    /// 【道具选择器】候选 = 国库珍品 + 全势力在职武将身上的珍品（含已装备）。
    ///   每个“道具 + 持有者”组合生成一条临时行，所以同名同道具由不同人持有时会分开展示；
    ///   重新打开时优先恢复当前选中的道具与持有者，找不到时才回退到“武将持有但未装备”的一条。
    ///
    /// 【二次确认】点"确定"不直接改数据，而是弹 GameDialog（Normal 样式）显示操作后果，
    ///   玩家再点"确定"才调 <see cref="CityGrantItem.ConfirmAndExecute"/>；
    ///   点"取消"只关弹窗，窗口保持不动。
    ///
    /// 【连续操作】执行成功后窗口不关闭，可继续给其他武将调配，每次都扣 10 行动力。
    ///
    /// 【职责边界】窗口只显示 <see cref="CityGrantItem"/> 的现成状态，自己不判断规则、
    ///   不修改游戏数据；二次确认弹窗的回调里才调用系统执行。
    /// </summary>
    public class UICityGrantItem : UGUIWindow
    {
        /// <summary>窗口标题（"授予没收"）</summary>
        public Text windowTitle;

        /// <summary>左侧入口提示（"全势力宝物"，仅文案，不再承载全量列表）</summary>
        public Text itemListTip;

        /// <summary>旧左栏珍品格模板；字段保留以兼容已有预制体，运行时不再实例化</summary>
        public UIBuildingTypeItem itemCellTemplate;

        /// <summary>旧左栏滚动区；字段保留以兼容已有预制体，运行时统一隐藏</summary>
        public ScrollRect itemScrollRect;

        /// <summary>旧左栏空列表提示；字段保留以兼容已有预制体，运行时统一隐藏</summary>
        public Text emptyItemLabel;

        // ==================== 中间：珍品详情 ====================

        /// <summary>珍品大图标</summary>
        public RawImage detailIcon;
        /// <summary>珍品名称（带品级颜色）</summary>
        public Text detailName;
        /// <summary>品级星级（★★★★★）</summary>
        public Text detailGrade;
        /// <summary>五维加成</summary>
        public Text detailBonus;
        /// <summary>附加特技（features）</summary>
        public Text detailFeature;
        /// <summary>道具说明（desc）</summary>
        public Text detailDesc;
        /// <summary>操作预览（授予 / 没收 / 转授 + 行动力、技巧点结算）</summary>
        public Text loyaltyChangeLabel;

        // ==================== 右：目标武将 ====================

        /// <summary>目标武将格（头像 / 姓名 / 特技）</summary>
        public UIPersonItem targetPersonItem;

        /// <summary>打开武将选择器的按钮（来自 personStatus_selectBtn 预制体）</summary>
        public Button targetPersonSelectBtn;
        /// <summary>目标武将忠诚</summary>
        public Text targetPersonLoyalty;
        /// <summary>目标武将当前装备概览</summary>
        public Text targetPersonEquip;

        // ==================== 底：消耗与确认 ====================

        /// <summary>行动力消耗显示</summary>
        public UITextField action_value;
        /// <summary>消耗标题（"行动力"）</summary>
        public Text actionTitleLabel;
        /// <summary>不能确认的原因（红字）</summary>
        public Text blockReasonLabel;
        /// <summary>软提示（黄字，不阻止确认）</summary>
        public Text hintLabel;
        public Button sureButton;
        public Button cancelButton;

        public UIStatusItem statusItem;

        /// <summary>当前正在操作的授予没收系统</summary>
        CityGrantItem currentSystem;

        /// <summary>
        /// 道具选择器临时行 → 真实道具 / 持有者。
        /// 选择器按 SangoObject 引用判断勾选，每行必须是独立实例；
        /// 回调时再用本表把选中行还原成系统层能执行的真实数据。
        /// </summary>
        Dictionary<ItemType, ItemSelectInfo> itemSelectInfos;

        /// <summary>道具选择器一行的来源信息</summary>
        class ItemSelectInfo
        {
            /// <summary>真实道具（剧本数据对象，不是选择器的临时副本）</summary>
            public readonly ItemType Item;

            /// <summary>持有者；null = 国库</summary>
            public readonly Person Holder;

            /// <summary>构造一行来源信息</summary>
            /// <param name="item">真实道具</param>
            /// <param name="holder">持有者；null = 国库</param>
            public ItemSelectInfo(ItemType item, Person holder)
            {
                Item = item;
                Holder = holder;
            }
        }

        public override void OnOpen()
        {
            currentSystem = GameSystemManager.Instance.CurrentCommand as CityGrantItem;
            if (currentSystem == null)
            {
                Sango.Log.Warning("window_item_grant 打开时当前系统不是授予没收系统，窗口将关闭。");
                Close();
                return;
            }

            if (windowTitle != null)
                windowTitle.text = currentSystem.customTitleName;
            if (itemListTip != null)
                itemListTip.text = "全势力宝物";
            if (actionTitleLabel != null)
                actionTitleLabel.text = "行动力";
            if (sureButton != null)
            {
                Text sureLabel = sureButton.GetComponentInChildren<Text>();
                if (sureLabel != null)
                    sureLabel.text = "确定";
            }

            BindButtons();
            RefreshAll();
        }

        /// <summary>
        /// 运行期绑定按钮事件：先 RemoveAllListeners 避免重复 Open 时叠加回调。
        /// </summary>
        void BindButtons()
        {
            if (sureButton != null)
            {
                sureButton.onClick.RemoveAllListeners();
                sureButton.onClick.AddListener(OnSure);
            }

            if (cancelButton != null)
            {
                cancelButton.onClick.RemoveAllListeners();
                cancelButton.onClick.AddListener(OnCancel);
            }

            if (targetPersonSelectBtn != null)
            {
                targetPersonSelectBtn.onClick.RemoveAllListeners();
                targetPersonSelectBtn.onClick.AddListener(OnSelectTargetPerson);
            }
        }

        /// <summary>整窗刷新：隐藏旧左栏 → 详情 → 武将格 → 底部</summary>
        public void RefreshAll()
        {
            if (currentSystem == null)
                return;

            HideItemList();
            RefreshDetail();
            RefreshTargetPerson();
            RefreshBottom();
        }

        /// <summary>
        /// 隐藏旧左栏全量列表。宝物改由通用选择器展示，
        /// 本窗口只保留选中项的详情，不再重复铺一份所有道具。
        /// </summary>
        void HideItemList()
        {
            if (itemScrollRect != null)
                itemScrollRect.gameObject.SetActive(false);
            if (emptyItemLabel != null)
                emptyItemLabel.gameObject.SetActive(false);
        }

        /// <summary>刷新中间详情区（无选中珍品时整体隐藏）</summary>
        void RefreshDetail()
        {
            ItemType item = currentSystem.selectedItem;
            bool has = item != null;

            if (detailName != null)
                detailName.text = has ? item.ColorName : "";
            if (detailGrade != null)
                detailGrade.text = has ? new string('★', Mathf.Clamp(item.grade, 0, 5)) : "";
            if (detailBonus != null)
                detailBonus.text = has ? BuildBonusText(item) : "";
            if (detailFeature != null)
                detailFeature.text = has ? BuildFeatureText(item) : "";
            if (detailDesc != null)
                detailDesc.text = has ? (string.IsNullOrEmpty(item.desc) ? "" : item.desc) : "";
            if (detailIcon != null)
            {
                detailIcon.enabled = has;
                detailIcon.texture = has ? GameRenderHelper.LoadItemIcon(item.icon) : null;
            }
        }

        /// <summary>刷新右侧目标武将格</summary>
        void RefreshTargetPerson()
        {
            Person person = currentSystem.TargetPerson;

            if (targetPersonItem != null)
                targetPersonItem.SetPerson(person);

            if (targetPersonLoyalty != null)
                // 忠诚显示截断到 100：内部值域 0..255（Person.MaxLoyalty），超额部分不对玩家展示
                targetPersonLoyalty.text = person != null ? $"忠诚 {System.Math.Min(100, person.loyalty)}" : "";

            if (targetPersonEquip != null)
                targetPersonEquip.text = person != null ? BuildEquipText(person) : "";

            statusItem?.SetPerson(person);
        }

        /// <summary>刷新行动力 / 技巧点预览与底部按钮</summary>
        void RefreshBottom()
        {
            if (action_value != null)
                action_value.text = $"{currentSystem.ActionCost}/{currentSystem.ActionPoint}";

            if (loyaltyChangeLabel != null)
            {
                // 字段名沿用旧 prefab 绑定（原"忠诚变化预览"），现用于展示操作预览。
                // 改名会断掉预制体的序列化引用，所以不改字段名，只改内容。
                if (!currentSystem.CanConfirm)
                {
                    loyaltyChangeLabel.text = "";
                }
                else
                {
                    string opName;
                    switch (currentSystem.CurrentOperation)
                    {
                        case CityGrantItem.GrantOperation.Grant:
                            opName = "授予";
                            break;
                        case CityGrantItem.GrantOperation.Confiscate:
                            opName = "没收";
                            break;
                        case CityGrantItem.GrantOperation.Transfer:
                            opName = "转授（先没收后授予，技巧点按两次计）";
                            break;
                        default:
                            opName = "";
                            break;
                    }
                    int times = currentSystem.CurrentOperation == CityGrantItem.GrantOperation.Transfer ? 2 : 1;
                    loyaltyChangeLabel.text = $"{opName}　行动力 -{currentSystem.ActionCost}　" +
                                              $"技巧点 -{ItemGrantRules.GetTechniqueCost() * times}";
                }
            }

            if (blockReasonLabel != null)
            {
                bool blocked = !string.IsNullOrEmpty(currentSystem.blockReason);
                blockReasonLabel.gameObject.SetActive(blocked);
                blockReasonLabel.text = blocked ? currentSystem.blockReason : "";
            }

            if (hintLabel != null)
            {
                bool hasHint = !string.IsNullOrEmpty(currentSystem.hintText);
                hintLabel.gameObject.SetActive(hasHint);
                hintLabel.text = hasHint ? currentSystem.hintText : "";
            }

            if (sureButton != null)
                sureButton.interactable = currentSystem.CanConfirm;
        }

        /// <summary>
        /// 构建道具选择器候选：国库珍品 + 全势力在职武将身上的珍品（含已装备）。
        /// 每个“道具 + 持有者”都生成独立临时行，同名同道具由不同人持有时分开展示。
        /// </summary>
        /// <param name="force">当前势力</param>
        /// <param name="preferredRow">回退预选行；优先当前已选道具，找不到时才用它</param>
        /// <returns>候选行列表</returns>
        List<ItemType> BuildSelectableRows(Force force, out ItemType preferredRow)
        {
            List<ItemType> rows = new List<ItemType>();
            // out 参数不能被 lambda 捕获，先用局部变量收集，方法末尾再写回 out
            ItemType preferred = null;
            preferredRow = null;
            if (force == null)
                return rows;

            // 负数行号只在选择器内作稳定排序兜底，绝不写回剧本数据
            int nextRowId = -1000000;

            // ① 国库（持有者 null）
            List<ItemType> treasury = new List<ItemType>();
            ItemGrantRules.GetGrantItemList(force, treasury);
            for (int i = 0; i < treasury.Count; i++)
                AddSelectableRow(rows, treasury[i], null, ref nextRowId);

            // ② 全势力在职武将（含外城 / 出征武将；这里只负责展示，没收时系统层会放开城市限制）
            force.ForEachPerson(person =>
            {
                if (!ItemGrantRules.IsForceMember(person, force))
                    return;

                List<ItemType> owned = new List<ItemType>();
                ItemGrantRules.GetConfiscatableItems(person, owned);
                for (int i = 0; i < owned.Count; i++)
                {
                    ItemType row = AddSelectableRow(rows, owned[i], person, ref nextRowId);
                    if (preferred == null && row != null && !IsEquipped(person, owned[i]))
                        preferred = row;
                }
            });

            // 没有“持有但未装备”的道具时仍给出第一项作为预选，减少一次多余点击
            if (preferred == null && rows.Count > 0)
                preferred = rows[0];
            preferredRow = preferred;
            return rows;
        }

        /// <summary>
        /// 按“真实道具 + 持有者”精确查找选择器行，用于重新打开选择器时恢复原来的选中项。
        /// 同一件道具可能被多人持有，所以不能只比道具引用。
        /// </summary>
        /// <param name="item">真实道具</param>
        /// <param name="holder">持有者；null = 国库</param>
        /// <returns>匹配的临时行；找不到返回 null</returns>
        ItemType FindSelectableRow(ItemType item, Person holder)
        {
            if (item == null || itemSelectInfos == null)
                return null;

            foreach (KeyValuePair<ItemType, ItemSelectInfo> pair in itemSelectInfos)
            {
                if (ReferenceEquals(pair.Value.Item, item) && ReferenceEquals(pair.Value.Holder, holder))
                    return pair.Key;
            }
            return null;
        }

        /// <summary>为一件道具 + 一个持有者生成独立选择行</summary>
        /// <param name="rows">候选行列表</param>
        /// <param name="source">真实道具</param>
        /// <param name="holder">持有者；null = 国库</param>
        /// <param name="nextRowId">自增的临时行 Id</param>
        /// <returns>生成的临时行；源道具为空时返回 null</returns>
        ItemType AddSelectableRow(List<ItemType> rows, ItemType source, Person holder, ref int nextRowId)
        {
            if (rows == null || source == null)
                return null;

            ItemType row = source.CreateRuntimeRowCopy();
            row.Id = nextRowId--;
            rows.Add(row);

            if (itemSelectInfos != null)
                itemSelectInfos[row] = new ItemSelectInfo(source, holder);
            return row;
        }

        /// <summary>
        /// 道具是否正装在武将的某个栏位上（按引用判断，不用 Id：同一 Id 可能属于不同持有者行）。
        /// 只有“持有但未装备”的行才进入回退预选（当前已选道具找不到时才使用）。
        /// </summary>
        /// <param name="person">持有武将</param>
        /// <param name="item">道具</param>
        /// <returns>已装备返回 true</returns>
        static bool IsEquipped(Person person, ItemType item)
        {
            if (person == null || item == null)
                return false;

            return ReferenceEquals(person.EquippedWeapon, item)
                || ReferenceEquals(person.EquippedArmor, item)
                || ReferenceEquals(person.EquippedHorse, item)
                || ReferenceEquals(person.EquippedTreasure, item);
        }

        /// <summary>
        /// 打开武将选择器。
        /// 复用通用对象选择系统（与兵装生产同一套），限本城可操作武将、单选。
        /// </summary>
        public void OnSelectTargetPerson()
        {
            if (currentSystem == null || currentSystem.targetList.Count == 0)
                return;

            GameSystem.GetSystem<PersonSelectSystem>().Start(currentSystem.targetList,
                currentSystem.personList, 1, OnTargetPersonChange,
                currentSystem.customTitleList, currentSystem.customTitleName);
        }

        /// <summary>武将选择回调</summary>
        /// <param name="personList">已被选中的武将（最多 1 个）</param>
        public void OnTargetPersonChange(List<Person> personList)
        {
            if (currentSystem == null)
                return;

            currentSystem.SetTargetPerson(personList != null && personList.Count > 0 ? personList[0] : null);
            RefreshAll();
        }

        /// <summary>
        /// 点"确定"：先做门禁，再弹二次确认框。
        /// 不在这一步修改任何数据；只有确认回调里才执行。
        /// </summary>
        public void OnSure()
        {
            if (currentSystem == null || !currentSystem.CanConfirm)
                return;

            string confirmText = currentSystem.BuildConfirmText();
            if (string.IsNullOrEmpty(confirmText))
                return;

            GameDialog.Instance.Open(GameDialog.DialogStyle.Normal, confirmText, OnConfirmed, cancelAction: null);
        }

        /// <summary>二次确认回调：真正执行操作并刷新整窗</summary>
        void OnConfirmed()
        {
            if (currentSystem == null)
                return;

            if (currentSystem.ConfirmAndExecute())
                RefreshAll();
        }

        /// <summary>取消（退出当前工作）</summary>
        public void OnCancel()
        {
            if (currentSystem == null)
            {
                Close();
                return;
            }

            currentSystem.Exit();
        }

        // ==================== 文本拼装 ====================

        /// <summary>五维加成文本（只列非 0 项；全部为 0 时显示"无能力加成"）</summary>
        static string BuildBonusText(ItemType item)
        {
            // 文本口径统一由 ItemType.GetBonusText 提供 —— 国库预览列表的「能力加成」列用的是同一段，
            // 两处各拼一套的话，改文案 / 加属性时必然漏一处。
            if (item == null)
                return "无能力加成";

            string text = item.GetBonusText();
            return string.IsNullOrEmpty(text) ? "无能力加成" : text;
        }

        /// <summary>附加特技文本（features 未配时显示"无"）</summary>
        static string BuildFeatureText(ItemType item)
        {
            Sango.Core.SangoObjectList<Feature> features = item != null ? item.features : null;
            if (features == null || features.Count == 0)
                return "无附加特技";

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < features.Count; i++)
            {
                Feature feature = features[i];
                if (feature == null)
                    continue;
                if (sb.Length > 0)
                    sb.Append("、");
                sb.Append(feature.Name);
            }

            return sb.Length == 0 ? "无附加特技" : sb.ToString();
        }

        /// <summary>目标武将当前装备概览</summary>
        static string BuildEquipText(Person person)
        {
            return $"武器：{NameOf(person.EquippedWeapon)}   铠甲：{NameOf(person.EquippedArmor)}\n" +
                   $"马匹：{NameOf(person.EquippedHorse)}   宝物：{NameOf(person.EquippedTreasure)}";
        }

        /// <summary>取道具名；为空时显示"－"</summary>
        static string NameOf(ItemType item)
        {
            return item != null ? item.Name : "－";
        }

        /// <summary>从选择器临时行取回真实道具；找不到时返回 null</summary>
        /// <param name="row">选择器临时行</param>
        /// <returns>真实道具</returns>
        ItemType GetRowItem(ItemType row)
        {
            if (row == null || itemSelectInfos == null)
                return null;
            ItemSelectInfo info;
            return itemSelectInfos.TryGetValue(row, out info) ? info.Item : null;
        }

        /// <summary>从选择器临时行取回持有者；找不到时按国库处理</summary>
        /// <param name="row">选择器临时行</param>
        /// <returns>持有武将或 null</returns>
        Person GetRowHolder(ItemType row)
        {
            if (row == null || itemSelectInfos == null)
                return null;
            ItemSelectInfo info;
            return itemSelectInfos.TryGetValue(row, out info) ? info.Holder : null;
        }

        /// <summary>
        /// 该行对应道具在当前来源里的数量：国库行取国库库存，武将行取该武将背包账本。
        /// 数量不缓存在临时行上，打开选择器时现算，避免显示过期数字。
        /// </summary>
        /// <param name="row">选择器临时行</param>
        /// <param name="force">当前势力（国库行取数用）</param>
        /// <returns>数量，异常时 0</returns>
        int GetRowCount(ItemType row, Force force)
        {
            ItemSelectInfo info;
            if (row == null || itemSelectInfos == null || !itemSelectInfos.TryGetValue(row, out info)
                || info.Item == null)
                return 0;

            if (info.Holder == null)
                return force != null && force.Treasury != null ? force.Treasury.GetNumber(info.Item) : 0;

            return info.Holder.itemStore != null ? info.Holder.itemStore.GetNumber(info.Item) : 0;
        }

        /// <summary>持有者列文本：国库行显示“国库”，武将行显示姓名</summary>
        /// <param name="row">选择器临时行</param>
        /// <returns>持有者文本</returns>
        string GetRowHolderName(ItemType row)
        {
            if (row == null || itemSelectInfos == null)
                return "—";
            ItemSelectInfo info;
            if (!itemSelectInfos.TryGetValue(row, out info))
                return "—";
            return info.Holder != null ? info.Holder.Name : "国库";
        }

        /// <summary>种类列：大类 / 小类都翻译成中文，避免直接漏出枚举数字</summary>
        /// <param name="item">真实道具</param>
        /// <returns>种类文本</returns>
        static string BuildKindText(ItemType item)
        {
            if (item == null)
                return "—";

            if (item.IsEquipment())
            {
                switch ((EquipmentKind)item.subKind)
                {
                    case EquipmentKind.Weapon: return "装备/武器";
                    case EquipmentKind.Armor: return "装备/铠甲";
                    case EquipmentKind.Horse: return "装备/马匹";
                    default: return $"装备/{item.subKind}";
                }
            }

            if (item.IsTreasure())
            {
                switch ((TreasureKind)item.subKind)
                {
                    case TreasureKind.FamousHorse: return "宝物/名马";
                    case TreasureKind.Sword: return "宝物/宝剑";
                    case TreasureKind.LongWeapon: return "宝物/长柄武器";
                    case TreasureKind.HiddenWeapon: return "宝物/暗器";
                    case TreasureKind.Bow: return "宝物/宝弓";
                    case TreasureKind.Book: return "宝物/书籍";
                    case TreasureKind.Jade: return "宝物/玉器";
                    case TreasureKind.Curio: return "宝物/珍玩";
                    case TreasureKind.TroopTally: return "宝物/兵符";
                    case TreasureKind.Armor: return "宝物/铠甲";
                    default: return $"宝物/{item.subKind}";
                }
            }

            switch ((ItemKindType)item.kind)
            {
                case ItemKindType.Weapon: return "兵器";
                case ItemKindType.Horse: return "战马";
                case ItemKindType.Machine: return "器械";
                case ItemKindType.Boat: return "船";
                default: return item.kind.ToString();
            }
        }

        /// <summary>效果说明列：五维加成 + 附加特技 + 配置说明，跟详情面板同一套文本来源</summary>
        /// <param name="item">真实道具</param>
        /// <returns>效果说明文本</returns>
        static string BuildEffectText(ItemType item)
        {
            if (item == null)
                return "—";

            List<string> parts = new List<string>();
            string bonus = item.GetBonusText();
            if (!string.IsNullOrEmpty(bonus))
                parts.Add(bonus);

            string featureText = BuildFeatureText(item);
            if (featureText != "无附加特技")
                parts.Add("特技：" + featureText);

            if (!string.IsNullOrEmpty(item.desc))
                parts.Add(item.desc);

            return parts.Count > 0 ? string.Join("；", parts) : "无特殊效果";
        }

        /// <summary>
        /// 构建选择器的六列：名字 / 数量 / 品级 / 种类 / 持有者 / 效果说明。
        /// 数量与持有者不属于道具自身，必须用闭包固定本次打开时的来源映射与势力。
        /// </summary>
        /// <param name="force">当前势力</param>
        /// <returns>列定义列表</returns>
        List<ObjectSortTitle> BuildItemSortTitles(Force force)
        {
            List<ObjectSortTitle> titles = new List<ObjectSortTitle>();

            // 名字列沿用国库预览的品级着色与排序口径，并固定为 8 个字的宽度。
            // 不用 isNameColumn：那会按剧本全局“名字最大字数”伸缩，不能保证 8 字。
            ItemTypeSortFunction.SortTitle nameTitle = ItemTypeSortFunction.SortByColorName.Copy();
            nameTitle.name = "名字";
            nameTitle.isNameColumn = false;
            nameTitle.width = 8.0f;
            titles.Add(nameTitle);

            titles.Add(new ItemTypeSortFunction.SortTitle()
            {
                name = "数量",
                width = 2.5f,
                valueStrGetCall = row => GetRowCount(row, force).ToString(),
                valueSortFunc = (a, b) => GetRowCount(a, force).CompareTo(GetRowCount(b, force)),
                valueObjGet = row => GetRowCount(row, force),
            });

            // 品级紧跟在数量之后；直接复用道具星级列（★ × grade，无品级显示「—」）
            ItemTypeSortFunction.SortTitle gradeTitle = ItemTypeSortFunction.SortByGradeStars.Copy();
            gradeTitle.name = "品级";
            titles.Add(gradeTitle);

            titles.Add(new ItemTypeSortFunction.SortTitle()
            {
                name = "种类",
                width = 6.0f, // 原 4 字宽 + 2 字
                valueStrGetCall = row => BuildKindText(GetRowItem(row)),
                valueSortFunc = (a, b) => string.Compare(
                    BuildKindText(GetRowItem(a)), BuildKindText(GetRowItem(b)), System.StringComparison.Ordinal),
                valueObjGet = row => BuildKindText(GetRowItem(row)),
            });

            titles.Add(new ItemTypeSortFunction.SortTitle()
            {
                name = "持有者",
                width = 4.0f,
                valueStrGetCall = row => GetRowHolderName(row),
                valueSortFunc = (a, b) => string.Compare(
                    GetRowHolderName(a), GetRowHolderName(b), System.StringComparison.Ordinal),
                valueObjGet = row => GetRowHolderName(row),
            });

            titles.Add(new ItemTypeSortFunction.SortTitle()
            {
                name = "效果说明",
                width = 50.0f, // 支持 50 个字
                alignment = (int)UnityEngine.TextAnchor.MiddleLeft,
                valueStrGetCall = row => BuildEffectText(GetRowItem(row)),
                valueSortFunc = (a, b) => string.Compare(
                    BuildEffectText(GetRowItem(a)), BuildEffectText(GetRowItem(b)), System.StringComparison.Ordinal),
                valueObjGet = row => BuildEffectText(GetRowItem(row)),
            });

            return titles;
        }

        /// <summary>道具选择器确认回调：临时行 → 真实道具 + 持有者 → 系统层选中状态</summary>
        /// <param name="selectedRows">已选中的临时行（单选，最多 1 条）</param>
        void OnSelectableItemConfirmed(List<ItemType> selectedRows)
        {
            if (currentSystem == null || itemSelectInfos == null)
                return;
            if (selectedRows == null || selectedRows.Count == 0)
                return;

            ItemType row = selectedRows[0];
            ItemSelectInfo info;
            if (!itemSelectInfos.TryGetValue(row, out info) || info.Item == null)
            {
                Sango.Log.Warning("[授予没收]道具选择结果无法映射回真实道具，已忽略。");
                return;
            }

            currentSystem.SetItem(info.Item, info.Holder);
            RefreshAll();
        }

        /// <summary>
        /// 左栏“选择宝物”按钮：打开通用道具选择器，单选一件全势力珍品。
        /// 候选含国库与所有在职武将身上（含已装备）的珍品，按“道具 + 持有者”分行；
        /// 重新打开时优先恢复当前选中的道具与持有者，找不到才回退到“武将持有但未装备”的道具。
        /// </summary>
        public void OnSelectItemButton()
        {
            if (currentSystem == null || currentSystem.TargetCity == null)
            {
                Sango.Log.Warning("[授予没收]窗口未绑定当前城市，无法打开宝物选择器。");
                return;
            }

            ItemTypeSelectSystem selectSystem = GameSystem.GetSystem<ItemTypeSelectSystem>();
            if (selectSystem == null)
            {
                Sango.Log.Error("[授予没收]ItemTypeSelectSystem 未注册，无法打开宝物选择器。");
                return;
            }

            Force force = currentSystem.TargetCity.BelongForce;
            itemSelectInfos = new Dictionary<ItemType, ItemSelectInfo>();

            ItemType preferredRow;
            List<ItemType> rows = BuildSelectableRows(force, out preferredRow);
            if (rows.Count == 0)
            {
                Sango.Log.Warning("[授予没收]当前势力没有可授予 / 没收的宝物。");
                return;
            }

            // 重新打开时优先恢复原来的选中项；原项已不在候选（被没收 / 转移等）才回退
            ItemType currentRow = FindSelectableRow(currentSystem.selectedItem, currentSystem.selectedHolder);
            ItemType preselectRow = currentRow != null ? currentRow : preferredRow;
            List<ItemType> preselect = preselectRow != null
                ? new List<ItemType>() { preselectRow }
                : new List<ItemType>();

            selectSystem.Start(
                rows,
                preselect,
                1,
                OnSelectableItemConfirmed,
                BuildItemSortTitles(force),
                "全势力宝物",
                -1,    // 保持“国库 → 武将”的构建顺序，玩家可再点表头排序
                false, // 这是选择而不是浏览，保留勾选与确定按钮
                true); // 列已固定为需求六列，不显示多余的排序组表卡
        }
    }
}
