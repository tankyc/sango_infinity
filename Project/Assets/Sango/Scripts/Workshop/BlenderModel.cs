using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using Sango.Core.San11;
using UnityEngine;
using UnityEngine.Rendering;
using static Sango.Workshop.WorkshopData;

namespace Sango.Workshop
{
    // Self-contained Blender GLB 2.0. All offsets are checked against BOTH the view
    // and the binary chunk. No URI from an imported file is opened.
    internal sealed partial class BlenderModel : IDisposable
    {
        sealed class Node
        {
            internal string name;
            internal int parent = -1;
            internal Matrix4x4 rest, world;
            internal Vector3 position, scale, basePosition, baseScale;
            internal Quaternion rotation, baseRotation;
        }

        sealed class Part
        {
            internal Mesh mesh;
            internal int node;
            internal int[] joints;
            internal Matrix4x4[] inverse;
            internal Texture2D texture;
            internal Color color = Color.white;
        }

        sealed class Channel
        {
            internal int node;
            internal string path;
            internal bool step;
            internal float[] times;
            internal Vector4[] values;

            internal Vector4 At(float t)
            {
                int i = Array.BinarySearch(times, t);
                if (i >= 0) return values[i];
                i = ~i;
                if (i == 0) return values[0];
                if (i == times.Length || step) return values[i - 1];
                float f = Mathf.InverseLerp(times[i - 1], times[i], t);
                if (path != "rotation") return Vector4.Lerp(values[i - 1], values[i], f);
                var q = Quaternion.Slerp(Rotation(values[i - 1]), Rotation(values[i]), f);
                return new Vector4(q.x, q.y, q.z, q.w);
            }
        }

        sealed class Clip
        {
            internal float duration;
            internal List<Channel> channels = new();
        }

        readonly List<Part> parts = new();
        readonly List<Clip> clips = new();
        readonly List<int> order = new();
        readonly Matrix4x4[] palette = new Matrix4x4[128];
        readonly Dictionary<int, Texture2D> embedded = new();
        internal readonly List<string> Names = new();
        internal int Vertices { get; private set; }
        internal int Parts => parts.Count;
        internal float Duration(int index) => (uint)index < clips.Count && clips[index].duration > 0 ? clips[index].duration : 2f;
        Node[] nodes;
        Matrix4x4 normalize;
        JObject json;
        byte[] data;
        int start, limit, indices, keys;

        static Quaternion Rotation(Vector4 v) => new Quaternion(v.x, v.y, v.z, v.w).normalized;
        static float Finite(float f)
        {
            Require(Mathf.Abs(f) <= 1000000, "模型数值无效");
            return f;
        }
        static Vector4 V(JToken a, Vector4 fallback)
        {
            if (a == null) return fallback;
            Require(a is JArray && (a.Count() == 3 || a.Count() == 4), "模型向量无效");
            return new Vector4(Finite((float)a[0]), Finite((float)a[1]), Finite((float)a[2]), a.Count() == 3 ? 0 : Finite((float)a[3]));
        }

        static Matrix4x4 Matrix(Func<int, float> read)
        {
            var m = new Matrix4x4();
            for (int j = 0; j < 16; j++) m[j] = Finite(read(j));
            return m;
        }

        JToken Item(string table, int index)
        {
            var items = json[table] as JArray;
            Require(items != null && (uint)index < items.Count, $"GLB 索引无效 · {table}");
            return items[index];
        }

        (int pos, int size, int stride) View(int index)
        {
            var v = Item("bufferViews", index);
            int offset = (int?)v["byteOffset"] ?? 0, size = (int)v["byteLength"];
            Require((int)v["buffer"] == 0 && offset >= 0 && size > 0 && (long)offset + size <= limit, "GLB 数据段越界");
            return (start + offset, size, (int?)v["byteStride"] ?? 0);
        }

