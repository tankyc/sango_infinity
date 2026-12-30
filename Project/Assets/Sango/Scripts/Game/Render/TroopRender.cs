
using Sango.Core;
using Sango.Render.Model;
using Sango.UI;
using UnityEngine;
using UnityEngine.UI;

namespace Sango.Render
{
    public class TroopRender : ObjectRender
    {
        Troop Troop { get; set; }
        internal UGUIWindow HeadBar { get; private set; }
        TroopModel TroopModel { get; set; }
        San11MapUnit modelTemplate;
        TroopType displayedType;
        internal TroopType DisplayedType => displayedType;
        string configuredModel;
        internal San11MapUnit MapUnit => TroopModel && TroopModel.Unit && TroopModel.Unit.isActiveAndEnabled ? TroopModel.Unit : null;
        bool marching;

        internal void March(bool active)
        {
            marching = active;
            if (TroopModel) TroopModel.Marching = active;
            if (MapUnit) MapUnit.Moving = active;
        }

        internal void StagePose(int motion, float age, float progress, Vector3 offset)
        {
            if (TroopModel) TroopModel.Pose(motion, age, progress, offset);
        }

        internal void ClearStagePose()
        {
            if (TroopModel) TroopModel.ClearPose();
        }

        /// <summary>战争迷雾裁切开关的 Shader 属性 Id。</summary>
        static readonly int FogClipDisabledId = Shader.PropertyToID("_FogClipDisabled");

        bool headbarCreate;
        public TroopRender(Troop troop)
        {
            Owener = troop;
            Troop = troop;
            headbarCreate = true;
            MapObject = MapObject.Create(Troop.Name, "Troops");
            MapObject.objType = Troop.TroopType.Id;
            MapObject.modelId = Troop.TroopType.Id;
            MapObject.modelAsset = Troop.TroopType.model;
            MapObject.transform.position = troop.cell.Position;
            MapObject.transform.rotation = Quaternion.Euler(new Vector3(0, 0, 0));
            MapObject.transform.localScale = Vector3.one;
            MapObject.bounds = new Sango.Tools.Rect(0, 0, 32, 32);
            MapObject.onModelLoadedCallback = OnModelLoaded;
            MapObject.onModelVisibleChange = OnModelVisibleChange;
            MapObject.onModelAssetCheck = OnModelAssetCheck;
            MapRender.Instance.AddDynamic(MapObject);

            //GameObject obj = GameObject.Instantiate(Resources.Load<GameObject>("TroopName")) as GameObject;
            //obj.transform.SetParent(MapObject.transform, false);
            //obj.transform.localPosition = new Vector3(0, 20, 0);
            //UnityEngine.UI.Text text = obj.GetComponent<UnityEngine.UI.Text>();
            //textInfo = text;
            UpdateInfo();
        }

        public TroopRender(Troop troop, bool headbar)
        {
            Owener = troop;
            Troop = troop;
            headbarCreate = headbar;
            MapObject = MapObject.Create(Troop.Name, "Troops");
            MapObject.objType = Troop.TroopType.Id;
            MapObject.modelId = Troop.TroopType.Id;
            MapObject.modelAsset = Troop.TroopType.model;
            MapObject.transform.position = troop.cell.Position;
            MapObject.transform.rotation = Quaternion.Euler(new Vector3(0, 0, 0));
            MapObject.transform.localScale = Vector3.one;
            MapObject.bounds = new Sango.Tools.Rect(0, 0, 32, 32);
            MapObject.onModelLoadedCallback = OnModelLoaded;
            MapObject.onModelVisibleChange = OnModelVisibleChange;
            MapObject.onModelAssetCheck = OnModelAssetCheck;
            MapRender.Instance.AddDynamic(MapObject);

            //GameObject obj = GameObject.Instantiate(Resources.Load<GameObject>("TroopName")) as GameObject;
            //obj.transform.SetParent(MapObject.transform, false);
            //obj.transform.localPosition = new Vector3(0, 20, 0);
            //UnityEngine.UI.Text text = obj.GetComponent<UnityEngine.UI.Text>();
            //textInfo = text;
            UpdateInfo();
        }

        public string OnModelAssetCheck(int currentModelId, string currentAsset)
        {
            return SelectModel(Troop.TroopType);
        }

        string SelectModel(TroopType type)
        {
            displayedType = type;
            configuredModel = type?.model;
            return San11TroopLibrary.ResolveModel(type, San11TroopLibrary.Enabled, out modelTemplate);
        }


