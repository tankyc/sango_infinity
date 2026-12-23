using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Sango.Mod;

using Sango.Core;
namespace Sango.UI
{
    /// <summary>
    /// MOD管理界面
    /// </summary>
    public class UIModManager : UGUIWindow
    {
        public Text modInfoText;
        public Text modDescriptionText;
        public Text authorText;
        public RawImage modPosterImg;
        public RawImage modDonateImg;
        public Button backButton;
        public Button applyButton;

        public InputField urlInput;
        public GameObject loadingNode;
        public GameObject rootNode;
        public Text loandingTxt;

        public RectTransform sliderRect;
        public Scrollbar scrollbar;
        public UIModItem[] uIModItems;
        UIModItem currentSelectItem;
        RectTransform[] uIObjectListItemsRect;
        protected int startIndex = 0;
        protected int itemCount = 0;
        protected int totalCount = 0;
        protected int selectedIndex = 0;

        public GameObject donateObj;
        public GameObject donateBtn;

        /// <summary>
        /// 封面请求序号：远程封面是异步下载的，回调回来时用户可能已经切到别的模组了，
        /// 用自增的序号判断"这次结果是否还属于当前选中项"，避免串图
        /// </summary>
        int posterRequestId = 0;

        /// <summary>
        /// 收款二维码请求序号：与封面同理，但必须用独立的计数器。
        /// 一张模组同时有封面和二维码时，两者下载完成顺序不固定，
        /// 共用一个序号会让先回来的那张把另一张判成"过期"而永远显示不出来。
        /// </summary>
        int donateRequestId = 0;



        List<Mod.Mod> allMods = new List<Mod.Mod>();
        List<Mod.Mod> enabledMods = new List<Mod.Mod>();
        bool isInstallingLocalMod = false;

        protected override void Awake()
        {
            itemCount = uIModItems.Length;
            uIObjectListItemsRect = new RectTransform[uIModItems.Length];
            for (int i = 0; i < uIModItems.Length; i++)
                uIObjectListItemsRect[i] = uIModItems[i].GetComponent<RectTransform>();

            // 二维码默认不显示：绝大多数模组没有收款码，
            // 不能等选中第一个模组时再隐藏，否则开窗瞬间会露出一个空图框
            HideDonateImage();

            // 动态新增「本地安装」按钮（不改动 prefab，无需重打 Content.pkg）
            EnsureInstallFromFileButton();
        }

        private void EnsureInstallFromFileButton()
        {
            if (rootNode == null) return;
            Transform rootTr = rootNode.transform;
            if (rootTr.Find("button_install_file") != null) return;

            Transform template = rootTr.Find("button_5") ?? rootTr.Find("button_4");
            if (template == null) return;

            GameObject go = Instantiate(template.gameObject, rootTr, false);
            go.name = "button_install_file";
            go.SetActive(true);

            RectTransform rt = go.GetComponent<RectTransform>();
            RectTransform templateRt = template.GetComponent<RectTransform>();
            Transform refTr = rootTr.Find("button_4") ?? template;
            RectTransform refRt = refTr.GetComponent<RectTransform>();
            if (rt != null && templateRt != null && refRt != null)
            {
                rt.anchorMin = templateRt.anchorMin;
                rt.anchorMax = templateRt.anchorMax;
                rt.pivot = templateRt.pivot;
                rt.sizeDelta = templateRt.sizeDelta;
                rt.anchoredPosition = new Vector2(refRt.anchoredPosition.x - 108f, templateRt.anchoredPosition.y);
            }

            Text txt = go.GetComponentInChildren<Text>(true);
            if (txt != null)
                txt.text = "本地安装";

            Button btn = go.GetComponent<Button>();
            if (btn != null)
            {
                btn.onClick = new Button.ButtonClickedEvent();
                btn.interactable = true;
                btn.onClick.AddListener(OnInstallModFromFile);
            }
        }

        public override void OnOpen()
        {
            rootNode.SetActive(false);
            loandingTxt.text = $"加载中.....0%";
            loadingNode.SetActive(true);
            ModManager.Instance.LoadMarketAsync(
                () =>
                {
                    rootNode.SetActive(true);
                    loadingNode.SetActive(false);
                    InitUI();
                },
                (f) =>
                {
                    loandingTxt.text = $"加载中.....{(int)(f * 100)}%";
                });
        }

        void InitUI()
        {
            LoadModList();
            selectedIndex = 0;
            ShowModInfo(-1);
            BindEvents();
            totalCount = allMods.Count;
            if (totalCount < itemCount)
            {
                sliderRect.gameObject.SetActive(false);
            }
            else
            {
                sliderRect.gameObject.SetActive(true);
                scrollbar.size = System.Math.Max(0.1f, (float)itemCount / (float)totalCount);
                scrollbar.SetValueWithoutNotify(0);
            }
            startIndex = 0;
            OnScrollBarValueChange(0);
            GameEvent.OnModUpdate -= OnModUpdate;
            GameEvent.OnModUpdate += OnModUpdate;
            GameEvent.OnModDownloadFailed -= OnModDownloadFailed;
            GameEvent.OnModDownloadFailed += OnModDownloadFailed;
        }

