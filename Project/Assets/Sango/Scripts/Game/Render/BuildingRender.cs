
using Sango.Render.Model;
using Sango.UI;
using Sango.Core;
using UnityEngine;
using UnityEngine.UI;
using System.Collections.Generic;

namespace Sango.Render
{
    public class BuildingRender : ObjectRender
    {
        Building Building { get; set; }
        BuildingModel BuildingModel { get; set; }
        UGUIWindow HeadBar { get; set; }
        bool isComplate = false;
        bool isUpgrading = false;

        /// <summary>
        /// 两个相邻同类建筑之间的链接模型。
        /// 同一实例会同时保存在**双方**的 <see cref="linkDatas"/> 中，任意一方被摧毁时
        /// 都能把链接模型与对方的引用一并清掉。
        /// </summary>
        protected class LinkData
        {
            public Building start;
            public Building end;
            public MapObject model;
        }

        protected List<LinkData> linkDatas = new List<LinkData>();

        public BuildingRender()
        {

        }

        public BuildingRender(Building building)
        {
            Owener = building;
            Building = building;
            // 【必须判空】异族 / 贼的根据地（建筑类型 15/16）不属于任何城，BelongCity 为 null。
            // 原版这类建筑的单位是「势力」（s11_game_month.cpp:1663 的 create_building(facility, pos, force_id)），
            // 而本项目 BelongCity 是"所属城"语义（用于 city.allBuildings 登记），
            // 所以这类建筑只能用势力名兜底，不能直接解引用 BelongCity。
            string ownerName = Building.BelongCity?.Name ?? Building.BelongForce?.Name ?? "据点";
            MapObject = MapObject.Create($"{ownerName}-{Building.Name}");
            MapObject.effectBuilding = building;
            MapObject.objType = Building.BuildingType.kind;
            MapObject.modelId = Building.BuildingType.Id;
            isComplate = building.isComplate;
            isUpgrading = building.isUpgrading;
            if (!building.isComplate || building.isUpgrading)
                MapObject.modelAsset = building.BuildingType.modelCreate;
            else
                MapObject.modelAsset = building.BuildingType.model;

            MapObject.transform.position = Building.CenterCell.Position;
            MapObject.transform.rotation = Quaternion.Euler(new Vector3(0, Building.rot * Mathf.Rad2Deg, 0));
            MapObject.transform.localScale = Vector3.one;
            MapObject.bounds = new Sango.Tools.Rect(0, 0, 32, 32);
            MapObject.onModelLoadedCallback = OnModelLoaded;
            MapObject.onModelVisibleChange = OnModelVisibleChange;
            MapRender.Instance.AddStatic(MapObject);
            UpdateInfo();
            // 读档时建筑已经是完成态，构造渲染器时直接补建与邻接建筑的链接模型
            TryCreateLinks();
        }

        public void Init()
        {

        }


        public void OnModelLoaded(GameObject obj)
        {
            BuildingModel = MapObject.GetComponentInChildren<BuildingModel>(true);
            MapObject.hasFacilityMotion = false;
            if (BuildingModel != null)
            {
                BuildingModel.Init(Building);
                MapObject.hasFacilityMotion = BuildingModel.Motion && BuildingModel.Motion.HasAmbient;
                BuildingModel.SetFlash(false);
                UpdateMaxLevelEffect();
            }
            if (HeadBar != null)
            {
                MapHeadbarManager.Detach(HeadBar.gameObject);
                PoolManager.Recycle(HeadBar.gameObject);
                HeadBar = null;
            }

            GameObject headBar = PoolManager.Create(GameRenderHelper.BuildingHeadbarRes, (x) =>
            {
                GameSetting.Instance.UpdateTargetGameObject(x);


            });
            if (headBar != null)
            {
                headBar.transform.SetParent(obj.transform, false);
                headBar.transform.localPosition = new Vector3(0, 25, 0);

                UGUIWindow uGUIWindow = headBar.GetComponent<UGUIWindow>();
                if (uGUIWindow != null)
                {
                    string windowName = System.IO.Path.GetFileNameWithoutExtension(GameRenderHelper.BuildingHeadbarRes);

                    UIBuildingHeadbar uITroopHeadbar = uGUIWindow as UIBuildingHeadbar;
                    if (uITroopHeadbar != null)
                    {
                        uITroopHeadbar.Init(Building);
                    }
                }
                // 集中驱动：见 MapHeadbarManager 的类注释
                MapHeadbarManager.Attach(headBar);
                HeadBar = uGUIWindow;

                // 立即套用显隐规则，避免"满耐久且没有工人"的空条闪一帧
                bool show = NeedHeadBar(Building);
                if (headBar.activeSelf != show)
                    headBar.SetActive(show);
            }

        }

