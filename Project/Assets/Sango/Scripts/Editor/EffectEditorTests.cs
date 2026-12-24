using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Sango.Core.San11;
using Sango.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using IO=System.IO;
using Obj=UnityEngine.Object;

namespace Sango.Tests.EditMode
{
    public sealed class EffectEditorTests
    {
        string root,assets;
        EffectLibrary bank;
        EffectEditor editor;
        [SetUp]
        public void SetUp()
        {
            root=IO.Path.Combine(Application.temporaryCachePath,"EffectTest_"+Guid.NewGuid().ToString("N"));
            assets=IO.Path.GetFullPath(IO.Path.Combine(Application.dataPath,"../../Build/Content/Assets"));
            bank=new EffectLibrary(assets,root);
        }

        [TearDown]
        public void TearDown()
        {
            if (editor) Obj.DestroyImmediate(editor.gameObject);
            if (IO.Directory.Exists(root)) IO.Directory.Delete(root,true);
        }

        [Test]
        public void EveryDefinitionAndPictureMatchesItsLinkEntry()
        {
            string dir=IO.Path.Combine(assets,"Effect","San11Effects");
            if (!IO.Directory.Exists(dir)) Assert.Ignore("Run Tools/San11Effects/Export.mjs to verify loose assets");
            using var pack=new San11Archive(IO.Path.Combine(assets,"san11pkres.bin"));
            Assert.AreEqual(259,bank.Index.effects[125].link);
            Assert.AreEqual(250,bank.Index.effects[129].link);
            var ids=new HashSet<int>();
            var failures=new List<string>();
            for (int key=0;key<246;key++)
            {
                try
                {
                    var entry=bank.Index.effects[key];
                    Assert.IsTrue(ids.Add(entry.link));
                    var data=new Sango.Core.San11.Data(IO.File.ReadAllBytes(IO.Path.Combine(dir,entry.file)));
                    Assert.AreEqual(pack.Read(entry.link,"KSEF0131").EntryTag(),data.EntryTag());
                    var source=bank.Sources(key);
                    var doc=bank.Original(key,source);
                    Assert.Greater(source.Count,0);
                    using var play=new EffectPlayback(bank,doc,source);
                    Assert.IsTrue(Enumerable.Range(0,source.Count).Any(i=>play.Image(i)));
                }
                catch (Exception ex) { failures.Add(key+" "+ex.Message); }
            }
            Assert.IsEmpty(failures,string.Join("\n",failures));
            for (int i=0;i<347;i++)
            {
                var actual=bank.FlatPixels(i,out int w,out int h);
                var src=pack.Read(369+i,"WFTX0010").Pixels(out int a,out int b,-1);
                Assert.AreEqual((a,b),(w,h));
                Assert.IsTrue(actual.SequenceEqual(src),"flat "+i);
            }
        }

        [Test]
        public void MountedEffectsResolveOverridesPerFile()
        {
            string assetsDir=IO.Path.Combine(assets,"Effect","San11Effects");
            if (!IO.Directory.Exists(assetsDir)) Assert.Ignore("Requires exported effects");
            string lower=IO.Path.Combine(root,"lower"),upper=IO.Path.Combine(root,"upper");
            void Place(string mod,int source,int target)
            {
                var dir=IO.Directory.CreateDirectory(IO.Path.Combine(mod,"Assets","Effect","San11Effects"));
                IO.File.Copy(IO.Path.Combine(assetsDir,bank.Index.effects[source].file),
                    IO.Path.Combine(dir.FullName,bank.Index.effects[target].file));
            }
            Place(lower,7,6);
            Place(lower,7,5);
            Place(upper,4,5);
            try
            {
                Sango.Path.AddSearchPath(lower);
                Sango.Path.AddSearchPath(upper);
                var mounted=new EffectLibrary(root:root);
                Assert.AreEqual(1,mounted.Sources(5).Count);
                Assert.AreEqual(3,mounted.Sources(6).Count);
                Sango.Path.RemoveSearchPath(upper);
                Assert.AreEqual(3,mounted.Sources(5).Count);
            }
            finally
            {
                Sango.Path.RemoveSearchPath(upper);
                Sango.Path.RemoveSearchPath(lower);
            }
        }

