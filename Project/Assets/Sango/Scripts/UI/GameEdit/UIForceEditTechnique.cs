using Sango.Core;
using Sango.Core.Player;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Sango.UI
{
    /// <summary>
    /// 势力技巧编辑窗口（window_edit_force_technique）- 用技巧树（<see cref="UITechniqueArea"/>）勾选势力已掌握的技巧。
    ///
    /// 【交互】点树上的技巧节点 = 切换该技巧的「已掌握」状态（节点上的完成图标亮 / 灭）。
    /// 改动只记在**快照**（<c>HashSet&lt;int&gt;</c>）里：
    ///   · 「确定」→ 把快照与打开时的状态求差集后写回势力；
    ///   · 「取消 / ESC / 右键」→ 直接丢弃快照，势力数据完全不动。
    ///
    /// 【为什么用 UITechniqueArea】技巧树有等级列、前置连线、分系排布，
    /// 与「技巧表」「技巧研究」共用同一控件，布局与连线口径天然一致；
    /// 本类只接管「点击切换状态」和「确定时提交」。
    ///
    /// 【为什么确定时才写】<see cref="Force.GainTechnique"/> /
    /// <see cref="Force.RemoveTechnique"/> 不只是改列表，还会重建被动 actionList、
    /// 可建造建筑、可生产道具与城池部队属性；逐次落库既浪费，也会让「取消」变得不可能。
    ///
    /// 【编辑器口径】授予技巧不扣技巧点与资金，也不校验前置技巧 —— 树里所有节点都可点。
    /// </summary>
    public class UIForceEditTechnique : UGUIWindow
    {
        #region UI组件引用
        /// <summary>窗口标题（win_frame/title）</summary>
        public Text titleLabel;

        /// <summary>技巧树滚动区域</summary>
        public ScrollRect scrollRect;

        /// <summary>技巧树控件（布局与连线由它负责）</summary>
        public UITechniqueArea techniqueArea;

        /// <summary>等级标题的父节点（techniqueArea/techtitle）</summary>
        public RectTransform titleNode;

        /// <summary>确定按钮（win_frame/button_ok）- 提交快照</summary>
        public Button confirmButton;

        /// <summary>取消按钮（win_frame/button_cancel）- 丢弃快照</summary>
        public Button cancelButton;
        #endregion

        /// <summary>当前技巧编辑系统</summary>
        private ForceTechniqueEdit currentSystem;

        /// <summary>快照：当前界面上勾选为「已掌握」的技巧 Id</summary>
        private readonly HashSet<int> snapshotTechniques = new HashSet<int>();

        /// <summary>打开窗口时的技巧 Id（用于确定时求差集）</summary>
        private readonly HashSet<int> originalTechniques = new HashSet<int>();

        /// <summary>Id → 技巧 的索引（快照里存的是 Id，提交时需要对象）</summary>
        private readonly Dictionary<int, Technique> techniqueMap = new Dictionary<int, Technique>();

        /// <summary>本次生成的技巧节点（每次重建前清空）</summary>
        private readonly List<UITechniqueItem> techniqueItemList = new List<UITechniqueItem>();

        #region 窗口生命周期
        /// <summary>
        /// 初始化 - 解析 prefab 引用并绑定确定 / 取消。
        /// 窗口实例由窗口池复用，因此这里只做一次性的准备。
        /// </summary>
        protected override void Awake()
        {
            base.Awake();
            ResolveReferences();
        }

        /// <summary>
        /// 按路径解析 prefab 引用（只在字段为空时解析，允许 Inspector 手工绑定覆盖）。
        /// </summary>
        private void ResolveReferences()
        {
            if (titleLabel == null) titleLabel = GetComponent<Text>("root/win_frame/title");
            if (scrollRect == null) scrollRect = GetComponent<ScrollRect>("root/tech");
            if (techniqueArea == null) techniqueArea = GetComponent<UITechniqueArea>("root/tech/techniqueArea");
            if (titleNode == null) titleNode = GetComponent<RectTransform>("root/tech/techniqueArea/techtitle");

            if (confirmButton == null) confirmButton = GetComponent<Button>("root/win_frame/button_ok");
            if (cancelButton == null) cancelButton = GetComponent<Button>("root/win_frame/button_cancel");

            if (confirmButton != null) confirmButton.onClick.AddListener(OnConfirmButton);
            if (cancelButton != null) cancelButton.onClick.AddListener(OnCancelButton);
        }

        /// <summary>
        /// 窗口打开 - 接收 <see cref="ForceTechniqueEdit"/>，建立快照并重建技巧树。
        /// </summary>
        /// <param name="objects">参数列表 - objects[0] 为 ForceTechniqueEdit</param>
        public override void OnOpen(params object[] objects)
        {
            currentSystem = objects != null && objects.Length > 0 ? objects[0] as ForceTechniqueEdit : null;
            if (currentSystem == null || currentSystem.Target == null)
            {
                Log.Error("UIForceEditTechnique.OnOpen 传入的对象不是 ForceTechniqueEdit 或目标势力为空");
                return;
            }

            Force force = currentSystem.Target;
            LoadSnapshot(force);
            RebuildTree(force);
        }

        /// <summary>窗口关闭 - 释放系统引用（快照随下次打开重建）</summary>
        public override void OnClose()
        {
            base.OnClose();
            currentSystem = null;
            techniqueItemList.Clear();
            snapshotTechniques.Clear();
            originalTechniques.Clear();
            techniqueMap.Clear();
        }
        #endregion

        #region 快照
        /// <summary>
        /// 从势力当前的技巧列表建立快照。
        /// 同时建立 Id → Technique 索引：<see cref="Force.Techniques"/> 里的对象来自本剧本，
        /// 但如果某个技巧在技巧表里已不存在（MOD 改表后的旧档），仍然用势力列表里的对象来移除。
        /// </summary>
        /// <param name="force">目标势力</param>
        private void LoadSnapshot(Force force)
        {
            snapshotTechniques.Clear();
            originalTechniques.Clear();
            techniqueMap.Clear();

            Scenario scenario = GetScenario();
            if (scenario != null && scenario.CommonData != null && scenario.CommonData.Techniques != null)
            {
                scenario.CommonData.Techniques.ForEach(technique =>
                {
                    if (technique != null)
                        techniqueMap[technique.Id] = technique;
                });
            }

            if (force.Techniques != null)
            {
                force.Techniques.ForEach(technique =>
                {
                    if (technique == null)
                        return;
                    originalTechniques.Add(technique.Id);
                    snapshotTechniques.Add(technique.Id);
                    if (!techniqueMap.ContainsKey(technique.Id))
                        techniqueMap[technique.Id] = technique;
                });
            }
        }

        /// <summary>
        /// 把快照差异写回势力：先移除被取消的，再授予新勾选的。
        ///
        /// 【为什么先移除】<see cref="Force.RemoveTechnique"/> 会按当前技巧列表重建被动 actionList；
        /// 先移除可以让重建结果不受"本次新增技巧"影响，顺序更接近"改完再点确定"的直觉。
        /// </summary>
        /// <param name="force">目标势力</param>
        private void ApplySnapshot(Force force)
        {
            int addCount = 0;
            int removeCount = 0;

            foreach (int id in originalTechniques)
            {
                if (snapshotTechniques.Contains(id))
                    continue;
                Technique technique;
                if (techniqueMap.TryGetValue(id, out technique) && technique != null && force.RemoveTechnique(technique))
                    removeCount++;
            }

            foreach (int id in snapshotTechniques)
            {
                if (originalTechniques.Contains(id))
                    continue;
                Technique technique;
                if (techniqueMap.TryGetValue(id, out technique) && technique != null && force.GainTechnique(technique))
                    addCount++;
            }

            Log.Info($"技巧编辑：{force.Name} 保存完成，新增 {addCount} 项、移除 {removeCount} 项");

            // 提交后以当前快照为准，避免重复点击确定时重复求差集
            originalTechniques.Clear();
            originalTechniques.UnionWith(snapshotTechniques);
        }
        #endregion

        #region 技巧树
        /// <summary>
        /// 重建技巧树并绑定点击。
        /// 树的数据来自 <see cref="Force.techniqueTree"/>（由 InitTechniques 决定，与已掌握列表无关），
        /// 因此这里能看到全部技巧，不依赖势力当前学会了多少。
        /// </summary>
        /// <param name="force">目标势力</param>
        private void RebuildTree(Force force)
        {
            if (techniqueArea == null)
            {
                Log.Error("技巧编辑：techniqueArea 未绑定，无法显示技巧树");
                return;
            }

            techniqueItemList.Clear();
            techniqueArea.CreateTitles(force, titleNode);
            techniqueArea.ShowForceTechnique(force, techniqueItemList);

            for (int i = 0; i < techniqueItemList.Count; i++)
            {
                UITechniqueItem item = techniqueItemList[i];
                if (item == null || item.technique == null)
                    continue;

                item.onClick = OnTechniqueItemClick;
                RefreshItemState(item);
            }

            if (titleLabel != null)
                titleLabel.text = "编辑技巧 - " + force.Name;

            if (techniqueItemList.Count == 0)
                Log.Warning($"技巧编辑：{force.Name} 没有技巧树（检查剧本的 InitTechniques 配置）");

            // 换势力 / 重新打开后回到树的左上角，避免沿用上次的滚动位置
            if (scrollRect != null)
                scrollRect.verticalNormalizedPosition = 1f;
        }

        /// <summary>
        /// 刷新单个节点的显示状态：完成图标 = 快照里是否勾选。
        ///
        /// 注：编辑器不校验前置技巧，因此统一用 <c>SetCanResearch(true)</c>（= 关掉灰遮罩），
        /// 让所有节点都能点；否则未满足前置的技巧会被遮罩盖住，反而无法编辑。
        /// </summary>
        /// <param name="item">技巧节点</param>
        private void RefreshItemState(UITechniqueItem item)
        {
            if (item == null || item.technique == null)
                return;

            item.SetValid(snapshotTechniques.Contains(item.technique.Id));
            item.SetCanResearch(true);
            item.SetSelected(false);
        }

        /// <summary>取当前剧本（编辑器里优先用 ScenarioEdit 正在编辑的剧本）</summary>
        private static Scenario GetScenario()
        {
            ScenarioEdit edit = GameSystem.GetSystem<ScenarioEdit>();
            if (edit != null && edit.Scenario != null)
                return edit.Scenario;
            return Scenario.Cur;
        }
        #endregion

        #region 交互
        /// <summary>
        /// 技巧节点点击 - 切换快照里的「已掌握」状态（不直接改势力数据）。
        /// </summary>
        /// <param name="item">被点击的节点</param>
        private void OnTechniqueItemClick(UITechniqueItem item)
        {
            if (item == null || item.technique == null)
                return;

            int id = item.technique.Id;
            // HashSet.Remove 返回 true 表示原本在集合里（= 取消勾选），否则为新增勾选
            if (!snapshotTechniques.Remove(id))
                snapshotTechniques.Add(id);

            RefreshItemState(item);
        }

        /// <summary>确定 - 提交快照并返回</summary>
        private void OnConfirmButton()
        {
            Force force = currentSystem != null ? currentSystem.Target : null;
            if (force != null)
                ApplySnapshot(force);
            if (currentSystem != null)
                currentSystem.Back();
        }

        /// <summary>取消 - 丢弃快照直接返回（势力数据不做任何修改）</summary>
        private void OnCancelButton()
        {
            Log.Info("技巧编辑：取消修改（快照已丢弃）");
            if (currentSystem != null)
                currentSystem.Back();
        }
        #endregion
    }
}