        public override void OnClose()
        {
            GameEvent.OnModUpdate -= OnModUpdate;
            GameEvent.OnModDownloadFailed -= OnModDownloadFailed;
            base.OnClose();
        }

        /// <summary>
        /// 模组下载失败时的界面反馈
        /// 失败原因必须弹给玩家看:否则进度条一消失就什么都没了,
        /// 玩家会以为"点了下载没有任何反应"(正式包还会把 Warning 日志整句编译剔除)
        /// </summary>
        /// <param name="mod">下载失败的模组</param>
        /// <param name="reason">失败原因(中文,可直接展示)</param>
        void OnModDownloadFailed(Mod.Mod mod, string reason)
        {
            string modName = mod == null ? "" : (string.IsNullOrEmpty(mod.Name) ? mod.Id : mod.Name);
            GameDialog.Instance.Open(GameDialog.DialogStyle.Normal,
                $"模组下载失败: {modName}\n{reason}",
                () => { });
        }

        void RefreshScrollbarState()
        {
            totalCount = allMods.Count;
            if (sliderRect != null)
            {
                if (totalCount <= itemCount)
                {
                    sliderRect.gameObject.SetActive(false);
                }
                else
                {
                    sliderRect.gameObject.SetActive(true);
                    if (scrollbar != null)
                    {
                        scrollbar.size = System.Math.Max(0.1f, (float)itemCount / (float)totalCount);
                        int maxStart = totalCount - itemCount;
                        scrollbar.SetValueWithoutNotify(maxStart > 0 ? (float)startIndex / maxStart : 0f);
                    }
                }
            }
        }

        void OnModUpdate(Mod.Mod mod)
        {
            if (mod == null) return;
            if (!ModManager.Instance.HasMod(mod))
            {
                allMods.Remove(mod);
                enabledMods.Remove(mod);
            }
            else if (!allMods.Contains(mod))
            {
                allMods.Add(mod);
            }
            totalCount = allMods.Count;
            // 有模组被删除时,选中下标可能越界,这里做一次收敛
            if (totalCount <= 0)
                selectedIndex = 0;
            else if (selectedIndex >= totalCount)
                selectedIndex = totalCount - 1;
            int maxStart = totalCount > itemCount ? totalCount - itemCount : 0;
            startIndex = UnityEngine.Mathf.Clamp(startIndex, 0, maxStart);
            RefreshScrollbarState();
            UpdateItemStartIndex(startIndex);
        }

        private void LoadModList()
        {
            allMods.Clear();
            enabledMods.Clear();

            // 获取所有MOD
            foreach (var mod in ModManager.Instance.mModMap.Values)
            {
                allMods.Add(mod);
            }

            // 获取已启用的MOD
            string[] enabledModNames = ModManager.Instance.LoadModList();
            if (enabledModNames != null)
            {
                for (int i = 0; i < enabledModNames.Length; i++)
                {
                    string modName = enabledModNames[i];
                    Mod.Mod mod = allMods.Find(x => x.Id == modName);
                    if (mod != null)
                    {
                        enabledMods.Add(mod);
                    }
                }
            }

            SortMod();
        }

        private void BindEvents()
        {
            if (backButton != null)
            {
                backButton.onClick.RemoveAllListeners();
                backButton.onClick.AddListener(OnReturn);
            }

            if (applyButton != null)
            {
                applyButton.onClick.RemoveAllListeners();
                applyButton.onClick.AddListener(OnApply);
            }
        }

        public void OnSelectMod(int index)
        {
            ShowModInfo(index);
        }

        /// <summary>
        /// 勾选/取消勾选某个模组
        /// 勾选时:自动把该模组的所有前置依赖一并勾选;
        /// 取消时:自动把依赖该模组的已启用模组一并取消,保证依赖关系始终完整
        ///
        /// 只有"连带勾选/取消了别的模组"时才需要重排列表(前置依赖必须排在前面);
        /// 单纯勾选/取消一个没有依赖牵连的模组不重排列表,只刷新当前可见行的勾选状态,
        /// 这样玩家正在浏览的窗口位置不会被刷新到别处
        /// </summary>
        public void OnToggleMod(int index, bool isEnabled)
        {
            if (index < 0 || index >= allMods.Count)
                return;

            Mod.Mod mod = allMods[index];
            bool dependChanged;
            if (isEnabled)
                dependChanged = EnableModWithDepends(mod);
            else
                dependChanged = DisableModWithDependents(mod);

            if (!dependChanged)
            {
                // 没有牵连其他模组:列表顺序不变,只按当前窗口位置重刷可见行
                UpdateItemStartIndex(startIndex);
                return;
            }

            // 依赖关系变化后重新排序(依赖在前),重排时保持当前窗口位置
            RefreshModListOrder();
        }