        [Test]
        public void LooseOnlyAndArchiveOnlyBothReadReorderedDefinition()
        {
            IO.Directory.CreateDirectory(root);
            string dir=IO.Directory.CreateDirectory(IO.Path.Combine(root,"Effect","San11Effects")).FullName;
            var entry=bank.Index.effects[125];
            string packPath=IO.Path.Combine(assets,"san11pkres.bin");
            if (!IO.File.Exists(packPath)) Assert.Ignore("Requires san11pkres.bin");
            var loose=new EffectLibrary(root,root);
            using (var pack=new San11Archive(packPath))
            {
                var def=pack.Read(entry.link,"KSEF0131");
                byte[] data=new byte[def.Length];
                for (int i=0;i<data.Length;i++) data[i]=def.Byte(i);
                IO.File.WriteAllBytes(IO.Path.Combine(dir,entry.file),data);
                Assert.AreEqual(San11Effects.Decode(def).Count,loose.Sources(125).Count);
            }
            // One-entry synthetic pack at the real slot, no loose file.
            var bytes=IO.File.ReadAllBytes(IO.Path.Combine(dir,entry.file));
            IO.File.Delete(IO.Path.Combine(dir,entry.file));
            using (var writer=new IO.BinaryWriter(IO.File.Create(IO.Path.Combine(root,"san11pkres.bin"))))
            {
                writer.Write(0x4B4E494C);
                writer.Write(260);
                writer.Write(1);
                writer.Write(0);
                writer.Write(new byte[259*8]);
                writer.Write(16+8*260);
                writer.Write(bytes.Length);
                writer.Write(bytes);
            }
            Assert.Greater(loose.Sources(125).Count,0);
            Assert.Throws<IO.InvalidDataException>(()=>loose.Sources(129));
        }

        Button Button(string name) => editor.GetComponentsInChildren<Button>()
            .First(b=>b.GetComponentInChildren<Text>().text==name);
        void Click(string name)
        {
            var button=Button(name);
            Assert.IsTrue(button.IsInteractable(),name);
            button.onClick.Invoke();
        }

        [Test]
        public void ImageImportTouchHistoryPersistenceAndPlayback()
        {
            editor=EffectEditor.Show(bank,187);
            Assert.AreEqual(187,editor.Document.key);
            Click("新增");
            int last=1;
            var sample=IO.Path.Combine(root,"source.png");
            IO.Directory.CreateDirectory(root);
            var picture=new Texture2D(8,4,TextureFormat.RGBA32,false);
            picture.SetPixels(Enumerable.Repeat(Color.red,32).ToArray());
            picture.Apply();
            IO.File.WriteAllBytes(sample,picture.EncodeToPNG());
            Obj.DestroyImmediate(picture);
            editor.Pick=(ok,cancel,error)=>ok(sample);
            Click("导入贴图");
            var layer=editor.Document.layers[last];
            Assert.IsNotEmpty(layer.png);
            Assert.AreEqual(2f,layer.width/layer.height,.001);
            Click("动态");
            var columns=editor.GetComponentsInChildren<Slider>().First(v=>v.transform.parent.name=="列数");
            columns.value=2;
            ExecuteEvents.Execute(columns.gameObject,new PointerEventData(null),ExecuteEvents.pointerUpHandler);
            Assert.AreEqual(2,layer.columns);
            Assert.AreEqual(new Vector4(.5f,1,1,0),EffectPlayback.UV(layer,default,.1f,.1f,0));
            var pointer=editor.GetComponentInChildren<UiDesignPointer>();
            var e=new PointerEventData(null) { pointerId=1,position=new Vector2(120,170) };
            pointer.OnPointerDown(e);
            pointer.OnBeginDrag(e);
            e.position+=new Vector2(30,10);
            pointer.OnDrag(e);
            pointer.OnPointerUp(e);
            Assert.Greater(layer.x,0);
            Click("撤销");
            Assert.AreEqual(0,editor.Document.layers[last].x);
            Click("重做");
            Assert.Greater(editor.Document.layers[last].x,0);
            Click("演出停用");
            Click("保存");
            Assert.IsTrue(IO.File.Exists(bank.FileName(187)));
            IO.File.Delete(sample);
            editor.Open(187);
            Assert.IsTrue(editor.Document.applied);
            Assert.AreEqual(layer.png,editor.Document.layers[last].png);
            using (var edits=new EffectOverrides(bank))
            {
                var clip=edits.Get(187);
                Assert.AreEqual(8,clip.Image(last).width);
                Assert.AreSame(clip,edits.Get(187));
                Assert.IsNull(edits.Get(188));
            }
            Click("还原");
            Click("保存");
            using var original=new EffectOverrides(bank);
            Assert.IsNull(original.Get(187));
        }

