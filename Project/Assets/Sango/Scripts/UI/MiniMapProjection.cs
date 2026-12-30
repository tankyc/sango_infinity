using Sango.Render;
using UnityEngine;

namespace Sango.UI
{
    /// <summary>所有局部坐标以一格为单位。格中心由 HexWorld 求得，平移时保留格内小数。</summary>
    public readonly struct MiniMapProjection
    {
        public readonly Vector2 Size, Center;
        public readonly Quaternion Rotation;
        public readonly float Scale, Grid, Crop;

        public MiniMapProjection(Vector2 size, float grid, Vector3 focus, float yaw, float diameter, float cells, float crop)
        {
            Size = size;
            Grid = Mathf.Max(.001f, grid);
            Center = Local(focus, Size, Grid);
            Rotation = Quaternion.Euler(0, 0, yaw - MapCamera.NorthYaw);
            Scale = diameter / Mathf.Max(1, cells);
            Crop = Mathf.Clamp(crop, 0, Mathf.Max(0, (Mathf.Min(size.x,size.y)-1)*.5f));
        }

        public static float FullMapRange(Vector2 size, float crop, float maxNodeRadius = 0f, float margin = 6f)
        {
            float safeCrop = Mathf.Clamp(crop, 0, Mathf.Max(0, (Mathf.Min(size.x, size.y) - 1) * .5f));
            float w = Mathf.Max(1f, size.x - 2f * safeCrop);
            float h = Mathf.Max(1f, size.y - 2f * safeCrop);
            float baseRange = Mathf.Max(w, h);
            if (maxNodeRadius <= 0f) return baseRange;
            float diagonal = Mathf.Sqrt(w * w + h * h);
            return Mathf.Clamp(Mathf.Max(baseRange, 2f * (maxNodeRadius + margin)), baseRange, diagonal);
        }

        public static Vector2 Local(Vector3 world, Vector2 size, float grid)
            => new Vector2(world.z / grid - size.x * .5f, size.y * .5f - world.x / grid);

        public Vector2 Project(Vector3 world)
            => Rotation * ((Local(world, Size, Grid) - Center) * Scale);

        public bool TryWorld(Vector2 point, float radius, out Vector3 world)
        {
            Vector2 p = Center + (Vector2)(Quaternion.Inverse(Rotation) * point) / Scale;
            world = new Vector3((Size.y * .5f - p.y) * Grid, 0, (p.x + Size.x * .5f) * Grid);
            return point.sqrMagnitude <= radius * radius &&
                world.x >= Crop * Grid && world.x < (Size.y - Crop) * Grid &&
                world.z >= Crop * Grid && world.z < (Size.x - Crop) * Grid;
        }
    }
}
