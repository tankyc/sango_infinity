using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Sango.Core.San11;
using Sango.Render;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using IO = System.IO;
using UObj = UnityEngine.Object;

namespace Sango.EditorTools
{
    public static class TroopFileExporter
    {
        internal static string Folder => IO.Path.GetFullPath(IO.Path.Combine(Application.dataPath,"../../Build/Content/Assets/Troops"));
        const string HashFile = "Assets/Sango/Resources/TroopDefaults.json";
        static byte[] Json(object obj) => Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(obj, Formatting.Indented));

        [MenuItem("Sango/部队表现/导出可替换兵模到 Assets/Troops")]
        public static void Export()
        {
            var bank=AssetDatabase.LoadAssetAtPath<San11TroopLibrary>(San11TroopImporter.Root+"Catalog.asset");
            if (!bank) throw new IO.FileNotFoundException("请先导入本体部队动画和特效");
            var files=new SortedDictionary<string,byte[]>(StringComparer.Ordinal);
            var units=new List<object>();
            void Sprite(int id,string key,San11MapUnit unit)
            {
                var sheet=unit.sheet;
                var info=TroopSheetFile.From(sheet);
                string png=San11TroopImporter.Root+key+".png";
                if (IO.File.Exists(png)) files[key+".png"]=IO.File.ReadAllBytes(png);
                else
                {
                    var tex=(Texture2D)sheet.material.mainTexture;
                    var flipped=new Texture2D(tex.width,tex.height,TextureFormat.RGBA32,false);
                    try
                    {
                        var pixels=tex.GetPixels32();
                        var copy=new Color32[pixels.Length];
                        for (int y=0;y<tex.height;y++)
                            Array.Copy(pixels,y*tex.width,copy,(tex.height-1-y)*tex.width,tex.width);
                        flipped.SetPixels32(copy);
                        flipped.Apply(false);
                        files[key+".png"]=flipped.EncodeToPNG();
                    }
                    finally { UObj.DestroyImmediate(flipped); }
                }
                files[key+".json"]=Json(info);
                units.Add(new {id,key,source=sheet.entry,frames=info.tracks.Sum(t=>t.frames.Length)});
            }
            for (int i=1;i<=5;i++) Sprite(i,"Soldiers/Unit"+i,bank.Unit(i));
            foreach (var style in SpecialSoldierImporter.Styles) Sprite(style.id,style.Prefix,SpecialSoldierImporter.Load(style));

            var scene=EditorSceneManager.NewPreviewScene();
            try
            {
                var anchor=new GameObject("Export");
                SceneManager.MoveGameObjectToScene(anchor,scene);
                foreach (var spec in San11TroopTables.Models)
                {
                    var rig=UObj.Instantiate(bank.Unit(spec.type),anchor.transform,false);
                    var skin=rig.GetComponent<SkinnedMeshRenderer>();
                    string key=(rig.IsShip?"Ships/":"Siege/")+spec.mesh;
                    var png=((Texture2D)skin.sharedMaterial.mainTexture).EncodeToPNG();
                    files[key+".png"]=png;
                    files[key+".glb"]=new TroopGlb().Write(skin.sharedMesh,png,rig);
                    units.Add(new { id=spec.type,key,source=spec.mesh,slots=rig.clips.Select(c=>c.name).ToArray() });
                }
                for(int id=6;id<=7;id++)
                {
                    string key="Transport/Troops"+id;
                    var shell=AssetDatabase.LoadAssetAtPath<GameObject>(San11TroopImporter.Root+key+".prefab");
                    var body=shell.transform.Find("default");
                    var tex=body.GetComponent<MeshRenderer>().sharedMaterial.GetTexture("_MainTex");
                    var png=IO.File.ReadAllBytes(AssetDatabase.GetAssetPath(tex));
                    files[key+".png"]=png;
                    files[key+".glb"]=new TroopGlb().Write(body.GetComponent<MeshFilter>().sharedMesh,png);
                    units.Add(new {id,key,source=2219});
                }
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
            files["Catalog.json"]=Json(new { version=1,archive=bank.archiveSha256,units });
            var hashes=files.ToDictionary(p=>p.Key,p=>TroopFileHash.Digest(p.Value));
            var old=IO.File.Exists(HashFile) ? JsonConvert.DeserializeObject<Dictionary<string,string>>(IO.File.ReadAllText(HashFile))
                : new Dictionary<string,string>();
            // Preserve the native entries independently of the editable exports.
            using(var archive=new San11Archive(IO.Path.Combine(Folder,"../san11pkres.bin")))
            {
                for(int id=2195;id<=2236;id++)
                {
                    var entry=archive.Read(id,"");
                    var bytes=new byte[entry.Length];
                    for(int j=0;j<bytes.Length;j++) bytes[j]=entry.Byte(j);
                    string kind=Encoding.ASCII.GetString(bytes,0,4).ToLowerInvariant();
                    if(kind!="wftx" && kind!="aimg" && kind!="wkmd" && kind!="link")
                        throw new IO.InvalidDataException("未知兵模条目 "+id);
                    files["Source/"+id+"."+kind]=bytes;
                    if (id!=2236) continue;
                    int count=entry.Int(4);
                    if (kind!="link" || count!=75) throw new IO.InvalidDataException("兵模动作库版本不匹配");
                    for (int i=0;i<count;++i)
                    {
                        int offset=entry.Int(16+8*i), length=entry.Int(20+8*i);
                        entry.Range(offset,1,length);
                        if (length<8 || Encoding.ASCII.GetString(bytes,offset,8)!="FCVD0022")
                            throw new IO.InvalidDataException("兵模动作头无效 "+i);
                        var action=new byte[length];
                        Buffer.BlockCopy(bytes,offset,action,0,length);
                        files[$"Source/2236/{i:D2}.fcvd"]=action;
                    }
                }
            }
            int saved=0;
            foreach(var pair in files)
            {
                string path=IO.Path.Combine(Folder,pair.Key);
                if(IO.File.Exists(path))
                {
                    var current=IO.File.ReadAllBytes(path);
                    if(current.AsSpan().SequenceEqual(pair.Value)) continue;
                    if(!old.TryGetValue(pair.Key,out var previous) || previous!=TroopFileHash.Digest(current))
                    {
                        Debug.LogWarning("保留已修改的兵模文件 "+path);
                        continue;
                    }
                }
                Sango.Workshop.WorkshopData.Write(path,pair.Value);
                ++saved;
            }
            var manifest=Json(new SortedDictionary<string,string>(hashes,StringComparer.Ordinal));
            if(!IO.File.Exists(HashFile) || !IO.File.ReadAllBytes(HashFile).AsSpan().SequenceEqual(manifest))
            {
                Sango.Workshop.WorkshopData.Write(HashFile,manifest);
                AssetDatabase.ImportAsset(HashFile);
            }
            Debug.Log($"兵模导出完成 · {units.Count} 兵种 · {files.Count} 文件 · 更新 {saved} · {Folder}");
        }
    }
}