        [Test]
        public void AmbientSlotsCanBeSelectedByNameFromTheTouchMenu()
        {
            editor=EffectEditor.Show(bank,2000);
            Click("用于演出");
            for (int page=0;page<5;page++) Click("下一页");
            Click("浪花  008");
            Click("保存并启用");
            using var clips=new EffectOverrides(bank);
            Assert.NotNull(clips.Get(8));
            Assert.IsNull(clips.Get(9));
        }

        [Test]
        public void CustomCompositionCanTargetTroopAndBeDisabled()
        {
            editor=EffectEditor.Show(bank,2000);
            Click("粒子");
            foreach (var slider in editor.GetComponentsInChildren<Slider>())
            {
                switch(slider.transform.parent.name)
                {
                    case "数量": slider.value=4; break;
                    case "初速": slider.value=10; break;
                    case "散射角": slider.value=360; break;
                    case "重力": slider.value=2; break;
                    default: continue;
                }
                ExecuteEvents.Execute(slider.gameObject,new PointerEventData(null),ExecuteEvents.pointerUpHandler);
            }
            Click("用于演出");
            Click("地图  036");
            Click("保存并启用");
            Assert.IsTrue(IO.File.Exists(bank.FileName(2000)));
            using var clips=new EffectOverrides(bank);
            var clip=clips.Get(36);
            Assert.NotNull(clip);
            Assert.AreEqual(-1,clip.Design.layers[0].source);
            Assert.IsTrue(clip.Design.applied);
            var layer=clip.Design.layers[0];
            Assert.AreEqual(4,layer.particles);
            var displacement=Vector3.zero;
            for (int i=0;i<4;i++) displacement+=EffectPlayback.Displacement(layer,i,4,1);
            Assert.AreEqual(0,displacement.x,.001f);
            Assert.AreEqual(-4,displacement.y,.001f);
            Assert.IsFalse(editor.Document.applied);
            Assert.AreEqual(2000,editor.Document.key);
            editor.Open(36);
            Click("演出启用");
            Click("保存");
            using var next=new EffectOverrides(bank);
            Assert.IsNull(next.Get(36));
            Assert.IsFalse(UnityEditor.ShaderUtil.ShaderHasError(Resources.Load<Shader>("San11EffectWorld")));
        }

        [Test]
        public void CancelledPickerAndPinchNeverCommitAnEdit()
        {
            editor=EffectEditor.Show(bank,2000);
            Action<string> late=null;
            editor.Pick=(ok,cancel,error)=>late=ok;
            Click("导入贴图");
            Click("取消");
            late("late.png");
            Assert.IsFalse(Button("撤销").IsInteractable());
            var p=editor.GetComponentInChildren<UiDesignPointer>();
            var one=new PointerEventData(null) { pointerId=4 };
            var two=new PointerEventData(null) { pointerId=5,position=new Vector2(100,0) };
            p.OnPointerDown(one);
            p.OnBeginDrag(one);
            one.position=new Vector2(10,0);
            p.OnDrag(one);
            p.OnPointerDown(two);
            two.position=new Vector2(190,0);
            p.OnDrag(two);
            p.OnPointerUp(one);
            p.OnPointerUp(two);
            Assert.AreEqual(Vector2.zero,new Vector2(editor.Document.layers[0].x,editor.Document.layers[0].y));
            Assert.IsFalse(Button("撤销").IsInteractable());
            Assert.AreEqual("2.00×",p.transform.Find("Zoom").GetComponent<Text>().text);
        }

