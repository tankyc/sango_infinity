using Sango.Core;
using UnityEngine;

namespace Sango.Render.Model
{
    public class TroopModel : MonoBehaviour
    {
        public FlagRender flag;
        public TroopsRender troopsRender;
        public new Animation animation;
        public ParticleSystem smoke;
        // 步骑的粒子挂在 TroopsRender，运输队和器械直接挂在外壳。
        ParticleSystem Smoke => troopsRender && troopsRender.smoke ? troopsRender.smoke : smoke;
        bool smokeRequested;
        San11MapUnit pooledUnit, sourceTemplate;
        TroopFiles looseFiles;
        Workshop.UnitVisual custom;
        internal San11MapUnit Unit => bound && custom == null ? pooledUnit : null;
        internal bool Marching;
        float strength = 1, started, sampleTime;
        int motion;
        bool staged;
        Vector3 displacement;
        bool restoreRenderer;
        bool bound;
        readonly System.Collections.Generic.List<Renderer> hidden = new System.Collections.Generic.List<Renderer>();

        // The shell stays pooled with its flag, smoke, headbar and buff attachments.
        internal void BindUnit(Troop troop, San11MapUnit template, int type = 0)
        {
            ReleaseUnit();
            // 加载外壳时会递归覆盖子节点层，复用时也要恢复挂件，包含旧兵模和工坊兵模。
            if (flag) UnityTools.SetLayer(flag.gameObject, LayerMask.NameToLayer("Flag"));
            if (Smoke) UnityTools.SetLayer(Smoke.gameObject, 0);
            if (type > 0) custom = Workshop.UnitVisual.Acquire(type);
            if (custom == null && !template)
            {
                if (type is 6 or 7) looseFiles = TroopFiles.Transport(gameObject, type);
                return;
            }
            // Two variants may share the same troopType and shell but use
            // different sheets. Compare the actual prefab when reusing a shell.
            if (custom == null && (!pooledUnit || sourceTemplate != template))
            {
                if (pooledUnit) Destroy(pooledUnit.gameObject);
                pooledUnit = Instantiate(template, transform, false);
                sourceTemplate = template;
            }
            bound = true;
            if (troopsRender)
            {
                restoreRenderer = troopsRender.enabled;
                troopsRender.enabled = false;
            }
            else
            {
                foreach (var r in GetComponentsInChildren<Renderer>(true))
                {
                    if (!r.enabled || r is ParticleSystemRenderer || (pooledUnit && r.transform.IsChildOf(pooledUnit.transform)) ||
                        (flag && r.transform.IsChildOf(flag.transform))) continue;
                    r.enabled = false;
                    hidden.Add(r);
                }
            }
            if (custom != null) return;
            Unit.gameObject.layer = MapLayers.TroopVisual(template.gameObject.layer);
            looseFiles = TroopFiles.Bind(Unit);
            Unit.transform.localPosition = Vector3.zero;
            Unit.transform.localRotation = Quaternion.identity;
            Unit.Terrain = true;
            Unit.SeedSoldiers(troop.Id);
            float grid = Scenario.Cur?.Map?.GridSize ?? 20;
            Unit.WorldScale = grid > 0 ? grid / 20f : 1f;
            Unit.transform.localScale = Vector3.one * Unit.WorldScale;
            Unit.gameObject.SetActive(true);
        }

        void OnDisable()
        {
            // 战略视角只隐藏整棵模型树，返回相同视野不会重新触发 OnModelLoaded。
            var root = MapRender.modelRoot;
            if (enabled && gameObject.activeSelf && root && !root.gameObject.activeSelf && transform.IsChildOf(root))
                return;
            ReleaseUnit();
        }

        void OnEnable()
        {
            // San11MapUnit 隐藏时会停止行军，期间部队仍可能开始或结束移动。
            if (Unit) Unit.Moving = Marching;
            if (smokeRequested) RefreshSmoke();
        }

        void OnDestroy()
        {
            // 直接卸载隐藏中的模型树时不会再次触发 OnDisable。
            looseFiles?.Dispose();
            custom?.Dispose();
        }

        internal void ReleaseUnit()
        {
            smokeRequested = false;
            var particles = Smoke;
            if (particles && (particles.isPlaying || particles.particleCount > 0))
                particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            ClearPose();
            Marching = false;
            looseFiles?.Dispose();
            looseFiles = null;
            if (!bound) return;
            if (Unit)
            {
                // The shell can be rebound while already inactive. OnDisable alone
                // cannot detach the previous cast in that case.
                Unit.ResetPose();
                Unit.gameObject.SetActive(false);
            }
            custom?.Dispose();
            custom = null;
            bound = false;
            if (troopsRender && restoreRenderer) troopsRender.enabled = true;
            restoreRenderer = false;
            foreach (var r in hidden) if (r) r.enabled = true;
            hidden.Clear();
        }

        internal void Pose(int action, float elapsed, float progress, Vector3 offset)
        {
            if (!bound && (!staged || motion != action)) SetAniShow(action is 2 or 4 ? 1 : action == 3 ? 3 : 0);
            staged = true;
            motion = action;
            sampleTime = elapsed;
            displacement = offset;
            if (!bound && troopsRender) troopsRender.StageOffset = offset;
            if (Unit)
            {
                Unit.motion = Unit.StageMotion(action);
                Unit.progress = progress;
                Unit.offset = offset;
            }
        }

