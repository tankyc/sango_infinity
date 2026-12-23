using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using Sango.Core.San11;
using Sango.Render;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using IO = System.IO;
using static Sango.Core.San11.Data;

namespace Sango.EditorTools
{
    using Data = Sango.Core.San11.Data;
    using Joint = Sango.Core.San11.Joint;
    using Motion = Sango.Core.San11.Motion;
    using Object = UnityEngine.Object;
    public static class San11TroopImporter
    {
        public const string Root = "Assets/Mods/Content/Assets/San11Troops/";
        const string Menu = "Sango/部队表现/";
        const string SourceHash = "36164c43e427fbf1888806e3bd5f26a6911c1b7f8105a644e07052d353873e79";
        const string ShaderPath = "Assets/Sango/Shader/San11Troop.shader";

        [MenuItem(Menu+"启用地图演出（重新载入部队生效）")]
        public static void Toggle() => PlayerPrefs.SetInt(San11TroopLibrary.Preference,San11TroopLibrary.Enabled?0:1);

        [MenuItem(Menu+"启用地图演出（重新载入部队生效）",true)]
        static bool Checked()
        {
            UnityEditor.Menu.SetChecked(Menu+"启用地图演出（重新载入部队生效）", San11TroopLibrary.Enabled);
            return true;
        }

        [MenuItem(Menu+"从指定原包导入")]
        public static void Select()
        {
            var path = EditorUtility.OpenFilePanel("选择部队资源包", "", "bin");
            if (!string.IsNullOrEmpty(path)) Import(path);
        }

        [MenuItem(Menu+"导入本体部队动画和特效")]
        public static void ImportDefault() => Import(IO.Path.GetFullPath(
            IO.Path.Combine(Application.dataPath,"../../Build/Content/Assets/san11pkres.bin")));

        public static void Import(string path)
        {
            // All tables below belong to this version. Reject other archives before writing any assets.
            using var source = IO.File.OpenRead(path);
            using var hash = SHA256.Create();
            string sha = BitConverter.ToString(hash.ComputeHash(source)).Replace("-","").ToLowerInvariant();
            Check(sha == SourceHash, "原包哈希与部队索引版本不匹配");
            using var archive = new San11Archive(path);
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
            Check(shader && !ShaderUtil.ShaderHasError(shader), "部队着色器");
            foreach (var dir in new[]{"Soldiers","Effects","Ships","Siege"})
                IO.Directory.CreateDirectory(Root+dir);
            if (!AssetDatabase.IsValidFolder(Root+"Soldiers")) AssetDatabase.Refresh();
            var library = AssetDatabase.LoadAssetAtPath<San11TroopLibrary>(Root+"Catalog.asset");
            if (!library) library=Save(ScriptableObject.CreateInstance<San11TroopLibrary>(),"Catalog.asset");
            var units = new San11MapUnit[15];
            var fx = new San11TroopEffect[89];
            var quad=Save(new Mesh {
                vertices=new[]{new Vector3(-.5f,-.5f),new Vector3(.5f,-.5f),new Vector3(.5f,.5f),new Vector3(-.5f,.5f)},
                uv=new[]{Vector2.up,Vector2.one,Vector2.right,Vector2.zero},triangles=new[]{0,1,2,0,2,3}
            },"Quad.asset");
            var atlas=archive.Read(2195,"WFTX0010");
            var bank = archive.Read(2236,"LINK");
            Check(bank.Int(8)==1,"FCVD bank");
            // 769BB0[model][1] via 411B40, including the longer mounted loop.
            int[] idleClips = {6,13,20,28,35};
            Check(atlas.Int(8)==atlas.Length && atlas.Int(12)==5,"WFTX soldiers");
            int cursor=16;
            for (int i=0;i<5;++i)
            {
                string prefix="Soldiers/Unit"+(i+1);
                var tex=Save(SoldierTexture(atlas,ref cursor),prefix+".asset");
                var sheet=Frames(archive.Read(2200+i,"AIMG0001"),tex,2200+i);
                sheet.cycle = (Clip(bank,idleClips[i]).U16(14)-1) / 60f;
                Check(sheet.cycle > 0, "FCVD soldier clock");
                sheet.material=Save(new Material(shader){mainTexture=tex,enableInstancing=true},prefix+".mat");
                var asset=Save(sheet,prefix+"Frames.asset");
                units[i+1]=Unit(library,i+1,"Troops"+(i+1),prefix,u=>u.sheet=asset);
            }
            Check(cursor==atlas.Length,"WFTX mip end");

            foreach (var m in San11TroopTables.Models)
            {
                var key=m.mesh;
                string prefix=(m.type<=10 ? "Ships/" : "Siege/")+key;
                var mesh=archive.Read(key,"WKMD0010");
                var tex=archive.Read(key-1,"WFTX0010");
                units[m.type]=Unit(library,m.type,m.model,prefix,
                    u=>BuildModel(u,prefix,mesh,tex,bank,m.clips,shader));
            }
            Effects(archive,fx,shader,out var alpha,out var add,out library.regions);
            library.units=units;
            library.effects=fx;
            library.quad=quad;
            library.alpha=alpha;
            library.additive=add;
            library.version=2;
            library.archiveSha256=sha;
            library.formations=San11TroopTables.Formations();
            library.moves=San11TroopTables.Moves();
            EditorUtility.SetDirty(library);
            AssetDatabase.SaveAssetIfDirty(library);
            Debug.Log("部队导入完成 · 5 套六向图集，7 套骨骼，56 个动作槽，30 个特效，27 条演出配置。",library);
        }