        [Test]
        public void IndependentDesignCanBindAndReloadWithoutOriginalPack()
        {
            bank=new EffectLibrary(root,root);
            using var cache=new EffectOverrides(bank);
            Assert.IsNull(cache.Get(36));
            editor=EffectEditor.Show(bank,2000);
            Click("用于演出");
            Click("地图  036");
            Click("保存并启用");
            Assert.IsTrue(IO.File.Exists(bank.FileName(36)));
            Assert.NotNull(cache.Get(36));
            editor.Open(36);
            Assert.IsTrue(editor.Document.applied);
            Click("演出启用");
            Click("保存");
            Assert.IsNull(cache.Get(36));
        }

        [Test]
        public void SavedChangesInvalidateBothHitsAndMisses()
        {
            using var cache=new EffectOverrides(bank);
            Assert.IsNull(cache.Get(36));
            editor=EffectEditor.Show(bank,36);
            Click("演出停用");
            Click("保存");
            var first=cache.Get(36);
            Assert.NotNull(first);
            Click("复制");
            Click("保存");
            Assert.AreEqual(first.Design.layers.Count+1,cache.Get(36).Design.layers.Count);
            Click("演出启用");
            Click("保存");
            Assert.IsNull(cache.Get(36));
        }

        [Test]
        public void DuplicateAndHistoryKeepTextureAndLayerSelection()
        {
            editor=EffectEditor.Show(bank,187);
            int TextureId() => editor.GetComponentsInChildren<RawImage>().Single(i=>i.name=="Image").texture.GetInstanceID();
            int id=TextureId();
            Click("复制");
            Assert.AreEqual(id,TextureId());
            Click("撤销");
            Assert.AreEqual(id,TextureId());
            Click("重做");
            Assert.AreEqual(id,TextureId());
            Click("显隐");
            Assert.IsTrue(editor.Document.layers[1].hidden);
        }

        [Test]
        public void FailedSaveDoesNotPublishPartialImages()
        {
            editor=EffectEditor.Show(bank,2000);
            editor.Save();
            var doc=bank.Load(2000,0);
            var first=Guid.NewGuid().ToString("N");
            doc.layers[0].png=first;
            doc.layers.Add(new EffectDesign.Layer { png=Guid.NewGuid().ToString("N") });
            var pic=new Texture2D(4,4);
            var pending=new Dictionary<string,byte[]> { [first]=pic.EncodeToPNG() };
            Obj.DestroyImmediate(pic);
            Assert.Throws<IO.FileNotFoundException>(()=>bank.Save(doc,0,pending));
            Assert.IsEmpty(IO.Directory.GetFiles(root,"*.png"));
            Assert.AreEqual(1,bank.Load(2000,0).layers.Count);
        }

        [Test]
        public void FullOfflineLibraryOpensWithoutOverwritingAnySlot()
        {
            bank=new EffectLibrary(root,root);
            for (int i=2000;i<2100;i++) bank.Save(bank.Original(i,bank.Sources(i)),0,null);
            string previous=IO.File.ReadAllText(bank.FileName(2000));
            editor=EffectEditor.Show(bank,36);
            Assert.AreEqual(2000,editor.Document.key);
            Click("新建");
            Assert.AreEqual(2000,editor.Document.key);
            Assert.AreEqual(100,bank.SavedKeys().Count);
            Assert.AreEqual(previous,IO.File.ReadAllText(bank.FileName(2000)));
            Assert.IsFalse(IO.File.Exists(bank.FileName(2000)+".bak"));
        }

