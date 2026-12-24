using System;
using System.IO;
using UnityEngine;

#if UNITY_EDITOR
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Assembly-CSharp-Editor")]
#endif

namespace Sango.Core.San11
{
    // LINK v1 (46E1A0 / 46E140). Never map the entire Content archive on mobile.
    internal sealed class San11Archive : IDisposable
    {
        readonly BinaryReader reader;
        readonly uint[] offsets, lengths;

        public San11Archive(string path)
        {
            reader = new BinaryReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read));
            try
            {
                Data.Check(reader.ReadUInt32() == 0x4B4E494C, "LINK");
                uint count = reader.ReadUInt32();
                long end = 16 + 8L * count;
                long length = reader.BaseStream.Length;
                Data.Check(reader.ReadUInt32() == 1 && count > 0 && count <= 65536 &&
                           end <= length, "LINK header");
                reader.ReadUInt32();
                offsets = new uint[count];
                lengths = new uint[count];
                for (int i = 0; i < count; i++)
                {
                    offsets[i] = reader.ReadUInt32();
                    lengths[i] = reader.ReadUInt32();
                    Data.Check(lengths[i] == 0 || (offsets[i] >= end &&
                               (long)offsets[i] + lengths[i] <= length), "LINK range");
                }
            }
            catch { Dispose(); throw; }
        }

        public Data Read(int id, string magic)
        {
            // Only character, horse, texture and clip entries are used by this view.
            Data.Check((uint)id < offsets.Length && lengths[id] >= magic.Length &&
                       lengths[id] <= 8 * 1024 * 1024, "LINK entry");
            reader.BaseStream.Position = offsets[id];
            var bytes = reader.ReadBytes((int)lengths[id]);
            Data.Check(bytes.Length == lengths[id], "LINK truncated");
            for (int i = 0; i < magic.Length; ++i)
                if (bytes[i] != magic[i]) throw new InvalidDataException($"LINK {id} expected {magic}");
            return new Data(bytes);
        }

        public void Dispose() => reader.Dispose();
    }

    internal readonly struct Data
    {
        readonly byte[] bytes;
        public Data(byte[] bytes) => this.bytes = bytes;
        public int Length => bytes.Length;
        // Same entry tag as Tools/San11Troops/Baker.cpp. An overridden KSEF
        // must run its own definitions, even if its size has not changed.
        internal uint EntryTag()
        {
            uint tag = 2166136261u;
            foreach (byte b in bytes) tag = unchecked((tag ^ b) * 16777619u);
            return tag;
        }
        public static void Check(bool valid, string field)
        {
            if (!valid) throw new InvalidDataException("San11 " + field);
        }

        public void Range(int offset, int size, int count = 1)
        {
            Check(offset >= 0 && count >= 0 && offset + (long)size * count <= Length, "entry range");
        }

        public byte Byte(int p) { Range(p, 1); return bytes[p]; }
        public int U16(int p) { Range(p, 2); return bytes[p] | bytes[p + 1] << 8; }

        public int Int(int p)
        {
            Range(p, 4);
            int value = BitConverter.ToInt32(bytes, p);
            Check(value >= 0, "unsigned offset");
            return value;
        }

        public float Float(int p)
        {
            Range(p, 4);
            float f = BitConverter.ToSingle(bytes, p);
            Check(!float.IsNaN(f) && !float.IsInfinity(f), "non-finite value");
            return f;
        }

        public Vector3 Vec(int p) => new Vector3(Float(p), Float(p + 4), Float(p + 8));

        public Matrix4x4 Matrix(int p)
        {
            // Source uses row vectors. Unity's linear index traverses columns.
            Matrix4x4 m = default;
            for (int i = 0; i < 16; i++) m[i] = Float(p + 4 * i);
            return m;
        }

        public void Picture(int layer,out int width,out int height,out int start,out int depth)
        {
            int count = Int(12), cursor = 16;
            Check(Int(8) == Length && count > 0 && count <= 33 &&
                (layer == -1 ? count == 1 : (uint)layer < count), "WFTX");
            int image = 0;
            for (int i = 0; i < count; i++)
            {
                if (i == layer || layer == -1) image = cursor;
                int w = U16(cursor), h = U16(cursor + 2), bits = Int(cursor + 4);
                Check(w > 0 && h > 0 && (bits == 24 || bits == 32), "WFTX dimensions");
                cursor = checked(cursor + 8 + w * h * (bits / 8));
            }
            Check(cursor == Length, "WFTX payload");
            width = U16(image);
            height = U16(image + 2);
            depth = Int(image + 4);
            start = image + 8;
        }

        public Color32[] Pixels(out int width, out int height, int layer, bool thumbnail=false)
        {
            Picture(layer,out width,out height,out int start,out int depth);
            if (thumbnail && (width>196 || height>80))
            {
                int w=width,h=height;
                float scale=Mathf.Min(196f/w,80f/h);
                width=Mathf.Max(1,Mathf.RoundToInt(w*scale));
                height=Mathf.Max(1,Mathf.RoundToInt(h*scale));
                var sample=new Color32[width*height];
                for (int y=0;y<height;y++)
                for (int x=0;x<width;x++)
                {
                    int row=(2*y+1)*h/(2*height),col=(2*x+1)*w/(2*width);
                    int p=start+(row*w+col)*(depth/8);
                    sample[y*width+x]=new Color32(bytes[p+2],bytes[p+1],bytes[p],depth==32 ? bytes[p+3] : (byte)255);
                }
                return sample;
            }
            var colors = new Color32[width * height];
            for (int i = 0, p = start; i < colors.Length; i++, p += depth / 8)
                colors[i] = new Color32(bytes[p + 2], bytes[p + 1], bytes[p], depth == 32 ? bytes[p + 3] : (byte)255);
            return colors;
        }
    }
}
