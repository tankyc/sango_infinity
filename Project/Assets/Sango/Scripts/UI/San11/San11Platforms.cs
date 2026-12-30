using UnityEngine;

namespace Sango.Core.San11
{
    // 51AA70 / 51C2C0: movement between levels is separate from destruction
    // of the outer ledge (137 -> 139) and the remaining pillar (138 -> 140).
    internal sealed class San11Platforms
    {
        readonly Motion[,] clips;
        readonly float[] descent = {-1,-1}, ledge = {-1,-1};
        readonly int[] descentEffect = new int[2];
        int loser = -1;
        float elapsed = -1, lead;
        float CollapseTime => elapsed - lead;
        public float ReactionTime => Mathf.Max(0,elapsed);
        // Give the large fragments of FCVD 1399/1400 time to clear the stage.
        public bool Framing => loser >= 0 && CollapseTime < 1.65f;

        public San11Platforms(Motion[,] clips) => this.clips = clips;

        public static Vector3 Origin(int side,float height) => new Vector3(side==0 ? -400 : 400,height,0);

        public void Move(int side,int level)
        {
            descent[side] = 0;
            descentEffect[side] = 0;
            if (level == 3) BreakLedge(side);
            else ledge[side] = -1;
        }

        public void BreakLedge(int side)
        {
            if (ledge[side] < 0) ledge[side] = 0;
        }

        public void Fall(int side,bool pursue)
        {
            if (loser >= 0) return;
            loser = side;
            // Use the 700 ms hold in 51C6B0 to separate the pursuit strike
            // from the destruction cue in Infinity's continuous result shot.
            lead = pursue ? .7f : 0;
        }

        public void Advance(float dt,float settledTime,San11Camera camera,San11Bursts effects,bool angry)
        {
            for (int side=0;side<2;side++)
            {
                if (ledge[side] >= 0) ledge[side] += dt;
                if (descent[side] < 0) continue;
                // 518C10 / 51D0F0: slots 8 and 17 follow their own platform.
                // 518040 stops them when the move ends.
                // Both participants' anger flags have been delivered by the first draw.
                if (descentEffect[side] == 0) descentEffect[side] = angry ? 240 : 226;
                bool moving = camera.DropRemaining(side) > 0;
                descent[side] = moving ? descent[side]+dt : -1;
                effects.TrackPlatform(side,moving ? descentEffect[side] : 0,
                    Origin(side,camera.Height[side]),descent[side]);
            }
            if (loser < 0 || settledTime < 0) return;
            float before = elapsed;
            elapsed = Mathf.Max(0,elapsed) + settledTime;
            if (before >= lead) return;
            var origin = Origin(loser,camera.Height[loser]);
            // 51AF60: only outcome 1 adds slots 16 and 2. The collapse itself
            // uses slot 14 or 18, once at the settled height (never on mercy).
            if (before < 0 && lead > 0)
            {
                var forward = loser==0 ? Vector3.right : Vector3.left;
                var actor = origin + forward * Mathf.Lerp(100,0,-origin.y/600);
                effects.Spawn(238,actor,Quaternion.identity,elapsed);
                effects.Spawn(220,actor+forward*40+Vector3.up*30,Quaternion.identity,elapsed);
            }
            if (elapsed >= lead)
                effects.Spawn(angry ? 241 : 232,origin,Quaternion.identity,CollapseTime);
        }

        public float FallDistance(int side)
        {
            if (side != loser) return 0;
            float t = Mathf.Max(0,CollapseTime-.7f);
            return 2200*t*t;
        }

        public void Sample(int side,Skeleton pose)
        {
            bool broken = side == loser && CollapseTime >= 0;
            float time = broken ? CollapseTime : ledge[side];
            int part = time < 0 ? 4 : broken ? 1 : 0;
            float frame = Mathf.Max(0,time)*60;
            if (frame >= clips[side,part].Frames)
            {
                part += 2;
                frame = 0;
            }
            pose.Sample(clips[side,part],frame);
        }
    }
}
