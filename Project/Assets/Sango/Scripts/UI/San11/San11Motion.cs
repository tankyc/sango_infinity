using System;
using UnityEngine;
using static Sango.Core.San11.Data;

namespace Sango.Core.San11
{
    internal struct Joint
    {
        public Vector3 Position;
        public Quaternion Rotation;

        public static Joint Mix(Joint a, Joint b, float t) => new Joint
        {
            Position = Vector3.Lerp(a.Position, b.Position, t),
            Rotation = Quaternion.Slerp(a.Rotation, b.Rotation, t)
        };
    }

    internal sealed class Skeleton
    {
        readonly int[] parents;
        readonly Joint[] rest, local;
        public readonly Matrix4x4[] World;

        public Skeleton(Data mesh, int count)
        {
            Check(mesh.Int(8) == mesh.Length && mesh.Int(56) == count, "WKMD skeleton");
            int matrices = mesh.Int(52), bones = mesh.Int(60);
            mesh.Range(matrices, 64, mesh.Int(48));
            mesh.Range(bones, 40, count);
            parents = new int[count];
            rest = new Joint[count];
            local = new Joint[count];
            World = new Matrix4x4[count];
            for (int i = 0; i < count; ++i)
            {
                int p = bones + 40 * i, index = mesh.U16(p), parent = mesh.U16(p + 2);
                Check(index < mesh.Int(48) && (parent == 65535 || parent < i), "WKMD hierarchy");
                parents[i] = parent == 65535 ? -1 : parent;
                Matrix4x4 m = mesh.Matrix(matrices + index * 64);
                rest[i] = new Joint { Position = m.GetColumn(3), Rotation = m.rotation };
            }
        }

        public Joint[] CapturePose() => (Joint[])local.Clone();

        public void Sample(Motion idle, float frame, Motion action = null, float progress = 0,
                           float blend = 0, FaceMotion face = null, float speech = 0, bool inPlace = false,
                           Joint[] transitionFrom = null)
        {
            Array.Copy(rest, local, rest.Length);
            idle?.Apply(local, frame % idle.Frames, 1);
            // FCVD 1719 moves the saddle and the whole horse forward by 569 units.
            // World-space charge travel already includes this displacement.
            if (inPlace) local[1].Position.z = 0;
            action?.Apply(local, progress * (action.Frames - 1), transitionFrom != null ? 1 : blend);
            if (transitionFrom != null && blend < 1)
                for (int i = 0; i < local.Length; i++)
                    local[i] = Joint.Mix(transitionFrom[i], local[i], blend);
            face?.Apply(local, speech);
            for (int i = 0; i < local.Length; ++i)
            {
                Matrix4x4 m = Matrix4x4.TRS(local[i].Position, local[i].Rotation, Vector3.one);
                World[i] = parents[i] < 0 ? m : World[parents[i]] * m;
            }
        }
    }

    // FCVD0022, 443A30 / 44C0C0. Segment coefficients use absolute frame time.
    internal sealed class Motion
    {
        struct Segment
        {
            public int End;
            public Vector3 Coefficients;
        }

        readonly Segment[][] curves;
        public readonly int Frames;

        public Motion(Data data, int bones, bool camera = false)
        {
            Frames = data.U16(12);
            int count = data.U16(14);
            Check(Frames > 1 && count > 0 && (camera ? count == 8 || count == 10 : count <= bones * 7), "FCVD header");
            curves = new Segment[camera ? 8 : bones * 7][];
            int total = 0;
            for (int i = 0; i < count; i++)
            {
                int p = checked(16 * data.Int(16 + i * 4));
                data.Range(p, 16);
                int blocks = data.Int(p), segments = data.Int(p + 8);
                data.Range(p, 16, blocks);
                int type = data.Byte(p + 5), bone = data.U16(p + 6);
                if (camera && i >= 8 && type == 38) continue;
                Check(data.Byte(p + 4) == 3 && segments > 0 && segments < blocks && bone < bones
                    && (camera ? type == 9 + i : (type >= 6 && type <= 8) || (type >= 34 && type <= 37)), "FCVD curve");
                int channel = camera ? i : bone * 7 + (type <= 8 ? type - 6 : type - 31);
                total += segments;
                Check(curves[channel] == null && total <= data.Length / 16, "FCVD duplicate");
                var list = curves[channel] = new Segment[segments];
                int last = -1;
                for (int j = 0; j < segments; ++j)
                {
                    p += 16;
                    int end = data.U16(p + 2);
                    Check(data.U16(p) == 4 && last < end && end < Frames, "FCVD segment");
                    list[j] = new Segment { End = end, Coefficients = data.Vec(p + 4) };
                    last = end;
                }
                Check(last == Frames - 1, "FCVD duration");
            }
            if (camera) return;
            for (int i = 0; i < curves.Length; i++)
                if (i % 7 != 0 && i % 7 != 3)
                    Check((curves[i] == null) == (curves[i - 1] == null), "FCVD channels");
        }

