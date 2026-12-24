using System;
using System.Collections.Generic;
using Sango.Core;
using Sango.Core.San11;
using UnityEngine;
using static UnityEngine.Mathf;

namespace Sango.Render
{
    // Lives with MapModels. Only the visible buildings from its existing spatial
    // query participate. Nothing in this class changes cells or simulation RNG.
    internal sealed partial class MapEffects : IDisposable
    {
        const int Town=-2,Harbor=-3;
        readonly MapEffectConfig config;
        internal MapEffectConfig Config => config;
        readonly MapData terrain;
        readonly MapEffectSprites sprites;
        readonly EffectOverrides edits;
        readonly Plane[] planes=new Plane[6];
        readonly List<Candidate> visible=new(128);
        readonly int layer;
        Vector3[] anchors, directions;
        Camera camera;
        Vector3 right,up,eye;
        float time;
        int limit,editBudget;
        bool far;
        internal int Drawn { get; private set; }
        internal int Submissions => sprites.Submissions;
        internal int Quads => sprites.Quads;

        struct Candidate : IComparable<Candidate>
        {
            internal int id,seed;
            internal float order,scale,fade;
            internal Vector3 point,forward;
            internal bool animated;
            public int CompareTo(Candidate other)
            {
                int result=order.CompareTo(other.order);
                return result!=0 ? result : seed.CompareTo(other.seed);
            }
        }

        internal static MapEffects Load(MapRender map)
        {
            try
            {
                string path=MapEffectConfig.Locate(map.FileName);
                if (path==null) return null;
                var settings=MapEffectConfig.Read(path,map.mapData,map.mapGrid.gridSize);
                return settings==null ? null : new MapEffects(settings,map.mapData,new EffectLibrary());
            }
            catch (Exception e)
            {
                Debug.LogWarning("已跳过地图特效 · "+e.Message);
                return null;
            }
        }

        internal MapEffects(MapEffectConfig config,MapData terrain,EffectLibrary bank)
        {
            this.config=config;
            this.terrain=terrain;
            sprites=new MapEffectSprites(bank);
            edits=new EffectOverrides(bank);
            layer=LayerMask.NameToLayer("TransparentFX");
            if (layer<0) layer=0;
            RefreshAnchors();
        }

        internal void RefreshAnchors()
        {
            if (anchors == null || anchors.Length != config.sites.Length)
            {
                anchors = new Vector3[config.sites.Length];
                directions = new Vector3[anchors.Length];
            }
            for (int i=0;i<anchors.Length;i++)
            {
                var site=config.sites[i];
                var p=site.Position;
                if (site.id is 8 or 9 or 18 or 23)
                {
                    float water=Water(p);
                    if (water>0) p.y=water+.24f;
                }
                anchors[i]=p;
                directions[i]=site.Forward;
            }
        }

        float Water(Vector3 p) => terrain.GetWaterHeight(RoundToInt(p.z/terrain.quadSize),RoundToInt(p.x/terrain.quadSize));
        float Ground(Vector3 p) => terrain.GetHeight(RoundToInt(p.z/terrain.quadSize),RoundToInt(p.x/terrain.quadSize));
        internal Vector3 Anchor(int index) => anchors[index];

        static uint Hash(int n)
        {
            unchecked
            {
                uint v=(uint)n+0x9e3779b9u;
                v=(v^(v>>16))*0x7feb352du;
                v=(v^(v>>15))*0x846ca68bu;
                return v^(v>>16);
            }
        }
        static float Sample(int n) => (Hash(n)>>8)*(1f/16777216);
        static float Fade(float t) => Clamp01(Min(t,1-t)*4);

        internal bool Begin(Camera view,bool topView,bool distant,bool mobile,float seconds)
        {
            visible.Clear();
            Drawn=0;
            sprites.Begin();
            if (!view || topView || !config.enabled || config.density<=0) return false;
            camera=view;
            eye=view.transform.position;
            right=view.transform.right;
            up=view.transform.up;
            GeometryUtility.CalculateFrustumPlanes(view,planes);
            time=seconds*config.speed;
            far=distant;
            limit=mobile ? config.mobileLimit : config.desktopLimit;
            if (far) limit=Min(limit,config.farLimit);
            if (limit<=0) return false;
            editBudget=mobile ? 96 : 256;
            for (int i=0;i<anchors.Length;i++)
            {
                var site=config.sites[i];
                if (!site.enabled || !config.SiteGroupEnabled(site.id)) continue;
                Add(site.id,anchors[i],directions[i],i,site.scale);
            }
            return true;
        }

