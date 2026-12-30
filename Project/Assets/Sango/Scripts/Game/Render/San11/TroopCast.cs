using System.Collections.Generic;
using Sango.Core;
using Sango.Core.San11;
using UnityEngine;

namespace Sango.Render
{
    // One visual playback per queued event. It never runs a combat callback, rolls a result or writes a cell.
    internal sealed partial class TroopCast
    {
        internal const float Hit = 1.2f;
        internal const float Launch = .2f;
        float soundTime = -1;
        int attackChannel = -1;
        readonly struct Target
        {
            internal readonly Vector3 position;
            internal readonly San11MapUnit actor;
            internal readonly bool building;
            internal readonly int hitEffect;
            public Target(Vector3 p,San11MapUnit unit,bool wall,int effect)
            {
                position=p;
                actor=unit;
                building=wall;
                hitEffect=effect;
            }
        }

        readonly List<Target> targets = new List<Target>(7);
        readonly San11TroopLibrary.Move move;
        readonly San11TroopLibrary bank;
        readonly San11MapUnit source;
        readonly Vector3 start, aim, direction;
        readonly Quaternion heading;
        readonly bool crit, assist, specialHit;
        // Workshop models own their pose. Native defenders, effects and sound
        // still follow the same cast clock when there is no bound source.
        internal bool CustomSource { get; }
        readonly int customLayer, volleySize;
        readonly San11MapUnit launcher;
        int Layer => CustomSource ? customLayer : source.gameObject.layer;
        bool InFog(Vector3 point) => (CustomSource || source.Terrain) && !FogIntel.IsWorldPosVisible(point);
        internal int Projectile => move.projectile == 5 && targets.Count > 1 ? (move.water ? 7 : 6) : move.projectile;
        internal int ShotCount => Projectile < 0 ? 0 : Projectile >= 5 ? targets.Count :
            CustomSource ? volleySize : source.Count;
        internal int TargetCount => targets.Count;
        internal int TargetEffect(int index) => targets[index].hitEffect;
        readonly float scale;
        // The render queue plays one event at a time. Both batches are flushed within Sample.
        static TroopBatch alpha, add;
        readonly EffectOverrides edits = new();
        Camera drawCamera;

        internal static float StrikeFraction(int strike, int action) => strike switch
        {
            41 or 51 or 80 => 0, 40 => action == 19 ? .95f : .9f, 37 => .1f,
            38 => .85f, 39 or 56 => .95f, 57 => .75f, _ => .5f
        };

        internal TroopCast(San11MapUnit unit,San11TroopLibrary.Move spec,Vector3 end,bool critical,bool assisted,bool hit82=false)
            : this(unit.library,spec,unit.transform.position,end,unit.WorldScale,unit.transform.forward)
        {
            source=unit;
            crit=critical;
            assist=assisted;
            specialHit=hit82;
            unit.Owner=this;
        }

        internal TroopCast(San11TroopLibrary library, San11TroopLibrary.Move spec, Vector3 origin,
            Vector3 end, float worldScale, int troops, int layer)
            : this(library,spec,origin,end,worldScale,Vector3.forward)
        {
            CustomSource=true;
            crit=true;
            customLayer=layer;
            if (move.projectile is >= 0 and < 5)
            {
                // Read stock bow, tower and ship firing positions without binding
                // the prefab or changing its strength, transform or owner.
                var template=bank.Unit(move.action switch { 18 => 13, 26 => 8, _ => 4 });
                if (template && template.CanBind())
                {
                    launcher=template;
                    volleySize=template.CountAt(troops);
                }
            }
        }

        TroopCast(San11TroopLibrary library, San11TroopLibrary.Move spec, Vector3 origin,
            Vector3 end, float worldScale, Vector3 forward)
        {
            bank=library;
            move=spec;
            scale=worldScale;
            start=origin;
            aim=end;
            var axis=end-start;
            axis.y=0;
            direction=axis.sqrMagnitude>.001f ? axis.normalized : forward;
            heading=Quaternion.LookRotation(direction);
        }

        // 5AFEC4 -> 5646D9 -> 566082. In the base data only the camp,
        // outpost and fort supply this aura. Snapshot before any displacement.
        internal static int HitEffect(int projectile,bool critical,bool assisted,Troop target,bool force82=false)
        {
            if (critical) return 44;
            if (force82 || (projectile>=5 && target?.buildingImproveMap?.ContainsKey(
                nameof(Sango.Core.Action.BuildingImproveTroopDefence))==true)) return 82;
            if (assisted) return 45;
            return projectile<0 ? 36 : -1;
        }