        [Test]
        public void FailedJsonCommitRollsBackOnlyNewImages()
        {
            IO.Directory.CreateDirectory(root);
            var pic=new Texture2D(8,4);
            var bytes=pic.EncodeToPNG();
            Obj.DestroyImmediate(pic);
            string shared=Guid.NewGuid().ToString("N"),fresh=Guid.NewGuid().ToString("N");
            var doc=bank.Original(2000,bank.Sources(2000));
            doc.layers[0].png=shared;
            bank.Save(doc,0,new Dictionary<string,byte[]> { [shared]=bytes });
            doc.key=2001;
            doc.layers.Add(new EffectDesign.Layer { image=-1,png=fresh });
            // The directory collision fails the final rename after the PNG write.
            IO.Directory.CreateDirectory(bank.FileName(2001));
            uint revision=EffectLibrary.Revision(2001);
            Exception error=Assert.Catch(()=>bank.Save(doc,0,new Dictionary<string,byte[]> { [fresh]=bytes }));
            Assert.IsTrue(error is IO.IOException || error is UnauthorizedAccessException,error.Message);
            Assert.IsFalse(IO.File.Exists(IO.Path.Combine(root,fresh+".png")));
            CollectionAssert.AreEqual(bytes,IO.File.ReadAllBytes(IO.Path.Combine(root,shared+".png")));
            Assert.IsEmpty(IO.Directory.GetFiles(root,"*.tmp"));
            Assert.AreEqual(revision,EffectLibrary.Revision(2001));
        }

        [Test]
        public void InvalidTemplateNumberRecoversLastValidVersion()
        {
            editor=EffectEditor.Show(bank,187);
            editor.Save();
            Click("复制");
            editor.Save();
            var damaged=bank.Load(187);
            damaged.layers[0].source=95;
            IO.File.WriteAllText(bank.FileName(187),JsonUtility.ToJson(damaged));
            var previous=IO.File.ReadAllText(bank.FileName(187)+".bak");
            editor.Open(187);
            Assert.AreEqual(0,editor.Document.layers[0].source);
            editor.Save();
            Assert.AreEqual(previous,IO.File.ReadAllText(bank.FileName(187)+".bak"));
            Assert.IsTrue(IO.File.Exists(bank.FileName(187)+".damaged"));
        }

        [Test]
        public void LostImageCanBeRepairedWithoutLosingTheDocument()
        {
            editor=EffectEditor.Show(bank,2000);
            IO.Directory.CreateDirectory(root);
            string path=IO.Path.Combine(root,"sample.png");
            var pic=new Texture2D(8,4);
            IO.File.WriteAllBytes(path,pic.EncodeToPNG());
            Obj.DestroyImmediate(pic);
            editor.Import(path);
            editor.Save();
            IO.File.Delete(IO.Path.Combine(root,editor.Document.layers[0].png+".png"));
            editor.Open(2000);
            Assert.Throws<IO.FileNotFoundException>(()=>editor.Save());
            Click("还原贴图");
            editor.Save();
            Assert.IsEmpty(bank.Load(2000,0).layers[0].png);
        }

        [Test]
        public void BrokenJsonOffersPreviousSaveWithoutReactivatingIt()
        {
            editor=EffectEditor.Show(bank,36);
            Click("演出停用");
            Click("保存");
            int original=editor.Document.layers.Count;
            Click("复制");
            Click("保存");
            IO.File.WriteAllText(bank.FileName(36),"{broken");
            editor.Open(36);
            Assert.AreEqual(original,editor.Document.layers.Count);
            Assert.IsFalse(editor.Document.applied);
            Assert.AreEqual("{broken",IO.File.ReadAllText(bank.FileName(36)));
            editor.Save();
            Assert.AreEqual(original,bank.Load(36,bank.Sources(36).Count).layers.Count);
        }

        [Test]
        public void PartialLibraryKeepsWorkingThumbnails()
        {
            var dir=IO.Directory.CreateDirectory(IO.Path.Combine(root,"Effect","San11Effects")).FullName;
            IO.File.Copy(IO.Path.Combine(assets,"Effect","San11Effects","effect_tex000.wft"),IO.Path.Combine(dir,"effect_tex000.wft"));
            bank=new EffectLibrary(root,root);
            editor=EffectEditor.Show(bank,2000);
            Click("特效库");
            Click("平面图片");
            var image=editor.GetComponentsInChildren<RawImage>().Single(i=>i.name=="Thumbnail");
            Assert.LessOrEqual(image.texture.width,196);
            Assert.LessOrEqual(image.texture.height,80);
            Click("平面图 000");
            Assert.AreEqual(1000,editor.Document.key);
        }

