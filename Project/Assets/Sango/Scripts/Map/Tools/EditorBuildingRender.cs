using Sango.Core;
using Sango.UI;
using Sango.Render.Model;
using UnityEngine;
using Sango.Render;

namespace Sango.Tools
{
    public class EditorBuildingRender : ObjectRender
    {
        readonly BuildingBase building;
        BuildingBaseModel buildingModel;
        UIBuildingBaseHeadbar headBar;
        bool flashing;

        public EditorBuildingRender(BuildingBase building)
        {
            Owener = building;
            this.building = building;
            CreateObject();
        }

        string ModelAsset => string.IsNullOrEmpty(building.model) ? building.BuildingType.model : building.model;

        void CreateObject()
        {
            if (building?.BuildingType == null || building.Id <= 0 || MapRender.Instance?.mapGrid == null) return;
            MapObject = MapObject.Create(building.Name ?? "", "Building");
            MapObject.objType = building.BuildingType.kind;
            MapObject.modelId = building.BuildingType.Id;
            MapObject.modelAsset = ModelAsset;
            RefreshPose();
            MapObject.transform.localScale = Vector3.one;
            MapObject.bounds = new Sango.Tools.Rect(0, 0, 32, 32);
            MapObject.onModelLoadedCallback = OnModelLoaded;
            MapObject.onModelVisibleChange = OnModelVisibleChange;
            MapObject.canSave = false;
            MapRender.Instance.AddDynamic(MapObject);
        }

        internal void RefreshPose()
        {
            var map = MapRender.Instance;
            if (!MapObject || map?.mapGrid == null) return;
            Vector3 p = map.mapGrid.CoordsToPosition(building.x, building.y);
            p.y = map.GetMaxVertexHeight(building.x, building.y) + building.heightOffset;
            MapObject.position = p;
            MapObject.transform.rotation = Quaternion.Euler(0, building.rot * Mathf.Rad2Deg, 0);
        }

        protected virtual string GetHeadbarAsset() => GameRenderHelper.CityHeadbarRes;

        public void OnModelLoaded(GameObject obj)
        {
            if (!MapObject || !obj) return;
            ReleaseModel();
            buildingModel = MapObject.GetComponentInChildren<BuildingBaseModel>(true);
            if (buildingModel)
            {
                buildingModel.Init(building);
                buildingModel.SetFlash(flashing);
            }

            GameObject bar = PoolManager.Create(GetHeadbarAsset());
            if (!bar) return;
            headBar = bar.GetComponent<UIBuildingBaseHeadbar>();
            if (!headBar) { PoolManager.Recycle(bar); return; }
            bar.transform.SetParent(obj.transform, false);
            bar.transform.localPosition = Vector3.zero;
            var billboard = bar.GetComponent<BillboardUI>();
            if (billboard) billboard.Update();
            headBar.Init(building);
        }

        public void UpdateInfo()
        {
            if (building?.BuildingType == null) { Clear(); return; }
            if (!MapObject) { CreateObject(); return; }
            MapObject.name = building.Name ?? "";
            MapObject.objType = building.BuildingType.kind;
            MapObject.modelId = building.BuildingType.Id;
            if (MapObject.modelAsset != ModelAsset)
            {
                ReleaseModel();
                MapObject.ChangeModel(ModelAsset);
                return;
            }
            if (headBar) headBar.Init(building);
            if (buildingModel) buildingModel.Init(building);
        }

        public override void UpdateRender() => UpdateInfo();

        void ReleaseModel()
        {
            if (buildingModel && buildingModel.flashFalg) buildingModel.SetFlash(false);
            buildingModel = null;
            if (headBar) PoolManager.Recycle(headBar.gameObject);
            headBar = null;
        }

        public override void Clear()
        {
            ReleaseModel();
            base.Clear();
        }

        public override void ShowInfo(int damage, int damageType)
        {
            if (headBar) headBar.ShowInfo(damage, damageType);
        }

        public override void SetFlash(bool b)
        {
            flashing = b;
            if (buildingModel) buildingModel.SetFlash(b);
        }
    }
}