        internal void TargetAt(Vector3 point,San11MapUnit victim,bool wall,Troop troop=null)
        {
            // 57094E..570968 / 570DAA..570DC4: empty hexes still receive
            // shots, but only a unit gets a 565FF0 hit and the associated SE.
            // The editor supplies actors without troops; custom models do the reverse.
            int effect = wall || (troop == null && !victim) ? -1 :
                HitEffect(move.projectile,crit,assist,troop,specialHit);
            if (victim && victim!=source) victim.Owner=this;
            targets.Add(new Target(point,victim,wall,effect));
        }

        internal static TroopCast Begin(SkillInstance skill,Cell primary,List<Cell> cells,bool critical)
        {
            var caster=skill.master;
            var unit=caster?.Render?.MapUnit;
            if (primary==null || skill.Id<1 || skill.Id>21) return null;
            string style=skill.skill.visualType;
            if (style!="Melee" && style!="Range" && style!="CyclonSkill") return null;
            bool detached = !unit || !unit.Ready;
            if (detached && (!critical || skill.skill.kind != 2 || skill.Id < 3 ||
                caster?.cell == null || caster.Render == null)) return null;
            var library = detached ? Loader.ObjectLoader.LoadObject<San11TroopLibrary>(San11TroopLibrary.Path) : unit.library;
            if (!library || !library.quad || (critical && (!library.Effect(78) || !library.Effect(44)))) return null;
            var spec=library.Resolve(skill.Id,detached ? skill.Id>=19 : unit.IsShip,primary.troop==null && primary.building!=null);
            if (spec==null || (uint)spec.formation>=8 || (uint)spec.motion>4 ||
                !library.alpha || !library.additive || !library.alpha.shader || !library.additive.shader ||
                !library.alpha.shader.isSupported || !library.additive.shader.isSupported ||
                !library.alpha.mainTexture || !library.additive.mainTexture ||
                (spec.strike>=0 && !library.Effect(spec.strike)) ||
                (spec.projectile>=0 && !library.Effect(spec.projectile>=5 ? 72 : 52+spec.projectile))) return null;
            TroopCast cast;
            if (detached)
            {
                float grid=Scenario.Cur?.Map?.GridSize ?? 20f;
                var shell=caster.Render?.GetTransform();
                cast=new TroopCast(library,spec,caster.cell.Position,primary.Position,
                    grid>0 ? grid/20f : 1f,caster.troops,shell ? shell.gameObject.layer : 0);
            }
            else cast=new TroopCast(unit,spec,primary.Position,critical,skill.assistAttackFlag);
            foreach(var cell in cells)
            {
                if (cell==null) continue;
                var target=cell.troop;
                if (target!=null && (!target.IsAlive || !skill.canDamageTroop ||
                    !(caster.IsEnemy(target) || skill.canDamageTeam || skill.forceDamageTeam))) continue;
                if (target==null && cell.building==null && spec.projectile<0) continue;
                cast.TargetAt(cell.Position,target?.Render?.MapUnit,target==null && cell.building!=null,target);
            }
            if (cast.targets.Count==0) cast.TargetAt(primary.Position,null,primary.building!=null);
            live.Add(cast);
            return cast;
        }

        internal void Finish()
        {
            if(finished) return;
            finished=true;
            ReleaseHits();
            edits.Dispose();
            San11Sound.Stop(AttackSound(move.action, assist), ref attackChannel);
            if (source && source.Owner==this) source.ResetPose();
            foreach (var target in targets)
                if (target.actor && target.actor.Owner==this) target.actor.ResetPose();
        }

        static float Ease(float v) => Mathf.SmoothStep(0,1,v);

        // The renderer and audio share the same compressed attack clock (5625D0 / 847778).
        internal static float StrikeTime(int action) => Hit * (action switch {
            6=>1.2f/1.4f, 7=>1.4f/1.6f, 8=>1.2f/1.25f, 9=>1.6f/1.75f,
            10=>1.5f/2.1f, 11=>1.5f/2.4f, 15=>2/2.2f, 16=>2/2.25f, 17=>2/2.1f,
            20=>1.7f/1.9f, 21 or 28=>.2f, _=>1
        });

        // 566580 and 567090 -> 565DB0. 566620 uses 565F60 for ranged assists.
        internal static int AttackSound(int action, bool assisted) => action switch
        {
            1 or 22 or 24 => assisted ? 89 : 47,
            2 when assisted => 89,
            _ => -1
        };