        [Test]
        public void NumberPadEditsSignedDecimalsAsOneUndoStep()
        {
            editor=EffectEditor.Show(bank,2000);
            Click("变换");
            void Key(string key)
            {
                var pad=editor.transform.Find("SafeArea/Modal/Dialog");
                Assert.IsNotNull(pad,editor.transform.Find("SafeArea/Status").GetComponent<Text>().text);
                var b=pad.GetComponentsInChildren<Button>().Single(x=>x.GetComponentInChildren<Text>().text==key);
                Assert.IsTrue(b.IsInteractable(),key);
                b.onClick.Invoke();
            }
            editor.transform.Find("SafeArea/Inspector/Properties/横移/Value").GetComponent<Button>().onClick.Invoke();
            foreach (var key in new[]{"1","2",".","5","±","确定"}) Key(key);
            Assert.AreEqual(-12.5f,editor.Document.layers[0].x);
            Click("撤销");
            Assert.AreEqual(0,editor.Document.layers[0].x);
            Assert.IsFalse(Button("撤销").IsInteractable());
            Click("动态");
            editor.transform.Find("SafeArea/Inspector/Properties/列数/Value").GetComponent<Button>().onClick.Invoke();
            Key("2");
            Key("0");
            Assert.IsFalse(Button("确定").IsInteractable());
            Click("取消");
            Assert.AreEqual(1,editor.Document.layers[0].columns);
        }

        [Test]
        public void DragUsesTouchDownAndCannotMoveAnotherLayer()
        {
            editor=EffectEditor.Show(bank,2000);
            Click("复制");
            var p=editor.GetComponentInChildren<UiDesignPointer>();
            var e=new PointerEventData(null) { pointerId=2,position=new Vector2(100,100) };
            p.OnPointerDown(e);
            e.position+=new Vector2(15,10);
            p.OnBeginDrag(e);
            p.OnDrag(e);
            Assert.Greater(editor.Document.layers[1].x,0);
            Click("上层");
            e.position+=new Vector2(15,0);
            p.OnDrag(e);
            p.OnPointerUp(e);
            Assert.AreEqual(0,editor.Document.layers[0].x);
            Click("撤销");
            Assert.AreEqual(0,editor.Document.layers[1].x);
        }

        [Test]
        public void DenseEffectDrawsTheLastLayer()
        {
            if (SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Null) Assert.Ignore("Needs GPU");
            var doc=bank.Original(2000,bank.Sources(2000));
            doc.layers[0].particles=32;
            doc.layers[0].tint=Color.red;
            for (int i=1;i<64;i++) doc.layers.Add(doc.layers[0].Copy());
            doc.layers[63].tint=Color.green;
            bank.Save(doc,0,null);
            editor=EffectEditor.Show(bank,2000);
            Canvas.ForceUpdateCanvases();
            editor.Render();
            var rt=(RenderTexture)editor.transform.Find("SafeArea/Preview").GetComponent<RawImage>().texture;
            var prev=RenderTexture.active;
            var pixel=new Texture2D(1,1,TextureFormat.RGBA32,false);
            try
            {
                RenderTexture.active=rt;
                pixel.ReadPixels(new Rect(rt.width/2,rt.height/2,1,1),0,0);
                var c=pixel.GetPixel(0,0);
                Assert.Greater(c.g,.9f,"Last layer must cover the first layer: "+c);
                Assert.Less(c.r,.1f);
            }
            finally { RenderTexture.active=prev; Obj.DestroyImmediate(pixel); }
        }

