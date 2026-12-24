using System;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Sango.Core;
using Sango.EditorTools;
using Sango.Render;
using Sango.Render.Model;
using Sango.Workshop;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using IO = System.IO;
using Obj = UnityEngine.Object;

namespace Sango.Tests.EditMode
{
    public sealed class TroopFileTests
    {
        string root, previous;
        static readonly PropertyInfo Custom=typeof(Sango.Path).GetProperty(nameof(Sango.Path.CustomEditRootPath));
        San11TroopLibrary bank;
        Scene scene;
        GameObject anchor;
        static string Source(string file) => IO.Path.Combine(TroopFileExporter.Folder,file);

        [SetUp]
        public void SetUp()
        {
            previous=Sango.Path.CustomEditRootPath;
            root=IO.Path.Combine(Application.temporaryCachePath,"TroopFiles-"+Guid.NewGuid().ToString("N"));
            IO.Directory.CreateDirectory(root);
            Custom.SetValue(null,root);
            bank=AssetDatabase.LoadAssetAtPath<San11TroopLibrary>(San11TroopImporter.Root+"Catalog.asset");
            scene=EditorSceneManager.NewPreviewScene();
            anchor=new GameObject("Troop replacements");
            SceneManager.MoveGameObjectToScene(anchor,scene);
        }

        [TearDown]
        public void TearDown()
        {
            if (scene.IsValid()) EditorSceneManager.ClosePreviewScene(scene);
            Custom.SetValue(null,previous);
            if (IO.Directory.Exists(root)) IO.Directory.Delete(root,true);
        }

        string Replace(string file,byte[] data)
        {
            string path=IO.Path.Combine(root,San11TroopLibrary.Root,file);
            WorkshopData.Write(path,data);
            return path;
        }

        [Test]
        public void AllConfiguredTypesAndFramesAreExported()
        {
            var catalog=JObject.Parse(IO.File.ReadAllText(Source("Catalog.json")));
            var rows=JObject.Parse(IO.File.ReadAllText(Source("../../Data/Common/TroopTypes.json")))["TroopTypes"];
            CollectionAssert.AreEquivalent(Enumerable.Range(1,26),catalog["units"].Select(t=>(int)t["id"]));
            foreach (var unit in catalog["units"])
            {
                string key=(string)unit["key"];
                string model=San11TroopLibrary.Root+key+".prefab";
                var row=rows.Children<JProperty>().Single(r=>(int)r.Value["Id"]==(int)unit["id"]);
                Assert.AreEqual(model,(string)row.Value["model"]);
                var obj=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Mods/Content/"+model);
                Assert.IsTrue(obj,model);
                Assert.IsTrue(IO.File.Exists(Source(key+".png")));
                if (unit["frames"]==null)
                {
                    Assert.IsTrue(IO.File.Exists(Source(key+".glb")));
                    continue;
                }
                var source=obj.GetComponent<San11MapUnit>().sheet;
                var map=JsonUtility.FromJson<TroopSheetFile>(IO.File.ReadAllText(Source(key+".json")));
                var sheet=Obj.Instantiate(source);
                try
                {
                    map.Apply(sheet,source.material.mainTexture,source.tracks[0].keys[0].uv.y>source.tracks[0].keys[0].uv.w);
                    for(int i=0;i<66;i++)
                    {
                        var original=source.tracks[i].keys;
                        var restored=sheet.tracks[i].keys;
                        Assert.AreEqual(original.Length,restored.Length);
                        for(int k=0;k<original.Length;k++)
                        {
                            Assert.AreEqual(original[k].uv,restored[k].uv,key);
                            Assert.AreEqual(original[k].center,restored[k].center);
                            Assert.AreEqual(original[k].end,restored[k].end,1e-5f);
                        }
                    }
                }
                finally { Obj.DestroyImmediate(sheet); }
            }
        }

        [Test]
        public void SpriteModSharedByMapAndBothPreviewsRestoresOnRelease()
        {
            string key="Soldiers/Unit2";
            var file=JsonUtility.FromJson<TroopSheetFile>(IO.File.ReadAllText(Source(key+".json")));
            file.pixelSize=.145f;
            var path=Replace(key+".json",System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(file)));
            var type=new TroopType { Id=2,kind=2,model=San11TroopLibrary.Root+key+".prefab" };
            string shellPath=San11TroopLibrary.ResolveModel(type,true,out var original);
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Mods/Content/"+shellPath);
            var shell=Obj.Instantiate(prefab,anchor.transform,false).GetComponent<TroopModel>();
            var troop=new Troop { Id=12, LandTroopType=type };
            shell.BindUnit(troop,original);
            var clone=shell.Unit;
            Assert.AreEqual(.145f,clone.sheet.pixelSize,1e-5f);
            Assert.AreNotSame(original.sheet,clone.sheet);
            using(var preview=new MapTroopPreview(type,true))
            using(var stage=new TroopStage(bank,TroopExample.All[0],false,false,original))
            {
                Assert.AreSame(clone.sheet,preview.Unit.sheet);
                Assert.AreSame(clone.sheet,stage.attacker.sheet);
                shell.BindUnit(troop,null);
                Assert.AreSame(original.sheet,clone.sheet);
                Assert.IsTrue(preview.Unit.sheet);
            }
            IO.File.Delete(path);
            using var restored=new MapTroopPreview(type,true);
            Assert.AreSame(original.sheet,restored.Unit.sheet);
        }