        // 561010 / 561450. A volley shares one cue per phase, regardless of soldier count.
        internal static (int launch, int impact) ProjectileSounds(int shot) => shot switch
        {
            0 or 2 or 3 => (51,68),
            1 => (52,68),
            5 => (55,83),
            6 => (86,113),
            7 => (86,83),
            9 or 10 or 11 => (107 + shot - 9,106), // 56121A..561237 / 561564
            _ => (-1,-1)
        };

        // Called only by the live render event. Editor scrubbing and per-camera
        // sampling cannot start sounds. A skipped event has no delayed work left.
        internal void AdvanceSound(float time, int actionSound, bool schemeAttack = false)
        {
            if (finished || time <= soundTime || (!CustomSource && (!source || source.Owner != this))) return;
            float previous = soundTime;
            soundTime = time;
            if (!schemeAttack && previous < 0 && time < Hit)
                attackChannel = San11Sound.PlayOriginal(AttackSound(move.action, assist), 1);
            var (launch, impact) = ProjectileSounds(Projectile);
            if (previous < Launch && time >= Launch) San11Sound.Play(launch);
            float strike = StrikeTime(move.action);
            if (previous < strike && time >= strike)
            {
                if (move.action is 22 or 24) San11Sound.Play(70);
                // Default melee sound 82 is the ordinary hit (effect 36), below.
                if (actionSound > 0 && !(move.skill == 1 && actionSound == 82))
                    GameMedia.Instance.PlaySfx(actionSound);
            }
            if (previous >= Hit || time < Hit) return;
            San11Sound.Stop(AttackSound(move.action, assist), ref attackChannel);
            bool heardImpact = false, heardMelee = false, heardCritical = false;
            foreach (var target in targets)
            {
                if (InFog(target.position)) continue;
                if (!heardImpact) San11Sound.Play(impact);
                heardImpact = true;
                // 565FF0 selects the sound together with each target's effect.
                // Distinct reactions may coexist in a volley, repeated cues are suppressed.
                switch (target.hitEffect)
                {
                    case 44 when !heardCritical: San11Sound.Play(103); heardCritical = true; break;
                    case 45: San11Sound.Play(112); break;
                    case 82: San11Sound.Play(93); break;
                    case 36 when !heardMelee && (move.skill != 1 || actionSound == 82):
                        GameMedia.Instance.PlaySfx(82);
                        heardMelee = true;
                        break;
                    case -1 when move.action == 3: San11Sound.Play(115); break;
                }
            }
        }

        // Launch and landing tangents are independent. Hermite interpolation preserves
        // actual terrain heights at both ends, including an archer on a slope.
        internal static Vector3 Flight(Vector3 from,Vector3 to,float rise,float drop,float t)
        {
            var pos=Vector3.LerpUnclamped(from,to,t);
            pos.y+=t*(1-t)*(rise*(1-t)+drop*t);
            return pos;
        }

        // 562B10 / 566D70 / 566E20: 27 (form up), 42 (hold), 28 (rush), 6 (regroup).
        // Scale the whole sequence to the map's hit time, including the 0.20/0.25 s rush.
        float SampleCharge(float time, float release, Vector3 end)
        {
            float clock = release / 2f;
            float form = Mathf.InverseLerp(.6f * clock, 1.3f * clock, time);
            float recover = Mathf.Clamp01((time - Hit) / (.5f * clock));
            var ready = start - direction * (7.5f * scale); // 56B860
            var contact = Vector3.Lerp(start, aim, move.advance); // 56B9F0
            source.blend = form * (1 - recover);
            source.yaw = 0;
            if (time < release)
            {
                source.motion = form <= 0 ? -1 : form < 1 ? 1 : 0;
                source.progress = form;
                source.offset = Vector3.Lerp(start, ready, form) - end;
                return 1;
            }
            if (time < Hit)
            {
                // 56D1A0 increases speed by 20% per step. Normalize the accumulated
                // distance on a 60 Hz clock so a skipped frame never changes contact.
                float ticks = (time - release) * 60;
                float total = (Hit - release) * 60;
                float rush = (Mathf.Pow(1.2f, ticks) - 1) / (Mathf.Pow(1.2f, total) - 1);
                source.motion = 1;
                source.progress = ticks / total;
                source.offset = Vector3.Lerp(ready, contact, rush) - end;
                return 1;
            }
            // Keep the momentum through the enemy. The actual committed cell also
            // handles blocked pushes and breakthroughs with no available landing.
            float remaining = (1 - recover) * (1 - recover);
            source.motion = recover < 1 ? 1 : -1;
            source.progress = recover;
            source.offset = (contact - end) * remaining;
            return remaining;
        }

