using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Box = UnityEngine.Rect;
using static Sango.Tools.StudioUI;

namespace Sango.Tools
{
    // Each panel owns a retained set of uGUI controls. A binding pass consumes just
    // the control that raised the event. No listeners capture a file, brush or map.
    internal sealed class StudioForm
    {
        enum Kind { Action, Note, Heading, Edit, Range, Image, Swatch, Count }
        sealed class Cell
        {
            internal RectTransform root;
            internal ActionButton action;
            internal Text text;
            internal InputField input;
            internal StudioSlider slider;
            internal StudioGraphic box, accent, point;
            internal RawImage image;
            internal float width, height;
        }
        readonly List<Cell>[] pools = new List<Cell>[(int)Kind.Count];
        readonly int[] used = new int[(int)Kind.Count];
        readonly List<Cell> row = new();
        readonly ScrollRect scroll;
        readonly RectTransform content, indicator;
        readonly Action bind;
        readonly Func<bool> available;
        float width, height, y;
        bool horizontal, binding, context;
        Cell source;
        internal bool Enabled { get; set; } = true;
        internal bool Dirty { get; set; } = true;
        const float Gap=6;
        internal static float ThumbnailWidth(float available) => (available-3*Gap)/4;
        internal float TileWidth => ThumbnailWidth(width);
        static float ControlHeight => MapEditor.TouchMode ? 46 : 39;

        internal StudioForm(Transform parent, Action bind, Func<bool> available)
        {
            this.bind=bind;
            this.available=available;
            for (int i=0;i<pools.Length;i++) pools[i]=new List<Cell>();
            var area=Surface(parent,"滚动区", Color.clear,hit:true);
            scroll=area.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal=false;
            scroll.vertical=true;
            scroll.movementType=ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity=38;
            var clip=Node(area.transform,"裁切");
            clip.Stretch();
            clip.gameObject.AddComponent<RectMask2D>();
            scroll.viewport=clip;
            content=Node(clip,"内容");
            scroll.content=content;
            indicator=Surface(parent,"滚动位置",new Color32(130,165,176,184),2).rectTransform;
            scroll.onValueChanged.AddListener(_=>UpdateBar());
        }

        internal void Resize(Box area)
        {
            ((RectTransform)scroll.transform).Place(area);
            width=area.width;
            height=area.height;
            Dirty=true;
        }

        void UpdateBar()
        {
            var b=(RectTransform)scroll.transform;
            float total=content.sizeDelta.y;
            bool show=total>height+1;
            if(indicator.gameObject.activeSelf!=show) indicator.gameObject.SetActive(show);
            if(!show) return;
            float h=Mathf.Max(26,height*height/total);
            float top=Mathf.Clamp01(content.anchoredPosition.y/(total-height))*(height-h);
            indicator.Place(new Box(b.anchoredPosition.x+width+5,-b.anchoredPosition.y+top,3,h));
        }

        internal void Reset()
        {
            scroll.StopMovement();
            content.anchoredPosition=Vector2.zero;
            Dirty=true;
        }

        internal void Page(int direction)
        {
            scroll.StopMovement();
            content.anchoredPosition=Vector2.up*Mathf.Clamp(content.anchoredPosition.y+direction*(height-24),0,Mathf.Max(0,content.sizeDelta.y-height));
            UpdateBar();
        }

        internal void ReleaseImages()
        {
            foreach(var c in pools[(int)Kind.Image]) c.image.texture=null;
        }

        void Signal(Cell c,bool secondary=false)
        {
            if(binding || !available() || !c.root.gameObject.activeInHierarchy) return;
            source=c;
            context=secondary;
            try { Refresh(); }
            finally { source=null; context=false; Dirty=true; }
        }

        internal void Refresh()
        {
            if(binding || width<=0) return;
            binding=true;
            Dirty=false;
            Enabled=true;
            Array.Clear(used,0,used.Length);
            row.Clear();
            horizontal=false;
            y=1;
            try { bind(); }
            finally
            {
                EndRow();
                for(int i=0;i<pools.Length;++i)
                    for(int j=used[i];j<pools[i].Count;++j)
                    {
                        var c=pools[i][j];
                        if(c.root.gameObject.activeSelf) c.root.gameObject.SetActive(false);
                        if(c.image) c.image.texture=null;
                    }
                var size=new Vector2(width,y+4);
                if(content.sizeDelta!=size) content.sizeDelta=size;
                if(content.anchoredPosition.y>Mathf.Max(0,size.y-height))
                    content.anchoredPosition=Vector2.up*Mathf.Max(0,size.y-height);
                UpdateBar();
                binding=false;
            }
        }

