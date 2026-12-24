using System.IO;
using UnityEngine;

namespace Sango.Render
{
    // 地图同名 .sky 文件，前 104 字节保留 DIST0002，后接按 x * 200 + y 排列的区域号。
    internal sealed class San11Sky
    {
        internal const int DistanceBytes = 104, Size = 200, LayerCount = 8;
        internal const int FileSize = DistanceBytes + Size * Size;
        internal const int NoTarget = 16;
        const int SourceMapSize = 1024;
        // MapRender.SeasonNames 的顺序为秋、春、夏、冬。原版 74E9E4 是春、夏、秋、冬。
        internal static readonly int[] SeasonEntries = { 4794, 4796, 4797, 4798 };

        readonly byte[] bytes;
        readonly double worldToSourceVertex;
        internal int CellSize { get; }
        internal int Revision { get; private set; }
        int savedRevision;
        internal bool Dirty => Revision != savedRevision;
        internal void MarkSaved() => savedRevision = Revision;
        double elapsedMs;
        internal int Current { get; private set; }
        internal int Target { get; private set; } = NoTarget;

        // 4042EC 先将毫秒整数乘以单精度常量，再向零截断至 8 位。
        internal float Blend => Target == NoTarget ? 0f : (int)((int)elapsedMs * (double)0.255f) / 255f;

        internal static string Locate(string mapFile)
        {
            if (string.IsNullOrEmpty(mapFile)) return null;
            string sibling = System.IO.Path.ChangeExtension(mapFile, ".sky");
            return File.Exists(sibling) ? sibling : null;
        }

        static int ScaleOf(MapRender map, int scale)
        {
            if (map.mapWidth < SourceMapSize || map.mapWidth != map.mapHeight ||
                map.mapWidth % SourceMapSize != 0 || map.mapData?.quadSize != 5 || map.mapGrid?.gridSize != 20 ||
                scale < 1 || scale > int.MaxValue / map.mapWidth)
                throw new InvalidDataException("DIST0002 远景需要按原图等比放大的地图，顶点间距 5，地格尺寸 20");
            return map.mapWidth / SourceMapSize * scale;
        }

        internal static San11Sky Read(string file, MapRender map, int scale = 1)
        {
            int factor = ScaleOf(map, scale);
            using var stream = System.IO.File.OpenRead(file);
            if (stream.Length != FileSize) throw new InvalidDataException("远景文件长度错误");
            using var reader = new BinaryReader(stream);
            return new San11Sky(reader.ReadBytes(FileSize), factor);
        }

        // DIST0002 只有一个固定的 200 × 200 源区域表。保留原始索引和方向表，
        // 放大倍率由配对的 .bin 尺寸决定，重复导出也不需要重采样分区。
        internal static bool WriteScaled(MapRender map, int scale, string outputSkyFile)
        {
            string source = Locate(map.FileName);
            var view = map.mapSkyBox?.SkyTable;
            if (view == null || !view.Dirty && source != null)
            {
                if (source == null) return false;
                view = Read(source, map, scale);
            }
            else if (view.CellSize != ScaleOf(map, 1) * 20 || scale < 1 || scale > int.MaxValue / map.mapWidth)
                throw new InvalidDataException("天空分区与当前地图尺寸不匹配");
            System.IO.File.WriteAllBytes(outputSkyFile, view.bytes);
            return true;
        }

        internal San11Sky(byte[] data) : this(data, 1) { }

        San11Sky(byte[] data, int scale)
        {
            if (data.Length != FileSize || System.Text.Encoding.ASCII.GetString(data, 0, 8) != "DIST0002")
                throw new InvalidDataException("远景文件长度或版本错误");
            for (int i = 40; i < DistanceBytes; i++)
                if (data[i] >= LayerCount) throw new InvalidDataException("远景贴图编号越界");
            for (int i = DistanceBytes; i < FileSize; i++)
                if (data[i] >= NoTarget) throw new InvalidDataException("远景区域编号越界");
            bytes = data;
            // Keep the original single-precision 0.2 coefficient at 1×.
            worldToSourceVertex = (double)0.2f / scale;
            CellSize = 20 * scale;
        }

        // 403680 从原版 +X 画到 +Z，403E70 按 Y 轴逐次转 90 度。
        // Unity 地图把原版 (X,Z) 放到 (Z,X)，所以顺时针四片对应源表 0、3、2、1。
        internal int Layer(int region, int sector) => bytes[40 + region * 4 + ((4 - sector) & 3)];

        // 561930 / 5A107D。这里按顶点截断，不能换成最近六边形或向下取整。
        internal int IndexAt(Vector3 focus)
        {
            // 先还原源顶点，再扣除原图边界和奇数列偏移。不能用放大后的列号判断奇偶。
            int x = ((int)(focus.z * worldToSourceVertex) - 112) / 4;
            int y = ((int)(focus.x * worldToSourceVertex) - 112 - 2 * (x & 1)) / 4;
            return (uint)x < Size && (uint)y < Size ? Size * x + y : -1;
        }

        internal int RegionAt(Vector3 focus)
        {
            int index = IndexAt(focus);
            return index >= 0 ? Region(index) : -1;
        }

        internal byte Region(int index) => bytes[DistanceBytes + index];

        internal void SetRegion(int index, int region)
        {
            if ((uint)index >= Size * Size || (uint)region >= NoTarget)
                throw new System.ArgumentOutOfRangeException();
            if (Region(index) == region) return;
            bytes[DistanceBytes + index] = (byte)region;
            Revision++;
        }

        // 404520 初始化区域 0。403AD0 过渡期间锁定目标，完成后下一帧再接受新目标。
        // 5A1099..5A10D9 越界时跳过整个推进，包括正在进行的计时。
        internal void Advance(Vector3 focus, float seconds)
        {
            int region = RegionAt(focus);
            if (region < 0) return;
            if (Target == NoTarget)
            {
                if (region == Current) return;
                Target = region;
                elapsedMs = 0;
            }

            elapsedMs += seconds * 1000.0;
            if (elapsedMs >= 1000)
            {
                Current = Target;
                Target = NoTarget;
            }
        }
    }
}