        void SampleAttack(float time, Vector3 end)
        {
            float before=Ease((time-.12f)/.93f);
            float after=1-Ease((time-Hit)/.92f);
            float weight=before*after;
            float travel=weight*move.advance;
            if (move.action is 17 or 27)
                travel=(move.advance*Ease((time-.52f)/.68f)-.18f*Mathf.Sin(Mathf.PI*Mathf.Clamp01(time/.74f)))*after;
            if (source.IsShip && travel>0)
            {
                float gap=Vector3.Distance(aim,start);
                travel=Mathf.Min(travel,Mathf.Max(0,1-11*scale/Mathf.Max(.01f,gap)));
            }
            source.offset=Vector3.Lerp(start+(aim-start)*travel,end,1-after)-end;
            source.blend=weight;
            float turn=Ease((time-.53f)/1.02f);
            source.yaw=move.action==11 ? 360*turn : move.action==10 ? (turn-.5f)*120*weight : 0;
            source.motion=time>1.9f ? -1 : move.motion;
            source.progress=Mathf.Clamp01((time-.12f)/1.6f);
        }

        internal void Sample(float time, Camera camera, bool deferReaction = false)
        {
            if (finished || !camera) return;
            SampleHits(time,camera);
            float strikeTime=StrikeTime(move.action);
            float elapsed=time-Hit;
            float remaining=1-Ease(elapsed/.68f);
            if (!CustomSource)
            {
                if (!source || source.Owner!=this) return;
                var end=source.transform.parent ? source.transform.parent.position : source.transform.position;
                if (!source.sheet && !source.transform.parent) end-=source.offset;
                source.formation=move.formation;
                if (move.action is 15 or 16)
                    remaining=SampleCharge(time,strikeTime,end);
                else SampleAttack(time,end);
            }
            foreach(var target in targets)
            {
                var unit=target.actor;
                if (!unit || unit==source || unit.Owner!=this || unit.Reaction!=null) continue;
                // A live tactic will play the actual soldier reaction after settlement.
                // Machines and ships use the simple hit animation below.
                if (elapsed<0 || (deferReaction && unit.sheet))
                {
                    unit.offset=Vector3.zero;
                    unit.motion=-1;
                    unit.progress=0;
                    continue;
                }
                var targetEnd=unit.transform.parent ? unit.transform.parent.position : unit.transform.position;
                if (!unit.sheet && !unit.transform.parent) targetEnd-=unit.offset;
                var back=target.position-targetEnd;
                float recoil=back.sqrMagnitude<.1f ? Mathf.Sin(Mathf.PI*Mathf.Clamp01(elapsed/.5f))*1.9f*scale : 0;
                var outward=target.position-start;
                outward.y=0;
                unit.offset=back*remaining+outward.normalized*recoil;
                unit.motion=elapsed<.53f ? unit.HitMotion : -1;
                unit.progress=Mathf.Clamp01(elapsed/.53f);
            }

            SampleEffects(time, camera, strikeTime);
        }

        void SampleEffects(float time, Camera camera, float strikeTime)
        {
            drawCamera=camera;
            float elapsed=time-Hit;
            alpha ??= new TroopBatch(512);
            add ??= new TroopBatch(512);
            var rotation=camera.transform.rotation;
            if (move.skill>2) Fx(crit?78:46,start,time,rotation,Quaternion.identity);
            // Keep the map event's existing hit deadline. Preserve each strike's
            // lead relative to its reaction (5625D0 / 847778).
            if (move.action is 22 or 24 or 27)
            {
                Fx(43,start,time-strikeTime*(move.action==27?.6f:.5f),rotation,heading);
                Fx(43,Vector3.Lerp(start,aim,move.advance),time-strikeTime,rotation,heading);
            }
            int strike=Projectile>=6 ? 80 : move.strike;
            if (strike>=0)
            {
                float fraction=StrikeFraction(strike,move.action);
                Fx(strike,Vector3.Lerp(start,aim,fraction),time-strikeTime,rotation,heading);
            }
            if (move.projectile>=0) Shots(time,rotation);
            foreach(var target in targets)
            {
                if (target.building)
                {
                    if (move.action==3)
                        Fx(36,Vector3.Lerp(start,target.position,.55f),elapsed,rotation,Quaternion.identity);
                }
                else if (target.hitEffect>=0)
                    Fx(target.hitEffect,target.position,elapsed,rotation,Quaternion.identity);
            }
            Flush(camera);
        }