        internal float Value(int channel, float frame)
        {
            var list = curves[channel];
            int lo = 0, hi = list.Length - 1;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (frame > list[mid].End) lo = mid + 1;
                else hi = mid;
            }
            var c = list[lo].Coefficients;
            double t = frame;
            return (float)(c.x + (c.y + c.z * t) * t);
        }

        public void Apply(Joint[] pose, float frame, float blend)
        {
            frame = Mathf.Clamp(frame, 0, Frames - 1);
            for (int i = 0; i < pose.Length; i++)
            {
                int p = i * 7;
                Joint joint = pose[i];
                if (curves[p] != null)
                    joint.Position = new Vector3(Value(p, frame), Value(p + 1, frame), Value(p + 2, frame));
                if (curves[p + 3] != null)
                    joint.Rotation = new Quaternion(Value(p + 3, frame), Value(p + 4, frame),
                                                    Value(p + 5, frame), Value(p + 6, frame)).normalized;
                pose[i] = blend >= 1 ? joint : Joint.Mix(pose[i], joint, blend);
            }
        }
    }

    // TOD2 facial joints 39..56 run independently of the body. PAC has three
    // variable-length programs for the eyebrows, mouth and eyes (414890 / 414B20).
    internal sealed class FaceMotion
    {
        readonly Joint[,] poses = new Joint[114, 18];
        readonly int[] masks = new int[114];
        static readonly int[] Neutral = { 0, 55, 100, 114 };
        readonly Data program;
        readonly int frames;

        public FaceMotion(Data data, Data pac)
        {
            Check(data.Int(8) * 16L == data.Length && data.U16(28) == 114, "TOD2");
            for (int i = 0; i < 114; i++)
            {
                int p = checked(data.Int(32 + 4 * i) * 16);
                data.Range(p, 16);
                int blocks = data.Int(p), count = data.Int(p + 4);
                data.Range(p, 16, blocks);
                Check(blocks >= 1 && count <= (blocks - 1) / 2 && count <= 57 && data.Int(p + 8) == i, "TOD2 frame");
                p += 16;
                for (int j = 0; j < count; j++, p += 32)
                {
                    int b = data.U16(p + 12) - 39;
                    Check(b < 18 && data.U16(p + 14) == 0x0D02, "TOD2 joint");
                    if (b < 0) continue;
                    masks[i] |= 1 << b;
                    poses[i, b] = new Joint
                    {
                        Position = data.Vec(p),
                        Rotation = new Quaternion(data.Float(p + 16), data.Float(p + 20),
                                                  data.Float(p + 24), data.Float(p + 28)).normalized
                    };
                }
            }

            program = pac;
            frames = pac.Int(12);
            int cursor = 32;
            for (int g = 0; g < 3; g++)
            {
                int count = pac.U16(16 + g * 2), time = 0;
                Check(count >= 2, "PAC keys");
                for (int i = 0; i < count; i++, cursor += 3)
                {
                    int key = pac.Byte(cursor), steps = pac.Byte(cursor + 2);
                    Check(key >= Neutral[g] && key < Neutral[g + 1] && steps > 0 &&
                        masks[key] == masks[Neutral[g]], "PAC pose");
                    if (i > 0) time += steps;
                }
                Check(time + 1 == frames, "PAC duration");
            }
        }

        public void Apply(Joint[] local, float speech)
        {
            int cursor = 32;
            for (int g = 0; g < 3; g++)
            {
                int from = Neutral[g], to = from;
                float t = 0;
                if (speech > 0)
                {
                    int count = program.U16(16 + g * 2);
                    float time = speech * 30 % (frames - 1);
                    from = program.Byte(cursor);
                    for (int j = 1; j < count; j++)
                    {
                        int p = cursor + j * 3;
                        to = program.Byte(p);
                        int steps = program.Byte(p + 2);
                        if (time <= steps) { t = time / steps; break; }
                        time -= steps;
                        from = to;
                    }
                    cursor += count * 3;
                }
                for (int b = 0; b < 18; b++)
                    if ((masks[from] & (1 << b)) != 0)
                        local[b + 39] = Joint.Mix(poses[from, b], poses[to, b], t);
            }
        }
    }
}
