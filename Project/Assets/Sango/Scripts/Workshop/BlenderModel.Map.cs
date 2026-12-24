using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using static Sango.Workshop.WorkshopData;

namespace Sango.Workshop
{
    internal sealed partial class BlenderModel
    {
        // The map retains its own renderer, bones, scale and attack displacement.
        // Remap Blender's joint order by name instead of relying on palette indices.
        internal Mesh MapMesh(SkinnedMeshRenderer skin, Action<UnityEngine.Object> own)
        {
            Require(parts.Count == 1, "地图 GLB 需为单网格、单材质");
            var part = parts[0];
            var mesh = UnityEngine.Object.Instantiate(part.mesh);
            own(mesh);
            var mirror = Matrix4x4.Scale(new Vector3(-1, 1, 1));
            var transform = part.joints != null ? mirror : mirror * nodes[part.node].world;
            var v = mesh.vertices;
            var normals = mesh.normals;
            var normalMatrix = transform.inverse.transpose;
            for (int i = 0; i < v.Length; ++i)
            {
                v[i] = transform.MultiplyPoint3x4(v[i]);
                normals[i] = normalMatrix.MultiplyVector(normals[i]).normalized;
                Require(v[i].sqrMagnitude < 1000000, "兵模超出地图尺寸");
            }
            var faces = mesh.triangles;
            if (transform.determinant < 0)
                for (int i=0; i<faces.Length; i+=3) (faces[i], faces[i+2]) = (faces[i+2], faces[i]);
            mesh.vertices = v;
            mesh.normals = normals;
            mesh.triangles = faces;
            if (!skin)
            {
                Require(part.joints == null, "运输模型需要静态网格");
                return mesh;
            }
            var palette = skin.bones;
            var poses = skin.sharedMesh.bindposes;
            var weights = new BoneWeight[v.Length];
            if (part.joints != null)
            {
                var remap = new int[part.joints.Length];
                for (int i=0; i<remap.Length; ++i)
                {
                    string name = nodes[part.joints[i]].name;
                    int index = Array.FindIndex(palette, t => t == skin.transform ? name == "Root" : t.name == name);
                    Require(index >= 0, "地图兵模缺少对应骨骼 " + name);
                    remap[i] = index;
                    poses[index] = mirror * part.inverse[i] * mirror;
                }
                var js = new List<Vector4>();
                var ws = new List<Vector4>();
                mesh.GetUVs(1, js);
                mesh.GetUVs(2, ws);
                for (int i=0; i<v.Length; ++i)
                {
                    var j = js[i];
                    for (int k=0; k<4; ++k) j[k] = remap[(int)j[k]];
                    weights[i] = Sango.Render.San11MapUnit.SkinWeight(j, ws[i]);
                }
                mesh.SetUVs(1, Array.Empty<Vector4>());
                mesh.SetUVs(2, Array.Empty<Vector4>());
            }
            else
            {
                int body = Array.FindIndex(palette, t => t.name == "Bone2");
                Require(body >= 0, "兵模缺少主体骨骼");
                for (int i=0; i<v.Length; ++i) weights[i] = new BoneWeight { boneIndex0=body, weight0=1 };
            }
            mesh.bindposes = poses;
            mesh.boneWeights = weights;
            return mesh;
        }

        internal Texture2D MapTexture => parts[0].texture;

        internal AnimationClip[] MapClips(Sango.Render.San11MapUnit unit, Action<UnityEngine.Object> own)
        {
            var output = (AnimationClip[])unit.clips.Clone();
            var paths = new Dictionary<string,string>();
            void VisitBone(Transform t, string parent)
            {
                string path = parent.Length == 0 ? t.name : parent + "/" + t.name;
                paths[t.name] = path;
                foreach (Transform child in t) VisitBone(child,path);
            }
            foreach (Transform child in unit.transform) VisitBone(child,"");
            foreach (var source in unit.clips.Distinct())
            {
                int i = Names.IndexOf(source.name);
                if (i < 0) continue;
                var data = clips[i];
                Require(data.duration > 0 && data.duration <= 60, "地图兵模动作时长无效");
                var clip = new AnimationClip { name = source.name, legacy = true, frameRate = 60 };
                own(clip);
                foreach (var ch in data.channels)
                {
                    string bone = nodes[ch.node].name;
                    Require(paths.TryGetValue(bone, out string path), "地图兵模动作骨骼无效 " + bone);
                    bool rotation = ch.path == "rotation";
                    string property = rotation ? "localRotation." : ch.path == "scale" ? "localScale." : "localPosition.";
                    for(int k=0; k<(rotation ? 4 : 3); ++k)
                    {
                        float sign = (rotation ? k==1 || k==2 : ch.path=="translation" && k==0) ? -1 : 1;
                        var keys = new Keyframe[ch.times.Length];
                        for (int f=0; f<keys.Length; ++f)
                        {
                            float Slope(int a, int b) => ch.step ? float.PositiveInfinity :
                                sign * (ch.values[b][k] - ch.values[a][k]) / (ch.times[b]-ch.times[a]);
                            keys[f] = new Keyframe(ch.times[f], sign*ch.values[f][k],
                                f>0 ? Slope(f-1,f) : 0, f+1<keys.Length ? Slope(f,f+1) : 0);
                        }
                        clip.SetCurve(path, typeof(Transform), property + "xyzw"[k], new AnimationCurve(keys));
                    }
                }
                clip.EnsureQuaternionContinuity();
                for (int k=0; k<output.Length; ++k) if (unit.clips[k] == source) output[k] = clip;
            }
            return output;
        }
    }
}
