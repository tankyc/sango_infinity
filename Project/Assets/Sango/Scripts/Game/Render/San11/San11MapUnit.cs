using Sango.Core;
using UnityEngine;

namespace Sango.Render
{
    public sealed class San11MapUnit : MonoBehaviour
    {
        public int troopType;
        public string replaces;
        public San11SoldierSheet sheet;
        public AnimationClip[] clips;
        public San11TroopLibrary library;
        public float scale = 1;
        public bool IsShip => troopType >= 8 && troopType <= 10;
        // Visual capacity only. Large sprites can use a wider interval between ranks.
        public int maxFigures;
        public float rankSpacing = 1;
        int strengthCount = 68;
        int LimitFigures(int count) => maxFigures>0 ? Mathf.CeilToInt(count*Mathf.Min(maxFigures,76)/76f) : count;
        public int Count => LimitFigures(strengthCount);
        public bool Moving { get; set; }
        public bool Terrain { get; set; }
        public float WorldScale { get; set; } = 1;
        internal TroopCast Owner;
        internal TroopReaction Reaction;
        internal float SoldierPhase(int index) => phases[index];
        internal int formation, motion = -1;
        internal float blend, progress, yaw;
        internal Vector3 offset;
        internal float flash = 1;
        internal Color team = Color.white;
        readonly Vector3[] locations = new Vector3[76];
        readonly float[] phases = new float[76];
        System.Random dustRandom;
        readonly System.Collections.Generic.List<(Vector3 point,float birth)> dust = new();
        static TroopBatch dustBatch;
        // Marching units share the same editable dust textures. The last unit
        // releases them when its final puff ends or the map closes.
        static readonly Sango.Core.San11.EffectOverrides dustEdits = new();
        static int dustUsers;
        bool usingDust;
        void ReleaseDust()
        {
            if (!usingDust) return;
            usingDust=false;
            if (--dustUsers==0) dustEdits.Dispose();
        }
        float lastDustTime;
        bool marching;
        internal int DustCount => dust.Count;
        internal bool HasDust => !IsShip && library && library.alpha && library.Effect(42);
        bool seeded;
        TroopBatch batch;
        Vector3 lastCenter, lastForward;
        int lastCount, lastFormation;
        float lastBlend;
        bool placed;
        SkinnedMeshRenderer skin;
        Transform hull;
        MaterialPropertyBlock modelBlock;
        float lastFlash;
        Vector3 lastOffset;
        int lastSlot = -1;
        float lastFrame = -1;

        public bool Ready => library && library.quad && library.formations?.Length == 8 &&
            (sheet ? sheet.material && sheet.material.shader && sheet.material.shader.isSupported && sheet.tracks?.Length == 66 :
                clips?.Length == 8 && clips[0] && clips[1] && clips[2] && clips[3] && clips[4]);

        // WKMD uses a shared palette for a whole batch. Unity keeps the first N
        // influences per vertex on lower quality levels, so move each index with its weight.
        internal static BoneWeight SkinWeight(Vector4 v,Vector4 w)
        {
            for(int i=1;i<4;i++)
                for(int j=i;j>0 && w[j]>w[j-1];--j)
                {
                    (w[j-1],w[j])=(w[j],w[j-1]);
                    (v[j-1],v[j])=(v[j],v[j-1]);
                }
            return new BoneWeight{
                boneIndex0=(int)v.x,boneIndex1=(int)v.y,boneIndex2=(int)v.z,boneIndex3=(int)v.w,
                weight0=w.x,weight1=w.y,weight2=w.z,weight3=w.w
            };
        }

        internal bool CanBind()
        {
            if (!Ready) return false;
            foreach (var row in library.formations)
                if (row?.positions?.Length != 76) return false;
            if (!sheet)
            {
                var model = GetComponent<SkinnedMeshRenderer>();
                return model && model.sharedMesh && model.sharedMaterial && model.sharedMaterial.shader &&
                    model.sharedMaterial.shader.isSupported && model.sharedMaterial.mainTexture;
            }
            for (int i = 0; i < 12; ++i)
                if (sheet.tracks[i].keys == null || sheet.tracks[i].keys.Length == 0) return false;
            return sheet.cycle > 0 && sheet.material.mainTexture;
        }

        // 56A720 gives each infantry/cavalry slot an independent initial
        // time. Keep it across camera turns and visibility changes. The seed
        // belongs to the troop, never to the pool slot or the combat RNG.
        internal void SeedSoldiers(int troopId)
        {
            dustRandom = new System.Random(unchecked(troopId * 7919 + troopType * 173 + 1));
            dust.Clear();
            marching = false;
            if (!sheet) return;
            var random = new System.Random(unchecked(troopId * 7919 + troopType * 173));
            for (int i = 0; i < phases.Length; i++) phases[i] = (float)random.NextDouble();
            seeded = true;
        }