        void Add(int id,Vector3 p,Vector3 forward,int seed,float scale=1,bool animated=false)
        {
            int key=unchecked(config.seed+seed*397);
            if (Sample(key)>=config.density) return;
            float distance=(p-eye).sqrMagnitude;
            float max=config.drawDistance;
            if (distance>=max*max) return;
            float diameter=(id switch { 8 or 9 => 95, >=16 and <=20 => 140, Harbor => 88,_ => 48 })*scale;
            if (!GeometryUtility.TestPlanesAABB(planes,new Bounds(p,Vector3.one*diameter))) return;
            if (!FogIntel.IsWorldPosVisible(p)) return;
            float weight=id is >=5 and <=7 ? .05f : id is >=16 and <=20 ? .25f : 1;
            visible.Add(new Candidate { id=id,point=p,forward=forward,scale=scale,seed=key,animated=animated,
                order=weight*distance,fade=Clamp01((1-Sqrt(distance)/max)*6) });
        }

        internal void Building(BuildingBase building,Vector3 point,bool animated)
        {
            int type=building.BuildingTypeId;
            int seed=10000+RoundToInt(point.z)*31+RoundToInt(point.x)*413;
            if (building is City city)
            {
                int id=config.CityEffect((city.BelongCity ?? city).disasterBits);
                if (id>=0) Add(id,point,Vector3.forward,seed);
                else if (!far && type==3 && config.harborBirds) Add(Harbor,point,Vector3.forward,seed);
                else if (!far && (type==1 || type==65) && config.roofSmoke) Add(Town,point,Vector3.forward,seed);
                return;
            }
            if (far || !config.workshops) return;
            bool finished=building.isComplate && !building.isUpgrading;
            int effect=config.FacilityEffect(type,finished,building.durability,building.DurabilityLimit);
            if (effect<0) return;
            var forward=new Vector3(Sin(building.rot),0,Cos(building.rot));
            Add(effect,point,forward,seed,1,finished && animated && config.skipAnimatedFacilities);
        }

        // Edited compositions loop independently. Bound their submissions even
        // if the user binds a 64-layer effect to every building in a dense city.
        bool Custom(int id,Vector3 point,Vector3 forward,float phase,float scale)
        {
            var clip=edits.Get(id, MapEffectConfig.UserSite(id));
            if (clip==null) return false;
            if (clip.Design.layers.Count>editBudget) return false;
            editBudget-=clip.Design.layers.Count;
            float duration=clip.Design.Duration;
            clip.Draw(Repeat(time+phase*duration,duration),point,Quaternion.LookRotation(forward),
                camera.transform.rotation,scale,null,default,null,camera,layer);
            return true;
        }

        internal void Draw(Vector3 focus)
        {
            visible.Sort();
            foreach (var item in visible)
            {
                if (Drawn>=limit) break;
                float phase=Sample(item.seed+1);
                if (item.id>=0 && Custom(item.id,item.point,item.forward,phase,item.scale)) { ++Drawn; continue; }
                if (item.animated || MapEffectConfig.UserSite(item.id)) continue;
                ++Drawn;
                switch (item.id)
                {
                    case 8: case 9: Waves(item,phase); break;
                    case 16: case 17: case 19: case 20: Cascade(item,phase); break;
                    case 18: Rapids(item,phase); break;
                    case 23: Spring(item,phase); break;
                    case Harbor: Birds(item.point,phase,time*.15f,item.fade,3); break;
                    case Town: Smoke(item.point,phase,item.fade,true); break;
                    default: Facility(item,phase); break;
                }
            }
            if (config.weather && Drawn<limit) Weather(focus);
            sprites.Flush(camera,layer);
        }

        public void Dispose()
        {
            edits.Dispose();
            sprites.Dispose();
            visible.Clear();
        }
    }
}
