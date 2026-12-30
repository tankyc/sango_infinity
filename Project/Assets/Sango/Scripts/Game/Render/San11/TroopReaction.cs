using System.Collections.Generic;
using Sango.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sango.Render
{
    // Per-cast presentation only. No callbacks, map edits or combat RNG during sampling.
    internal sealed class TroopReaction
    {
        internal readonly San11MapUnit actor;
        internal readonly Troop troop;
        internal readonly int before;
        internal int after, route;
        internal float elapsed;
        internal readonly bool counter;
        internal bool secondary, detached;
        internal Vector3 Start => origin;
        internal bool Resolved => route != 0;
        readonly San11SoldierSheet sheet;
        readonly Mesh quad;
        readonly Vector3 origin, forward, axis;
        readonly int layer;
        readonly bool mounted, terrain;
        readonly float scale, pixel;
        readonly Color team;
        readonly Slot[] slots;
        readonly TroopBatch solid, fading;
        readonly Sprite[] order;
        Vector3 travel;
        float delay;
        Material fade;

        struct Slot
        {
            internal Vector3 home, impulse;
            internal float phase, idle, arc, rate, stagger, turn;
        }

        struct Sprite
        {
            internal Matrix4x4 matrix;
            internal Vector4 uv;
            internal Color color;
            internal float depth;
        }

        internal struct Pose
        {
            internal Vector3 position, facing;
            internal int motion;
            internal float clock, alpha, height;
        }

        // 847778[37] and [31] share 5671A0. Stones do not split ranks like cavalry.
        internal static int Route(int action, bool moved, bool collision) => action switch
        {
            2 or 12 or 13 or 14 or 18 or 23 or 26 => 30,
            6 or 8 or 27 => collision ? 32 : 31,
            15 when moved => 31,
            17 => 31,
            9 when moved => 33,
            16 => 34,
            21 or 28 => 35,
            _ => 29
        };

        internal TroopReaction(San11MapUnit unit, Troop owner, Vector3 hit, Vector3 direction,
            int seed, bool retaliation = false)
        {
            actor=unit;
            troop=owner;
            counter=retaliation;
            sheet=unit.sheet;
            quad=unit.library.quad;
            terrain=unit.Terrain;
            layer=unit.gameObject.layer;
            origin=hit;
            forward=unit.transform.forward;
            axis=direction;
            mounted=unit.troopType==5;
            scale=unit.WorldScale;
            pixel=sheet.pixelSize*unit.scale*scale;
            team=unit.team;
            before=after=unit.Count;
            slots=new Slot[before];
            order=new Sprite[before];
            solid=new TroopBatch(76);
            fading=new TroopBatch(76);
            var rng=new System.Random(unchecked(seed*7919+(owner?.Id ?? 0)*173+sheet.entry));
            float Random01() => (float)rng.NextDouble();
            for(int i=0;i<before;i++)
            {
                ref var s=ref slots[i];
                s.home=unit.Position(i,hit,forward,retaliation?unit.formation:0,retaliation?unit.blend:0);
                s.phase=Random01();
                s.idle=unit.SoldierPhase(i);
                s.impulse=new Vector3(Random01()-.5f,15*(1+Random01()),Random01()-.5f);
                s.arc=12+15*Random01();
                s.rate=1.2f+.8f*Random01();
                s.turn=18*Random01()-9;
                // 56A030 / 56D590. Precompute the first successful tick so rewind is exact.
                int tick=0;
                while(tick<66 && rng.Next(tick<33 ? 5 : 3)!=0) ++tick;
                s.stagger=tick/60f;
            }
        }

        internal void Resolve(int action, Vector3 end, int remaining, bool collision=false)
        {
            after=Mathf.Clamp(remaining,0,before);
            travel=end-origin;
            bool moved=travel.x*travel.x+travel.z*travel.z>.0001f;
            route=secondary ? 29 : Route(action,moved,collision);
            delay=secondary ? .6f : 0;
        }

        // Reactions use their own local clock so delayed settlement never skips them.
        internal const float Duration = 1.28f;
        internal Pose Sample(int index)
        {
            ref var s=ref slots[index];
            bool lost=index>=after;
            var p=new Pose {position=s.home, facing=forward, motion=-1, alpha=1};
            float cycle=mounted ? 188/60f : 1.5f;
            float length=route switch
            {
                30 => cycle+2.2f, 31 => 2.4f, 32 => 2.1f, 33 => 1.3f, 34 => 2f, _ => 2.2f
            };
            float t=Mathf.Clamp01(elapsed/Duration)*(length+delay)-delay;
            if(t<0) return p;
            int state=route switch {30=>46,31=>48,33=>53,34=>49,_=>45};
            float hit=state switch {46=>cycle+1.1f,48=>1.2f,53=>.3f,49=>1f,_=>1.1f};
            if(route==32) hit=.2f;
            float fadeTime=state==46 ? 1.1f : hit;
            if(lost)
            {
                // The pull has no 53 alpha ramp. Remove its casualties at the sync point.
                p.alpha=state==53 ? (t<hit ? 1 : 0) : (int)(255*Mathf.Clamp01(1-t/fadeTime))/255f;
                if(p.alpha<=0) return p;
            }
            if(t>=length)
            {
                p.position+=travel;
                return p;
            }

            float u=Mathf.Min(t,hit);
            float recover=Mathf.SmoothStep(0,1,Mathf.InverseLerp(hit,length,t));
            var delta=Vector3.zero;
            float height=0;
            p.motion=lost ? 4 : 5;
            p.clock=u+s.phase*.17f;
            if(state==45 || state==49)
            {
                if(index!=0)
                {
                    var v=s.impulse;
                    v.x*=lost?20:15;
                    v.z*=lost?20:15;
                    if(state==49)
                    {
                        var side=Vector3.Cross(Vector3.up,axis);
                        float sign=Vector3.Dot(side,s.home-origin)<0 ? -1 : 1;
                        var lateral=Quaternion.AngleAxis(s.turn,Vector3.up)*side*(sign*(8.5f+3*s.phase));
                        v.x=lateral.x;
                        v.z=lateral.z;
                    }
                    else if(mounted)
                    {
                        p.motion=lost?6:5;
                        p.clock=u*cycle/hit;
                        p.facing=Quaternion.AngleAxis(s.turn*6*(1-recover),Vector3.up)*forward;
                        v.y=0;
                    }
                    // Closed form of position-before-gravity Euler steps (56D3E0).
                    height=Mathf.Max(0,u*(v.y-.5f*96.04f*Mathf.Max(0,u-1/60f)));
                    delta=new Vector3(v.x,0,v.z)*u;
                }
                if(route==32 && t>=hit)
                {
                    float first=Mathf.Clamp01((t-.2f)/.4f);
                    float second=Mathf.Clamp01((t-.6f)/1.1f);
                    float phase=t<.6f?first:second;
                    delta*=1-first;
                    height=index==0 ? 0 : 2*phase*(1-phase)*s.arc;
                    p.position+=travel*(.5f*(first+second));
                    p.clock=phase;
                    recover=Mathf.SmoothStep(0,1,Mathf.InverseLerp(1.7f,2.1f,t));
                    if(t>=1.7f) p.motion=-1;
                }
                else if(route!=32) p.position+=travel*Mathf.Clamp01(t/hit);
            }
            else if(state==46)
            {
                float age=t-(lost ? 0 : s.stagger);
                if(index!=0)
                {
                    p.motion=age<0 || age>=cycle ? -1 : lost ? 6 : 5;
                    p.clock=Mathf.Max(0,age);
                    float roll=Mathf.Sin(Mathf.PI*Mathf.Clamp01(age/cycle));
                    delta=-axis*(roll*(1+s.phase));
                    p.facing=Quaternion.AngleAxis(s.turn*4*roll,Vector3.up)*forward;
                }
                p.position+=travel*Mathf.Clamp01(t/hit);
            }
            else
            {
                float a=Mathf.Clamp01(u/hit*(state==48?s.rate:1));
                p.position+=travel*a;
                if(index!=0 && state==48) height=2*a*(1-a)*s.arc;
                if(index!=0 && state==53) delta=new Vector3(s.impulse.x,0,s.impulse.z)*(10*a);
                p.clock=a*cycle;
            }
            if(route!=32 && t>=hit) p.motion=-1;
            p.position+=delta*(scale*(1-recover));
            p.height=height*scale*(1-recover);
            p.position.y+=p.height;
            return p;
        }

        internal void Draw(Camera camera, float time, bool casualtiesOnly=false)
        {
            if(!camera || !sheet || !quad || !Resolved) return;
            if(terrain && (MapRender.Instance.IsTopView || !FogIntel.IsWorldPosVisible(origin+travel))) return;
            int count=0;
            var rot=camera.transform.rotation;
            var view=camera.transform.forward;
            for(int i=casualtiesOnly?after:0;i<before;i++)
            {
                var pose=Sample(i);
                if(pose.alpha<=0) continue;
                var point=pose.position;
                if(terrain && San11MapUnit.OnMap(point) && MapRender.QueryHeight(point,out float y))
                    point.y=y+pose.height;
                int facing=San11SoldierSheet.Facing(pose.facing,point,camera);
                int m=pose.motion;
                var k=m<0 || sheet.tracks[m*6+facing].keys?.Length is null or 0
                    ? sheet.Frame(1,facing,(time+slots[i].idle*sheet.cycle)%sheet.cycle) : sheet.Frame(m,facing,pose.clock);
                point+=rot*new Vector3(k.center.x*pixel,k.center.y*pixel,0);
                var matrix=Matrix4x4.TRS(point,rot,new Vector3(k.size.x*pixel,k.size.y*pixel,1));
                var tint=team;
                tint.a=pose.alpha;
                if(i<after)
                {
                    solid.Put(matrix,k.uv,tint);
                    continue;
                }
                float depth=Vector3.Dot(view,point);
                int j=count++;
                while(j>0 && order[j-1].depth<depth) { order[j]=order[j-1]; --j; }
                order[j]=new Sprite { matrix=matrix, uv=k.uv, color=tint, depth=depth };
            }
            solid.Flush(quad,sheet.material,camera,layer);
            if(count==0) return;
            if(!fade)
            {
                fade=new Material(sheet.material) { renderQueue=2990, hideFlags=HideFlags.HideAndDontSave };
                fade.SetFloat("_Write",0);
                fade.SetFloat("_Cutoff",.004f);
                fade.SetFloat("_Src",(int)BlendMode.SrcAlpha);
                fade.SetFloat("_Dst",(int)BlendMode.OneMinusSrcAlpha);
            }
            for(int i=0;i<count;i++) fading.Put(order[i].matrix,order[i].uv,order[i].color);
            fading.Flush(quad,fade,camera,layer);
        }

        internal void Release()
        {
            if(actor && actor.Reaction==this) actor.Reaction=null;
            if(!fade) return;
            Sango.Core.San11.San11Renderer.Free(fade);
            fade=null;
        }
    }

    internal sealed partial class TroopCast
    {
        readonly List<TroopReaction> reactions=new(8);
        internal IReadOnlyList<TroopReaction> Reactions => reactions;
        static readonly HashSet<TroopCast> live=new();
        bool collision, finished;
        internal bool HasTail
        {
            get
            {
                if(!finished) foreach(var reaction in reactions) if(reaction.Resolved) return true;
                return false;
            }
        }

        internal static void CancelAll()
        {
            if(live.Count==0) return;
            foreach(var cast in new List<TroopCast>(live)) cast.Finish();
        }

        // Called once inside the event's guarded Action. Keep the affected ranks separate
        // from targets: counters and collisions must not create more shots or sounds.
        internal void Capture(Troop victim, bool counter=false, bool blocker=false)
        {
            if(finished || victim==null) return;
            if(blocker) collision=true;
            var unit=victim.Render?.MapUnit;
            if(!unit || !unit.sheet || !unit.Ready || !victim.Render.IsEffectVisible()) return;
            foreach(var current in reactions) if(current.troop==victim) return;
            if(unit.Owner!=this && (!blocker || unit.Owner!=null)) return;
            unit.Owner=this;
            var from=unit.transform.position+(counter?unit.offset:Vector3.zero);
            var hit=new TroopReaction(unit,victim,from,counter?-direction:direction,move.action,counter)
            {
                secondary=blocker
            };
            reactions.Add(hit);
        }

        internal void CommitHits()
        {
            if(finished) return;
            foreach(var hit in reactions)
            {
                var troop=hit.troop;
                if(troop==null || hit.Resolved) continue;
                bool alive=troop.IsAlive && troop.troops>0;
                hit.detached=!alive;
                if(alive && (!hit.actor || hit.actor.Owner!=this || troop.Render?.MapUnit!=hit.actor)) continue;
                int after=alive?hit.actor.Count:0;
                if(hit.counter && after>=hit.before) continue;
                var end=alive ? troop.cell?.Position ?? hit.actor.transform.position : hit.Start;
                hit.Resolve(hit.counter ? (move.projectile>=0?2:1) : move.action,end,after,collision);
            }
        }

        internal void PracticeHit(San11MapUnit unit, Vector3 end, int survivors, bool blocked, bool other)
        {
            if(!unit || !unit.sheet) return;
            var hit=new TroopReaction(unit,null,unit.transform.position,direction,move.action+reactions.Count)
            {
                secondary=other
            };
            hit.Resolve(move.action,end,survivors,blocked);
            reactions.Add(hit);
        }

        // Only post-commit reactions run here. Do not replay projectiles, cues or the attack.
        internal bool SettlementComplete(float elapsed, Camera camera)
        {
            if (!HasTail || elapsed >= TroopReaction.Duration) return true;
            if (camera) SampleHits(Hit + elapsed, camera);
            return false;
        }

        void SampleHits(float time, Camera camera)
        {
            foreach(var hit in reactions)
            {
                if(!hit.Resolved) continue;
                hit.elapsed=time-Hit;
                if(hit.detached)
                {
                    if(hit.elapsed>=0) hit.Draw(camera,time,true);
                    continue;
                }
                var unit=hit.actor;
                if(!unit || unit.Owner!=this) continue;
                if(hit.counter)
                {
                    if(hit.elapsed>=0) hit.Draw(camera,time,true);
                    continue;
                }
                unit.Reaction=hit.elapsed<0 ? null : hit;
                unit.offset=Vector3.zero;
                unit.motion=hit.elapsed>=0 && hit.elapsed<.53f ? unit.HitMotion : -1;
                unit.progress=Mathf.Clamp01(hit.elapsed/.53f);
            }
        }

        void ReleaseHits()
        {
            live.Remove(this);
            foreach(var hit in reactions)
            {
                hit.Release();
                if(hit.actor && hit.actor.Owner==this) hit.actor.ResetPose();
            }
            reactions.Clear();
        }
    }
}
