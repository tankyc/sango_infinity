using System.Runtime.InteropServices;
using UnityEngine;

namespace Sango.Render
{
    public sealed class San11TroopEffect : MonoBehaviour
    {
        // The first 76 bytes are a header. All subsequent records are captured
        // before native view culling. Frame offsets include that header.
        [StructLayout(LayoutKind.Sequential, Pack=4)]
        internal struct Sample
        {
            public byte type, blend;
            public ushort tick;
            public int image;
            public uint tint;
            public float width, height, angle;
            public Vector4 uv;
            public Vector3 position, right, up;
        }

        public int number;
        public TextAsset frames;
        public int[] starts;
        public float duration;

        internal void Append(TroopBatch alpha, TroopBatch add, Vector3 pos, Quaternion heading,
            Quaternion camera, float age, float scale, Vector4[] regions)
        {
            if (!frames || age < 0 || age >= duration) return;
            AppendFrame(frames, starts, (int)(age*60), alpha, add, pos, heading, camera, scale, regions);
        }

        internal static void AppendFrame(TextAsset frames, int[] starts, int tick,
            TroopBatch alpha, TroopBatch add, Vector3 pos, Quaternion heading,
            Quaternion camera, float scale, Vector4[] regions)
        {
            if ((uint)tick >= starts.Length - 1) return;
            var data = frames.GetData<Sample>();
            var forward = camera * Vector3.forward;
            for (int i=starts[tick]; i<starts[tick+1]; ++i)
                AppendSample(data[i], alpha, add, pos, heading, camera, forward, scale, regions);
        }

        internal static void AppendSample(in Sample s, TroopBatch alpha, TroopBatch add, Vector3 pos,
            Quaternion heading, Quaternion camera, Vector3 forward, float scale, Vector4[] regions)
        {
            Vector3 x,y;
            if (s.type < 2)
            {
                var face = s.type == 0 ? camera : camera * Quaternion.AngleAxis(
                    s.angle * Mathf.Rad2Deg, Vector3.forward);
                x = face * Vector3.right;
                y = face * Vector3.up;
            }
            else
            {
                y = heading * s.up;
                // 442480 keeps the local vertical axis, including the
                // original basis when it is parallel to the view vector.
                x = s.type == 3 ? Vector3.Cross(y,forward).normalized : Vector3.zero;
                if (x == Vector3.zero) x = heading * s.right;
            }
            var center = pos + heading * (s.position * scale);
            var matrix = Matrix4x4.identity;
            matrix.SetColumn(0,x * (s.width*scale));
            matrix.SetColumn(1,y * (s.height*scale));
            matrix.SetColumn(2,Vector3.Cross(x,y));
            matrix.SetColumn(3,new Vector4(center.x,center.y,center.z,1));
            var r = regions[s.image];
            var uv = new Vector4(r.x+s.uv.x*r.z,r.y+s.uv.y*r.w,r.x+s.uv.z*r.z,r.y+s.uv.w*r.w);
            uint c = s.tint;
            var tint = new Color32((byte)(c>>16),(byte)(c>>8),(byte)c,(byte)(c>>24));
            (s.blend == 1 ? add : alpha).Put(matrix,uv,tint);
        }
    }
}