        /// <summary>
        /// 勾选模组时,连同它的前置依赖一起勾选(递归)
        /// 尚未下载的依赖会单独提示玩家,不会写进启用列表
        /// </summary>
        /// <returns>true=连带启用了其他未启用的前置依赖(此时列表需要重排,保证依赖在前)</returns>
        bool EnableModWithDepends(Mod.Mod mod)
        {
            List<Mod.Mod> chain = ModManager.Instance.CollectDepends(mod);
            List<string> notDownloaded = new List<string>();
            bool dependEnabled = false;
            for (int i = 0; i < chain.Count; i++)
            {
                Mod.Mod dep = chain[i];
                if (dep == mod)
                    continue;

                // 依赖还没下载时不能启用,记下来提示玩家先下载
                if (!dep.IsValidMod())
                {
                    notDownloaded.Add(string.IsNullOrEmpty(dep.Name) ? dep.Id : dep.Name);
                    continue;
                }

                if (!enabledMods.Contains(dep))
                {
                    enabledMods.Add(dep);
                    dependEnabled = true;
                }
            }

            if (!enabledMods.Contains(mod))
                enabledMods.Add(mod);

            if (notDownloaded.Count > 0)
            {
                GameDialog.Instance.Open(GameDialog.DialogStyle.Normal,
                    $"以下前置模组尚未下载,下载后依赖会自动勾选:\n{string.Join("\n", notDownloaded)}",
                    () => { });
            }

            return dependEnabled;
        }

        /// <summary>
        /// 取消勾选模组时,把所有(直接或间接)依赖它的已启用模组一并取消
        /// </summary>
        /// <returns>true=连带取消了其他模组(此时列表需要重排)</returns>
        bool DisableModWithDependents(Mod.Mod mod)
        {
            // 先收集被牵连的模组(含自身)
            List<Mod.Mod> affected = new List<Mod.Mod>();
            affected.Add(mod);

            // 反复扫描,直到没有新的模组被牵连为止(处理多层依赖)
            bool changed = true;
            while (changed)
            {
                changed = false;
                for (int i = 0; i < enabledMods.Count; i++)
                {
                    Mod.Mod candidate = enabledMods[i];
                    if (IsModInList(affected, candidate))
                        continue;

                    string[] depIds = ModManager.ParseDepends(candidate.Depends);
                    for (int j = 0; j < depIds.Length; j++)
                    {
                        if (IsModIdInList(affected, depIds[j]))
                        {
                            affected.Add(candidate);
                            changed = true;
                            break;
                        }
                    }
                }
            }

            // 统一取消勾选
            for (int i = 0; i < affected.Count; i++)
                enabledMods.Remove(affected[i]);

            // 只有自身被取消时不需要重排列表;牵连到其他模组才需要重排
            return affected.Count > 1;
        }

        /// <summary>
        /// 判断模组是否在列表中(按引用比较)
        /// </summary>
        static bool IsModInList(List<Mod.Mod> list, Mod.Mod mod)
        {
            for (int i = 0; i < list.Count; i++)
                if (list[i] == mod)
                    return true;
            return false;
        }

        /// <summary>
        /// 判断模组Id是否在列表中
        /// </summary>
        static bool IsModIdInList(List<Mod.Mod> list, string id)
        {
            if (string.IsNullOrEmpty(id))
                return false;
            for (int i = 0; i < list.Count; i++)
                if (list[i].Id == id)
                    return true;
            return false;
        }

        /// <summary>
        /// 重新排列模组列表:
        /// 1. 已启用的模组排到前面,并按依赖做拓扑排序(被依赖者在前);
        /// 2. 未启用的模组保持原有相对顺序排在后面;
        /// 3. 重排后让当前选中项继续保持选中;
        /// 4. 保持重排前的窗口(滚动)位置,只做越界钳制,不滚动到选中项,
        ///    避免玩家勾选模组时列表突然跳到别的位置
        /// </summary>
        void RefreshModListOrder()
        {
            Mod.Mod selectedMod = (selectedIndex >= 0 && selectedIndex < allMods.Count) ? allMods[selectedIndex] : null;

            // 记录重排前的窗口位置:重排只改变行内容,不应该改变玩家看到的列表起点
            int keepStartIndex = startIndex;

            SortMod();
            totalCount = allMods.Count;

            if (selectedMod != null)
            {
                int newIndex = allMods.IndexOf(selectedMod);
                if (newIndex >= 0)
                    selectedIndex = newIndex;
            }
            if (selectedIndex < 0 || selectedIndex >= allMods.Count)
                selectedIndex = 0;

            // 条目数量可能因重排而有界,起点越界时钳制回有效范围
            int maxStart = totalCount > itemCount ? totalCount - itemCount : 0;
            startIndex = UnityEngine.Mathf.Clamp(keepStartIndex, 0, maxStart);
            SyncScrollbar();
            UpdateItemStartIndex(startIndex);
        }

        /// <summary>
        /// 对已启用的模组做依赖拓扑排序,并把未启用的模组接在后面
        /// </summary>
        void SortMod()
        {
            // 已启用的模组先按依赖拓扑排序,保证"被依赖的模组"排在前面(加载顺序满足依赖)
            List<Mod.Mod> mods = SortModsByDepends(enabledMods);
            for (int i = 0; i < allMods.Count; i++)
            {
                Mod.Mod dest = allMods[i];
                if (!enabledMods.Contains(dest))
                    mods.Add(dest);
            }
            allMods = mods;
        }