        [Test]
        public void MobilePngKeepsItsBytesAndLargeHeadersFailBeforeDecode()
        {
            editor=EffectEditor.Show(bank,2000);
            IO.Directory.CreateDirectory(root);
            string path=IO.Path.Combine(root,"image.png");
            var pic=new Texture2D(12,6,TextureFormat.RGB24,false);
            var png=pic.EncodeToPNG();
            var jpeg=pic.EncodeToJPG();
            Obj.DestroyImmediate(pic);
            IO.File.WriteAllBytes(path,png);
            editor.Import(path);
            editor.Save();
            var saved=IO.Path.Combine(root,editor.Document.layers[0].png+".png");
            CollectionAssert.AreEqual(png,IO.File.ReadAllBytes(saved));
            IO.File.WriteAllBytes(path,jpeg);
            editor.Import(path);
            Assert.AreEqual(2,editor.Document.layers[0].width/editor.Document.layers[0].height,.0001);
            var previous=JsonUtility.ToJson(editor.Document);
            png[17]=1;
            IO.File.WriteAllBytes(path,png);
            Assert.Throws<IO.InvalidDataException>(()=>editor.Import(path));
            IO.File.WriteAllBytes(path,new byte[]{255,216,255,224,0,0,0,0,0,0,255,217});
            Assert.Throws<IO.InvalidDataException>(()=>editor.Import(path));
            Assert.AreEqual(previous,JsonUtility.ToJson(editor.Document));
        }

        [Test]
        public void PausedPreviewOnlyRedrawsOnChangeAndSurvivesLostTarget()
        {
            editor=EffectEditor.Show(bank,2000);
            Canvas.ForceUpdateCanvases();
            Click("暂停");
            Assert.IsTrue(editor.Render());
            Assert.IsFalse(editor.Render());
            Click("背景");
            Assert.IsTrue(editor.Render());
            Click("放大");
            Assert.IsTrue(editor.Render());
            Click("显隐");
            Assert.IsTrue(editor.Render());
            Assert.IsFalse(editor.Render());
            var screen=editor.transform.Find("SafeArea/Preview").GetComponent<RawImage>();
            ((RenderTexture)screen.texture).Release();
            Assert.IsTrue(editor.Render());
            Assert.IsTrue(((RenderTexture)screen.texture).IsCreated());
        }

        [Test]
        public void WorksWithoutPackAndRejectsInvalidData()
        {
            bank=new EffectLibrary(root,root);
            editor=EffectEditor.Show(bank,36);
            Assert.AreEqual(2000,editor.Document.key);
            Click("复制");
            Click("保存");
            editor.Open(2000);
            Assert.AreEqual(2,editor.Document.layers.Count);
            editor.Document.layers[0].png="../other";
            Assert.Throws<IO.InvalidDataException>(()=>editor.Save());
            Assert.IsEmpty(bank.Load(2000,0).layers[0].png);
            Assert.Throws<IO.InvalidDataException>(()=>bank.FileName(-1));
            Assert.Throws<IO.InvalidDataException>(()=>San11Effects.Decode(new Sango.Core.San11.Data(new byte[20])));
        }

        [Test]
        public void ProjectMenuOpensEditorWithNoInheritedClick()
        {
            var prefab=UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Mods/Content/Assets/UI/Prefab/window_start_project.prefab");
            var menu=Obj.Instantiate(prefab);
            try
            {
                var start=menu.GetComponent<UIStartProject>();
                typeof(UIStartProject).GetMethod("Awake",System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Instance).Invoke(start,null);
                var button=menu.transform.Find("layout_1/effectEditor").GetComponent<Button>();
                Assert.AreEqual(0,button.onClick.GetPersistentEventCount());
                Assert.AreEqual("特效编辑器",button.GetComponentInChildren<Text>().text);
                button.onClick.Invoke();
                editor=Obj.FindObjectOfType<EffectEditor>();
                Assert.IsTrue(editor);
            }
            finally { Obj.DestroyImmediate(menu); }
        }

