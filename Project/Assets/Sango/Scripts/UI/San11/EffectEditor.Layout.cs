using System;
using Sango.Core.San11;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using System.IO;

using Studio = Sango.Tools;

namespace Sango.UI
{
    public sealed partial class EffectEditor
    {
        static readonly Color32 Ink = Studio.StudioUI.Ink, Panel = Studio.StudioUI.Panel, Tile = Studio.StudioUI.Control,
            Accent = Studio.StudioUI.Jade, Gold = Studio.StudioUI.Gold, TextColor = Studio.StudioUI.Paper,
            Muted = Studio.StudioUI.Muted, Danger = Studio.StudioUI.Danger;
        static readonly string[] Groups={ "通用","地图","环境","平面","扩展","前台","单挑","舌战","室内","附加" };
        Font font;
        RectTransform frame,modal,controls;
        RawImage screen,thumb;
        Text title,clock,status,playText,speedText,layerTitle,zoomText;
        Button undoButton,redoButton,applyButton;
        Slider timeline;
        int lastTick=-1;
        float lastDuration;
        bool lightBackground;

        static RectTransform Rect(Transform parent,string name)
        {
            var go=new GameObject(name,typeof(RectTransform)) { layer=5 };
            var r=(RectTransform)go.transform;
            r.SetParent(parent,false);
            return r;
        }

        static RectTransform Box(Transform parent,string name,float x,float y,float w,float h)
        {
            var r=Rect(parent,name);
            r.anchorMin=r.anchorMax=r.pivot=Vector2.up;
            r.anchoredPosition=new Vector2(x,-y);
            r.sizeDelta=new Vector2(w,h);
            return r;
        }

        static RectTransform Fill(Transform parent,string name,float left=0,float top=0,float right=0,float bottom=0)
        {
            var r=Rect(parent,name);
            r.anchorMin=Vector2.zero;
            r.anchorMax=Vector2.one;
            r.offsetMin=new Vector2(left,bottom);
            r.offsetMax=new Vector2(-right,-top);
            return r;
        }

        static RectTransform Paint(RectTransform r,Color color,bool blocks=false)
        {
            var image=r.gameObject.AddComponent<Image>();
            image.color=color;
            image.raycastTarget=blocks;
            return r;
        }

        Text Label(RectTransform r,string text,int size=21,Color? color=null,TextAnchor align=TextAnchor.MiddleCenter)
        {
            var t=r.gameObject.AddComponent<Text>();
            t.font=font;
            t.fontSize=size;
            t.color=color ?? TextColor;
            t.alignment=align;
            t.raycastTarget=false;
            t.supportRichText=false;
            t.text=text;
            t.resizeTextForBestFit=true;
            t.resizeTextMinSize=14;
            t.resizeTextMaxSize=size;
            return t;
        }

        Button Button(Transform p,string text,float x,float y,float w,float h,Action click,bool primary=false)
        {
            var r=Paint(Box(p,text,x,y,w,h),primary ? Accent : Tile,true);
            var b=r.gameObject.AddComponent<Button>();
            b.targetGraphic=r.GetComponent<Image>();
            Studio.StudioButtonSkin.Apply(b);
            Label(Fill(r,"Caption",4,0,4,0),text,21,primary ? Ink : TextColor);
            b.onClick.AddListener(()=>Safe(click));
            return b;
        }

        Slider Slider(RectTransform r,float min,float max,float value,Action<float> update)
        {
            var hit=Paint(r,Color.clear,true);
            Paint(Fill(hit,"Track",10,25,10,25),Tile);
            var area=Fill(hit,"Range",10,0,10,0);
            var fill=Paint(Fill(area,"Value",0,25,0,25),Accent);
            var handle=Paint(Fill(area,"Handle",0,11,0,11),Gold);
            handle.sizeDelta=new Vector2(17,-22);
            var s=r.gameObject.AddComponent<Slider>();
            s.navigation=new Navigation { mode=Navigation.Mode.None };
            s.minValue=min;
            s.maxValue=max;
            s.fillRect=fill;
            s.handleRect=handle;
            s.targetGraphic=handle.GetComponent<Image>();
            s.value=value;
            s.onValueChanged.AddListener(v=>update(v));
            return s;
        }

        void Status(string message,bool error=false)
        {
            status.text=message;
            status.color=error ? Danger : Muted;
        }

        void Safe(Action operation)
        {
            try { operation(); }
            catch (Exception ex) { Dismiss(); Status(ex.Message,true); }
        }

        static void Delete(GameObject go)
        {
            go.SetActive(false);
            San11Renderer.Free(go);
        }