        /// <summary>
        /// 对模组集合做依赖拓扑排序(深度优先,后序输出)
        /// 结果中:被依赖的模组在前,依赖它们的模组在后;无依赖关系的模组尽量保持原相对顺序;
        /// 遇到循环依赖时自动跳过,避免死循环
        /// </summary>
        /// <param name="mods">待排序的模组集合</param>
        /// <returns>依赖优先的模组列表</returns>
        List<Mod.Mod> SortModsByDepends(List<Mod.Mod> mods)
        {
            List<Mod.Mod> sorted = new List<Mod.Mod>();
            HashSet<Mod.Mod> visited = new HashSet<Mod.Mod>();
            HashSet<Mod.Mod> visiting = new HashSet<Mod.Mod>();
            for (int i = 0; i < mods.Count; i++)
                VisitModForSort(mods[i], mods, sorted, visited, visiting);
            return sorted;
        }

        /// <summary>
        /// 拓扑排序的单次深度优先访问
        /// </summary>
        /// <param name="mod">当前访问的模组</param>
        /// <param name="mods">本次排序的模组集合(只在其中查找依赖,避免把未启用的模组混进来)</param>
        /// <param name="sorted">排序结果</param>
        /// <param name="visited">已排好的模组</param>
        /// <param name="visiting">正在访问路径上的模组(用于检测循环依赖)</param>
        void VisitModForSort(Mod.Mod mod, List<Mod.Mod> mods, List<Mod.Mod> sorted,
            HashSet<Mod.Mod> visited, HashSet<Mod.Mod> visiting)
        {
            if (mod == null || visited.Contains(mod) || visiting.Contains(mod))
                return;

            visiting.Add(mod);

            string[] depIds = ModManager.ParseDepends(mod.Depends);
            for (int i = 0; i < depIds.Length; i++)
            {
                Mod.Mod dep = null;
                for (int j = 0; j < mods.Count; j++)
                {
                    if (mods[j].Id == depIds[i])
                    {
                        dep = mods[j];
                        break;
                    }
                }
                if (dep != null)
                    VisitModForSort(dep, mods, sorted, visited, visiting);
            }

            visiting.Remove(mod);
            visited.Add(mod);
            sorted.Add(mod);
        }

        /// <summary>
        /// 上移:把当前选中项向上移动一位
        /// </summary>
        public void ModUp()
        {
            MoveSelectedBy(-1);
        }

        /// <summary>
        /// 下移:把当前选中项向下移动一位
        /// </summary>
        public void ModDown()
        {
            MoveSelectedBy(1);
        }

        /// <summary>
        /// 置顶:把当前选中项直接移到第一位
        /// </summary>
        public void UpToFront()
        {
            MoveSelectedTo(0);
        }

        /// <summary>
        /// 置底:把当前选中项直接移到最后一位
        /// </summary>
        public void DownToEnd()
        {
            MoveSelectedTo(allMods.Count - 1);
        }

        /// <summary>
        /// 当前选中项相对移动(offset 为 -1 表示上移一位,1 表示下移一位)
        /// </summary>
        /// <param name="offset">相对偏移量</param>
        void MoveSelectedBy(int offset)
        {
            if (!HasSelected())
                return;
            MoveTo(selectedIndex, selectedIndex + offset);
        }

        /// <summary>
        /// 当前选中项移动到指定下标
        /// </summary>
        /// <param name="targetIndex">目标下标</param>
        void MoveSelectedTo(int targetIndex)
        {
            if (!HasSelected())
                return;
            MoveTo(selectedIndex, targetIndex);
        }

        /// <summary>
        /// 是否存在有效的选中项
        /// </summary>
        bool HasSelected()
        {
            return selectedIndex >= 0 && selectedIndex < allMods.Count;
        }

        /// <summary>
        /// 把第 fromIndex 个模组移动到 toIndex 位置(中间模组依次顺移,而不是两两交换)
        /// 移动后:
        ///   1. 选中项跟随被移动的模组;
        ///   2. 同步启用列表的顺序,避免下次勾选/取消模组时被重新排序把手动顺序冲掉;
        ///   3. 让选中项保持在可视区域内(位于当前界面第一位/最后一位时,列表同步位移显示)
        /// </summary>
        /// <param name="fromIndex">被移动模组当前所在下标</param>
        /// <param name="toIndex">目标下标</param>
        void MoveTo(int fromIndex, int toIndex)
        {
            if (fromIndex < 0 || fromIndex >= allMods.Count)
                return;
            if (toIndex < 0 || toIndex >= allMods.Count)
                return;
            if (fromIndex == toIndex)
                return;

            Mod.Mod mod = allMods[fromIndex];
            allMods.RemoveAt(fromIndex);
            allMods.Insert(toIndex, mod);

            // 选中项跟随被移动的模组
            selectedIndex = toIndex;

            SyncEnabledOrder();

            // 被移动到显示区外时(原本在界面第一位/最后一位),同步滚动让选中项继续可见
            ScrollToSelected();
            UpdateItemStartIndex(startIndex);
        }

        /// <summary>
        /// 让已启用列表 enabledMods 的顺序与界面列表 allMods 中已启用模组的顺序保持一致
        /// 否则下次勾选/取消模组触发 SortMod 重排时,会按旧的启用顺序把玩家手动调整好的顺序冲掉
        /// </summary>
        void SyncEnabledOrder()
        {
            List<Mod.Mod> ordered = new List<Mod.Mod>(enabledMods.Count);
            for (int i = 0; i < allMods.Count; i++)
            {
                Mod.Mod mod = allMods[i];
                if (enabledMods.Contains(mod))
                    ordered.Add(mod);
            }
            enabledMods = ordered;
        }

