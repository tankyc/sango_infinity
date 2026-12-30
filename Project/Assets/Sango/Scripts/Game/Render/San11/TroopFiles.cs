using System;
using System.Collections.Generic;
using System.Text;
using Newtonsoft.Json;
using Sango.Core.San11;
using Sango.Workshop;
using UnityEngine;
using static Sango.Workshop.WorkshopData;
using IO = System.IO;
using UObj = UnityEngine.Object;

namespace Sango.Render
{
    // Only instances are rebound. Never change a prefab, shared sheet, or a pooled
    // shell's original material. A map and both previewers use the same file search.
    internal sealed class TroopFiles : IDisposable
    {
        static Dictionary<string,string> defaults;
        static readonly Dictionary<string,(long time,long size,string path)> unchanged = new();
        static readonly Dictionary<(UObj,string,string),Assets> active = new();

        static System.Threading.Tasks.Task<List<File>> checking;

        static Dictionary<string,string> Defaults()
        {
            if (defaults != null) return defaults;
            var json = Resources.Load<TextAsset>("TroopDefaults");
            return defaults = json ? JsonConvert.DeserializeObject<Dictionary<string,string>>(json.text) : new();
        }

        // 地图加载期间只在主线程解析路径和资源。后台只读文件并核对原版内容，
        // 不创建贴图，不占用兵模池。专项替换和缺失文件仍走绑定时的常规查找。
        internal static void PrepareSoldiers()
        {
            CollectCheckedFiles();
            if (checking != null) return;
            try
            {
                var candidates = new List<(File file, string expected)>(28);
                var hashes = Defaults();
                for (int type = 1; type <= 5; type++)
                {
                    string prefix = "Soldiers/Unit" + type;
                    Add(prefix + ".png");
                    Add(prefix + ".json");
                }
                // 攻城器、船和运输队同样在首次出兵时同步绑定。仅检查内置清单里的
                // 常规兵模，不扫描模组目录，也不提前读取整套特殊兵种。
                foreach (string key in hashes.Keys)
                {
                    if ((key.StartsWith("Siege/", StringComparison.Ordinal) ||
                         key.StartsWith("Ships/", StringComparison.Ordinal) ||
                         key.StartsWith("Transport/", StringComparison.Ordinal)) &&
                        (key.EndsWith(".glb", StringComparison.Ordinal) || key.EndsWith(".png", StringComparison.Ordinal)))
                        Add(key);
                }
                if (candidates.Count == 0) return;
                checking = System.Threading.Tasks.Task.Run(() =>
                {
                    var matches = new List<File>(candidates.Count);
                    foreach (var (file, expected) in candidates)
                    {
                        try
                        {
                            // 预检只为命中原版文件。大尺寸替换留到实际绑定，沿用各自的读取上限。
                            if (TroopFileHash.Digest(Read(file.path, 2 << 20)) == expected) matches.Add(file);
                        }
                        catch (IO.IOException) { } // 文件在加载期间被替换，下次绑定重新检查。
                        catch (UnauthorizedAccessException) { }
                        catch (IO.InvalidDataException) { }
                    }
                    return matches;
                });

                void Add(string key)
                {
                    if (!hashes.TryGetValue(key, out var hash)) return;
                    var file = new File(key);
                    if (file.stamp != null) candidates.Add((file, hash));
                }
            }
            catch (Exception e) { Debug.LogWarning($"跳过兵模预检 · {e.Message}"); }
        }

        // 绑定不等待磁盘。只发布核对时的路径、大小和时间，File 构造时还会匹配当前版本。
        internal static bool CollectCheckedFiles()
        {
            if (checking == null) return true;
            if (!checking.IsCompleted) return false;
            var completed = checking;
            checking = null;
            if (completed.IsFaulted)
                Debug.LogWarning($"跳过兵模预检 · {completed.Exception.GetBaseException().Message}");
            else if (!completed.IsCanceled)
                foreach (var file in completed.Result) file.MarkOriginal();
            return true;
        }