        void Build()
        {
            font=Resources.Load<Font>("siyuancn") ?? Resources.Load<Font>("kaiti");
            Paint(Fill(transform,"Background"),Ink,true);
            frame=Fill(transform,"SafeArea");
            EditorMobileLayout.Install(frame,new Vector2(1180,660));
            var header=Paint(Fill(frame,"Header"),Panel);
            header.anchorMin=Vector2.up;
            header.offsetMin=new Vector2(0,-72);
            Studio.StudioButtonSkin.Brand(Label(Box(header,"Brand",14,0,150,72),"特效编辑器",25,Gold),Studio.StudioIcon.Spark);
            title=Label(Fill(header,"Title",168,0,784,0),"",21,TextColor,TextAnchor.MiddleLeft);
            var tools=Box(header,"Tools",-772,7,772,58);
            tools.anchorMin=tools.anchorMax=Vector2.one;
            Button(tools,"特效库",0,0,103,58,()=>Library(0,Document.key<246 ? Document.key/16 : 0));
            Button(tools,"新建",111,0,80,58,()=>Confirm(LoadEmpty));
            undoButton=Button(tools,"撤销",199,0,78,58,()=>History(undo,redo));
            redoButton=Button(tools,"重做",285,0,78,58,()=>History(redo,undo));
            Button(tools,"还原",371,0,78,58,()=>Confirm(()=>Open(Document.key,true)));
            applyButton=Button(tools,"演出停用",457,0,118,58,()=>
            {
                if (Document.key>=1000) { BindToPerformance(0); return; }
                Change(()=>Document.applied=!Document.applied);
                Status(Document.applied ? "保存后，相关演出将使用当前特效" : "保存后，相关演出将恢复默认版本");
            });
            Button(tools,"保存",583,0,90,58,Save,true);
            Button(tools,"退出",681,0,82,58,Exit);
            status=Label(Fill(frame,"Status",16,0,16,0),"",19,Muted,TextAnchor.MiddleLeft);
            status.rectTransform.anchorMax=Vector2.right;
            status.rectTransform.offsetMax=new Vector2(-16,42);

            var viewport=Fill(frame,"Preview",12,84,462,170);
            screen=viewport.gameObject.AddComponent<RawImage>();
            var gesture=viewport.gameObject.AddComponent<UiDesignPointer>();
            Vector2 start=default,offset=default;
            gesture.down=e=>start=Local(e.position);
            gesture.begin=e=>
            {
                End();
                Begin();
                dragging=Active;
                offset=new Vector2(dragging.x,dragging.y);
            };
            gesture.move=e=>
            {
                if (dragging==null || dragging!=Active) return;
                previewDirty=true;
                Vector2 xy=offset+(Local(e.position)-start)*Units;
                dragging.x=Mathf.Clamp(xy.x,-100000,100000);
                dragging.y=Mathf.Clamp(xy.y,-100000,100000);
            };
            gesture.end=_=>{ if (dragging!=null) { End(); Inspector(); } };
            gesture.cancel=()=>
            {
                if (dragging==null) return;
                previewDirty=true;
                dragging.x=offset.x;
                dragging.y=offset.y;
                dragging=null;
                before=null;
            };
            gesture.pinch=(_,__,ratio)=>Zoom(ratio);
            gesture.wheel=e=>Zoom(Mathf.Pow(1.12f,e.scrollDelta.y));
            zoomText=Label(Box(viewport,"Zoom",10,4,100,38),"",18,Muted);
            var bar=Fill(frame,"Transport",12,0,462,44);
            bar.anchorMax=Vector2.right;
            bar.offsetMax=new Vector2(-462,164);
            clock=Label(Box(bar,"Clock",0,0,170,58),"",20,Gold);
            var track=Fill(bar,"Time",172,0,0,0);
            track.anchorMin=Vector2.up;
            track.offsetMin=new Vector2(172,-58);
            timeline=Slider(track,0,1,0,v=>
            {
                float time=Mathf.Min(v*Document.Duration,Document.Duration-.0001f);
                if (Mathf.Approximately(time,age)) return;
                age=time;
                playing=false;
                UpdateHeader();
            });
            playText=Button(bar,"暂停",0,60,86,58,()=>{ playing=!playing; UpdateHeader(); },true).GetComponentInChildren<Text>();
            Button(bar,"重播",94,60,84,58,()=>{ playing=true; age=0; UpdateHeader(); });
            speedText=Button(bar,"1×",186,60,84,58,()=>
            {
                speed=speed>=2 ? .25f : speed*2;
                speedText.text=speed+"×";
            }).GetComponentInChildren<Text>();
            Button(bar,"背景",278,60,84,58,()=>{ lightBackground=!lightBackground; previewDirty=true; });
            Button(bar,"缩小",370,60,84,58,()=>Zoom(.8f));
            Button(bar,"放大",462,60,84,58,()=>Zoom(1.25f));
            Button(bar,"适配",554,60,96,58,()=>{ Fit(); UpdateHeader(); });
            var right=Paint(Fill(frame,"Inspector",0,84,12,44),Panel);
            right.anchorMin=Vector2.right;
            right.offsetMin=new Vector2(-450,44);
            var top=Box(right,"Layers",9,10,420,128);
            Button(top,"上层",0,0,78,58,()=>Select(selected-1));
            var layers=Button(top,"图层",86,0,248,58,()=>LayerList(selected/16));
            layerTitle=layers.GetComponentInChildren<Text>();
            Button(top,"下层",342,0,78,58,()=>Select(selected+1));
            Button(top,"新增",0,66,99,58,()=>AddLayer(false));
            Button(top,"复制",107,66,99,58,()=>AddLayer(true));
            Button(top,"移除",214,66,99,58,()=>
            {
                if (Document.layers.Count==1) { Status("请至少保留一层"); return; }
                Change(()=>{ Document.layers.RemoveAt(selected); selected=Mathf.Min(selected,Document.layers.Count-1); },true);
            });
            Button(top,"显隐",321,66,99,58,()=>Change(()=>Active.hidden=!Active.hidden));
            controls=Fill(right,"Properties",9,142,9,0);
        }