        /// <summary>
        /// 让当前选中项保持在可视区域内(必要时调整 startIndex)
        /// </summary>
        void ScrollToSelected()
        {
            if (totalCount <= itemCount)
            {
                startIndex = 0;
            }
            else
            {
                int maxStart = totalCount - itemCount;
                if (selectedIndex < startIndex)
                    startIndex = selectedIndex;
                else if (selectedIndex >= startIndex + itemCount)
                    startIndex = selectedIndex - itemCount + 1;
                startIndex = UnityEngine.Mathf.Clamp(startIndex, 0, maxStart);
            }
            SyncScrollbar();
        }

        /// <summary>
        /// 把当前滚动位置同步到滚动条(不触发滚动条回调)
        /// </summary>
        void SyncScrollbar()
        {
            if (scrollbar != null && totalCount > itemCount)
                scrollbar.SetValueWithoutNotify((float)startIndex / (totalCount - itemCount));
        }

        /// <summary>
        /// UGUI 单个 Text 顶点数超过 65000 会抛
        /// "ArgumentException: Mesh can not have more than 65000 vertices"。
        /// Mod 描述由作者任意填写（常见把整篇 README 塞进来），展示前截断。
        /// 6000 字符 ≈ 24000 顶点，仍有足够余量。
        /// </summary>
        static string LimitDescription(string text)
        {
            const int maxLength = 6000;
            if (string.IsNullOrEmpty(text) || text.Length <= maxLength)
                return text;
            return text.Substring(0, maxLength) + "\n…（内容过长，已截断）";
        }

        public void ShowModInfo(int index)
        {
            // 切换选中项即作废上一次的封面/二维码请求
            // （远程图片是异步下载的，回来后可能已经不属于当前项）
            posterRequestId++;
            donateRequestId++;

            if (index < 0 || index >= allMods.Count)
            {
                modInfoText.text = "";
                modDescriptionText.text = "";
                if (modPosterImg != null)
                {
                    modPosterImg.texture = null;
                    modPosterImg.enabled = false;
                }
                HideDonateImage();
                return;
            }

            Mod.Mod mod = allMods[index];
            string modVersion = mod.IsValidMod() ? mod.Version : mod.UrlVersion;
            // 带上模组 ID：它就是前置依赖要填的那个 ID，玩家在游戏里能直接看到、抄给别人
            modInfoText.text = string.IsNullOrEmpty(mod.Id)
                ? $"{mod.Name} v{modVersion}"
                : $"{mod.Name} v{modVersion}   [{mod.Id}]";
            modDescriptionText.text = LimitDescription(mod.Description);
            authorText.text = $"作者: {mod.Author}";
            if (modPosterImg != null)
            {
                if (string.IsNullOrEmpty(mod.Poster))
                {
                    // 没有封面：清掉上一张，避免显示成上一个模组的图
                    modPosterImg.texture = null;
                    modPosterImg.enabled = false;
                }
                else if (ModPosterLoader.IsRemote(mod.Poster))
                {
                    // 创意工坊上传的封面：包内 mod.info 里记的是封面的 http(s) 地址，需要联网取图。
                    // 先显示占位图，下载完成后（若期间没切走）再替换。
                    modPosterImg.enabled = true;
                    modPosterImg.texture = ModPosterLoader.EmptyTexture();

                    int requestId = posterRequestId;
                    ModPosterLoader.LoadRemote(this, mod.Poster, texture =>
                    {
                        if (modPosterImg == null || requestId != posterRequestId) return;
                        modPosterImg.texture = texture != null ? texture : ModPosterLoader.EmptyTexture();
                    });
                }
                else
                {
                    // 包内文件名：老包与手工打包的包都是这种，保持原来的同步本地加载
                    modPosterImg.enabled = true;
                    modPosterImg.texture = ModPosterLoader.LoadLocal(mod.GetFullPath(mod.Poster));
                }
            }

            // 收款/赞赏二维码：作者没放就整体隐藏，不留空图框
            ShowDonateImage(mod);
        }