        /// <summary>
        /// 是否需要显示头顶条。
        ///
        /// 【规则】普通设施在"耐久满 + 没有工人 + 不在建造/升级中"时整条隐藏，
        /// 否则地图上会铺满一排"满血且无事可做"的空条，既挡地形，又要不断重算各自的
        /// World Space Canvas 批次。
        ///
        /// 以下任一情况必须显示（也就是隐藏后能自动恢复显示的触发条件）：
        ///   · 建造中 / 升级中 —— 玩家需要看进度，此时耐久本来也不满；
        ///   · 有工人入驻（内政设施）或有建造者 —— 需要看到人；
        ///   · 耐久未满 —— 说明被打过或还没修好，血条必须可见。
        ///
        /// 城 / 港 / 关 各有自己的 Headbar（UICityHeadbar / UIPortHeadbar / UIGateHeadbar），
        /// 不经过本方法，这里保留判断只是防御脏数据。
        /// </summary>
        /// <param name="building">目标建筑</param>
        /// <returns>true 需要显示</returns>
        public static bool NeedHeadBar(Building building)
        {
            if (building == null)
                return false;

            // 城 / 港 / 关 交给各自的 Headbar，绝不在普通设施这一层隐藏
            if (building.IsCityBase())
                return true;

            // 建造中 / 升级中：需要进度感
            if (!building.isComplate || building.isUpgrading)
                return true;

            // 有工人或有建造者：需要看到人
            if (building.Workers != null && building.Workers.Count > 0)
                return true;
            if (building.Builder != null && building.Builder.Count > 0)
                return true;

            // 耐久未满：必须能看见血条；满耐久 → 整条隐藏
            return building.durability < building.DurabilityLimit;
        }

        public override void OnModelVisibleChange(MapObject obj)
        {
            base.OnModelVisibleChange(obj);

            if (obj.visible == false)
            {
                BuildingModel = null;
                if (HeadBar != null)
                {
                    MapHeadbarManager.Detach(HeadBar.gameObject);
                    PoolManager.Recycle(HeadBar.gameObject);
                    HeadBar = null;
                }
                return;
            }
        }

        public void UpdateInfo()
        {
            if (HeadBar != null)
            {
                // 满耐久且没有工人的普通设施整条隐藏；有工人 / 掉耐久 / 建造升级中会自动恢复（见 NeedHeadBar）
                bool show = NeedHeadBar(Building);
                if (HeadBar.gameObject.activeSelf != show)
                    HeadBar.gameObject.SetActive(show);

                if (show)
                {
                    UIBuildingHeadbar uITroopHeadbar = HeadBar as UIBuildingHeadbar;
                    if (uITroopHeadbar != null)
                    {
                        uITroopHeadbar.UpdateState(Building);
                    }
                }
            }


            // 跳过施工帧（快速结算、离屏升级）时也要更新模型编号和预制体。
            var type = Building.BuildingType;
            if (type == null || MapObject == null) return;
            bool completed = !isComplate && Building.isComplate;
            if (isComplate != Building.isComplate || isUpgrading != Building.isUpgrading ||
                MapObject.modelId != type.Id)
            {
                isComplate = Building.isComplate;
                isUpgrading = Building.isUpgrading;
                MapObject.modelId = type.Id;
                MapObject.objType = type.kind;
                MapObject.ChangeModel(!isComplate || isUpgrading ? type.modelCreate : type.model);
                if (completed) TryCreateLinks();
            }
            UpdateMaxLevelEffect();
        }

        void UpdateMaxLevelEffect()
        {
            if (!BuildingModel || !BuildingModel.maxLevelEffect || Building.BuildingType == null) return;
            bool show = Building.isComplate && !Building.isUpgrading && Building.BuildingType.nextId == 0;
            if (BuildingModel.maxLevelEffect.activeSelf != show)
                BuildingModel.maxLevelEffect.SetActive(show);
        }

        public override void UpdateRender()
        {
            base.UpdateRender();
            UpdateInfo();
        }

        /// <summary>
        /// 建筑修建完成后，扫描周围一圈是否有同类型建筑，为相邻且配置了同一链接模型
        /// （<see cref="BuildingType.modelLink"/>）的建筑创建链接模型，
        /// 用于土垒 / 石墙等墙体的连贯显示。
        ///
        /// 【创建位置】链接模型的中心点位于模型左端，因此直接放在**发起链接的建筑**中心，
        /// 把朝向对准目标建筑后，再在原有旋转基础上加 90 度，模型即可延伸到相邻建筑。
        /// 【双方都保存】链接实例会同时登记到链接双方的 <see cref="linkDatas"/>。
        /// 【不重复创建】需要对方的渲染器已就绪才创建：读档时建筑按序初始化，
        /// 先初始化的一方先跳过，由后初始化的一方完成这次链接，最终每对相邻建筑只有一条。
        /// </summary>
        void TryCreateLinks()
        {
            if (Building == null || !Building.isComplate || Building.CenterCell == null)
                return;

            BuildingType type = Building.BuildingType;
            if (type == null || string.IsNullOrEmpty(type.modelLink))
                return;

            Scenario scenario = Scenario.Cur;
            if (scenario == null || scenario.Map == null)
                return;

            // 周围一圈：建筑自身占用半径 + 1 的环，即与该建筑相邻的地格
            List<Cell> cells = new List<Cell>();
            scenario.Map.GetSpiralRing(Building.CenterCell, type.radius + 1, type.radius + 1, cells);

            for (int i = 0; i < cells.Count; i++)
            {
                Cell cell = cells[i];
                if (cell == null)
                    continue;

                Building other = cell.building as Building;
                if (other == null || other == Building || !other.isComplate)
                    continue;

                BuildingType otherType = other.BuildingType;
                if (otherType == null || otherType.Id != type.Id || otherType.modelLink != type.modelLink)
                    continue;

                // 对方渲染器未就绪时先跳过，由对方在自己渲染器创建时补建
                if (!(other.Render is BuildingRender otherRender))
                    continue;

                if (HasLinkTo(other))
                    continue;

                CreateLink(other, otherRender);
            }
        }