        Vector2 Local(Vector2 point)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(screen.rectTransform,point,null,out var local);
            return local;
        }

        void Zoom(float factor)
        {
            if (factor!=1) previewDirty=true;
            zoom=Mathf.Clamp(zoom*factor,.1f,20);
            zoomText.text=$"{zoom:0.00}×";
        }

        static readonly string[] FacilityNames={
            "施工","施工","施工","市场","农场","兵舍","锻冶厂","厩舍","工房","造船厂","造币厂","谷仓",
            "根据地","根据地","符节台","军事府","人材府","外交府","计略府","炼兵所","大市场","鱼市","黑市","军屯农",
            "市场Ⅱ","市场Ⅲ","农场Ⅱ","农场Ⅲ","兵舍Ⅱ","兵舍Ⅲ","锻冶厂Ⅱ","锻冶厂Ⅲ","厩舍Ⅱ","厩舍Ⅲ"
        };

        string Name(int key)
        {
            if (key>=2000) return $"自建 {key}";
            if (key>=1000) return $"平面图 {key-1000:D3}";
            string ambient=key switch
            {
                4=>"飞鸟",5=>"疫病",6=>"蝗灾",7=>"丰收",8=>"浪花",9=>"双浪",
                16 or 17 or 19 or 20=>"瀑布",18=>"急流",21=>"流云",23=>"毒泉",
                102=>"军乐台",103=>"太鼓台",104=>"石兵八阵",
                >=138 and <=171=>FacilityNames[key-138],_=>null
            };
            if (ambient!=null) return $"{ambient}  {key:D3}";
            var e=library.Index.effects[key];
            return key<244 ? $"{Groups[e.group]}  {key:D3}" : "附加  LINK "+e.link;
        }

        void UpdateHeader()
        {
            int key=Document.key;
            title.text=Name(key)+(key>=1000 && key<2000 ? $"  ·  {key}" : "")+(dirty ? "  *" : "");
            undoButton.interactable=undo.Count>0;
            redoButton.interactable=redo.Count>0;
            applyButton.interactable=key>=1000 || CanApply(key);
            applyButton.GetComponentInChildren<Text>().text=key>=1000 ? "用于演出" :
                !applyButton.interactable ? "仅预览" : Document.applied ? "演出启用" : "演出停用";
            applyButton.image.color=Document.applied ? new Color32(32,105,90,255) : Tile;
            playText.text=playing ? "暂停" : "播放";
            Zoom(1);
        }

        static readonly int[] TroopEffects={36,37,38,39,40,41,42,43,44,45,46,47,48,49,50,51,52,53,54,55,56,57,65,67,72,78,80,82,87,88};
        static bool CanApply(int key) => (key>=185 && key<=241 && key!=197) ||
            Array.IndexOf(TroopEffects,key)>=0 || Sango.Render.MapEffectConfig.Supports(key);
        void Refresh() { previewDirty=true; UpdateHeader(); Inspector(); }