        /// <summary>
        /// 显示当前模组的收款/赞赏二维码。
        ///
        /// 地址来源有两种（见 <see cref="Mod.Mod.Donate"/>）：
        ///   1. 创意工坊市场清单下发的 http(s) 绝对地址 —— 异步下载，带磁盘缓存；
        ///   2. 作者自己在包内放的文件名 —— 同步读本地文件。
        /// 两者都取不到时隐藏控件，绝不显示空白占位：玩家看到一个空框会以为是界面坏了。
        /// </summary>
        /// <param name="mod">当前选中的模组</param>
        void ShowDonateImage(Mod.Mod mod)
        {
            if (modDonateImg == null || mod == null)
                return;

            string donate = mod.Donate;
            if (string.IsNullOrEmpty(donate))
            {
                HideDonateImage();
                return;
            }

            if (ModPosterLoader.IsRemote(donate))
            {
                // 先显示占位图撑住布局，下载完成后再替换
                modDonateImg.enabled = true;
                modDonateImg.texture = ModPosterLoader.EmptyTexture();

                int requestId = donateRequestId;
                ModPosterLoader.LoadRemote(this, donate, texture =>
                {
                    // 期间切走了别的模组、或窗口已关闭：丢弃这次结果，避免串图
                    if (modDonateImg == null || requestId != donateRequestId)
                        return;

                    if (texture == null)
                    {
                        // 断网且没有磁盘缓存：隐藏而不是留一个空白占位
                        modDonateImg.texture = null;
                        modDonateImg.enabled = false;
                        return;
                    }

                    modDonateImg.texture = texture;
                });
                return;
            }

            // 包内文件：未安装的模组没有本地目录可读，直接隐藏
            if (!mod.IsValidMod())
            {
                HideDonateImage();
                return;
            }

            string fullPath = mod.GetFullPath(donate);
            if (!System.IO.File.Exists(fullPath))
            {
                Sango.Log.Warning($"模组收款二维码文件不存在，已隐藏: {mod.Id} -> {fullPath}");
                HideDonateImage();
                return;
            }

            modDonateImg.enabled = true;
            modDonateImg.texture = ModPosterLoader.LoadLocal(fullPath);
        }

        /// <summary>
        /// 隐藏收款二维码控件（没配二维码 / 图片取不到时调用）
        /// </summary>
        void HideDonateImage()
        {
            if (modDonateImg == null)
                return;
            modDonateImg.texture = null;
            modDonateImg.enabled = false;
        }

        public void OnReturn()
        {
            Window.Instance.Open("window_start");
            Window.Instance.Close("window_mod_manager");
        }

        public void OnApply()
        {

            List<Mod.Mod> enabled_list = new List<Mod.Mod>();
            foreach (Mod.Mod mod in allMods)
            {
                if (enabledMods.Contains(mod))
                    enabled_list.Add(mod);
            }

            // 保存前再做一次依赖拓扑排序,保证"前置依赖"永远排在"依赖它的模组"之前(先加载)
            List<Mod.Mod> sorted_list = SortModsByDepends(enabled_list);

            // 保存MOD列表
            ModManager.Instance.SaveModList(sorted_list.ToArray());
            //// 重新初始化MOD
            //ModManager.Instance.InitMods(enabledMods.ToArray());
            // 显示提示，需要重启游戏才能生效
            GameDialog.Instance.Open(GameDialog.DialogStyle.Normal, "修改MOD后需要重启游戏才能生效，点击确定重启游戏。", () =>
            {
                // 重启游戏(按平台分别处理,不是简单的退出)
                Sango.Platform.RestartGame();
            });
        }

        public void OnScrollBarValueChange(float value)
        {
            // 【防御】totalCount < itemCount 时 Lerp 的上界为负，会算出负的 startIndex；
            // 后续 allMods[负下标] 直接抛 ArgumentOutOfRange。这里先夹到合法滚动区间。
            int maxStart = totalCount > itemCount ? totalCount - itemCount : 0;
            startIndex = (int)UnityEngine.Mathf.Lerp(0, maxStart, value);
            if (startIndex < 0) startIndex = 0;
            else if (startIndex > maxStart) startIndex = maxStart;
            UpdateItemStartIndex(startIndex);
        }

        public void UpdateItemStartIndex(int startIndex)
        {
            if (uIModItems == null)
                return;
            if (startIndex < 0)
                startIndex = 0;

            int modCount = allMods != null ? allMods.Count : 0;
            for (int i = 0; i < itemCount && i < uIModItems.Length; i++)
            {
                UIModItem listItem = uIModItems[i];
                if (listItem == null) continue;
                int destIndex = i + startIndex;
                listItem.targetIndex = destIndex;
                // 用 allMods.Count 而不是 totalCount 做边界，totalCount 可能因异步删除而滞后
                if (destIndex >= 0 && destIndex < modCount)
                {
                    Mod.Mod mod = allMods[destIndex];
                    listItem.SetSelected(selectedIndex == destIndex).
                        SetEnabled(enabledMods.Contains(mod)).
                        SetArrowInteractable(destIndex > 0, destIndex < totalCount - 1);
                    listItem.BindToggleCall(OnToggleMod);
                    // 上移/下移统一由本窗口处理,列表项只持有窗口引用
                    listItem.SetManager(this);
                    listItem.SetMod(mod);
                }
                else
                {
                    listItem.SetMod(null);
                }
            }
        }

        public void UpShow()
        {
            int maxStart = totalCount > itemCount ? totalCount - itemCount : 0;
            if (startIndex > 0)
                startIndex--;
            if (startIndex > maxStart)
                startIndex = maxStart;
            UpdateItemStartIndex(startIndex);
            // 【防御】totalCount <= itemCount 时分母为 0，会写入 NaN 滚动值
            scrollbar.SetValueWithoutNotify(maxStart > 0 ? (float)startIndex / maxStart : 0f);
        }

        public void DownShow()
        {
            int maxStart = totalCount > itemCount ? totalCount - itemCount : 0;
            if (startIndex < maxStart)
                startIndex++;
            UpdateItemStartIndex(startIndex);
            scrollbar.SetValueWithoutNotify(maxStart > 0 ? (float)startIndex / maxStart : 0f);
        }