        Cell Make(Kind kind)
        {
            var c=new Cell();
            switch(kind)
            {
                case Kind.Action:
                    c.action=new ActionButton(content,"操作",StudioIcon.None,()=>Signal(c));
                    c.root=c.action.Rect;
                    c.text=c.action.label;
                    break;
                case Kind.Heading:
                    c.root=Node(content,"分组");
                    Icon(c.root,StudioIcon.Diamond,Gold).rectTransform.Place(new Box(0,7,15,15));
                    c.text=Caption(c.root,"",16,Gold);
                    c.text.fontStyle=FontStyle.Bold;
                    c.text.rectTransform.Stretch();
                    c.text.rectTransform.offsetMin=new Vector2(21,0);
                    break;
                case Kind.Note:
                    c.text=Caption(content,"",15,Muted);
                    c.root=c.text.rectTransform;
                    break;
                case Kind.Edit:
                    c.box=Surface(content,"输入",Ink,5,true,true);
                    c.root=c.box.rectTransform;
                    c.text=Caption(c.root,"",16,Paper);
                    c.text.rectTransform.Stretch(7,1);
                    c.text.horizontalOverflow=HorizontalWrapMode.Overflow;
                    c.input=c.root.gameObject.AddComponent<InputField>();
                    c.input.textComponent=c.text;
                    c.input.targetGraphic=c.box;
                    c.input.caretColor=Jade;
                    c.input.customCaretColor=true;
                    c.input.selectionColor=new Color(.18f,.59f,.55f,.7f);
                    c.input.onValueChanged.AddListener(_=>Signal(c));
                    c.input.onEndEdit.AddListener(_=>Dirty=true);
                    break;
                case Kind.Range:
                    c.root=Surface(content,"滑杆",Color.clear,hit:true).rectTransform;
                    var rail=Surface(c.root,"轨道",Ink,3);
                    rail.rectTransform.anchorMin=new Vector2(0,.5f);
                    rail.rectTransform.anchorMax=new Vector2(1,.5f);
                    rail.rectTransform.offsetMin=new Vector2(9,-3);
                    rail.rectTransform.offsetMax=new Vector2(-9,3);
                    var fill=Surface(rail.transform,"进度",Jade,3);
                    fill.rectTransform.Stretch();
                    var handleArea=Node(c.root,"范围");
                    handleArea.Stretch(9);
                    var handle=Surface(handleArea,"滑块",Paper,10,true);
                    handle.rectTransform.pivot=Vector2.one*.5f;
                    handle.rectTransform.anchorMin=Vector2.zero;
                    handle.rectTransform.anchorMax=Vector2.up;
                    handle.rectTransform.sizeDelta=new Vector2(18,18-ControlHeight);
                    handle.rectTransform.anchoredPosition=Vector2.zero;
                    c.slider=c.root.gameObject.AddComponent<StudioSlider>();
                    c.slider.panel=scroll;
                    c.slider.targetGraphic=handle;
                    c.slider.fillRect=fill.rectTransform;
                    c.slider.handleRect=handle.rectTransform;
                    NavigationOff(c.slider);
                    c.slider.onValueChanged.AddListener(_=>Signal(c));
                    break;
                case Kind.Image:
                case Kind.Swatch:
                    c.box=Surface(content,"预览",Control,5,true,true);
                    c.root=c.box.rectTransform;
                    c.box.shade=false;
                    var listener=c.root.gameObject.AddComponent<StudioThumbnail>();
                    listener.pick=()=>Signal(c);
                    listener.replace=()=>Signal(c,true);
                    if(kind==Kind.Image)
                    {
                        c.image=Node(c.root,"图像").gameObject.AddComponent<RawImage>();
                        c.image.raycastTarget=false;
                        c.image.rectTransform.pivot=Vector2.one*.5f;
                        c.image.rectTransform.anchorMin=c.image.rectTransform.anchorMax=Vector2.one*.5f;
                        c.image.rectTransform.anchoredPosition=Vector2.zero;
                    }
                    break;
            }
            return c;
        }

        Cell Next(Kind kind,float w=0,float h=0)
        {
            var list=pools[(int)kind];
            int i=used[(int)kind]++;
            if(i==list.Count) list.Add(Make(kind));
            var c=list[i];
            if(!c.root.gameObject.activeSelf) c.root.gameObject.SetActive(true);
            c.width=w;
            c.height=h>0?h:ControlHeight;
            row.Add(c);
            return c;
        }

        void Finish() { if(!horizontal) EndRow(); }
        internal void BeginRow() { EndRow(); horizontal=true; }
        internal void EndRow()
        {
            horizontal=false;
            if(row.Count==0) return;
            float room=width-Gap*(row.Count-1), fixedWidth=0, h=0;
            int flexible=0;
            foreach(var c in row)
            {
                if(c.width>0) fixedWidth+=c.width; else flexible++;
                h=Mathf.Max(h,c.height);
            }
            float scale=Mathf.Min(1,(room-flexible*32)/Mathf.Max(1,fixedWidth));
            float share=(room-fixedWidth*scale)/Mathf.Max(1,flexible);
            float x=0;
            foreach(var c in row)
            {
                float w=c.width>0?c.width*scale:share;
                c.root.Place(new Box(x,y,w,h));
                if(c.image && c.image.texture)
                {
                    var tex=c.image.texture;
                    float fit=Mathf.Min((w-8)/tex.width,(h-8)/tex.height);
                    var size=new Vector2(tex.width,tex.height)*fit;
                    if(c.image.rectTransform.sizeDelta!=size) c.image.rectTransform.sizeDelta=size;
                }
                x+=w+Gap;
            }
            y+=h+Gap;
            row.Clear();
        }

