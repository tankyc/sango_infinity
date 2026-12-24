using System;
using IO = System.IO;
using Sango.Render;
using Edit = Sango.Tools.UndoRedo.TerrainEditCommand.EditType;

namespace Sango.Tools.UndoRedo
{
    // Dense imports can touch every vertex. A single byte per vertex swaps in place
    // for undo and redo, avoiding a dictionary entry for every pixel of the image.
    internal sealed class VertexBitmap : IUndoableCommand, IHistoryCost
    {
        readonly MapRender map;
        readonly Edit type;
        readonly int width, height;
        byte[] values;
        public long HistoryBytes => values?.LongLength ?? 0;
        public string Description => type == Edit.Height ? "导入高度" : type == Edit.Water ? "导入水域" : "导入图层";

        internal VertexBitmap(MapRender map, string path, Edit type)
        {
            this.map = map;
            this.type = type;
            using var stream = IO.File.OpenRead(path);
            using var reader = new IO.BinaryReader(stream);
            if (reader.ReadUInt16() != 0x4D42) throw new IO.InvalidDataException("请选择 BMP 位图");
            stream.Position = 10;
            uint offset = reader.ReadUInt32();
            uint header = reader.ReadUInt32();
            int w = reader.ReadInt32(), h = reader.ReadInt32();
            int planes = reader.ReadUInt16(), bits = reader.ReadUInt16();
            int compression = reader.ReadInt32();
            if (header < 40 || offset < 14L + header || planes != 1 || w < 1 || h == 0 ||
                bits != 24 && bits != 32 || compression != 0)
                throw new IO.InvalidDataException("仅支持未压缩的 24 或 32 位 BMP");
            long stride = ((long)w * (bits / 8) + 3) & ~3L;
            long rows = Math.Abs((long)h);
            if (offset > stream.Length || (stream.Length - offset) / stride < rows)
                throw new IO.InvalidDataException("BMP 像素数据不完整");
            // As in the original importer, clip larger images to the top-left corner.
            width = Math.Min(w, map.mapData.vertex_x_max);
            height = (int)Math.Min(rows, map.mapData.vertex_y_max);
            int channels = bits / 8;
            var line = new byte[checked(width * channels)];
            values = new byte[checked(width * height)];
            for (int y = 0; y < height; y++)
            {
                stream.Position = offset + (h < 0 ? y : rows - 1 - y) * stride;
                int count = 0;
                while (count < line.Length)
                {
                    int n = stream.Read(line, count, line.Length - count);
                    if (n == 0) throw new IO.EndOfStreamException();
                    count += n;
                }
                for (int x = 0; x < width; x++)
                {
                    int p = x * channels;
                    if (type != Edit.Texture) values[y * width + x] = (byte)(255 - line[p]);
                    else
                    {
                        if (!MapData.TryLayerIndex(line[p+2], line[p+1], line[p], out byte index))
                            throw new IO.InvalidDataException($"图层颜色无法识别，像素 ({x}, {y})");
                        if (map.mapLayer?.layerDatas != null && index >= map.mapLayer.layerDatas.Length)
                            throw new IO.InvalidDataException($"请先配置图层 {index + 1}");
                        values[y * width + x] = index;
                    }
                }
            }
        }

        public void Execute()
        {
            var vertices = map.mapData.vertexDatas;
            for (int x = 0; x < width; x++)
            {
                var column = vertices[x];
                for (int y = 0; y < height; y++)
                {
                    ref byte field = ref TerrainEditCommand.Value(ref column[y], type);
                    int offset = y * width + x;
                    byte previous = field;
                    field = values[offset];
                    values[offset] = previous;
                }
            }
            map.mapTerrain?.Rebuild();
            if (type == Edit.Water) map.mapModels?.effects?.RefreshAnchors();
        }

        public void Undo() => Execute();
        public void Redo() => Execute();
        public void Destroy() => values = null;
    }
}
