using Sango.Core;
using UnityEngine;

namespace Sango.Render.Model
{
    public class TroopModel : MonoBehaviour
    {
        public FlagRender flag;
        public TroopsRender troopsRender;
        public Animation animation;
        public ParticleSystem smoke;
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

        void OnDisable() => ReleaseUnit();

        void ReleaseUnit()
        {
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
        string propertyName = "_FlashFactor";
        float curFactor = 0;
        float factorDir = 1;

        private void Awake()
        {
            if (animation == null)
                animation = GetComponent<Animation>();

            UnityTools.SetLayer(flag.gameObject, LayerMask.NameToLayer("Flag"));
            for (int i = 0; i < flashRenderers.Length; i++)
            {
                Renderer renderer = flashRenderers[i];
                renderer.material.SetFloat(propertyName, 1);
            }

            if(troopsRender != null)
            {
                for(int i = 0; i < troopsRender.aniMaterials.Length;i++)
                {
                    troopsRender.aniMaterials[i].SetFloat(propertyName, 1);
                }
            }
        }

        public virtual void SetFlash(bool b)
        {
            flashFalg = b;
            if (!flashFalg)
            {
                if (Unit) Unit.flash = 1;
                for (int i = 0; i < flashRenderers.Length; i++)
                {
                    Renderer renderer = flashRenderers[i];
                    renderer.material.SetFloat(propertyName, 1);
                }

                if (troopsRender != null)
                {
                    for (int i = 0; i < troopsRender.aniMaterials.Length; i++)
                    {
                        troopsRender.aniMaterials[i].SetFloat(propertyName, 1);
                    }
                }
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

                for (int i = 0; i < flashRenderers.Length; i++)
                {
                    Renderer renderer = flashRenderers[i];
                    renderer.material.SetFloat(propertyName, v);
                }

                if (troopsRender != null)
                {
                    for (int i = 0; i < troopsRender.aniMaterials.Length; i++)
                    {
                        troopsRender.aniMaterials[i].SetFloat(propertyName, v);
                    }
                }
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
                if (restoreRenderer && troopsRender) troopsRender.enabled = legacy;
                foreach (var r in hidden) if (r) r.enabled = legacy;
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
            if (troopsRender != null)
            {
                troopsRender.SetSmokeShow(b);
            }
        }
    }
}
