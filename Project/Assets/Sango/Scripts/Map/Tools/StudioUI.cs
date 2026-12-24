using UnityEngine;
using UnityEngine.UI;
using Box = UnityEngine.Rect;
using UnityEngine.Events;

namespace Sango.Tools
{
    internal static class StudioUI
    {
        internal static readonly Color Ink = new Color32(15,26,36,255), Panel = new Color32(21,36,47,250),
            Control = new Color32(40,61,75,255), Selected = new Color32(35,93,93,255),
            Line = new Color32(66,86,97,255), Jade = new Color32(131,231,208,255),
            Gold = new Color32(244,202,130,255), Paper = new Color32(245,241,222,255),
            Muted = new Color32(179,199,206,255), Danger = new Color32(255,165,140,255);
        static Font body, title;

        // Use the product title from Player Settings for both workshop landing pages.
        internal static string SeriesTitle => Application.productName;

        internal static RectTransform Node(Transform parent, string name)
        {
            var r = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            r.SetParent(parent,false);
            r.anchorMin = r.anchorMax = r.pivot = new Vector2(0,1);
            return r;
        }

        internal static void Place(this RectTransform r, Box b)
        {
            var p = new Vector2(b.x,-b.y);
            if (r.anchoredPosition != p) r.anchoredPosition = p;
            if (r.sizeDelta != b.size) r.sizeDelta = b.size;
        }

        internal static void Stretch(this RectTransform r, float x=0, float y=0)
        {
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.offsetMin = new Vector2(x,y);
            r.offsetMax = new Vector2(-x,-y);
        }

        internal static StudioGraphic Surface(Transform parent, string name, Color tint, float radius=0, bool rim=false, bool hit=false)
        {
            var g = Node(parent,name).gameObject.AddComponent<StudioGraphic>();
            g.raycastTarget=hit;
            g.radius=radius;
            g.rim=g.shade=rim;
            g.color=tint;
            return g;
        }

        internal static StudioGraphic Icon(Transform parent, StudioIcon glyph, Color tint)
        {
            var g=Surface(parent,glyph.ToString(),tint);
            g.icon=glyph;
            return g;
        }

        internal static Text Caption(Transform parent, string text, int size, Color tint, TextAnchor alignment=TextAnchor.MiddleLeft, bool script=false)
        {
            if (!body) body=Resources.Load<Font>("siyuancn");
            if (script && !title) title=Resources.Load<Font>("kaiti");
            var t=Node(parent,"文字").gameObject.AddComponent<Text>();
            t.raycastTarget=false;
            t.font=script && title ? title : body;
            t.fontSize=size;
            t.color=tint;
            t.alignment=alignment;
            t.supportRichText=false;
            t.horizontalOverflow=HorizontalWrapMode.Wrap;
            t.verticalOverflow=VerticalWrapMode.Truncate;
            t.text=text;
            return t;
        }

        internal static void NavigationOff(Selectable s)
        {
            s.navigation = new Navigation { mode=Navigation.Mode.None };
            var c=s.colors;
            c.normalColor=Color.white;
            c.highlightedColor=new Color(1.15f,1.18f,1.2f,1);
            c.pressedColor=new Color(.67f,.8f,.83f,1);
            c.selectedColor=Color.white;
            c.disabledColor=new Color(.7f,.75f,.8f,.65f);
            c.fadeDuration=.08f;
            s.colors=c;
        }

        internal sealed class ActionButton
        {
            internal readonly StudioGraphic face, glyph;
            internal readonly Text label;
            internal readonly Button button;
            internal RectTransform Rect => face.rectTransform;

            internal ActionButton(Transform parent, string text, StudioIcon icon, UnityAction click, int size=15)
            {
                face=Surface(parent,text,Control,6,true,true);
                button=face.gameObject.AddComponent<Button>();
                button.targetGraphic=face;
                NavigationOff(button);
                if (click != null) button.onClick.AddListener(click);
                if(icon!=StudioIcon.None) glyph=Icon(Rect,icon,Paper);
                label=Caption(Rect,text,size,Paper,TextAnchor.MiddleCenter);
                label.resizeTextForBestFit=true;
                label.resizeTextMinSize=12;
                label.resizeTextMaxSize=size;
                label.rectTransform.Stretch(3,1);
            }

            internal void Paint(Color fill, Color foreground, bool enabled=true)
            {
                button.interactable=enabled;
                face.color=fill;
                Color c=enabled?foreground:new Color32(108,129,139,255);
                if(glyph) glyph.color=c;
                label.color=c;
            }

            internal void Set(Box b, bool vertical=false)
            {
                Rect.Place(b);
                if(!glyph) return;
                float n=vertical ? (b.height>=50 ? 23:20) : Mathf.Min(22,b.height-12);
                bool only=string.IsNullOrEmpty(label.text);
                float x=vertical || only ? (b.width-n)/2 : Mathf.Max(4,(b.width-n-label.fontSize*label.text.Length-7)/2);
                glyph.rectTransform.Place(new Box(x,vertical? (b.height-n-18)/2 : (b.height-n)/2,n,n));
                var t=label.rectTransform;
                t.anchorMin=t.anchorMax=new Vector2(0,1);
                if(vertical) t.Place(new Box(0,(b.height+n-18)/2,b.width,19));
                else
                {
                    t.Place(new Box(x+n+6,0,Mathf.Max(0,b.width-x-n-8),b.height));
                    label.alignment=TextAnchor.MiddleLeft;
                }
            }
        }
    }
}