        public void OnObjectListItemPressDown(UIModItem item)
        {
            item.SetPressd(true);
            currentSelectItem = item;
        }

        public void OnObjectListItemPressUp(UIModItem item)
        {
            item.SetPressd(false);
            for (int i = 0; i < itemCount; i++)
            {
                RectTransform itemRect = uIObjectListItemsRect[i];
                UIModItem listItem = uIModItems[i];
                if (listItem == currentSelectItem && RectTransformUtility.RectangleContainsScreenPoint(itemRect, Input.mousePosition, Sango.Core.Game.Instance.UICamera))
                {
                    OnItemSelected(item);
                    break;
                }
            }
        }

        public void OnObjectListItemPointEnter(UIModItem item)
        {
            item.SetOver(true);
            ShowModInfo(item.targetIndex);
        }
        public void OnObjectListItemPointExit(UIModItem item)
        {
            item.SetOver(false);
        }

        public virtual void OnItemSelected(UIModItem item)
        {
            if (item.targetIndex >= totalCount)
                return;

            int destIndex = item.targetIndex;
            if (destIndex == selectedIndex)
                return;

            for (int i = 0; i < itemCount; i++)
            {
                UIModItem listItem = uIModItems[i];
                if (listItem.targetIndex == selectedIndex)
                {
                    listItem.SetSelected(false);
                    break;
                }
            }
            selectedIndex = destIndex;
            item.SetSelected(true);
            OnSelectMod(selectedIndex);
        }

        public void RefreshModList()
        {
            OnOpen();
        }

        bool CheckUrlValid(string url)
        {
            if (!url.StartsWith("http"))
                return false;
            else if (!url.EndsWith("/mod_list.txt"))
                return false;
            return true;
        }

        public void OnAddUrlModMarket()
        {
            string txt = urlInput.text;
            AddUrlMarket(txt);
        }

        void AddUrlMarket(string url)
        {
            if (CheckUrlValid(url))
            {
                loandingTxt.text = $"加载中.....0%";
                loadingNode.SetActive(true);
                ModManager.Instance.AddMarketFromUrl(
                    url, () =>
                    {
                        loadingNode.SetActive(false);
                        InitUI();
                    },
                    (f) =>
                    {
                        loandingTxt.text = $"加载中.....{(int)(f * 100)}%";
                    });
            }
        }

        public void OpenWorkshop()
        {
            Application.OpenURL("http://139.155.98.66/browse");
        }

        /// <summary>
        /// 从本地文件安装模组：全平台零临时 zip 副本流式直解。
        /// Android 端在原生层用 ZipInputStream 直接解压到 Mods/.tmp_local_xxx 并回传字节进度；
        /// iOS / Windows / Editor 原地打开文件由 C# 64KB 缓冲流式直解。
        /// </summary>
        public void OnInstallModFromFile()
        {
            if (isInstallingLocalMod) return;
            isInstallingLocalMod = true;
            GameMedia.Instance.PlayButtonSfx();

            if (NativeFilePicker.SupportsDirectZipStreamExtract)
            {
                string tempDir = null;
                try
                {
                    tempDir = ModManager.Instance.CreateLocalModTempDir();
                }
                catch (System.Exception e)
                {
                    isInstallingLocalMod = false;
                    GameDialog.Instance.Open(GameDialog.DialogStyle.Normal,
                        $"无法创建临时解压目录:\n{e.Message}",
                        () => { });
                    return;
                }

                NativeFilePicker.PickAndStreamExtractZip(
                    tempDir,
                    onStarted: () =>
                    {
                        if (this == null) return;
                        if (loandingTxt != null)
                            loandingTxt.text = "正在流式解压模组.....0%";
                        if (loadingNode != null)
                            loadingNode.SetActive(true);
                    },
                    onProgress: p =>
                    {
                        if (this == null) return;
                        if (loandingTxt != null)
                            loandingTxt.text = $"正在流式解压模组.....{(int)(p * 100)}%";
                    },
                    onExtracted: dir =>
                    {
                        if (this == null)
                        {
                            CleanupLocalTempDir(dir);
                            return;
                        }
                        if (loandingTxt != null)
                            loandingTxt.text = "正在校验并安装模组.....98%";
                        ModManager.Instance.CommitPreExtractedModTempDir(dir, HandleLocalInstallComplete);
                    },
                    onCancel: () =>
                    {
                        CleanupLocalTempDir(tempDir);
                        if (this == null) return;
                        isInstallingLocalMod = false;
                        if (loadingNode != null)
                            loadingNode.SetActive(false);
                    },
                    onError: err =>
                    {
                        CleanupLocalTempDir(tempDir);
                        if (this == null) return;
                        isInstallingLocalMod = false;
                        if (loadingNode != null)
                            loadingNode.SetActive(false);
                        if (gameObject != null && gameObject.activeInHierarchy)
                        {
                            GameDialog.Instance.Open(GameDialog.DialogStyle.Normal,
                                $"安装模组失败:\n{err}",
                                () => { });
                        }
                    });
                return;
            }

            NativeFilePicker.PickZipFile(
                onSuccess: zipPath =>
                {
                    if (this == null)
                    {
                        NativeFilePicker.ReleasePickedFile();
                        return;
                    }
                    if (string.IsNullOrEmpty(zipPath))
                    {
                        NativeFilePicker.ReleasePickedFile();
                        isInstallingLocalMod = false;
                        return;
                    }
                    StartLocalZipInstall(zipPath);
                },
                onCancel: () =>
                {
                    if (this == null) return;
                    isInstallingLocalMod = false;
                },
                onError: err =>
                {
                    if (this == null) return;
                    isInstallingLocalMod = false;
                    if (gameObject != null && gameObject.activeInHierarchy)
                    {
                        GameDialog.Instance.Open(GameDialog.DialogStyle.Normal,
                            $"选择文件失败:\n{err}",
                            () => { });
                    }
                });
        }