        void Select(int index)
        {
            End();
            selected=(index+Document.layers.Count)%Document.layers.Count;
            Inspector();
            age=Active.delay;
        }

        void Inspector()
        {
            for (int i=controls.childCount-1;i>=0;i--) Delete(controls.GetChild(i).gameObject);
            var l=Active;
            layerTitle.text=$"图层  {selected+1} / {Document.layers.Count}"+(l.hidden ? "  已隐藏" : !playback.Image(selected) ? "  缺图" : "");
            string[] tabs={ "贴图","变换","动态","颜色","粒子" };
            for (int i=0;i<tabs.Length;i++)
            {
                int choice=i;
                Button(controls,tabs[i],i*85,0,80,56,()=>{ End(); tab=choice; Inspector(); },tab==i);
            }
            if (tab==0)
            {
                Paint(Box(controls,"Swatch",0,68,142,130),Ink);
                var texture=playback.Image(selected);
                if (texture)
                {
                    float k=Mathf.Min(134f/texture.width,122f/texture.height);
                    float w=texture.width*k,h=texture.height*k;
                    thumb=Box(controls,"Image",71-w/2,133-h/2,w,h).gameObject.AddComponent<RawImage>();
                    thumb.texture=texture;
                    thumb.raycastTarget=false;
                    if (string.IsNullOrEmpty(l.png)) thumb.uvRect=new Rect(0,1,1,-1);
                }
                string image=!string.IsNullOrEmpty(l.png) ? "导入图片" : l.image>=1000 ? Name(l.image) : l.image<0 ? "纯色" : "图集 "+l.image;
                Label(Box(controls,"Info",152,66,268,56),image+(texture ? $"  {texture.width}×{texture.height}" : "  ·  需换图"),20,Gold);
                Button(controls,"导入贴图",152,132,128,62,PickImage,true);
                Button(controls,"图库",288,132,132,62,()=>Library(3,0));
                Button(controls,l.additive ? "混合 · 加亮" : "混合 · 透明",0,210,205,60,()=>Change(()=>l.additive=!l.additive));
                Button(controls,l.fullImage ? "整图 / 序列" : "原始 UV",214,210,206,60,()=>
                {
                    if (l.source<0) { Status("新增图层可在「动态」中设置序列帧"); return; }
                    Change(()=>l.fullImage=!l.fullImage);
                });
                Button(controls,"向前移",0,282,130,60,()=>Move(1));
                Button(controls,"向后移",138,282,130,60,()=>Move(-1));
                Button(controls,"还原贴图",276,282,144,60,()=>Change(()=>
                {
                    l.png=null;
                    l.image=l.source>=0 ? sources[l.source].Image : Document.key is >=1000 and <1347 ? Document.key : -1;
                    l.fullImage=l.source<0;
                    l.rows=l.columns=1;
                },true));
                return;
            }

            float span=Mathf.Clamp(viewSpan,1,100000);
            if (tab==1)
            {
                Field(0,"宽度",l.width,.1f,Mathf.Min(100000,span*2),v=>l.width=v,max:100000);
                Field(1,"高度",l.height,.1f,Mathf.Min(100000,span*2),v=>l.height=v,max:100000);
                Field(2,"横移",l.x,-span,span,v=>l.x=v,min:-100000,max:100000);
                Field(3,"纵移",l.y,-span,span,v=>l.y=v,min:-100000,max:100000);
                Field(4,"角度",l.angle,-180,180,v=>l.angle=v,min:-360,max:360);
            }
            if (tab==2)
            {
                Field(0,"延时",l.delay,0,5,v=>l.delay=v,max:30);
                Field(1,"时长",l.life,.08f,8,v=>l.life=v,max:30);
                if (l.fullImage)
                {
                    Field(2,"列数",l.columns,1,16,v=>l.columns=(int)v,true);
                    Field(3,"行数",l.rows,1,16,v=>l.rows=(int)v,true);
                    Field(4,"帧率",l.fps,0,60,v=>l.fps=v,true,max:120);
                }
                else
                {
                    Field(2,"速度",l.motion,-3,3,v=>l.motion=v,min:-10,max:10);
                    Field(3,"旋转/秒",l.spin,-720,720,v=>l.spin=v,min:-1440,max:1440);
                }
            }
            if (tab==3)
            {
                string[] names={ "红","绿","蓝","透明度" };
                for (int i=0;i<4;i++)
                {
                    int c=i;
                    Field(i,names[i],Mathf.Round(l.tint[c]*255),0,255,v=>l.tint[c]=v/255f,true);
                }
                Field(4,"旋转/秒",l.spin,-720,720,v=>l.spin=v,min:-1440,max:1440);
            }
            if (tab==4)
            {
                int count=l.particles>0 ? l.particles : l.source>=0 ? sources[l.source].Particles.Length : 1;
                float max=Mathf.Min(100000,span*2);
                Field(0,"数量",count,1,32,v=>l.particles=(int)v,true);
                Field(1,"初速",l.launchSpeed,0,max,v=>l.launchSpeed=v,min:-100000,max:100000);
                Field(2,"散射角",l.spread,0,360,v=>l.spread=v,true);
                Field(3,"重力",l.gravity,-max,max,v=>l.gravity=v,min:-100000,max:100000);
                Field(4,"末端倍数",1+l.growth,0,4,v=>l.growth=v-1);
            }
        }