        readonly struct File
        {
            internal readonly string key,path,stamp;
            readonly long size,time;
            internal File(string key)
            {
                this.key=key;
                path=Sango.Path.FindFileExact(San11TroopLibrary.Root+key);
                stamp=null;
                size=time=0;
                if (path==null) return;
                var info=new IO.FileInfo(path);
                size=info.Length;
                time=info.LastWriteTimeUtc.Ticks;
                if (unchanged.TryGetValue(key,out var old) && old==(time,size,path)) return;
                stamp=path+"|"+size+"|"+time;
            }
            internal void MarkOriginal() => unchanged[key] = (time, size, path);
            internal byte[] ReadChanged(int limit)
            {
                if (stamp==null) return null;
                var bytes=Read(path,limit);
                // Stock files already exist as optimized Unity objects. Verify content once
                // per revision and reuse those objects until a replacement actually differs.
                if (!Defaults().TryGetValue(key,out var hash) || hash!=TroopFileHash.Digest(bytes)) return bytes;
                MarkOriginal();
                return null;
            }
        }

        sealed class Assets
        {
            internal int references;
            internal Mesh mesh;
            internal AnimationClip[] clips;
            internal Material material;
            internal San11SoldierSheet sheet;
            readonly List<UObj> owned=new();
            long pixels;
            internal void Dispose()
            {
                foreach(var item in owned) San11Renderer.Free(item);
                owned.Clear();
            }
            Texture2D Decode(byte[] png)
            {
                var size=UnitVisual.ImageSize(png);
                pixels+=(long)size.x*size.y;
                Require(pixels<=32L<<20,"兵模贴图合计过大");
                var t=UnitVisual.LoadImage(png,size);
                owned.Add(t);
                return t;
            }
            internal void Load(San11MapUnit unit, Renderer renderer, byte[] png,byte[] data)
            {
                Texture2D tex=png!=null ? Decode(png) : null;
                if (unit && unit.sheet)
                {
                    var basis=unit.sheet;
                    sheet=UObj.Instantiate(basis);
                    owned.Add(sheet);
                    var atlas=tex ? tex : basis.material.mainTexture;
                    bool upright=tex || basis.tracks[0].keys[0].uv.y>basis.tracks[0].keys[0].uv.w;
                    var frames=data==null ? TroopSheetFile.From(basis) :
                        JsonUtility.FromJson<TroopSheetFile>(Encoding.UTF8.GetString(data));
                    frames.Apply(sheet,atlas,upright);
                    if (tex)
                    {
                        tex.wrapMode=TextureWrapMode.Clamp;
                        tex.filterMode=basis.material.mainTexture.filterMode;
                        material=new Material(basis.material) { mainTexture=tex };
                        owned.Add(material);
                        sheet.material=material;
                    }
                    return;
                }
                if (data!=null)
                {
                    using var model=new BlenderModel(data,tex,Decode,true);
                    mesh=model.MapMesh(renderer as SkinnedMeshRenderer,owned.Add);
                    if (unit) clips=model.MapClips(unit,owned.Add);
                    tex=model.MapTexture;
                }
                if (tex)
                {
                    material=new Material(renderer.sharedMaterial);
                    owned.Add(material);
                    if (material.HasProperty("_MainTex")) material.SetTexture("_MainTex",tex);
                    if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap",tex);
                }
            }
        }

        static string Key(San11MapUnit unit)
        {
            if (!unit.sheet)
            {
                var mesh=unit.GetComponent<SkinnedMeshRenderer>().sharedMesh;
                return (unit.IsShip ? "Ships/" : "Siege/")+mesh.name;
            }
            string name=unit.sheet.name;
            if (!name.EndsWith("Frames",StringComparison.Ordinal)) return null;
            name=name.Substring(0,name.Length-6);
            return (name.StartsWith("Unit",StringComparison.Ordinal) ? "Soldiers/" : "Specials/")+name;
        }