        private static void CleanupLocalTempDir(string tempDir)
        {
            if (string.IsNullOrEmpty(tempDir)) return;
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    if (System.IO.Directory.Exists(tempDir))
                        System.IO.Directory.Delete(tempDir, true);
                }
                catch { }
            });
        }

        private void StartLocalZipInstall(string zipPath)
        {
            isInstallingLocalMod = true;
            if (loandingTxt != null)
                loandingTxt.text = "正在流式解压模组.....0%";
            if (loadingNode != null)
                loadingNode.SetActive(true);

            ModManager.Instance.InstallModFromZip(
                zipPath,
                progress =>
                {
                    if (this == null) return;
                    if (loandingTxt != null)
                        loandingTxt.text = $"正在流式解压模组.....{(int)(progress * 100)}%";
                },
                HandleLocalInstallComplete,
                deleteSourceZip: false);
        }

        private void HandleLocalInstallComplete(GitDownloader.LocalModInstallResult result, List<Mod.Mod> installedMods)
        {
            if (this == null) return;
            isInstallingLocalMod = false;
            if (loadingNode != null)
                loadingNode.SetActive(false);

            bool uiActive = gameObject != null && gameObject.activeInHierarchy;

            if (result == null || !result.IsSuccess)
            {
                string msg = result != null && !string.IsNullOrEmpty(result.ErrorMessage)
                    ? result.ErrorMessage
                    : "未知错误";
                if (uiActive)
                {
                    GameDialog.Instance.Open(GameDialog.DialogStyle.Normal,
                        $"安装模组失败:\n{msg}",
                        () => { });
                }
                return;
            }

            // 合并到当前列表（保留玩家当前已勾选但尚未应用的 enabledMods 状态）
            int focusIndex = -1;
            List<string> installedNames = new List<string>();
            List<string> missingDeps = new List<string>();

            for (int i = 0; i < installedMods.Count; i++)
            {
                Mod.Mod mod = installedMods[i];
                if (mod == null) continue;
                int idx = allMods.IndexOf(mod);
                if (idx < 0)
                {
                    allMods.Add(mod);
                    idx = allMods.Count - 1;
                }
                if (focusIndex < 0)
                    focusIndex = idx;

                string display = string.IsNullOrEmpty(mod.Name) ? mod.Id : $"{mod.Name} [{mod.Id}]";
                installedNames.Add(display);

                List<string> missing = ModManager.Instance.GetMissingDepends(mod);
                for (int j = 0; j < missing.Count; j++)
                {
                    if (!missingDeps.Contains(missing[j]))
                        missingDeps.Add(missing[j]);
                }
            }

            totalCount = allMods.Count;
            if (focusIndex >= 0)
            {
                selectedIndex = focusIndex;
                ScrollToSelected();
            }
            RefreshScrollbarState();
            UpdateItemStartIndex(startIndex);
            ShowModInfo(selectedIndex);

            if (uiActive)
            {
                string tip = $"模组安装成功：\n{string.Join("\n", installedNames)}\n\n请在列表中勾选后点击确定并重启游戏生效。";
                if (missingDeps.Count > 0)
                    tip += $"\n\n提示：以下前置依赖尚未找到：\n{string.Join("、", missingDeps)}";

                GameDialog.Instance.Open(GameDialog.DialogStyle.Normal, tip, () => { });
            }
        }

        /// <summary>
        /// 清理市场数据和所有模组(按钮入口)
        /// 流程: 先弹对话框询问玩家,点击确定才真正清理,清理完成后提示玩家重启游戏
        /// </summary>
        public void OnClearAllMods()
        {
            GameDialog.Instance.Open(GameDialog.DialogStyle.Normal,
                "清理将删除市场数据和所有已下载的模组,清理完成后需要重启游戏才能生效。确定要清理吗?",
                OnConfirmClearAllMods);
        }

        /// <summary>
        /// 玩家点击确定后: 清理市场数据和所有模组,然后提示重启游戏
        /// </summary>
        void OnConfirmClearAllMods()
        {
            ModManager.Instance.ClearAll();
            GameDialog.Instance.Open(GameDialog.DialogStyle.Normal,
                "清理完成,点击确定重启游戏。",
                () =>
                {
                    // 与修改模组后一致:模组环境需要重启游戏重新初始化
                    Sango.Platform.RestartGame();
                });
        }

        public void OpenDonatePanel()
        {
            donateObj?.SetActive(true);
        }

        public void CloseDonatePanel()
        {
            donateObj?.SetActive(false);
        }
    }
}
