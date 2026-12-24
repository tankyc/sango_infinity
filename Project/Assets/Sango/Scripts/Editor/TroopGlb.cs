using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Sango.Render;
using UnityEngine;

namespace Sango.EditorTools
{
    // One right-handed, Y-up GLB per map mesh. Keep the original joint names,
    // inverse binds, clip names and units so an edited mesh can use the same rig.
    internal sealed class TroopGlb
    {
        readonly MemoryStream binary = new();
        readonly List<object> views = new(), accessors = new(), animations = new();
        readonly List<JObject> nodes = new();
        readonly Dictionary<Transform,int> ids = new();
        BinaryWriter writer;
        static Vector3 Mirror(Vector3 p) => new(-p.x,p.y,p.z);
        static float[] V(Vector3 v) => new[]{v.x,v.y,v.z};
        static float[] Q(Quaternion q) => new[]{q.x,-q.y,-q.z,q.w};
        void Align() { while ((binary.Position & 3) != 0) writer.Write((byte)0); }
        int View(Action write)
        {
            Align();
            long start = binary.Position;
            write();
            views.Add(new { buffer = 0, byteOffset = start, byteLength = binary.Position-start });
            return views.Count-1;
        }
        int Field(string type, int count, Action<int> write, int component = 5126, float[] min = null, float[] max = null)
        {
            int view = View(() => { for (int i=0; i<count; ++i) write(i); });
            accessors.Add(new { bufferView=view, componentType=component, type, count, min, max });
            return accessors.Count-1;
        }
        void Vec(Vector3 p) { writer.Write(p.x); writer.Write(p.y); writer.Write(p.z); }

        int Joint(Transform bone, bool root)
        {
            int id = nodes.Count;
            ids.Add(bone,id);
            var entry = new JObject { ["name"]=root ? "Root" : bone.name };
            nodes.Add(entry);
            if (!root)
            {
                entry["translation"]=new JArray(V(Mirror(bone.localPosition)));
                entry["rotation"]=new JArray(Q(bone.localRotation));
                entry["scale"]=new JArray(V(bone.localScale));
            }
            if (bone.childCount>0)
            {
                var children = new JArray();
                foreach (Transform child in bone) children.Add(Joint(child,false));
                entry["children"]=children;
            }
            return id;
        }

        void Animation(GameObject root, AnimationClip clip)
        {
            int count = Mathf.RoundToInt(clip.length*60)+1;
            var joints = ids.Keys.Where(t=>t!=root.transform).ToArray();
            var positions = new Vector3[joints.Length,count];
            var rotations = new Quaternion[joints.Length,count];
            for (int f=0; f<count; ++f)
            {
                clip.SampleAnimation(root, f/60f);
                for (int j=0; j<joints.Length; ++j)
                {
                    positions[j,f]=Mirror(joints[j].localPosition);
                    rotations[j,f]=joints[j].localRotation;
                }
            }
            int input = Field("SCALAR",count,i=>writer.Write(i/60f),5126,new[]{0f},new[]{(count-1)/60f});
            var channels = new List<object>();
            var samplers = new List<object>();
            for (int j=0; j<joints.Length; ++j)
            {
                void Add(string path,int output)
                {
                    channels.Add(new { sampler=samplers.Count, target=new { node=ids[joints[j]],path } });
                    samplers.Add(new { input,output,interpolation="LINEAR" });
                }
                Add("translation", Field("VEC3",count,i=>Vec(positions[j,i])));
                Add("rotation", Field("VEC4",count,i=>{
                    var q=rotations[j,i];
                    writer.Write(q.x); writer.Write(-q.y); writer.Write(-q.z); writer.Write(q.w);
                }));
            }
            animations.Add(new { name=clip.name, channels, samplers });
        }