        readonly struct Stream
        {
            readonly byte[] data;
            readonly int pos, stride, size, type;
            internal readonly bool normalized;
            internal readonly int count;
            internal Stream(BlenderModel model, int index, string shape, int width, int max, params int[] formats)
            {
                var a = model.Item("accessors", index);
                type = (int)a["componentType"];
                count = (int)a["count"];
                normalized = (bool?)a["normalized"] ?? false;
                Require(!normalized || type == 5121 || type == 5123, "GLB 归一化格式无效");
                Require((string)a["type"] == shape && a["sparse"] == null && formats.Contains(type)
                    && count > 0 && count <= max, "GLB 顶点格式或数量不支持，请关闭压缩与稀疏访问器");
                var view = model.View((int)a["bufferView"]);
                size = type == 5121 ? 1 : type == 5123 ? 2 : 4;
                stride = view.stride == 0 ? width * size : view.stride;
                int offset = (int?)a["byteOffset"] ?? 0;
                Require(offset >= 0 && stride >= width * size && stride <= 252 &&
                    offset + (long)(count - 1) * stride + width * size <= view.size, "GLB 访问器越界");
                pos = view.pos + offset;
                data = model.data;
            }
            internal float Read(int i, int k)
            {
                int p = pos + i * stride + k * size;
                if (type == 5126) return Finite(BitConverter.ToSingle(data, p));
                if (type == 5125) return BitConverter.ToUInt32(data, p);
                if (type == 5123) return BitConverter.ToUInt16(data, p) / (normalized ? 65535f : 1);
                return data[p] / (normalized ? 255f : 1);
            }
            internal Vector3 Vec3(int i) => new(Read(i, 0), Read(i, 1), Read(i, 2));
            internal Vector4 Vec4(int i) => new(Read(i, 0), Read(i, 1), Read(i, 2), Read(i, 3));
        }

        internal BlenderModel(byte[] bytes, Texture2D external, Func<byte[], Texture2D> decode,
            bool forMap = false, bool staticMap = false)
        {
            data = bytes;
            int Int(int p) => BitConverter.ToInt32(data, p);
            try
            {
                Require(data.Length >= 36 && Int(0) == 0x46546C67 && Int(4) == 2 && Int(8) == data.Length &&
                    Int(16) == 0x4E4F534A, "请从 Blender 导出 glTF 2.0 二进制 (.glb)");
                int size = Int(12);
                Require(size > 0 && size <= 4 << 20 && size <= data.Length - 28, "GLB JSON 长度无效");
                json = JObject.Parse(Encoding.UTF8.GetString(data, 20, size));
                start = 28 + size;
                limit = (int)Item("buffers", 0)["byteLength"];
                Require(Int(start - 4) == 0x004E4942 && Int(start - 8) == data.Length - start &&
                    limit > 0 && limit <= data.Length - start && Item("buffers", 0)["uri"] == null &&
                    (string)json["asset"]?["version"] == "2.0", "请使用内嵌二进制的 GLB 2.0");
                var list = json["nodes"] as JArray;
                Require(list != null && list.Count > 0 && list.Count <= 512, "模型需包含 1 至 512 个节点");
                nodes = new Node[list.Count];
                foreach (int root in Item("scenes", (int?)json["scene"] ?? 0)["nodes"].Values<int>()) Visit(root, -1, 0);
                var bounds = new Bounds();
                foreach (int id in order)
                {
                    var n = list[id];
                    if (n["mesh"] == null) continue;
                    var mesh = Item("meshes", (int)n["mesh"]);
                    foreach (var p in mesh["primitives"]) Primitive(id, n, p, external, decode, ref bounds);
                }
                if (staticMap)
                {
                    // 道路、地面等静态物件可完全平铺，使用原点和原始尺寸，不需要兵模的归一化和动作。
                    Require(parts.Count > 0 && bounds.size.sqrMagnitude > 1e-10f, "地图模型没有有效网格");
                    return;
                }
                Require(parts.Count > 0 && bounds.size.y > .00001f && bounds.size.magnitude / bounds.size.y < 20, "模型高度或宽高比无效");
                // GLB is right-handed, Y up. Align the bottom of the assembled model with the ground.
                normalize = Matrix4x4.Scale(new Vector3(-1, 1, 1) / bounds.size.y) *
                    Matrix4x4.Translate(-new Vector3(bounds.center.x, bounds.min.y, bounds.center.z));
                Animations();
                if (!forMap) foreach (var part in parts) part.mesh.UploadMeshData(true);
            }
            catch { Dispose(); throw; }
            finally { data = null; json = null; }
        }

        void Visit(int i, int parent, int depth)
        {
            Require((uint)i < nodes.Length && nodes[i] == null && depth <= 64, "GLB 节点环或层级过深");
            var a = Item("nodes", i);
            var n = nodes[i] = new Node { name = (string)a["name"], parent = parent, position = V(a["translation"], Vector4.zero),
                scale = V(a["scale"], Vector4.one), rotation = Rotation(V(a["rotation"], new Vector4(0, 0, 0, 1))) };
            n.basePosition = n.position;
            n.baseScale = n.scale;
            n.baseRotation = n.rotation;
            n.rest = a["matrix"] == null ? Matrix4x4.TRS(n.position, n.rotation, n.scale) : Matrix(k => (float)a["matrix"][k]);
            n.world = parent < 0 ? n.rest : nodes[parent].world * n.rest;
            for (int j = 0; j < 16; j++) Finite(n.world[j]);
            order.Add(i);
            if (a["children"] != null) foreach (int child in a["children"].Values<int>()) Visit(child, i, depth + 1);
        }

