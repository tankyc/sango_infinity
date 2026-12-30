using System;
using UnityEngine;

namespace Sango.Render
{
    public sealed class San11SoldierSheet : ScriptableObject
    {
        [Serializable]
        public struct Key
        {
            public float end;
            public Vector4 uv;
            public Vector2 center, size;
        }

        [Serializable]
        public struct Track
        {
            public Key[] keys;
            public float Duration => keys[keys.Length - 1].end;
        }

        public int entry;
        public Material material;
        public Track[] tracks;
        public float pixelSize = .1f;
        public float cycle;

        // 402AD0 uses end times (a key boundary belongs to the next frame).
        public Key Frame(int motion, int facing, float time)
            => Frame(motion, facing, time, out _);

        internal Key Frame(int motion, int facing, float time, out int index)
        {
            var track = tracks[6 * motion + facing];
            if (track.keys == null || track.keys.Length == 0) track = tracks[facing];
            var keys = track.keys;
            if (motion == 1 && time > track.Duration)
            {
                time %= track.Duration;
                if (time == 0) time = track.Duration;
            }
            index = 0;
            while (index + 1 < keys.Length && time >= keys[index].end) ++index;
            return keys[index];
        }

        // AIMG 2200..2204: front, front-right, back-right, back, back-left, front-left.
        // The view ray points FROM the formation TO the viewer. Ignore camera pitch.
        public static int Facing(Vector3 forward, Vector3 toCamera)
        {
            forward.y = toCamera.y = 0;
            float angle = Mathf.Atan2(Vector3.Cross(forward,toCamera).y,
                Vector3.Dot(forward,toCamera)) * Mathf.Rad2Deg;
            float degrees = Mathf.Abs(angle);
            // At an exact side view choose the front-facing pair symmetrically.
            if (degrees < 30) return 0;
            if (degrees >= 150) return 3;
            if (degrees <= 90) return angle > 0 ? 1 : 5;
            return angle > 0 ? 2 : 4;
        }

        internal static int Facing(Vector3 forward, Vector3 center, Camera camera)
        {
            var view = camera.transform;
            Vector3 toCamera = camera.orthographic ? -view.forward : view.position - center;
            if (toCamera.x*toCamera.x + toCamera.z*toCamera.z < 1e-8f)
                toCamera = -view.up;
            return Facing(forward,toCamera);
        }
    }
}
