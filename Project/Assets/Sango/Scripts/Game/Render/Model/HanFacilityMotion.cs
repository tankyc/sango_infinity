using Sango.Core;
using UnityEngine;

namespace Sango.Render.Model
{
    // 跟随 MapObject 的对象池启停。没有活动部件、行人或生产效果的设施不创建组件。
    internal sealed class HanFacilityMotion : MonoBehaviour
    {
        // 建筑描边替换通道会把特效透明边缘画成黑色实心面。
        internal static int EffectsLayer => LayerMask.NameToLayer("TransparentFX");
        string id;
        Transform wheel;
        HanBattleMotion battle;
        HanPedestrians people;
        HanWorkshopEffects work;
        bool ambient, nearby, afterEffect;
        internal bool HasAmbient => ambient;
        float phase, nextCheck;

        internal static HanFacilityMotion Attach(Transform root)
        {
            var body=root.Find("default");
            if (!body || !body.TryGetComponent<MeshFilter>(out var filter) || !filter.sharedMesh) return null;
            var name=filter.sharedMesh.name;
            if (!name.StartsWith("han_", System.StringComparison.Ordinal)) return null;
            string key=name.Substring(4);
            bool idle=HanPedestrians.Supports(key) || HanWorkshopEffects.Supports(key);
            bool armed=HanBattleMotion.Supports(key);
            if (!idle && !armed) return null;
            var motion=root.gameObject.AddComponent<HanFacilityMotion>();
            motion.id=key;
            motion.ambient=idle;
            if (key=="farm_3" || key=="forge_3")
                motion.wheel=body.Find(key=="farm_3"?"Waterwheel":"Flywheel");
            if (armed) motion.battle=new HanBattleMotion(body,key);
            motion.enabled=idle;
            return motion;
        }

        internal bool SampleAttack(Vector3 target,float progress)
        {
            if (battle==null || !gameObject.activeInHierarchy || !battle.SampleAttack(target,progress)) return false;
            enabled=true;
            return true;
        }

        internal void EndAttack(bool impact)
        {
            if (battle==null || !battle.Firing) return;
            battle.EndAttack(impact);
            afterEffect=impact;
            enabled=impact || ambient;
        }

        internal void PlaySupport()
        {
            if (battle!=null && gameObject.activeInHierarchy && battle.Support()) afterEffect=enabled=true;
        }

        void ShowLife(bool visible)
        {
            if (visible==nearby) return;
            nearby=visible;
            if (visible)
            {
                if (people==null && HanPedestrians.Supports(id)) people=new HanPedestrians(transform,id);
                if (work==null && HanWorkshopEffects.Supports(id)) work=new HanWorkshopEffects(transform,id);
                var p=transform.position;
                phase=p.x*1.33f+p.z*2.71f;
            }
            people?.SetVisible(visible);
            work?.SetVisible(visible);
        }

        void LateUpdate()
        {
            var map=MapRender.Instance;
            var camera=map?.mapCamera?.camera;
            if (!camera || map.IsTopView)
            {
                ShowLife(false);
                battle?.Reset();
                return;
            }
            float time=Time.time;
            if (afterEffect && !battle.Firing)
            {
                afterEffect=battle.Tick(camera,time);
                if (!afterEffect && !ambient) enabled=false;
            }
            if (!ambient) return;
            // 远景只低频检查距离。进出阈值错开，避免镜头在边界来回时频繁切换。
            if (time>=nextCheck)
            {
                var p=transform.position;
                float distance=nearby ? 365 : 335;
                ShowLife((camera.transform.position-p).sqrMagnitude<distance*distance && FogIntel.IsWorldPosVisible(p));
                nextCheck=time+(nearby?.12f:.28f);
            }
            if (!nearby) return;
            if (wheel) wheel.localRotation=Quaternion.AngleAxis(phase+time*(id=="farm_3"?-26:73),Vector3.right);
            people?.Tick(camera,time);
            work?.Tick(camera,time);
        }

        void OnDisable()
        {
            afterEffect=false;
            ShowLife(false);
            nextCheck=0;
            battle?.Reset();
            if (wheel) wheel.localRotation=Quaternion.identity;
        }

        void OnDestroy()
        {
            people?.Dispose();
            work?.Dispose();
            battle?.Dispose();
        }
    }
}