        internal byte[] Write(Mesh mesh, byte[] png, San11MapUnit rig = null)
        {
            using var output = new MemoryStream();
            using var dest = new BinaryWriter(output);
            using var data = new BinaryWriter(binary);
            writer=data;
            var v=mesh.vertices;
            var normals=mesh.normals;
            var uv=mesh.uv;
            var faces=mesh.triangles;
            var bounds=new Bounds(Mirror(v[0]),Vector3.zero);
            foreach (var p in v) bounds.Encapsulate(Mirror(p));
            var attrs = new Dictionary<string,int> {
                ["POSITION"]=Field("VEC3",v.Length,i=>Vec(Mirror(v[i])),5126,V(bounds.min),V(bounds.max)),
                ["TEXCOORD_0"]=Field("VEC2",v.Length,i=>{writer.Write(uv[i].x); writer.Write(1-uv[i].y);})
            };
            if (normals.Length==v.Length) attrs["NORMAL"]=Field("VEC3",v.Length,i=>Vec(Mirror(normals[i]).normalized));
            int indices=Field("SCALAR",faces.Length,i=>writer.Write(faces[i/3*3+2-i%3]),5125);
            var roots=new List<int>();
            object[] skins=null;
            var model=new JObject { ["name"]=mesh.name, ["mesh"]=0 };
            if (rig)
            {
                var renderer=rig.GetComponent<SkinnedMeshRenderer>();
                roots.Add(Joint(rig.transform,true));
                var bind=mesh.bindposes;
                var weights=mesh.boneWeights;
                attrs["JOINTS_0"]=Field("VEC4",v.Length,i=>{
                    var w=weights[i];
                    writer.Write((ushort)w.boneIndex0); writer.Write((ushort)w.boneIndex1);
                    writer.Write((ushort)w.boneIndex2); writer.Write((ushort)w.boneIndex3);
                },5123);
                attrs["WEIGHTS_0"]=Field("VEC4",v.Length,i=>{
                    var w=weights[i];
                    writer.Write(w.weight0); writer.Write(w.weight1); writer.Write(w.weight2); writer.Write(w.weight3);
                });
                var mirror=Matrix4x4.Scale(new Vector3(-1,1,1));
                int inverse=Field("MAT4",bind.Length,i=>{
                    var m=mirror*bind[i]*mirror;
                    for(int k=0;k<16;k++) writer.Write(m[k]);
                });
                int[] joints=renderer.bones.Select(t=>ids[t]).ToArray();
                skins=new object[]{new { skeleton=0, joints, inverseBindMatrices=inverse }};
                model["skin"]=0;
                foreach(var clip in rig.clips.Distinct()) Animation(rig.gameObject,clip);
            }
            roots.Add(nodes.Count);
            nodes.Add(model);
            int image=View(()=>writer.Write(png));
            Align();
            var doc=new {
                asset=new {version="2.0",generator="Sango Troop Export"},scene=0,
                scenes=new[]{new {nodes=roots}},nodes,skins,animations=animations.Count==0 ? null : animations,
                meshes=new[]{new {primitives=new[]{new {attributes=attrs,indices,material=0}}}},
                materials=new[]{new {doubleSided=true,alphaMode="MASK",alphaCutoff=.3f,
                    pbrMetallicRoughness=new {baseColorTexture=new {index=0},metallicFactor=0}}},
                textures=new[]{new {source=0}},images=new[]{new {bufferView=image,mimeType="image/png"}},
                accessors,bufferViews=views,buffers=new[]{new {byteLength=binary.Length}}
            };
            string json=JsonConvert.SerializeObject(doc,new JsonSerializerSettings {NullValueHandling=NullValueHandling.Ignore});
            byte[] text=System.Text.Encoding.UTF8.GetBytes(json);
            int padded=(text.Length+3)&~3;
            dest.Write(0x46546c67); dest.Write(2); dest.Write(28+padded+(int)binary.Length);
            dest.Write(padded); dest.Write(0x4e4f534a); dest.Write(text);
            for(int i=text.Length;i<padded;i++) dest.Write((byte)32);
            dest.Write((int)binary.Length); dest.Write(0x004e4942); binary.WriteTo(output);
            return output.ToArray();
        }
    }
}
