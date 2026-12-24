using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Box = UnityEngine.Rect;

namespace Sango.Tools
{
    // A single non-interactive mesh below the controls, even on a map with 2,048 sites.
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class StudioOverlay : MaskableGraphic
    {
        struct Quad
        {
            internal Vector2 a,b,c,d;
            internal Color32 tint;
        }
        readonly List<Quad> marks = new();
        int count;
        bool changed, showCaption;
        StudioGraphic bubble;
        Text label;

        internal void Begin()
        {
            count=0;
            changed=false;
            showCaption=false;
        }
        internal void End()
        {
            if(bubble && bubble.gameObject.activeSelf!=showCaption) bubble.gameObject.SetActive(showCaption);
            if(count!=marks.Count)
            {
                marks.RemoveRange(count,marks.Count-count);
                changed=true;
            }
            if(changed) SetVerticesDirty();
        }
        internal void Caption(Box area,string text)
        {
            if(!bubble)
            {
                bubble=StudioUI.Surface(transform,"选中模型",StudioUI.Panel,6,true);
                label=StudioUI.Caption(bubble.transform,"",14,StudioUI.Gold,TextAnchor.MiddleCenter);
                label.rectTransform.Stretch(6);
            }
            bubble.rectTransform.Place(area);
            label.text=text;
            showCaption=true;
        }

        internal void Fill(Box area,Color tint) =>
            Add(area.min,new Vector2(area.xMax,area.yMin),area.max,new Vector2(area.xMin,area.yMax),tint);

        internal void Segment(Vector2 from,Vector2 to,Color tint)
        {
            var d=(to-from).normalized;
            var side=new Vector2(-d.y,d.x)*1.5f;
            Add(from-side,to-side,to+side,from+side,tint);
        }

        void Add(Vector2 a,Vector2 b,Vector2 c,Vector2 d,Color32 tint)
        {
            int i=count++;
            if(i<marks.Count)
            {
                var old=marks[i];
                if(old.a==a && old.b==b && old.c==c && old.d==d &&
                    old.tint.r==tint.r && old.tint.g==tint.g && old.tint.b==tint.b && old.tint.a==tint.a) return;
            }
            var quad=new Quad{a=a,b=b,c=c,d=d,tint=tint};
            if(i==marks.Count) marks.Add(quad);
            else marks[i]=quad;
            changed=true;
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            foreach(var mark in marks)
            {
                int i=vh.currentVertCount;
                vh.AddVert(new Vector2(mark.a.x,-mark.a.y),mark.tint,Vector2.zero);
                vh.AddVert(new Vector2(mark.b.x,-mark.b.y),mark.tint,Vector2.zero);
                vh.AddVert(new Vector2(mark.c.x,-mark.c.y),mark.tint,Vector2.zero);
                vh.AddVert(new Vector2(mark.d.x,-mark.d.y),mark.tint,Vector2.zero);
                vh.AddTriangle(i,i+1,i+2);
                vh.AddTriangle(i+2,i+3,i);
            }
        }
    }
}