        internal void Section(string text)
        {
            EndRow();
            if(y>2) y+=5;
            var c=Next(Kind.Heading,0,29);
            c.text.text=text;
            Finish();
        }

        internal void Label(string text,float w=0)
        {
            var c=Next(Kind.Note,w,25);
            c.text.text=text??"";
            c.text.alignment=horizontal&&w==0?TextAnchor.MiddleCenter:TextAnchor.MiddleLeft;
            if(!horizontal)
            {
                c.root.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal,width);
                c.height=Mathf.Max(24,Mathf.Ceil(c.text.preferredHeight)+5);
            }
            Finish();
        }

        internal void Footer(int rows=1)
        {
            EndRow();
            y=Mathf.Max(y+6,height-rows*(ControlHeight+Gap)-4);
        }

        internal bool Button(string caption,float w=0,bool selected=false,bool primary=false)
        {
            var c=Next(Kind.Action,w);
            bool pressed=c==source && Enabled && caption==c.text.text;
            if(c.text.text!=caption)
            {
                c.text.text=caption;
                c.root.name=caption??"";
            }
            c.action.Paint(primary?Gold:selected?Selected:Control,
                primary?Ink:selected?Jade:caption!=null && caption.StartsWith("删除",StringComparison.Ordinal)?Danger:Paper,Enabled);
            if(c.accent) c.accent.gameObject.SetActive(false);
            Finish();
            return pressed;
        }

        internal bool Toggle(bool selected,string caption,float w=0) => Button(caption,w,selected) ? !selected : selected;
        internal int Choices(int selected,string[] labels,int columns)
        {
            int result=selected;
            for(int i=0;i<labels.Length;i+=columns)
            {
                BeginRow();
                for(int j=i;j<i+columns&&j<labels.Length;j++)
                    if(Button(labels[j],selected:j==selected)) result=j;
                EndRow();
            }
            return result;
        }

        internal void Stripe(Color color)
        {
            var c=row[row.Count-1];
            if(!c.accent)
            {
                c.accent=Surface(c.root,"颜色",color,2);
                var t=c.accent.rectTransform;
                t.anchorMin=Vector2.zero;
                t.anchorMax=Vector2.right;
                t.offsetMin=new Vector2(4,2);
                t.offsetMax=new Vector2(-4,6);
            }
            c.accent.gameObject.SetActive(true);
            c.accent.color=color;
        }

        internal string Field(string text,int limit=0,float w=0, InputField.ContentType type=InputField.ContentType.Standard)
        {
            var c=Next(Kind.Edit,w);
            var field=c.input;
            if(field.contentType!=type) field.contentType=type;
            if(field.characterLimit!=limit) field.characterLimit=limit;
            if(c==source) text=field.text;
            else if(!field.isFocused && field.text!=text) field.SetTextWithoutNotify(text??"");
            Finish();
            return text;
        }

        internal int Integer(int n,float w=0) => int.TryParse(Field(n.ToString(),11,w,InputField.ContentType.IntegerNumber),out var v)?v:n;
        internal float Decimal(float n,float w=0) => float.TryParse(Field(n.ToString("R"),24,w,InputField.ContentType.DecimalNumber),out var v)
                                                    && !float.IsNaN(v) && !float.IsInfinity(v) ? v:n;
        internal float Range(float value,float min,float max)
        {
            var c=Next(Kind.Range);
            if(c==source) value=Mathf.Lerp(min,max,c.slider.value);
            else c.slider.SetValueWithoutNotify(Mathf.InverseLerp(min,max,value));
            Finish();
            return value;
        }

        internal bool Swatch(Color color,float w=0)
        {
            var c=Next(Kind.Swatch,w,36);
            c.box.color=color;
            Finish();
            return c==source;
        }

        internal bool Picture(Texture image,float h,bool selected=false,float w=0,bool passive=false)
        {
            var c=Next(Kind.Image,w,h);
            c.box.color=selected?Jade:Ink;
            c.box.raycastTarget=!passive;
            c.image.texture=image;
            c.image.enabled=image;
            if(c.point) c.point.gameObject.SetActive(false);
            Finish();
            return c==source;
        }
        internal bool RightClick => context;
        internal void MarkPreview(int index,int size)
        {
            var c=pools[(int)Kind.Image][used[(int)Kind.Image]-1];
            if(!c.point) c.point=Surface(c.image.transform,"当前位置",Paper,4,true);
            c.point.gameObject.SetActive(true);
            c.point.rectTransform.Place(new Box(index/size-4,index%size-4,8,8));
        }
    }
}