        [TestCase(1280,720,0)]
        [TestCase(1560,720,74)]
        [TestCase(1024,768,0)]
        public void LandscapeLayout(int width,int height,int notch)
        {
            editor=EffectEditor.Show(bank,187);
            var camera=new GameObject("EditorTestCamera",typeof(Camera)).GetComponent<Camera>();
            var rt=new RenderTexture(width,height,24);
            var previous=RenderTexture.active;
            var capture=new Texture2D(width,height,TextureFormat.RGB24,false);
            try
            {
                camera.enabled=false;
                camera.orthographic=true;
                camera.cullingMask=1<<5;
                camera.targetTexture=rt;
                var canvas=editor.GetComponent<Canvas>();
                canvas.renderMode=RenderMode.ScreenSpaceCamera;
                canvas.worldCamera=camera;
                Canvas.ForceUpdateCanvases();
                var frame=(RectTransform)editor.transform.Find("SafeArea");
                var size=new Vector2(width,height);
                EditorMobileLayout.Fit(frame,((RectTransform)editor.transform).rect.size,size,
                    new Rect(notch,0,width-notch,height),new Vector2(1180,660));
                Canvas.ForceUpdateCanvases();
                Assert.GreaterOrEqual(frame.rect.width,1179.9f);
                var corners=new Vector3[4];
                foreach (var b in editor.GetComponentsInChildren<Button>())
                {
                    ((RectTransform)b.transform).GetWorldCorners(corners);
                    Assert.GreaterOrEqual(camera.WorldToScreenPoint(corners[0]).x,notch-1,b.name);
                    Assert.GreaterOrEqual(camera.WorldToScreenPoint(corners[0]).y,-1,b.name);
                    Assert.LessOrEqual(camera.WorldToScreenPoint(corners[2]).x,width+1,b.name);
                    Assert.LessOrEqual(camera.WorldToScreenPoint(corners[2]).y,height+1,b.name);
                }
                editor.Render();
                Canvas.ForceUpdateCanvases();
                camera.Render();
                RenderTexture.active=rt;
                capture.ReadPixels(new Rect(0,0,width,height),0,0);
                capture.Apply();
                IO.File.WriteAllBytes(IO.Path.Combine(Application.dataPath,$"../Logs/Effects-{width}.png"),capture.EncodeToPNG());
                if (notch>0)
                {
                    Click("变换");
                    editor.transform.Find("SafeArea/Inspector/Properties/横移/Value").GetComponent<Button>().onClick.Invoke();
                    Assert.IsTrue(Button("确定"));
                    Canvas.ForceUpdateCanvases();
                    camera.Render();
                    RenderTexture.active=rt;
                    capture.ReadPixels(new Rect(0,0,width,height),0,0);
                    capture.Apply();
                    IO.File.WriteAllBytes(IO.Path.Combine(Application.dataPath,"../Logs/Effects-Keypad.png"),capture.EncodeToPNG());
                }
            }
            finally
            {
                RenderTexture.active=previous;
                camera.targetTexture=null;
                Obj.DestroyImmediate(camera.gameObject);
                Obj.DestroyImmediate(rt);
                Obj.DestroyImmediate(capture);
            }
        }

        [Test]
        public void LibraryPaginatesAndPreviewDraws()
        {
            editor=EffectEditor.Show(bank,187);
            Canvas.ForceUpdateCanvases();
            var preview=editor.transform.Find("SafeArea/Preview").GetComponent<RawImage>();
            Assert.IsTrue(preview);
            Assert.Greater(preview.rectTransform.rect.width,200);
            editor.Render();
            Assert.IsNotNull(preview.texture);
            if (SystemInfo.graphicsDeviceType!=UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                var previous=RenderTexture.active;
                var rt=(RenderTexture)preview.texture;
                var pixels=new Texture2D(rt.width,rt.height,TextureFormat.RGBA32,false);
                try
                {
                    RenderTexture.active=rt;
                    pixels.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);
                    pixels.Apply();
                    Assert.Greater(pixels.GetPixels32().Count(p=>p.r>100 || p.g>100 || p.b>100),100);
                }
                finally { RenderTexture.active=previous; Obj.DestroyImmediate(pixels); }
            }
            Click("特效库");
            Click("平面图片");
            Click("下一页");
            Click("平面图 012");
            Assert.AreEqual(1012,editor.Document.key);
            Click("图库");
            Click("图集 03");
            Assert.AreEqual(3,editor.Document.layers[0].image);
            Click("退出");
            Click("取消");
            Assert.IsTrue(editor);
        }
    }
}
