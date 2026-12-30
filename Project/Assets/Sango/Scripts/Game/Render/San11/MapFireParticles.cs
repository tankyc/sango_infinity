using System;
using System.Collections.Generic;
using UnityEngine;
using Sample = Sango.Render.San11TroopEffect.Sample;
using FireData = Sango.Core.San11.Data;

namespace Sango.Render
{
    // LINK 138, effect013.efdx. The map owns a single root per cell (59FEA0).
    // Play whole particle paths, so a new emission never cuts off an older one.
    internal sealed class MapFireParticles
    {
        internal readonly struct Particle
        {
            internal readonly ushort Index, Age;
            internal readonly byte Group;
            internal Particle(int index, int age, int group)
            {
                Index = (ushort)index;
                Age = (ushort)age;
                Group = (byte)group;
            }
        }

        // Rows are in the packet's original draw order. 0/6 are the two
        // continuous flames, 1 sparks, 2 smoke, 3 ground glow. 4/5/7 are
        // ignition only. 2 also has two separate initial puffs.
        readonly List<Particle>[][] rows = new List<Particle>[8][];
        readonly List<Particle>[] initial = new List<Particle>[360];
        readonly TextAsset frames;
        internal readonly int TrackCount;
        internal readonly int MaxAge;
        // The measured uninterrupted runs between first and next matching
        // emissions. The packet's last frame contains 23 live particles.
        const int Regular = 240, Sparks = 285;

        internal MapFireParticles(SchemeEffects.Clip clip)
        {
            frames = clip.frames;
            var source = frames.GetData<Sample>();
            var asset = Resources.Load<TextAsset>("San11Schemes/FireTracks");
            FireData.Check(asset && asset.GetData<ushort>().Length == 8 + source.Length-1, "缺少火焰轨迹表");
            var ids = asset.GetData<ushort>();
            var header = frames.GetData<uint>();
            FireData.Check(ids[0] == 0x4653 && ids[1] == 0x3154 && header[6] == 0x9F9D6BDDu &&
                (ids[2] | ((uint)ids[3] << 16)) == header[6] &&
                ids[4] == source.Length - 1 && ids[5] == 0 && ids[6] == 106 && ids[7] == 0,
                "火焰轨迹表与采样不匹配");
            TrackCount = ids[6];
            var start = new int[TrackCount+1];
            var last = new int[TrackCount+1];
            var group = new int[TrackCount+1];
            Array.Fill(last, -1);
            for (int i = 0; i < rows.Length; i++)
                rows[i] = new List<Particle>[i == 1 ? Sparks : Regular];
            // Index once at load. No per-cell search, sorting or frame copies.
            for (int i = 1; i < source.Length; i++)
            {
                int key = ids[7+i], track = key & 255, g = key >> 8;
                int tick = source[i].tick;
                FireData.Check(g < 8 && track > 0 && track <= TrackCount && tick < initial.Length, "火焰轨迹编号");
                if (last[track] < 0)
                {
                    start[track] = tick;
                    group[track] = g;
                }
                else FireData.Check(last[track]+1 == tick && group[track] == g, "火焰轨迹不连续");
                last[track] = tick;
                int birth = start[track], age = tick-birth;
                var p = new Particle(i,age,g);
                if (g is 4 or 5 or 7 || g == 2 && birth < 30)
                    (initial[tick] ??= new List<Particle>(4)).Add(p);
                else
                {
                    int period = rows[g].Length;
                    if (birth >= First(g)+period) continue;
                    FireData.Check(tick < initial.Length-1 && age < period, "火焰轨迹末帧被截断");
                    (rows[g][tick % period] ??= new List<Particle>(6)).Add(p);
                }
                MaxAge = Math.Max(MaxAge,age);
            }
            for (int t = 1; t <= TrackCount; t++)
                FireData.Check(last[t] >= 0, "火焰轨迹缺失");
            // After wrapping, new births still precede the previous generation.
            foreach (var row in rows)
                foreach (var list in row) list?.Sort((a,b) => a.Age.CompareTo(b.Age));
        }

        static int First(int group) => group switch { 1 => 12, 2 => 30, 3 => 60, _ => 19 };

        // Shift each cell by complete emission intervals. A particle keeps the
        // same trajectory for its whole life, even during culling or fast-forward.
        static int Phase(int group, uint seed) => group switch
        {
            0 => (int)(seed % 12)*20,
            1 => (int)((seed >> 4) % 285),
            2 => (int)((seed >> 13) % 8)*30,
            3 => (int)((seed >> 16) % 4)*60,
            6 => (int)((seed >> 18) % 12)*20,
            _ => 0
        };

        internal int SampleFrame(int tick, uint seed, int stop, Span<Particle> output)
        {
            if (tick < 0 || tick - MaxAge > stop) return 0;
            var flashes = tick < initial.Length ? initial[tick] : null;
            int count = 0;
            for (int g = 0; g < rows.Length; g++)
            {
                // 59FF56 -> 413470, 45C0D3. Only parent-bound flames stop
                // immediately. Free particles finish, with no further births.
                if (tick >= stop && g is 0 or 6) continue;
                int first = First(g);
                if (tick >= first && g is 0 or 1 or 2 or 3 or 6)
                {
                    var row = rows[g];
                    var list = row[(tick % row.Length + Phase(g,seed)) % row.Length];
                    if (list != null)
                        foreach (var p in list)
                        {
                            int birth = tick-p.Age;
                            // Smoke is already emitted at zero opacity one
                            // tick before its first visible sample.
                            if (birth >= first && birth - (g == 2 ? 1 : 0) < stop) output[count++] = p;
                        }
                }
                if (flashes != null)
                    foreach (var p in flashes)
                        if (p.Group == g && tick-p.Age < stop) output[count++] = p;
            }
            return count;
        }

        internal void Draw(int tick, uint seed, int stop, Vector3 point, float scale,
            Camera camera, TroopBatch alpha, TroopBatch add, Vector4[] regions)
        {
            Span<Particle> active = stackalloc Particle[48];
            int count = SampleFrame(tick,seed,stop,active);
            var data = frames.GetData<Sample>();
            var rotation = camera.transform.rotation;
            var forward = rotation * Vector3.forward;
            for (int i = 0; i < count; i++)
                San11TroopEffect.AppendSample(data[active[i].Index],alpha,add,point,Quaternion.identity,
                    rotation,forward,scale,regions);
        }
    }
}
