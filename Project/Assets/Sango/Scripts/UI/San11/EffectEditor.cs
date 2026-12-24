using System;
using System.Collections.Generic;
using System.IO;
using Sango.Core;
using Sango.Core.San11;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace Sango.UI
{
    // Runtime canvas. Keeps the editor out of the map, combat and gameplay clocks.
    public sealed partial class EffectEditor : MonoBehaviour
    {
        static EffectEditor instance;
        EffectLibrary library;
        internal EffectDesign Document { get; private set; }
        List<San11Effects.Layer> sources;
        EffectPlayback playback;
        readonly Dictionary<string,byte[]> imports = new();
        readonly List<(string json,int layer)> undo = new(), redo = new();
        string saved;
        (string json,int layer)? before;
        EffectDesign.Layer dragging;
        int selected, tab;
        bool playing=true, dirty, previewDirty=true;
        float renderedAge=-1;
        float age, zoom=1, speed=1;
        RenderTexture target;
        Material stage;
        CommandBuffer commands;
        internal Action<Action<string>,Action,Action<string>> Pick = NativeImagePicker.PickImage;
        EffectDesign.Layer Active => Document.layers[selected];

        public static EffectEditor Show() => Show(new EffectLibrary(),36);

        internal static EffectEditor Show(EffectLibrary bank, int key)
        {
            if (instance) return instance;
            var root = Rect(null,"EffectEditor");
            try
            {
                var canvas = root.gameObject.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 32000;
                var scaler = root.gameObject.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1180,660);
                scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
                root.gameObject.AddComponent<GraphicRaycaster>();
                var e = instance = root.gameObject.AddComponent<EffectEditor>();
                e.library = bank;
                e.Build();
                e.stage = new Material(Resources.Load<Shader>("San11Performance"));
                e.commands = new CommandBuffer { name="特效编辑器" };
                try { e.Open(key); }
                catch (Exception ex)
                {
                    // A missing default pack must not lock users out of a full library.
                    if (!e.TryLoadEmpty()) e.Open(2000);
                    e.Status(ex.Message,true);
                }
                return e;
            }
            catch
            {
                San11Renderer.Free(root.gameObject);
                instance=null;
                throw;
            }
        }

        void LoadEmpty()
        {
            if (!TryLoadEmpty()) throw new InvalidOperationException("100 个自建位置均已使用，请在作品库中打开已有特效");
        }

        bool TryLoadEmpty()
        {
            var used=new HashSet<int>(library.SavedKeys());
            for (int key=2000;key<2100;key++)
            {
                if (used.Contains(key)) continue;
                var empty=new List<San11Effects.Layer>();
                var doc=library.Original(key,empty);
                // A new document can start without a mounted pack.
                CommitOpen(doc,empty);
                return true;
            }
            return false;
        }

        internal void Open(int key, bool original=false)
        {
            EffectDesign doc=null;
            bool damaged=false;
            List<San11Effects.Layer> layers=null;
            EffectDesign ReadSaved(bool backup)
            {
                var item=library.Load(key,backup:backup);
                if (item==null) return null;
                var templates=library.Sources(key,item);
                item.Validate(key,templates.Count);
                layers=templates;
                return item;
            }
            if (!original)
            {
                try { doc=ReadSaved(false); }
                catch (InvalidDataException)
                {
                    damaged=true;
                    try { doc=ReadSaved(true); }
                    catch (InvalidDataException) { doc=null; }
                    if (doc!=null) doc.applied=false;
                }
            }
            layers ??= library.Sources(key);
            CommitOpen(doc ?? library.Original(key,layers),layers);
            if (original || damaged)
            {
                dirty=true;
                saved=null;
                UpdateHeader();
                if (damaged) Status("作品损坏，已打开"+(doc==null ? "默认参数" : "上次备份")+"，演出停用。保存后才会替换损坏文件",true);
                else Status("已恢复默认参数，保存后停用此项的编辑版本");
            }
        }

        void CommitOpen(EffectDesign doc, List<San11Effects.Layer> layers)
        {
            var next = new EffectPlayback(library,doc,layers,repair:true);
            playback?.Dispose();
            playback=next;
            Document=doc;
            sources=layers;
            selected=tab=0;
            imports.Clear();
            undo.Clear();
            redo.Clear();
            before=null;
            dragging=null;
            dirty=false;
            saved=JsonUtility.ToJson(doc);
            Dismiss();
            Fit();
            Refresh();
            Status(doc.key==197 ? "武器拖尾仅预览带状贴图，实战由武器关节驱动" :
                "单指拖动当前层 · 双指缩放视图 · 预览使用粒子模板采样");
            int missing=MissingImage();
            if (missing>=0) Status($"第 {missing+1} 层缺图，请重新导入、换图或移除此层后保存",true);
        }

        int MissingImage()
        {
            for (int i=0;i<Document.layers.Count;i++)
            {
                var l=Document.layers[i];
                // Keep the seven out-of-atlas references in the original templates.
                if (!playback.Image(i) && (!string.IsNullOrEmpty(l.png) || l.image<=32 || l.image>=1000)) return i;
            }
            return -1;
        }

        internal void Save()
        {
            End();
            int missing=MissingImage();
            if (missing>=0) throw new FileNotFoundException($"第 {missing+1} 层缺图，请重新导入、换图或移除此层");
            library.Save(Document,sources.Count,imports);
            foreach (var l in Document.layers)
                if (!string.IsNullOrEmpty(l.png)) imports.Remove(l.png);
            dirty=false;
            saved=JsonUtility.ToJson(Document);
            UpdateHeader();
            Status(Document.applied ? "已保存，下次相关演出使用编辑版本" : "已保存到我的作品 · " + System.IO.Path.GetFileName(library.FileName(Document.key)));
        }

        void Fit()
        {
            float radius=1;
            for (int i=0;i<Document.layers.Count;i++)
            {
                var l=Document.layers[i];
                if (l.hidden || !playback.Image(i)) continue;
                float offset=0;
                if (l.source>=0)
                    foreach (var p in sources[l.source].Particles)
                    {
                        var end=p.Origin+p.Velocity*(l.motion*l.life);
                        offset=Mathf.Max(offset,Mathf.Abs(p.Origin.x),Mathf.Abs(p.Origin.y),
                            Mathf.Abs(end.x),Mathf.Abs(end.y));
                    }
                offset+=Mathf.Abs(l.launchSpeed)*l.life+.5f*Mathf.Abs(l.gravity)*l.life*l.life;
                float half=.5f*Mathf.Max(1,1+l.growth);
                radius=Mathf.Max(radius,offset+Mathf.Abs(l.x)+l.width*half,offset+Mathf.Abs(l.y)+l.height*half);
            }
            viewSpan=radius*2.55f;
            zoom=1;
            age=0;
            playing=true;
        }

        void Restore((string json,int layer) state)
        {
            var doc=JsonUtility.FromJson<EffectDesign>(state.json);
            playback.Rebind(library,doc,imports,true);
            Document=doc;
            selected=state.layer;
            dirty=state.json!=saved;
            age=Active.delay;
            Refresh();
        }

        void History(List<(string json,int layer)> from,List<(string json,int layer)> to)
        {
            End();
            if (from.Count==0) return;
            var current=(JsonUtility.ToJson(Document),selected);
            Restore(from[from.Count-1]);
            from.RemoveAt(from.Count-1);
            to.Add(current);
            UpdateHeader();
        }

        void Begin()
        {
            previewDirty=true;
            before ??= (JsonUtility.ToJson(Document),selected);
        }
        void End()
        {
            dragging=null;
            if (before==null) return;
            string after=JsonUtility.ToJson(Document);
            if (after!=before.Value.json)
            {
                if (undo.Count>=40) undo.RemoveAt(0);
                undo.Add(before.Value);
                redo.Clear();
                dirty=after!=saved;
                UpdateHeader();
            }
            before=null;
        }

        void Change(Action edit, bool textures=false)
        {
            End();
            Begin();
            try
            {
                edit();
                if (textures) playback.Rebind(library,Document,imports,true);
            }
            catch
            {
                selected=before.Value.layer;
                JsonUtility.FromJsonOverwrite(before.Value.json,Document);
                before=null;
                Refresh();
                throw;
            }
            End();
            Refresh();
            age=Active.delay;
        }

        void AddLayer(bool copy)
        {
            if (Document.layers.Count>=64) throw new InvalidOperationException("最多 64 层");
            Change(() =>
            {
                float size=Mathf.Min(100000,viewSpan*.35f);
                var value=copy ? Active.Copy() : new EffectDesign.Layer { width=size,height=size,fullImage=true,image=-1 };
                Document.layers.Insert(++selected,value);
            },true);
        }

        internal void Import(string path)
        {
            byte[] bytes=EffectLibrary.ImportPng(path,out var source);
            string id=Guid.NewGuid().ToString("N");
            try
            {
                long total=bytes.Length;
                foreach (var entry in imports.Values) total+=entry.Length;
                if (total>48L*1024*1024) throw new InvalidOperationException("本次导入已达 48 MiB，请保存并重新打开");
                imports.Add(id,bytes);
                Change(() =>
                {
                    var l=Active;
                    l.png=id;
                    l.fullImage=true;
                    l.columns=l.rows=1;
                    float side=Mathf.Max(l.width,l.height)/Mathf.Max(source.x,source.y);
                    l.width=Mathf.Min(100000,source.x*side);
                    l.height=Mathf.Min(100000,source.y*side);
                    l.tint=Color.white;
                    l.hidden=false;
                },true);
                Status($"已导入 {source.x} × {source.y}，保存后写入作品目录");
            }
            catch { imports.Remove(id); throw; }
        }

        void PickImage()
        {
            var box=Popup("从相册或文件选择图片",560,200);
            var waiting=modal;
            bool Current() => this && isActiveAndEnabled && waiting && waiting==modal;
            Button(box,"取消",180,104,200,64,Dismiss);
            Pick(path =>
            {
                try { if (Current()) { Dismiss(); Safe(()=>Import(path)); } }
                finally
                {
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
                    if (!string.IsNullOrEmpty(path) && System.IO.Path.GetDirectoryName(path)==Application.temporaryCachePath &&
                        System.IO.Path.GetFileName(path).StartsWith("portrait_pick_",StringComparison.Ordinal))
                    {
                        try { System.IO.File.Delete(path); }
                        catch (IOException e) { Debug.LogWarning(e.Message); }
                    }
#endif
                }
            },()=>{ if (Current()) Dismiss(); },err=>{ if (Current()) { Dismiss(); Status(err,true); } });
        }

        float viewSpan;
        float Units => viewSpan / (zoom*Mathf.Max(1,Mathf.Min(screen.rectTransform.rect.width,screen.rectTransform.rect.height)));

        internal bool Render()
        {
            float duration=Document.Duration;
            if (age>=duration) age=duration-.0001f;
            var r=screen.rectTransform.rect;
            if (r.width<1 || r.height<1) return false;
            float scale=Mathf.Min(1.5f,1024f/Mathf.Max(r.width,r.height));
            int w=Mathf.Max(1,Mathf.RoundToInt(r.width*scale)),h=Mathf.Max(1,Mathf.RoundToInt(r.height*scale));
            if (!playing && !previewDirty && age==renderedAge && target && target.IsCreated() &&
                target.width==w && target.height==h) return false;
            timeline.SetValueWithoutNotify(age/duration);
            int tick=(int)(age*30);
            if (tick!=lastTick || duration!=lastDuration)
            {
                clock.text=$"{age:0.00} / {duration:0.00} 秒";
                lastTick=tick;
                lastDuration=duration;
            }
            if (!target || !target.IsCreated() || target.width!=w || target.height!=h)
            {
                San11Renderer.Free(target);
                target=new RenderTexture(w,h,0,RenderTextureFormat.ARGB32) { name="FX Preview" };
                target.Create();
                screen.texture=target;
            }
            float x=r.width*Units*.5f,y=r.height*Units*.5f;
            var vp=GL.GetGPUProjectionMatrix(Matrix4x4.Ortho(-x,x,-y,y,-100000,100000),true);
            commands.Clear();
            commands.SetRenderTarget(target);
            commands.ClearRenderTarget(false,true,lightBackground ? new Color(.44f,.46f,.48f) : new Color(.025f,.042f,.062f));
            playback.Draw(age,Vector3.zero,Quaternion.identity,Quaternion.identity,1,commands,vp,stage);
            Graphics.ExecuteCommandBuffer(commands);
            renderedAge=age;
            previewDirty=false;
            return true;
        }

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (modal) Dismiss();
                else Exit();
                return;
            }
            if (modal || playback==null) return;
            if (playing) age=(age+Time.unscaledDeltaTime*speed)%Document.Duration;
            Render();
        }

        void OnDestroy()
        {
            foreach (var t in thumbnails) San11Renderer.Free(t);
            if (instance==this) instance=null;
            commands?.Dispose();
            playback?.Dispose();
            San11Renderer.Free(stage);
            San11Renderer.Free(target);
        }
    }
}