        [Test]
        public void BrokenSheetDoesNotMutateOriginalOrPoisonNextBind()
        {
            const string key="Soldiers/Unit2.json";
            var original=bank.Unit(2);
            var unit=Obj.Instantiate(original,anchor.transform,false);
            Replace(key,System.Text.Encoding.UTF8.GetBytes("{}"));
            UnityEngine.TestTools.LogAssert.Expect(LogType.Warning,new System.Text.RegularExpressions.Regex("跳过兵模替换 Soldiers/Unit2"));
            Assert.IsNull(TroopFiles.Bind(unit));
            Assert.AreSame(original.sheet,unit.sheet);
            var valid=TroopSheetFile.From(unit.sheet);
            valid.pixelSize=.185f;
            Replace(key,System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(valid)));
            using(var lease=TroopFiles.Bind(unit))
            {
                Assert.NotNull(lease);
                Assert.AreEqual(.185f,unit.sheet.pixelSize,1e-6f);
            }
            Assert.AreSame(original.sheet,unit.sheet);
        }

        [Test]
        public void TextureOnlyOverrideUsesUprightFileCoordinates()
        {
            var source=bank.Unit(1);
            var image=new Texture2D(2,2);
            try
            {
                Assert.IsTrue(image.LoadImage(IO.File.ReadAllBytes(Source("Soldiers/Unit1.png"))));
                image.SetPixel(0,0,Color.magenta);
                image.Apply();
                Replace("Soldiers/Unit1.png",image.EncodeToPNG());
            }
            finally { Obj.DestroyImmediate(image); }
            var actor=Obj.Instantiate(source,anchor.transform,false);
            using(var lease=TroopFiles.Bind(actor))
            {
                Assert.NotNull(lease);
                var key=actor.sheet.tracks[6].keys[0];
                var orig=source.sheet.tracks[6].keys[0];
                Assert.AreEqual(1-orig.uv.y,key.uv.y,1e-6f);
                Assert.AreEqual(1-orig.uv.w,key.uv.w,1e-6f);
                Assert.AreNotSame(source.sheet.material.mainTexture,actor.sheet.material.mainTexture);
            }
            Assert.AreSame(source.sheet,actor.sheet);
        }

        void EditedModel(string key)
        {
            var bytes=IO.File.ReadAllBytes(Source(key+".glb"));
            // Change only the generator string to exercise the replacement path without
            // changing the geometry being compared.
            int offset=System.Text.Encoding.ASCII.GetString(bytes,20,BitConverter.ToInt32(bytes,12)).IndexOf("Sango Troop Export",StringComparison.Ordinal);
            Assert.GreaterOrEqual(offset,0);
            bytes[20+offset]=(byte)'s';
            Replace(key+".glb",bytes);
        }

        [TestCase(6)]
        [TestCase(7)]
        public void TransportReplacementRestoresSharedMesh(int id)
        {
            string key="Transport/Troops"+id;
            EditedModel(key);
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(San11TroopImporter.Root+key+".prefab");
            var shell=Obj.Instantiate(prefab,anchor.transform,false);
            var filter=shell.transform.Find("default").GetComponent<MeshFilter>();
            var mesh=filter.sharedMesh;
            using(var binding=TroopFiles.Transport(shell,id))
            {
                Assert.IsNotNull(binding);
                Assert.AreNotSame(mesh,filter.sharedMesh);
                Assert.AreEqual(mesh.vertexCount,filter.sharedMesh.vertexCount);
            }
            Assert.AreSame(mesh,filter.sharedMesh);
        }

        [TestCase(8)]
        [TestCase(9)]
        [TestCase(10)]
        [TestCase(11)]
        [TestCase(12)]
        [TestCase(13)]
        [TestCase(14)]
        public void ModelRoundTripKeepsEveryAnimatedVertex(int id)
        {
            var source=bank.Unit(id);
            var a=Obj.Instantiate(source,anchor.transform,false);
            var b=Obj.Instantiate(source,anchor.transform,false);
            var left=a.GetComponent<SkinnedMeshRenderer>();
            var right=b.GetComponent<SkinnedMeshRenderer>();
            string key=(a.IsShip?"Ships/":"Siege/")+left.sharedMesh.name;
            EditedModel(key);
            using var files=TroopFiles.Bind(b);
            Assert.IsNotNull(files,key);
            Assert.AreNotSame(left.sharedMesh,right.sharedMesh);
            Assert.AreEqual(left.sharedMesh.vertexCount,right.sharedMesh.vertexCount);
            CollectionAssert.AreEqual(left.sharedMesh.triangles,right.sharedMesh.triangles);
            var baked=new Mesh();
            try
            {
                for(int i=0;i<8;i++)
                {
                    Assert.AreNotSame(a.clips[i],b.clips[i]);
                    Assert.AreEqual(a.clips[i].length,b.clips[i].length,.0001f);
                    foreach(float f in new[]{0f,.35f,.95f})
                    {
                        float t=Mathf.Round(a.clips[i].length*f*60)/60;
                        a.clips[i].SampleAnimation(a.gameObject,t);
                        b.clips[i].SampleAnimation(b.gameObject,t);
                        left.BakeMesh(baked);
                        var v=baked.vertices;
                        right.BakeMesh(baked);
                        var u=baked.vertices;
                        float max=0;
                        for(int j=0;j<u.Length;j++) max=Mathf.Max(max,Vector3.Distance(v[j],u[j]));
                        Assert.Less(max,.002f,key+" "+i+" "+t);
                    }
                }
            }
            finally { Obj.DestroyImmediate(baked); }
        }
    }
}