        internal void PreviewEffect(int id,float time,Camera camera)
        {
            drawCamera=camera;
            alpha ??= new TroopBatch(512);
            add ??= new TroopBatch(512);
            Fx(id,Vector3.zero,time,camera.transform.rotation,heading);
            Flush(camera);
        }

        void Flush(Camera camera)
        {
            alpha.Flush(bank.quad,bank.alpha,camera,Layer);
            add.Flush(bank.quad,bank.additive,camera,Layer);
        }

        void Fx(int id,Vector3 pos,float age,Quaternion camera,Quaternion basis)
        {
            var fx=bank.Effect(id);
            if (!fx || age<0 || InFog(pos)) return;
            var edit=edits.Get(id);
            if (edit!=null)
            {
                edit.Draw(age,pos,basis,camera,scale,null,default,null,drawCamera,Layer);
                return;
            }
            if (age>=fx.duration) return;
            fx.Append(alpha,add,pos,basis,camera,age,scale,bank.regions);
        }

        // Separate deterministic stream per shooter. Seeking an editor preview
        // produces the same trajectories without consuming any gameplay RNG.
        static float Next(ref uint seed)
        {
            seed=unchecked(seed*1664525u+1013904223u);
            return (seed>>8)*(1f/16777216f);
        }

        Vector3 Scatter(Vector3 center,ref uint seed)
        {
            float x=20*Next(ref seed)-10, z=20*Next(ref seed)-10;
            return center+scale*new Vector3(x,5*Next(ref seed),z);
        }

        void Shots(float time,Quaternion camera)
        {
            if (targets.Count==0 || time<Launch) return;
            int shot=Projectile;
            bool stone=shot>=5, ship=move.water;
            var emitter=CustomSource ? launcher : source;
            if (!stone && !emitter) return;
            bool soldiers=!stone && emitter.sheet, tower=!ship && !soldiers;
            int count=ShotCount;
            float h=stone ? ship ? 10 : 18 : ship ? 7 : tower ? 11 : 1;
            for (int i=0;i<count;i++)
            {
                uint seed=unchecked((uint)(i+1)*2654435761u);
                float delay=0;
                if (!stone)
                {
                    if (!soldiers) delay=(i%10+1)*.04f;
                    else
                    {
                        uint clock=seed;
                        while (delay<.4f && clock%10!=0) { Next(ref clock); delay+=1/60f; }
                    }
                }
                float age=time-Launch-delay;
                if (age<0) continue;
                var center=targets[stone ? i : (int)(Next(ref seed)*targets.Count)].position;
                if (InFog(center)) continue;
                var origin=start;
                if (soldiers)
                    origin=CustomSource ? start+emitter.Position(i,Vector3.zero,direction,move.formation,1)*scale :
                        emitter.Position(i,start,direction,move.formation,1);
                if (ship && !stone) origin+=direction*(scale*(8*Next(ref seed)-4));
                origin+=Vector3.up*(scale*h);
                var target=!stone || ship ? Scatter(center,ref seed) : center;
                if (!soldiers && !stone)
                {
                    var to=target-origin;
                    to.y=0;
                    origin+=to.normalized*Mathf.Min(17.5f*scale,to.magnitude*.95f);
                }
                float rise=scale*(stone || soldiers ? 20+25*Next(ref seed) :
                    tower ? 5+10*Next(ref seed) : 12.5f+15*Next(ref seed));
                float drop=scale*(20+25*Next(ref seed));
                int rounds=shot==6 ? 1+(int)(Next(ref seed)*3) : 1;
                for (int j=0;j<rounds;j++)
                {
                    if (j>0) target=Scatter(center,ref seed);
                    float duration=stone ? 1+.15f*j : soldiers ? 1 : 1+.1f*Next(ref seed);
                    float t=Mathf.Min(1,age/duration);
                    var pos=Flight(origin,target,rise,drop,t);
                    var velocity=pos-Flight(origin,target,rise,drop,t-.001f);
                    var basis=velocity.sqrMagnitude>1e-10f ? Quaternion.LookRotation(velocity) : heading;
                    if (age<duration) Fx(stone?72:52+shot,pos,age,camera,basis);
                    // 561450: arrow impacts retain the last tangent. Rocks use a
                    // position only. The area burst belongs to the central shot.
                    else if (!stone)
                    {
                        if (Next(ref seed)<1f/3) Fx(67,target,age-duration,camera,basis);
                    }
                    else if (shot!=6 || (j==0 && (center-aim).sqrMagnitude<.1f))
                        Fx(shot==6?88:65,target,age-duration,camera,Quaternion.identity);
                }
            }
        }
    }
}