        void Primitive(int id, JToken n, JToken primitive, Texture2D external, Func<byte[], Texture2D> decode, ref Bounds bounds)
        {
            Require(parts.Count < 32 && ((int?)primitive["mode"] ?? 4) == 4 && primitive["extensions"]?["KHR_draco_mesh_compression"] == null,
                "仅支持未压缩三角网格，最多 32 个材质分组");
            var attr = primitive["attributes"];
            var src = new Stream(this, (int)attr["POSITION"], "VEC3", 3, 100000 - Vertices, 5126);
            var part = new Part { node = id, mesh = new Mesh { name = "Workshop GLB", indexFormat = src.count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 } };
            parts.Add(part);
            var v = new Vector3[src.count];
            for (int i = 0; i < v.Length; i++)
            {
                v[i] = src.Vec3(i);
                var point = nodes[id].world.MultiplyPoint3x4(v[i]);
                if (Vertices == 0 && i == 0) bounds = new Bounds(point, Vector3.zero);
                else bounds.Encapsulate(point);
            }
            Vertices += v.Length;
            part.mesh.vertices = v;
            int[] tris;
            if (primitive["indices"] == null) tris = Enumerable.Range(0, v.Length).ToArray();
            else
            {
                var ix = new Stream(this, (int)primitive["indices"], "SCALAR", 1, 300000 - indices, 5121, 5123, 5125);
                Require(!ix.normalized, "三角形索引不能归一化");
                tris = new int[ix.count];
                for (int i = 0; i < tris.Length; i++) tris[i] = (int)ix.Read(i, 0);
            }
            indices += tris.Length;
            Require(indices <= 300000 && tris.Length % 3 == 0 && tris.All(k => (uint)k < v.Length), "模型三角形索引越界");
            part.mesh.triangles = tris;
            if (attr["NORMAL"] == null) part.mesh.RecalculateNormals();
            else
            {
                var normal = new Stream(this, (int)attr["NORMAL"], "VEC3", 3, v.Length, 5126);
                Require(normal.count == v.Length, "法线数量无效");
                part.mesh.normals = Enumerable.Range(0, v.Length).Select(normal.Vec3).ToArray();
            }
            if (attr["TEXCOORD_0"] != null)
            {
                var uv = new Stream(this, (int)attr["TEXCOORD_0"], "VEC2", 2, v.Length, 5126, 5123, 5121);
                Require(uv.count == v.Length, "UV 数量无效");
                part.mesh.uv = Enumerable.Range(0, v.Length).Select(i => new Vector2(uv.Read(i, 0), 1 - uv.Read(i, 1))).ToArray();
            }
            if (n["skin"] != null)
            {
                var skin = Item("skins", (int)n["skin"]);
                part.joints = skin["joints"].Values<int>().ToArray();
                Require(part.joints.Length > 0 && part.joints.Length <= palette.Length &&
                    part.joints.All(j => (uint)j < nodes.Length && nodes[j] != null), "蒙皮最多支持 128 根有效骨骼");
                part.inverse = Enumerable.Repeat(Matrix4x4.identity, part.joints.Length).ToArray();
                if (skin["inverseBindMatrices"] != null)
                {
                    var ib = new Stream(this, (int)skin["inverseBindMatrices"], "MAT4", 16, 128, 5126);
                    Require(ib.count == part.joints.Length, "绑定矩阵数量无效");
                    for (int i = 0; i < ib.count; i++) part.inverse[i] = Matrix(k => ib.Read(i, k));
                }
                var joint = new Stream(this, (int)attr["JOINTS_0"], "VEC4", 4, v.Length, 5121, 5123);
                Require(!joint.normalized, "骨骼索引不能归一化");
                var weight = new Stream(this, (int)attr["WEIGHTS_0"], "VEC4", 4, v.Length, 5126, 5121, 5123);
                Require(joint.count == v.Length && weight.count == v.Length && attr["JOINTS_1"] == null, "请将骨骼影响数限制为每顶点 4 个");
                var js = new List<Vector4>(v.Length);
                var ws = new List<Vector4>(v.Length);
                for (int i = 0; i < v.Length; ++i)
                {
                    var j = joint.Vec4(i);
                    var w = weight.Vec4(i);
                    for (int k = 0; k < 4; k++) Require(j[k] >= 0 && j[k] < part.joints.Length && w[k] >= 0, "骨骼索引或权重越界");
                    float total = Vector4.Dot(w, Vector4.one);
                    Require(total > 0, "空蒙皮权重");
                    js.Add(j);
                    ws.Add(w / total);
                }
                part.mesh.SetUVs(1, js);
                part.mesh.SetUVs(2, ws);
            }
            part.texture = external;
            if (primitive["material"] != null)
            {
                var pbr = Item("materials", (int)primitive["material"])["pbrMetallicRoughness"];
                part.color = V(pbr?["baseColorFactor"], Vector4.one);
                var tex = pbr?["baseColorTexture"];
                if (!external && tex != null)
                {
                    int image = (int)Item("textures", (int)tex["index"])["source"];
                    if (!embedded.TryGetValue(image, out part.texture))
                    {
                        var img = Item("images", image);
                        Require(img["bufferView"] != null, "材质引用外部文件，请另选贴图或导出内嵌贴图");
                        var view = View((int)img["bufferView"]);
                        Require(view.size <= 16 << 20, "内嵌贴图过大");
                        var bytes = new byte[view.size];
                        Buffer.BlockCopy(data, view.pos, bytes, 0, view.size);
                        embedded[image] = part.texture = decode(bytes);
                    }
                }
            }
        }