        void Field(int row,string name,float value,float lo,float hi,Action<float> set,bool integer=false,
            float? min=null,float? max=null)
        {
            var line=Box(controls,name,0,62+row*61,420,58);
            Label(Box(line,"Name",0,0,86,58),name,20,Muted);
            var edit=Button(line,value.ToString("0.###"),332,3,88,52,
                ()=>NumberPad(name,value,min??lo,max??hi,integer,set));
            edit.name="Value";
            var number=edit.GetComponentInChildren<Text>();
            number.color=Gold;
            var slider=Slider(Box(line,"Slider",87,0,240,58),Mathf.Min(lo,value),Mathf.Max(hi,value),value,
                v=>
                {
                    if (Mathf.Approximately(value,v) || modal || !line.gameObject.activeInHierarchy) return;
                    if (dragging!=null) End();
                    Begin();
                    value=v;
                    set(v);
                    number.text=v.ToString("0.###");
                });
            slider.wholeNumbers=integer;
            var events=slider.gameObject.AddComponent<EventTrigger>();
            void Hook(EventTriggerType type,Action action)
            {
                var entry=new EventTrigger.Entry { eventID=type };
                entry.callback.AddListener(_=>action());
                events.triggers.Add(entry);
            }
            Hook(EventTriggerType.PointerUp,()=>{ if (dragging==null) End(); });
            Hook(EventTriggerType.EndDrag,()=>{ if (dragging==null) End(); });
        }

        // A local keypad keeps the preview layout stable on phones and makes
        // negative / decimal values available regardless of the system keyboard.
        void NumberPad(string name,float value,float min,float max,bool integer,Action<float> set)
        {
            var box=Popup($"精确调整 · {name}    {min:0.###} 至 {max:0.###}",572,506);
            var culture=System.Globalization.CultureInfo.InvariantCulture;
            string text=value.ToString("0.###",culture);
            var display=Label(Fill(Paint(Box(box,"Number",22,70,528,68),Ink),"Value"),text,32,Gold);
            bool replace=true;
            float parsed=value;
            var ok=Button(box,"确定",292,416,258,68,()=>
            {
                Dismiss();
                if (!replace && value!=parsed) Change(()=>set(parsed));
            },true);
            void Type(string key)
            {
                switch (key)
                {
                    case "退格": text=text.Length>0 ? text.Substring(0,text.Length-1) : ""; break;
                    case "清空": text=""; break;
                    case "±": text=text.StartsWith("-") ? text.Substring(1) : "-"+text; break;
                    default:
                        if (replace) text="";
                        if (key=="." && (text=="" || text=="-")) text+="0";
                        if (text.Length<12 && (key!="." || !text.Contains("."))) text+=key;
                        break;
                }
                replace=false;
                display.text=text;
                ok.interactable=float.TryParse(text,System.Globalization.NumberStyles.Float,culture,out parsed)
                    && parsed>=min && parsed<=max && (!integer || parsed==Mathf.Round(parsed));
                display.color=ok.interactable ? Gold : Danger;
            }
            string[] keys={"7","8","9","退格","4","5","6","清空","1","2","3","±","0","."};
            for (int i=0;i<keys.Length;i++)
            {
                string key=keys[i];
                var b=Button(box,key,22+(i>=12 ? 268*(i-12) : 134*(i%4)),148+66*(i/4),
                    i>=12 ? 260 : 126,60,()=>Type(key));
                b.interactable=key=="±" ? min<0 : key!="." || !integer;
            }
            Button(box,"取消",22,416,258,68,Dismiss);
        }

        void Move(int delta)
        {
            int i=selected+delta;
            if ((uint)i>=Document.layers.Count) return;
            Change(()=>
            {
                var l=Active;
                Document.layers.RemoveAt(selected);
                Document.layers.Insert(i,l);
                selected=i;
            },true);
        }
    }
}