        GameObject pendingInitialModel;
        internal bool InitialModelPending => pendingInitialModel;

        internal void FinishInitialModel()
        {
            var model = pendingInitialModel;
            pendingInitialModel = null;
            if (!model || MapObject == null || !MapObject.visible || MapObject.loadedModel != model)
                return;
            BindModel(model);
            UpdateInfo();
        }

        void OnModelLoaded(GameObject obj)
        {
            // 分帧开局时仅暂存当前部队在 Init 内同步取得的模型。后续回调取代旧请求。
            pendingInitialModel = null;
            // 模型加载失败时回调仍会到达，obj 可能为 null；
            // 部队也可能在异步加载过程中被删除，Troop 为空时整段回调都应安全退出。
            if (obj == null || Troop == null)
                return;

            BindModel(obj);
        }

        void BindModel(GameObject obj)
        {
            UnityTools.SetLayer(obj, obj.layer);

            TroopModel = obj.GetComponent<TroopModel>();
            // 战争迷雾：部队显隐统一由 CPU 的 MapObject.fogHidden 按逻辑格控制。
            // 关闭兵模/旗帜的逐像素裁切，避免移动插值跨格时被裁断。
            SetFogClipDisabled(obj, TroopModel, true);
            if (TroopModel != null)
            {
                TroopModel.BindUnit(Troop, modelTemplate, (displayedType ?? Troop.TroopType).Id);
                TroopModel.Init(Troop);
                TroopModel.UpdateFlag(Troop);
                March(marching);
                SetSmokeShow(marching);
            }

            RecycleHeadBar();

            if (Troop.buffManager != null)
                Troop.buffManager.OnModelLoaded(obj);

            if (!headbarCreate) return;

            GameObject headBar = PoolManager.Create(GameRenderHelper.TroopHeadbarRes, (x) =>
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
                if (uGUIWindow == null)
                {
                    PoolManager.Recycle(headBar);
                    return; // 池中的对象缺窗口组件时只跳过头栏，不影响模型本体
                }

                UITroopHeadbar uITroopHeadbar = uGUIWindow as UITroopHeadbar;
                if (uITroopHeadbar != null)
                {
                    uITroopHeadbar.Init(Troop);
                }
                // 交给集中管理器驱动：关掉 BillboardUI 的每帧 Update，
                // 由 MapHeadbarManager 在相机/锚点变化时统一批量更新。
                MapHeadbarManager.Attach(headBar);
                HeadBar = uGUIWindow;
            }



        }

        /// <summary>
        /// 给整个部队模型关闭 shader 迷雾裁切。
        /// 普通 Renderer 用 MaterialPropertyBlock 逐实例设置；兵模是 TroopsRender 自行 DrawMeshInstanced，
        /// 需要单独把同一个开关写进它的动画属性块。
        /// </summary>
        /// <param name="model">部队模型根节点</param>
        /// <param name="troopModel">模型上的 TroopModel 组件，可为空</param>
        /// <param name="disabled">true 跳过逐像素裁切</param>
        static void SetFogClipDisabled(GameObject model, TroopModel troopModel, bool disabled)
        {
            if (model == null)
                return;

            MaterialPropertyBlock mpb = new MaterialPropertyBlock();
            Renderer[] renderers = model.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null)
                    continue;
                renderer.GetPropertyBlock(mpb);
                mpb.SetFloat(FogClipDisabledId, disabled ? 1f : 0f);
                renderer.SetPropertyBlock(mpb);
            }

            FlagRender[] flags = model.GetComponentsInChildren<FlagRender>(true);
            for (int i = 0; i < flags.Length; i++)
            {
                if (flags[i] != null)
                    flags[i].SetFogClipDisabled(disabled);
            }

