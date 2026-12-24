
using Sango.Core;
using Sango.UI;
using Sango.Render.Model;
using UnityEngine;
using UnityEngine.UI;

namespace Sango.Render
{
    public class BuildingBaseRender : ObjectRender
    {
        BuildingBase Building { get; set; }
        BuildingBaseModel BuildingModel { get; set; }
        UGUIWindow HeadBar { get; set; }

        bool isComplate = false;

        /// <summary>
        /// 黑雾区头顶数据面板的隐藏状态缓存。
        /// 头顶板由 OnModelLoaded 异步创建，且显隐切换时会回收重建；
        /// 必须在 render 侧保留状态，重建后才能把 fogHideDetail 重新写回，
        /// 否则城池进入黑雾后仍会显示耐久 / 兵力等数据。
        /// </summary>
        bool fogDetailHidden;

        public BuildingBaseRender(BuildingBase building)
        {
            Owener = building;
            Building = building;
            MapObject = MapObject.Create($"{Building.BelongCity?.Name}-{Building.Name}", "Building");
            MapObject.effectBuilding = building;
            MapObject.objType = Building.BuildingType.kind;
            MapObject.modelId = Building.BuildingType.Id;

            isComplate = building.isComplate;
            if (!string.IsNullOrEmpty(building.model))
                MapObject.modelAsset = building.model;
            else
            {
                if (building.isComplate)
                    MapObject.modelAsset = building.BuildingType.model;
                else
                    MapObject.modelAsset = building.BuildingType.modelBroken;
            }
            Vector3 p = Building.CenterCell.Position;
            p.y = MapRender.Instance.GetMaxVertexHeight(Building.CenterCell.x, Building.CenterCell.y);
            MapObject.transform.position = p;
            MapObject.transform.rotation = Quaternion.Euler(new Vector3(0, Building.rot * Mathf.Rad2Deg, 0));
            MapObject.transform.localScale = Vector3.one;
            MapObject.bounds = new Sango.Tools.Rect(0, 0, 32, 32);
            MapObject.onModelLoadedCallback = OnModelLoaded;
            MapObject.onModelVisibleChange = OnModelVisibleChange;
            MapRender.Instance.AddStatic(MapObject);
            UpdateInfo();
        }

        protected virtual string GetHeadbarAsset()
        {
            return null;
        }

        public void OnModelLoaded(GameObject obj)
        {
            BuildingModel = MapObject.GetComponentInChildren<BuildingBaseModel>(true);
            if (BuildingModel != null)
            {
                BuildingModel.Init(Building);
            }

            if (HeadBar != null)
            {
                MapHeadbarManager.Detach(HeadBar.gameObject);
                PoolManager.Recycle(HeadBar.gameObject);
                HeadBar = null;
            }

            string headbarAsset = GetHeadbarAsset();
            GameObject headBar = PoolManager.Create(headbarAsset, (x) =>
            {
                GameSetting.Instance.UpdateTargetGameObject(x);
            });
            if (headBar != null)
            {
                headBar.transform.SetParent(obj.transform, false);
                headBar.transform.localPosition = Vector3.zero;
                BillboardUI billboardUI = headBar.GetComponent<BillboardUI>();
                if (billboardUI != null)
                {
                    //billboardUI.cacheOffset = new Vector3(0, 30, 0);
                    billboardUI.Update();
                }
                UGUIWindow uGUIWindow = headBar.GetComponent<UGUIWindow>();
                if (uGUIWindow != null)
                {
                    UIBuildingBaseHeadbar uITroopHeadbar = uGUIWindow as UIBuildingBaseHeadbar;
                    if (uITroopHeadbar != null)
                    {
                        uITroopHeadbar.Init(Building);
                        // 头顶板是异步创建 / 池化复用的：Init 之后必须把 render 侧缓存的迷雾状态写回，
                        // 否则重建出来的板子会用默认 false，把黑雾区城池的兵力、耐久重新显示出来。
                        uITroopHeadbar.SetFogDetailHidden(fogDetailHidden);
                    }
                }
                // 集中驱动：见 MapHeadbarManager 的类注释
                MapHeadbarManager.Attach(headBar);
                HeadBar = uGUIWindow;
            }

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

        /// <summary>
        /// 战争迷雾：切换头顶数据面板（兵力 / 耐久 / 内政详情）的隐藏，仅保留名称与势力色。
        /// 由 FogSystem 在城池进入/离开黑雾区时调用；空引用安全。
        /// </summary>
        public void SetFogDetailHidden(bool hide)
        {
            // render 侧永远保留最新值；HeadBar 此刻可能尚未加载或刚被回收。
            fogDetailHidden = hide;
            UIBuildingBaseHeadbar headbar = HeadBar as UIBuildingBaseHeadbar;
            if (headbar != null)
                headbar.SetFogDetailHidden(hide);
        }

        public void UpdateInfo()
        {
            if (HeadBar != null)
            {
                UIBuildingBaseHeadbar uITroopHeadbar = HeadBar as UIBuildingBaseHeadbar;
                if (uITroopHeadbar != null)
                {
                    uITroopHeadbar.UpdateState(Building);
                }
            }

            if (BuildingModel != null)
            {
                BuildingModel.Init(Building);
            }

            if (isComplate == false && Building.isComplate)
            {
                isComplate = Building.isComplate;
                MapObject.ChangeModel(Building.BuildingType.model);
            }
        }

        public override void UpdateRender()
        {
            base.UpdateRender();
            UpdateInfo();
        }

        public override void Clear()
        {
            BuildingModel = null;
            fogDetailHidden = false;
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
                UIBuildingBaseHeadbar uITroopHeadbar = HeadBar as UIBuildingBaseHeadbar;
                if (uITroopHeadbar != null)
                {
                    uITroopHeadbar.ShowInfo(damage, damageType);
                }
            }
        }

        public override void SetFlash(bool b)
        {
            BuildingModel?.SetFlash(b);
        }
    }
}