        internal San11SoldierSheet.Key SoldierFrame(int soldier, int facing, float elapsed)
        {
            if (!seeded) SeedSoldiers(0);
            float phase = phases[soldier];
            if (motion < 0)
            {
                // 568E40 chooses motion 1 on ordinary terrain, even at rest.
                // 5681A0 wraps the FCVD clock, 402AD0 wraps the shorter UV track.
                float cycle = sheet.cycle > 0 ? sheet.cycle : sheet.tracks[6 + facing].Duration;
                float age = elapsed + phase * cycle;
                if (age > cycle) age %= cycle;
                return sheet.Frame(1, facing, age);
            }
            var track = sheet.tracks[motion*6 + facing];
            if (track.keys == null || track.keys.Length == 0)
                return sheet.Frame(1, facing, elapsed + phase * sheet.cycle);
            // Finite actions may start late but must still finish by the
            // event boundary. Do not wrap the last pose back into an attack.
            float delay = phase * (motion == HitMotion ? .22f : .17f);
            float ageInAction = Mathf.Clamp01((progress - delay) / (1 - delay));
            return sheet.Frame(motion, facing, track.Duration * ageInAction);
        }

        static int RankCount(float fraction) =>
            Mathf.Clamp(Mathf.CeilToInt(Mathf.Clamp01(fraction) * 76), 1, 76);

        public void SetStrength(float fraction) => strengthCount=RankCount(fraction);

        internal int CountAt(int strength) => strength<=0 ? 0 :
            LimitFigures(RankCount(Model.TroopModel.Strength(strength)));

        // AIMG 4 is a fall, 5 recoils and recovers. Skeletons use clip 4 for hits.
        internal int HitMotion => sheet ? 5 : 4;

        // Workshop action IDs are stable in saved timelines. Only some sheets include a bow track.
        internal int StageMotion(int action) => action switch
        {
            0 => -1,
            1 => 1,
            2 => 2,
            3 => HitMotion,
            4 => !sheet || sheet.tracks[3*6].keys?.Length > 0 ? 3 : 2,
            _ => -1
        };

        internal void ResetPose()
        {
            Owner = null;
            Reaction = null;
            if (!sheet && transform.parent) transform.localPosition = Vector3.zero;
            lastOffset = default;
            offset = default;
            blend = progress = yaw = 0;
            formation = 0;
            motion = -1;
        }

        void OnDisable()
        {
            ReleaseDust();
            ResetPose();
            placed = Moving = false;
            marching = false;
            dust.Clear();
            flash = 1;
        }

        void LateUpdate()
        {
            if (Application.isPlaying && Camera.main) Draw(Camera.main, Time.time);
        }

        // 56A870 and 568920 emit Fx42 on land. Infantry and cavalry roll
        // on their own FCVD wraps. Siege engines roll once per simulation step.
        void DrawDust(Camera camera,float elapsed)
        {
            if (!Moving && dust.Count==0) { marching=false; ReleaseDust(); return; }
            if (!HasDust) { ReleaseDust(); return; }
            var fx = library.Effect(42);
            if (elapsed<lastDustTime) { dust.Clear(); marching=false; }
            if (Moving && marching && elapsed>lastDustTime && elapsed-lastDustTime<=fx.duration)
            {
                if (dustRandom==null) SeedSoldiers(0);
                if (sheet)
                {
                    float cycle=sheet.cycle;
                    for (int i=0; i<Count; ++i)
                    {
                        float phase=phases[i]*cycle;
                        if (Mathf.FloorToInt((elapsed+phase)/cycle)==Mathf.FloorToInt((lastDustTime+phase)/cycle))
                            continue;
                        if (dustRandom.Next(troopType==5 ? 5 : 10)==0) dust.Add((locations[i],elapsed));
                    }
                }
                else
                {
                    int end=(int)(elapsed*60);
                    for (int tick=(int)(lastDustTime*60)+1;tick<=end;tick++)
                        if (dustRandom.Next(5)==0) dust.Add((transform.position,tick/60f));
                }
            }
            marching=Moving;
            lastDustTime=elapsed;
            if (dust.Count==0) return;
            if (!usingDust) { usingDust=true; ++dustUsers; }
            var edit=dustEdits.Get(42);
            float duration=edit?.Design.Duration ?? fx.duration;
            dustBatch ??= new TroopBatch(256);
            var rotation=camera.transform.rotation;
            for (int i=dust.Count-1;i>=0;--i)
            {
                var puff=dust[i];
                float age=elapsed-puff.birth;
                if (age>=duration) { dust.RemoveAt(i); continue; }
                if (Terrain && !FogIntel.IsWorldPosVisible(puff.point)) continue;
                if (edit!=null)
                {
                    edit.Draw(age,puff.point,transform.rotation,rotation,WorldScale,null,default,null,camera,gameObject.layer);
                    continue;
                }
                // Fx42 contains only camera-facing alpha records.
                fx.Append(dustBatch,dustBatch,puff.point,transform.rotation,rotation,age,WorldScale,library.regions);
            }
            dustBatch.Flush(library.quad,library.alpha,camera,gameObject.layer);
        }