        internal static T Save<T>(T fresh,string path) where T:Object
        {
            fresh.name=IO.Path.GetFileNameWithoutExtension(path);
            path=Root+path;
            var old=AssetDatabase.LoadAssetAtPath<T>(path);
            if (!old)
            {
                AssetDatabase.CreateAsset(fresh,path);
                return fresh;
            }
            EditorUtility.CopySerialized(fresh,old);
            Object.DestroyImmediate(fresh);
            EditorUtility.SetDirty(old);
            AssetDatabase.SaveAssetIfDirty(old);
            return old;
        }

        internal static T Prefab<T>(string prefix,Action<T> build) where T:MonoBehaviour
        {
            var root=new GameObject(IO.Path.GetFileName(prefix));
            try
            {
                build(root.AddComponent<T>());
                return PrefabUtility.SaveAsPrefabAsset(root,Root+prefix+".prefab").GetComponent<T>();
            }
            finally { Object.DestroyImmediate(root); }
        }

        static San11MapUnit Unit(San11TroopLibrary catalog,int id,string source,string prefix,Action<San11MapUnit> setup)
        {
            return Prefab<San11MapUnit>(prefix,u=>{
                u.library=catalog;
                u.troopType=id;
                u.replaces="Assets/Model/Prefab/"+source+".prefab";
                setup(u);
            });
        }

        static Texture2D SoldierTexture(Data a,ref int p)
        {
            int w=a.U16(p),h=a.U16(p+2),bits=a.U16(p+4),mips=a.U16(p+6);
            Check(w>0 && h>0 && bits==32 && mips<16,"WFTX dimensions");
            p+=8;
            var texture=new Texture2D(w,h,TextureFormat.RGBA32,mips+1,false){wrapMode=TextureWrapMode.Clamp};
            for (int level=0;level<=mips;++level)
            {
                int count=Math.Max(1,w>>level)*Math.Max(1,h>>level);
                a.Range(p,4,count);
                var colors=new Color32[count];
                for(int i=0;i<count;++i,p+=4)
                    colors[i]=new Color32(a.Byte(p+2),a.Byte(p+1),a.Byte(p),a.Byte(p+3));
                texture.SetPixels32(colors,level);
            }
            texture.Apply(false);
            return texture;
        }

        static San11SoldierSheet Frames(Data a,Texture2D texture,int id)
        {
            Check(a.Int(12)==6,"AIMG directions");
            var result=ScriptableObject.CreateInstance<San11SoldierSheet>();
            result.entry=id;
            result.pixelSize=id==2204?.12f:.1f;
            result.tracks=new San11SoldierSheet.Track[66];
            for (int i=0;i<66;i++)
            {
                int p=a.Int(16+i*8), count=a.Int(20+i*8);
                a.Range(p,28,count);
                var keys=result.tracks[i].keys=new San11SoldierSheet.Key[count];
                float w=texture.width,h=texture.height;
                for(int k=0;k<count;k++,p+=28)
                {
                    float l=a.Int(p+4),t=a.Int(p+8),r=a.Int(p+12),b=a.Int(p+16);
                    int x=a.Int(p+20),y=a.Int(p+24);
                    Check(l<r && t<b && r<=w && b<=h,"AIMG rect");
                    keys[k]=new San11SoldierSheet.Key {
                        end=a.Float(p),size=new Vector2(r-l,b-t),center=new Vector2((r+l)*.5f-x,y-(t+b)*.5f),
                        uv=new Vector4((l+.5f)/w,(t+.5f)/h,(r-.5f)/w,(b-.5f)/h)
                    };
                    Check(keys[k].end>0 && (k==0 || keys[k-1].end<=keys[k].end),"AIMG time");
                }
            }
            return result;
        }