        internal static TroopFiles Bind(San11MapUnit unit) =>
            Bind(unit,unit.sheet ? null : unit.GetComponent<SkinnedMeshRenderer>(),Key(unit));

        internal static TroopFiles Transport(GameObject shell,int type)
        {
            if (type is not (6 or 7) || !shell || shell.name!="Troops"+type && shell.name!="Troops"+type+"(Clone)") return null;
            var root=shell.transform.Find("default");
            var body=root ? root.GetComponent<MeshRenderer>() : null;
            return body && body.GetComponent<MeshFilter>() ? Bind(null,body,"Transport/Troops"+type) : null;
        }

        static TroopFiles Bind(San11MapUnit unit,Renderer renderer,string key)
        {
            if (key==null || key.Contains("..") || key.Contains("\\") || key.Contains(":") || key.IndexOf('/')!=key.LastIndexOf('/')) return null;
            bool sprite=unit && unit.sheet;
            try
            {
                CollectCheckedFiles();
                var image=new File(key+".png");
                var file=new File(key+(sprite ? ".json" : ".glb"));
                if (image.stamp==null && file.stamp==null) return null;
                UObj basis=sprite ? unit.sheet : renderer.sharedMaterial;
                var id=(basis,image.stamp,file.stamp);
                if (!active.TryGetValue(id,out var assets))
                {
                    var png=image.ReadChanged(16<<20);
                    var data=file.ReadChanged(sprite ? 2<<20 : 48<<20);
                    if (png==null && data==null) return null;
                    // Use the same key on subsequent binds even if one file was stock.
                    id=(basis,png==null?null:image.stamp,data==null?null:file.stamp);
                    if (!active.TryGetValue(id,out assets))
                    {
                        assets=new Assets();
                        try { assets.Load(unit,renderer,png,data); }
                        catch { assets.Dispose(); throw; }
                        active.Add(id,assets);
                    }
                }
                return new TroopFiles(unit,renderer,id,assets);
            }
            catch(Exception ex)
            {
                Debug.LogWarning($"跳过兵模替换 {key}，保留内置资源 · {ex.Message}");
                return null;
            }
        }

        readonly (UObj,string,string) id;
        readonly Renderer renderer;
        readonly MeshFilter filter;
        readonly San11MapUnit unit;
        readonly San11SoldierSheet sheet;
        readonly Material material;
        readonly Mesh mesh;
        readonly AnimationClip[] clips;
        Assets assets;

        TroopFiles(San11MapUnit unit, Renderer renderer, (UObj,string,string) id, Assets assets)
        {
            this.assets=assets;
            this.id=id;
            this.renderer=renderer;
            this.unit=unit;
            assets.references++;
            if (unit)
            {
                sheet=unit.sheet;
                clips=unit.clips;
                if (assets.sheet) unit.sheet=assets.sheet;
                if (assets.clips!=null) unit.clips=assets.clips;
            }
            if (!renderer) return;
            material=renderer.sharedMaterial;
            if (assets.material) renderer.sharedMaterial=assets.material;
            if (!assets.mesh) return;
            if (renderer is SkinnedMeshRenderer skin)
            {
                mesh=skin.sharedMesh;
                skin.sharedMesh=assets.mesh;
            }
            else
            {
                filter=renderer.GetComponent<MeshFilter>();
                mesh=filter.sharedMesh;
                filter.sharedMesh=assets.mesh;
            }
        }

        public void Dispose()
        {
            if (assets==null) return;
            if (unit) { unit.sheet=sheet; unit.clips=clips; }
            if (renderer)
            {
                renderer.sharedMaterial=material;
                if (filter) filter.sharedMesh=mesh;
                if (mesh && renderer is SkinnedMeshRenderer skin) skin.sharedMesh=mesh;
            }
            if (--assets.references==0)
            {
                active.Remove(id);
                assets.Dispose();
            }
            assets=null;
        }
    }
}