        void Animations()
        {
            if (json["animations"] == null) return;
            foreach (var a in json["animations"])
            {
                Require(clips.Count < 64, "最多 64 个模型动作");
                var clip = new Clip();
                foreach (var c in a["channels"])
                {
                    var t = c["target"];
                    int target = (int)t["node"];
                    string path = (string)t["path"];
                    if (path == "weights") continue;
                    Require((uint)target < nodes.Length && nodes[target] != null && (path == "rotation" || path == "translation" || path == "scale"), "动作目标无效");
                    var sampler = a["samplers"][(int)c["sampler"]];
                    var mode = (string)sampler["interpolation"] ?? "LINEAR";
                    Require(mode == "LINEAR" || mode == "STEP", "请在 Blender 导出时烘焙动作（线性或阶梯插值）");
                    var input = new Stream(this, (int)sampler["input"], "SCALAR", 1, 500000 - keys, 5126);
                    keys += input.count;
                    bool rot = path == "rotation";
                    var output = new Stream(this, (int)sampler["output"], rot ? "VEC4" : "VEC3", rot ? 4 : 3, input.count, 5126);
                    Require(input.count == output.count && clip.channels.Count < 1536, "动画采样数量不匹配");
                    var ch = new Channel { node = target, path = path, step = mode == "STEP", times = new float[input.count], values = new Vector4[input.count] };
                    for (int i = 0; i < input.count; i++)
                    {
                        ch.times[i] = input.Read(i, 0);
                        Require(ch.times[i] >= 0 && (i == 0 || ch.times[i] > ch.times[i - 1]), "关键帧时间必须递增");
                        ch.values[i] = rot ? output.Vec4(i) : (Vector4)output.Vec3(i);
                    }
                    clip.duration = Mathf.Max(clip.duration, ch.times[input.count - 1]);
                    clip.channels.Add(ch);
                }
                clips.Add(clip);
                Names.Add((string)a["name"] ?? $"动作 {clips.Count}");
            }
        }

        // Sample absolute time, so dragging backwards and looping cannot accumulate transforms.
        internal void Draw(UnitDesign.Motion action, float time, MaterialPropertyBlock block, Action<Mesh, Matrix4x4> draw)
        {
            var clip = (uint)action.animation < clips.Count ? clips[action.animation] : null;
            foreach (int i in order)
            {
                var n = nodes[i];
                n.world = n.rest;
                n.position = n.basePosition;
                n.scale = n.baseScale;
                n.rotation = n.baseRotation;
            }
            if (clip != null)
            {
                if (action.loop && clip.duration > 0) time %= clip.duration;
                foreach (var ch in clip.channels)
                {
                    var n = nodes[ch.node];
                    var v = ch.At(time);
                    if (ch.path == "rotation") n.rotation = Rotation(v);
                    else if (ch.path == "scale") n.scale = v;
                    else n.position = v;
                    n.world = Matrix4x4.TRS(n.position, n.rotation, n.scale);
                }
            }
            foreach (int i in order)
            {
                var n = nodes[i];
                if (n.parent >= 0) n.world = nodes[n.parent].world * n.world;
            }
            foreach (var p in parts)
            {
                block.SetTexture("_MainTex", p.texture ? p.texture : Texture2D.whiteTexture);
                block.SetColor("_Base", p.color);
                block.SetFloat("_Skin", p.joints == null ? 0 : 1);
                if (p.joints != null)
                {
                    for (int j = 0; j < p.joints.Length; j++) palette[j] = nodes[p.joints[j]].world * p.inverse[j];
                    block.SetMatrixArray("_Bones", palette);
                }
                draw(p.mesh, p.joints == null ? normalize * nodes[p.node].world : normalize);
            }
        }

        public void Dispose()
        {
            foreach (var p in parts) San11Renderer.Free(p.mesh);
        }
    }
}