        static Texture2D Texture(Color32[] pixels,int width,int height)
        {
            var tex = new Texture2D(width,height,TextureFormat.RGBA32,false){wrapMode=TextureWrapMode.Clamp};
            tex.SetPixels32(pixels);
            tex.Apply(false);
            return tex;
        }

        static Data Clip(Data bank,int index)
        {
            Check(index<bank.Int(4),"inner LINK");
            int start=bank.Int(16+index*8), length=bank.Int(20+index*8);
            bank.Range(start,1,length);
            var bytes=new byte[length];
            for(int i=0;i<length;i++) bytes[i]=bank.Byte(start+i);
            var data=new Data(bytes);
            Check(data.Int(0)==0x44564346 && data.Int(4)==0x32323030,"FCVD0022");
            return data;
        }

        static void BuildModel(San11MapUnit unit,string prefix,Data geo,Data image,Data bank,int[] ids,Shader shader)
        {
            int n=geo.Int(56);
            var part=new San11Part(geo,image,n);
            var bones=new Transform[n];
            var rest=new Joint[n];
            var root=unit.transform;
            for(int i=0;i<n;i++)
            {
                int offset=geo.Int(60)+40*i;
                int parent=geo.U16(offset+2);
                Check(parent==65535 || parent<i,"WKMD parent");
                var m=geo.Matrix(geo.Int(52)+64*geo.U16(offset));
                var bone=bones[i]=new GameObject("Bone"+i).transform;
                bone.SetParent(parent==65535 ? root : bones[parent],false);
                bone.localPosition=m.GetColumn(3);
                bone.localRotation=m.rotation;
                rest[i]=new Joint{Position=bone.localPosition,Rotation=bone.localRotation};
            }
            var mesh=new Mesh();
            mesh.SetVertices(part.Positions);
            mesh.SetNormals(part.Normals);
            mesh.SetUVs(0,part.UV);
            mesh.SetTriangles(part.Triangles,0);
            var weights=new BoneWeight[part.Weights.Count];
            for (int i=0;i<weights.Length;i++)
            {
                var v=part.Indices[i];
                var w=part.Weights[i];
                weights[i]=new BoneWeight{
                    boneIndex0=(int)v.x,boneIndex1=(int)v.y,boneIndex2=(int)v.z,boneIndex3=(int)v.w,
                    weight0=w.x,weight1=w.y,weight2=w.z,weight3=w.w
                };
            }
            mesh.bindposes=part.Local.ToArray();
            mesh.boneWeights=weights;
            var renderer=unit.gameObject.AddComponent<SkinnedMeshRenderer>();
            renderer.bones=part.Bones.ConvertAll(i=>i<0?root:bones[i]).ToArray();
            renderer.rootBone=root;
            renderer.sharedMesh=Save(mesh,prefix+".asset");
            renderer.localBounds=new Bounds(Vector3.zero,Vector3.one*80);
            var tex=Save(Texture(part.Pixels,part.Width,part.Height),prefix+"Texture.asset");
            renderer.sharedMaterial=Save(new Material(shader){mainTexture=tex},prefix+".mat");
            var cache=new Dictionary<int,AnimationClip>();
            unit.clips=new AnimationClip[ids.Length];
            for(int slot=0;slot<ids.Length;slot++)
            {
                int id=ids[slot];
                if (!cache.TryGetValue(id,out var clip))
                {
                    var motion=new Motion(Clip(bank,id),n);
                    clip=Save(Bake(root,bones,rest,motion),prefix+"_"+id+".anim");
                    cache.Add(id,clip);
                }
                unit.clips[slot]=clip;
            }
        }

        static AnimationClip Bake(Transform root,Transform[] bones,Joint[] rest,Motion motion)
        {
            var clip=new AnimationClip{frameRate=60};
            var pose=new Joint[rest.Length];
            string[] channels={"localPosition.x","localPosition.y","localPosition.z",
                "localRotation.x","localRotation.y","localRotation.z","localRotation.w"};
            var keys=new Keyframe[bones.Length*7][];
            for(int i=0;i<keys.Length;i++) keys[i]=new Keyframe[motion.Frames];
            for(int f=0;f<motion.Frames;f++)
            {
                Array.Copy(rest,pose,rest.Length);
                motion.Apply(pose,f,1);
                for (int b=0;b<bones.Length;b++)
                    for (int c=0;c<7;c++)
                        keys[b*7+c][f]=new Keyframe(f/60f,c<3?pose[b].Position[c]:pose[b].Rotation[c-3]);
            }
            for(int b=0;b<bones.Length;b++)
            {
                var path=AnimationUtility.CalculateTransformPath(bones[b],root);
                for (int c=0;c<7;c++)
                {
                    var values=keys[b*7+c];
                    if (Array.TrueForAll(values,k=>k.value==values[0].value))
                        values=new[]{values[0],values[values.Length-1]};
                    clip.SetCurve(path,typeof(Transform),channels[c],new AnimationCurve(values));
                }
            }
            clip.EnsureQuaternionContinuity();
            return clip;
        }