        internal void ClearPose()
        {
            if (!staged) return;
            staged = false;
            displacement = Vector3.zero;
            if (troopsRender) troopsRender.StageOffset = Vector3.zero;
            if (Unit) Unit.ResetPose();
            SetAniShow(0);
        }

        void LateUpdate()
        {
            if (custom == null) return;
            var camera = Camera.main;
            if (!camera) return;
            float grid = Scenario.Cur?.Map?.GridSize ?? 20;
            int action = !staged && motion == 0 && Marching ? 1 : motion;
            custom.Draw(camera, gameObject.layer, transform.position + displacement, transform.rotation, action,
                staged ? sampleTime : Time.time - started, grid > 0 ? grid / 20 : 1, strength,
                flashFalg ? Mathf.Lerp(flashFactor.x, flashFactor.y, curFactor / flashTime) : 1);
        }

        public Renderer[] flashRenderers;
        public bool flashFalg = false;
        Vector2 flashFactor = new Vector2(1f, 1.8f);
        float flashTime = 0.6f;
        float curFactor = 0;
        float factorDir = 1;

        private void Awake()
        {
            if (animation == null)
                animation = GetComponent<Animation>();

            if (flag) UnityTools.SetLayer(flag.gameObject, LayerMask.NameToLayer("Flag"));
            ApplyFlash(1);
        }

        void ApplyFlash(float value)
        {
            ModelFlash.Apply(flashRenderers, value);
            if (troopsRender) troopsRender.SetFlashFactor(value);
        }

        public virtual void SetFlash(bool b)
        {
            flashFalg = b;
            if (!flashFalg)
            {
                if (Unit) Unit.flash = 1;
                ApplyFlash(1);
            }
        }

        private void Update()
        {
            if (flashFalg)
            {
                curFactor += Time.deltaTime * factorDir;
                if (curFactor > flashTime && factorDir > 0)
                {
                    curFactor = flashTime;
                    factorDir = -1;
                }
                else if (curFactor < 0 && factorDir < 0)
                {
                    curFactor = 0;
                    factorDir = 1;
                }
                float v = Mathf.Lerp(flashFactor.x, flashFactor.y, curFactor / flashTime);
                if (Unit) Unit.flash = v;

                ApplyFlash(v);
            }
        }


        public void Init(Troop troop)
        {
            if (flag != null)
                flag.Init(troop);
            SetAniShow(0);
            UpdateTroop(troop);
            if (troopsRender != null)
            {
                troopsRender.ResetPoisitonCheck();
                troopsRender.UpdateHeight();
            }
        }

        internal static float Strength(int troops)
        {
            float rest=1f-Mathf.Clamp01(troops/20000f);
            return 1f-rest*rest;
        }

        public void UpdateTroop(Troop troop)
        {
            float p=Strength(troop.troops);
            if(custom!=null) strength=p;
            if(troopsRender) troopsRender.SetShowPercent(p);
            if(Unit) Unit.SetStrength(p);
        }

        /// <summary>
        /// 刷新旗帜所属势力:部队换旗(登庸主将 / 招降)后立刻把旗色调成新势力色。
        /// 内部带"值没变就不写"的守卫,可以随表现层刷新被高频调用。
        /// </summary>
        /// <param name="troop">所属部队</param>
        public void UpdateFlag(Troop troop)
        {
            if (flag != null)
                flag.UpdateForce(troop);
            if (Unit)
                Unit.team = Color.Lerp(Color.white, troop.BelongForce?.mFlag?.color ?? Color.white, .26f);
        }

        public void SetAniShow(int name, bool onlyRenderAni = false)
        {
            if (custom != null)
            {
                motion = name == 0 ? 0 : name == 3 ? 3 : name == 1 && onlyRenderAni ? 4 : 2;
                started = Time.time;
                return;
            }
            // Existing skill visualizers, construction and timelines still drive the original shell.
            if (bound && Unit && Unit.Owner == null)
            {
                bool legacy = name != 0;
                Unit.gameObject.SetActive(!legacy);
                if (!legacy) Unit.Moving = Marching;
                if (restoreRenderer && troopsRender) troopsRender.enabled = legacy;
                foreach (var r in hidden) if (r) r.enabled = legacy;
                if (smokeRequested) RefreshSmoke();
            }
            if (troopsRender != null)
            {
                troopsRender.SetAniType(name);

            }
            if (name == 1 && animation != null)
                animation.Play("troop_atk_1");
        }

        public void SetSmokeShow(bool b)
        {
            smokeRequested = b;
            RefreshSmoke();
        }

        void RefreshSmoke()
        {
            var particles = Smoke;
            if (!particles || !particles.gameObject.activeInHierarchy) return;
            // 建造等旧动作会暂时隐藏原生兵模，届时由外壳接手。行军已有扬尘时避免双重发射。
            var unit = Unit;
            bool native = unit && (unit.IsShip || (unit.gameObject.activeSelf && unit.HasDust));
            bool customMarch = Marching && custom != null && custom.Design.effect >= 0 && custom.Design.effectMotion == 1;
            if (smokeRequested && !native && !customMarch)
            {
                if (!particles.isEmitting) particles.Play();
            }
            else if (particles.isEmitting) particles.Stop();
        }
    }
}