        internal Vector3 Position(int i, Vector3 center, Vector3 forward, int layout, float weight)
        {
            var rest = library.formations[0].positions[i];
            if (troopType == 5) rest *= 1.12f;
            Vector2 p = Vector2.Lerp(rest, library.formations[layout].positions[i], weight);
            if (rankSpacing>0) p *= rankSpacing;
            return center + (forward * p.y + new Vector3(forward.z,0,-forward.x)*p.x) * WorldScale;
        }

        public void Draw(Camera camera, float elapsed)
        {
            if (!Ready || !camera) return;
            if (!sheet)
            {
                int slot = motion >= 0 ? motion : Moving ? 1 : 0;
                if (!skin) skin = GetComponentInChildren<SkinnedMeshRenderer>();
                if (lastFlash != flash && skin)
                {
                    modelBlock ??= new MaterialPropertyBlock();
                    modelBlock.SetVector("_Tint", new Vector4(flash,flash,flash,1));
                    skin.SetPropertyBlock(modelBlock);
                    lastFlash = flash;
                }
                if (offset != lastOffset || transform.localPosition != Vector3.zero)
                {
                    transform.position = transform.parent ? transform.parent.position + offset : transform.position + offset - lastOffset;
                    lastOffset = offset;
                }
                var clip = clips[slot];
                float age = motion >= 0 ? clip.length * progress : elapsed % clip.length;
                if (slot != lastSlot || age != lastFrame)
                {
                    clip.SampleAnimation(gameObject, age);
                    if (IsShip && (slot == 2 || slot == 3))
                    {
                        // FCVD 52/63 moves the hull by up to one full hex. The cast
                        // already supplies world travel and accounts for a blocked target.
                        if (!hull) hull = transform.Find("Bone0/Bone1/Bone2");
                        if (hull)
                        {
                            var local = hull.localPosition;
                            local.z = 0;
                            hull.localPosition = local;
                        }
                    }
                    lastSlot = slot;
                    lastFrame = age;
                }
                DrawDust(camera,elapsed);
                return;
            }

            if (Reaction!=null)
            {
                Reaction.Draw(camera,elapsed);
                placed=false;
                return;
            }
            batch ??= new TroopBatch(76);
            var fwd = Quaternion.AngleAxis(yaw,Vector3.up) * transform.forward;
            fwd.y = 0;
            fwd.Normalize();
            var center = transform.position + offset;
            bool changed = !placed || lastCenter != center || lastForward != fwd ||
                lastCount != Count || lastBlend != blend || lastFormation != formation;
            if (changed)
            {
                for (int i = 0; i < Count; ++i)
                {
                    var p = Position(i,center,fwd,formation,blend);
                    if (Terrain && OnMap(p) && MapRender.QueryHeight(p,out float y)) p.y = y;
                    locations[i] = p;
                }
                placed = true;
                lastCenter = center;
                lastCount = Count;
                lastBlend = blend;
                lastFormation = formation;
                lastForward = fwd;
            }
            int direction = San11SoldierSheet.Facing(fwd,center,camera);
            float pixel = sheet.pixelSize * scale * WorldScale;
            var rot = camera.transform.rotation;
            var tint = team * flash;
            tint.a = 1;
            for (int i = 0; i < Count; ++i)
            {
                var k = SoldierFrame(i,direction,elapsed);
                var pos = locations[i] + rot * new Vector3(k.center.x*pixel,k.center.y*pixel,0);
                var size = new Vector3(k.size.x*pixel,k.size.y*pixel,1);
                batch.Put(Matrix4x4.TRS(pos,rot,size),k.uv,tint);
            }
            batch.Flush(library.quad,sheet.material,camera,gameObject.layer);
            DrawDust(camera,elapsed);
        }

        // Raycast indexes the four enclosing terrain samples directly. An outer
        // rank can straddle the map edge even when its logical cell is valid.
        internal static bool OnMap(Vector3 p)
        {
            var data = MapRender.Instance?.mapData;
            var vertices = data?.vertexDatas;
            if (vertices == null || data.quadSize <= 0 || p.x < 0 || p.z < 0) return false;
            int x = (int)p.z / data.quadSize, y = (int)p.x / data.quadSize;
            return x+1 < vertices.Length && y+1 < vertices[x].Length && y+1 < vertices[x+1].Length;
        }
    }
}