        static void Effects(San11Archive pack,San11TroopEffect[] result,Shader shader,out Material alpha,out Material add,out Vector4[] regions)
        {
            // 776930 is contiguous for this subset only. Use the stage decoder, not its camera.
            var source=pack.Read(124,"WFTX0010");
            var captures=new Dictionary<int,(TextAsset frames,int[] starts)>();
            var images=new SortedSet<int>();
            foreach(int id in San11TroopTables.Effects)
            {
                var m=pack.Read(125+id,"KSEF0131");
                Check(m.Int(8)==m.Length && m.Int(188)==m.Length-188,"KSEF size");
                int n=m.Int(204), table=188+m.Int(220);
                Check(n>0 && n<=4,"KSEF root count");
                var list=new List<San11Effects.Layer>();
                for(int j=0;j<n;j++) San11Effects.SystemAt(m,188+m.Int(table+4*j),0,list);
                var expected=new SortedSet<int>();
                foreach(var layer in list) expected.Add(layer.Image);
                string label="Fx"+id;
                var frames=AssetDatabase.LoadAssetAtPath<TextAsset>(Root+"Effects/"+label+".bytes");
                Check(frames,label+" 缺少逐帧数据，请先运行 Tools/San11Troops 下的采样工具");
                var bytes=frames.bytes;
                int Header(int offset)=>BitConverter.ToInt32(bytes,offset);
                Check(bytes.Length>=152 && bytes.Length%76==0 && Header(0)==0x32465853 &&
                    Header(4)==id && Header(8)==m.Length && Header(12)==bytes.Length/76-1 &&
                    Header(20)==60,label+" 采样文件头错误");
                var data=frames.GetData<San11TroopEffect.Sample>();
                var actual=new SortedSet<int>();
                int end=data[data.Length-1].tick;
                var starts=new int[end+2];
                int cursor=1, peak=0;
                for(int tick=0;tick<=end;tick++)
                {
                    starts[tick]=cursor;
                    while(cursor<data.Length && data[cursor].tick==tick)
                    {
                        var s=data[cursor++];
                        Check(s.type<=3 && s.blend<=1 && s.width>0 && s.height>0 &&
                            s.position.sqrMagnitude<10000 && (s.tint>>24)>0,label);
                        actual.Add(s.image);
                    }
                    peak=Math.Max(peak,cursor-starts[tick]);
                }
                starts[end+1]=cursor;
                Check(cursor==data.Length && peak==Header(16) && actual.SetEquals(expected),
                    label+" 帧顺序、峰值或贴图与 KSEF 不符");
                captures.Add(id,(frames,starts));
                images.UnionWith(actual);
            }
            var textures=new List<Texture2D>();
            regions=new Vector4[images.Max+1];
            var atlas=new Texture2D(2,2,TextureFormat.RGBA32,false){wrapMode=TextureWrapMode.Clamp};
            try
            {
                foreach(int image in images)
                {
                    var pixels=source.Pixels(out int w,out int h,image);
                    textures.Add(Texture(pixels,w,h));
                }
                var rects=atlas.PackTextures(textures.ToArray(),4,2048,false);
                int i=0;
                foreach(int image in images)
                {
                    var r=rects[i++];
                    regions[image]=new Vector4(r.x,r.y,r.width,r.height);
                }
            }
            finally { foreach(var tex in textures) Object.DestroyImmediate(tex); }
            atlas=Save(atlas,"Effects/Atlas.asset");
            Material Blend(bool additive)
            {
                var m=new Material(shader){mainTexture=atlas,enableInstancing=true,renderQueue=additive?3010:3000};
                m.SetFloat("_Write",0);
                m.SetFloat("_Cutoff",.004f);
                m.SetFloat("_Src",(int)BlendMode.SrcAlpha);
                m.SetFloat("_Dst",(int)(additive?BlendMode.One:BlendMode.OneMinusSrcAlpha));
                return Save(m,"Effects/"+(additive?"Add":"Alpha")+".mat");
            }
            alpha=Blend(false);
            add=Blend(true);
            foreach(var pair in captures)
            {
                result[pair.Key]=Prefab<San11TroopEffect>("Effects/Fx"+pair.Key,fx=>{
                    fx.number=pair.Key;
                    fx.frames=pair.Value.frames;
                    fx.starts=pair.Value.starts;
                    fx.duration=(fx.starts.Length-1)/60f;
                });
            }
        }
    }
}