        /// <summary>当前建筑是否已经与指定建筑建立过链接</summary>
        bool HasLinkTo(Building other)
        {
            if (linkDatas == null)
                return false;

            for (int i = 0; i < linkDatas.Count; i++)
            {
                LinkData link = linkDatas[i];
                if (link != null && (link.start == other || link.end == other))
                    return true;
            }
            return false;
        }

        /// <summary>在发起链接的建筑处创建链接模型，并登记到双方</summary>
        void CreateLink(Building other, BuildingRender otherRender)
        {
            Vector3 startPos = Building.CenterCell.Position;
            Vector3 endPos = other.CenterCell.Position;
            Vector3 dir = endPos - startPos;
            dir.y = 0;

            MapObject linkObject = MapObject.Create($"{Building.Name}-{other.Name}-Link");
            linkObject.modelAsset = Building.BuildingType.modelLink;
            // 模型中心在左端：放在发起链接的建筑中心，让模型向右延伸到目标建筑
            linkObject.transform.position = startPos;
            // 朝向目标建筑，并在原朝向基础上再绕 Y 轴旋转 90 度
            if (dir.sqrMagnitude > 0.0001f)
                linkObject.transform.rotation = Quaternion.LookRotation(dir) * Quaternion.Euler(0, 90f, 0);
            linkObject.transform.localScale = Vector3.one;
            linkObject.bounds = new Sango.Tools.Rect(0, 0, 32, 32);
            MapRender.Instance.AddStatic(linkObject);

            LinkData link = new LinkData
            {
                start = Building,
                end = other,
                model = linkObject
            };

            // 链接双方都保存该链接模型
            linkDatas.Add(link);
            otherRender.linkDatas.Add(link);
        }

        /// <summary>
        /// 删除本建筑参与的所有链接模型（自身被摧毁时调用）。
        /// 链接实例由双方共享，因此同时从对方列表中移除，避免留下悬空引用。
        /// </summary>
        void ClearLinks()
        {
            if (linkDatas == null || linkDatas.Count == 0)
                return;

            for (int i = 0; i < linkDatas.Count; i++)
            {
                LinkData link = linkDatas[i];
                if (link == null)
                    continue;

                Building other = link.start == Building ? link.end : link.start;
                if (other != null && other.Render is BuildingRender otherRender)
                    otherRender.RemoveLink(link);

                if (link.model != null)
                {
                    link.model.Destroy();
                    link.model = null;
                }
            }
            linkDatas.Clear();
        }

        /// <summary>从本建筑的链接列表中移除指定链接（由链接的另一方销毁时调用）</summary>
        void RemoveLink(LinkData link)
        {
            linkDatas?.Remove(link);
        }

        public override void Clear()
        {
            EndAttack(false);
            // 建筑被摧毁时，先删除自己与其他建筑之间的链接模型（对方列表中的同一实例一并移除）
            ClearLinks();
            BuildingModel = null;
            if (HeadBar != null)
            {
                MapHeadbarManager.Detach(HeadBar.gameObject);
                PoolManager.Recycle(HeadBar.gameObject);
                HeadBar = null;
            }
            base.Clear();
        }

        public override void ShowInfo(int damage, int damageType)
        {
            if (!IsEffectVisible()) return;
            if (HeadBar != null)
            {
                UIBuildingHeadbar uITroopHeadbar = HeadBar as UIBuildingHeadbar;
                if (uITroopHeadbar != null)
                {
                    uITroopHeadbar.ShowInfo(damage, damageType);
                }
            }
        }
        public override void SetFlash(bool b)
        {
            if(BuildingModel != null)
                BuildingModel.SetFlash(b);
        }

        // 由 BuildingAttackEvent 的结算时钟驱动，未拆分的城防沿用原来的箭矢。
        public bool SampleAttack(Vector3 target, float progress)
        {
            var motion = BuildingModel ? BuildingModel.Motion : null;
            return motion && motion.SampleAttack(target, progress);
        }

        public void EndAttack(bool impact)
        {
            if (BuildingModel && BuildingModel.Motion) BuildingModel.Motion.EndAttack(impact);
        }

        public void PlaySupport()
        {
            // 支援效果来自数值结算回调，表现缺失不能阻断结算。
            try
            {
                if (BuildingModel && BuildingModel.Motion && IsEffectVisible())
                    BuildingModel.Motion.PlaySupport();
            }
            catch (System.Exception ex) { Debug.LogException(ex); }
        }
    }
}