            if (troopModel != null && troopModel.troopsRender != null)
                troopModel.troopsRender.SetFogClipDisabled(disabled);
        }

        public override void OnModelVisibleChange(MapObject obj)
        {
            base.OnModelVisibleChange(obj);
            if (obj.visible == false)
            {
                pendingInitialModel = null;
                Troop.buffManager?.OnModelClear();
                TroopModel = null;
                RecycleHeadBar();
                return;
            }
        }

        internal void RefreshStateIcon()
        {
            if (HeadBar is UITroopHeadbar bar && bar) bar.UpdateTroopState();
        }

        public void UpdateInfo()
        {
            //textInfo.color = Troop.BelongForce.Flag.color;
            //textInfo.text = $"<{Troop.BelongForce.Name}>\n[{Troop.Name}队 - {Troop.TroopType.Name}]\n [{Troop.troops}] \n -{Troop.food}-";

            if (HeadBar != null)
            {
                UITroopHeadbar uITroopHeadbar = HeadBar as UITroopHeadbar;
                if (uITroopHeadbar != null)
                {
                    uITroopHeadbar.UpdateState(Troop);
                }
            }

            if (TroopModel != null)
            {
                // 势力色不在 UpdateTroop 里(它只刷兵力),单独走旗帜刷新:
                // 部队换旗后靠它在下一次表现层刷新时把旗色纠过来。
                TroopModel.UpdateFlag(Troop);
                TroopModel.UpdateTroop(Troop);
            }
        }

        public override void UpdateRender()
        {
            base.UpdateRender();
            UpdateInfo();
        }

        // 离开视野和切换模型也会回收头栏，必须在重新入池前退订回合事件。
        void RecycleHeadBar()
        {
            var bar = HeadBar;
            HeadBar = null;
            if (bar == null) return;
            MapHeadbarManager.Detach(bar.gameObject);
            bar.OnClose();
            PoolManager.Recycle(bar.gameObject);
        }

        public override void Clear()
        {
            pendingInitialModel = null;
            TroopModel = null;
            RecycleHeadBar();
            base.Clear();
        }

        public void SetAniShow(int name, bool onlyRenderAni = false)
        {
            if (TroopModel != null)
            {
                TroopModel.SetAniShow(name, onlyRenderAni);
            }
        }

        public void FaceTo(Vector3 dest)
        {
            if (MapObject != null)
            {
                Vector3 forward = dest - MapObject.transform.position;
                forward.y = 0;
                forward.Normalize();
                SetForward(forward);
            }
        }

        public void SetSmokeShow(bool b)
        {
            if (TroopModel != null)
            {
                // 船壳同样带有旧烟尘粒子。换乘先于逻辑位置更新，以当前显示兵种为准。
                TroopModel.SetSmokeShow(b && (displayedType ?? Troop?.TroopType)?.kind != 6);
            }
        }

        public override void ShowInfo(int damage, int damageType)
        {
            if (!IsEffectVisible()) return;
            if (HeadBar != null)
            {
                UITroopHeadbar uITroopHeadbar = HeadBar as UITroopHeadbar;
                if (uITroopHeadbar != null)
                {
                    uITroopHeadbar.ShowInfo(damage, damageType);
                }
            }
        }

        public override void ShowInfo(int damage, int damageType, bool isCrit)
        {
            if (!IsEffectVisible()) return;
            if (HeadBar != null)
            {
                UITroopHeadbar uITroopHeadbar = HeadBar as UITroopHeadbar;
                if (uITroopHeadbar != null)
                {
                    uITroopHeadbar.ShowInfo(damage, isCrit, damageType);
                }
            }
        }

        public override void ShowSkill(SkillInstance skill, bool isFail, bool isCritical)
        {
            if (HeadBar != null)
            {
                UITroopHeadbar uITroopHeadbar = HeadBar as UITroopHeadbar;
                if (uITroopHeadbar != null)
                {
                    uITroopHeadbar.ShowSkill(skill, isFail, isCritical);
                }
            }
        }

        internal void ShowSchemeResult(string text, Color color)
        {
            if (HeadBar is UITroopHeadbar bar && bar && bar.skillText && IsEffectVisible())
            {
                bar.skillText.flipY = false;
                bar.skillText.Create(text, color, 1f);
            }
        }

        public void UpdateModelByCell(Cell destCell)
        {
            if (!IsVisible()) return;
            // The destination is known before UpdateCell commits the new terrain.
            var type = destCell.TerrainType.isWater ? Troop.WaterTroopType : Troop.LandTroopType;
            if (type == displayedType && type?.model == configuredModel) return;
            var previous = modelTemplate;
            var previousType = displayedType;
            string asset = SelectModel(type);
            if (asset != MapObject.modelAsset) MapObject.ChangeModel(asset);
            else if (TroopModel && (previous != modelTemplate || previousType != type))
            {
                TroopModel.BindUnit(Troop, modelTemplate, type.Id);
                TroopModel.UpdateTroop(Troop);
                TroopModel.UpdateFlag(Troop);
                March(marching);
                SetSmokeShow(marching);
            }
        }

        public override void SetFlash(bool b)
        {
            TroopModel?.SetFlash(b);
        }

    }
}
