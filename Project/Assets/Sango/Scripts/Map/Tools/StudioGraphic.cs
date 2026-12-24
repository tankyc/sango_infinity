using UnityEngine;
using UnityEngine.UI;

namespace Sango.Tools
{
    internal enum StudioIcon
    {
        None, Compass, Mountain, Hex, Cube, Flag, Tower, Cloud, Spark,
        Folder, Eye, Undo, Redo, Sliders, Save, Close, Add, Book, Back, Settings, Arrow, Diamond, Map
    }

    // Icons share uGUI's white texture with the panel surfaces. Coordinates use a 24-unit artboard.
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class StudioGraphic : MaskableGraphic
    {
        internal StudioIcon icon;
        internal float radius;
        internal bool shade, rim, fade;
        VertexHelper mesh;
        float unit;
        Vector2 origin;
        static readonly Vector2[] Arc = {
            new(1,0), new(.924f,.383f), new(.707f,.707f), new(.383f,.924f),
            new(0,1), new(-.383f,.924f), new(-.707f,.707f), new(-.924f,.383f),
            new(-1,0), new(-.924f,-.383f), new(-.707f,-.707f), new(-.383f,-.924f),
            new(0,-1), new(.383f,-.924f), new(.707f,-.707f), new(.924f,-.383f)
        };

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            mesh = vh;
            var r = rectTransform.rect;
            if (r.width <= 0 || r.height <= 0) return;
            if (icon == StudioIcon.None)
            {
                DrawSurface(vh,r,color,radius,shade,rim,fade);
                mesh = null;
                return;
            }
            unit = Mathf.Min(r.width, r.height) / 24;
            origin = r.center + new Vector2(-12, 12) * unit;
            switch (icon)
            {
                case StudioIcon.Compass:
                    Ring(12,12,9); Line(6,18,10,10); Line(10,10,18,6); Line(18,6,14,14); Line(14,14,6,18); Line(10,10,14,14); break;
                case StudioIcon.Mountain:
                    Line(2,20,10,4); Line(10,4,18,20); Line(2,20,22,20);
                    Line(14,12,17,8); Line(17,8,22,20); Line(7,10,10,12); Line(10,12,13,10); break;
                case StudioIcon.Hex:
                    for (int i=0;i<6;i++)
                    {
                        float a=i*Mathf.PI/3, b=(i+1)*Mathf.PI/3;
                        Line(12+10*Mathf.Sin(a),12-10*Mathf.Cos(a),12+10*Mathf.Sin(b),12-10*Mathf.Cos(b));
                    }
                    Line(12,12,12,22); Line(12,12,3.5f,7); Line(12,12,20.5f,7); break;
                case StudioIcon.Cube:
                    Line(12,2,22,7); Line(22,7,12,12); Line(12,12,2,7); Line(2,7,12,2);
                    Line(2,7,2,17); Line(22,7,22,17); Line(2,17,12,22); Line(22,17,12,22);
                    Line(12,12,12,22); Line(7,4.5f,17,9.5f); break;
                case StudioIcon.Flag:
                    Line(5,22,5,3); Line(5,4,12,3); Line(12,3,20,5); Line(20,5,20,15);
                    Line(20,15,12,13); Line(12,13,5,14); break;
                case StudioIcon.Tower:
                    Line(2,9,22,9); Line(3,9,12,3); Line(12,3,21,9);
                    Line(6,9,6,14); Line(18,9,18,14); Line(3,14,21,14); Line(5,14,4,21); Line(19,14,20,21);
                    Line(2,21,22,21); Line(12,17,12,20,3); break;
                case StudioIcon.Cloud:
                    Ring(16,7,4); Line(5,19,19,19); Line(19,19,22,16); Line(22,16,20,13);
                    Line(20,13,15,13); Line(15,13,12,9); Line(12,9,8,9); Line(8,9,5,13);
                    Line(5,13,2,15); Line(2,15,2,17); Line(2,17,5,19); break;
                case StudioIcon.Spark:
                    Line(10,3,12,10); Line(12,10,19,13); Line(19,13,12,15); Line(12,15,10,22);
                    Line(10,22,8,15); Line(8,15,1,13); Line(1,13,8,10); Line(8,10,10,3);
                    Line(19,2,19,8); Line(16,5,22,5); break;
                case StudioIcon.Folder:
                    Line(2,5,9,5); Line(9,5,12,8); Line(12,8,22,8); Line(22,8,22,19);
                    Line(22,19,2,19); Line(2,19,2,5); Line(2,11,22,11); break;
                case StudioIcon.Eye:
                    Ring(12,12,3);
                    for(int i=0;i<2;i++)
                    {
                        float y= i==0?6:18;
                        Line(2,12,7,y+ (12-y)*.22f); Line(7,y+(12-y)*.22f,12,y);
                        Line(12,y,17,y+(12-y)*.22f); Line(17,y+(12-y)*.22f,22,12);
                    }
                    break;
                case StudioIcon.Undo:
                case StudioIcon.Redo:
                    int d = icon == StudioIcon.Undo ? 1 : -1;
                    Line(12-9*d,10,12-3*d,4); Line(12-9*d,10,12-3*d,16); Line(12-9*d,10,12+3*d,10);
                    Line(12+3*d,10,12+7*d,12); Line(12+7*d,12,12+9*d,16); Line(12+9*d,16,12+9*d,20); break;
                case StudioIcon.Sliders:
                    Line(3,7,8,7); Ring(11,7,3); Line(14,7,21,7); Line(3,17,12,17); Ring(15,17,3); Line(18,17,21,17); break;
                case StudioIcon.Save:
                    Line(3,3,16,3); Line(16,3,21,8); Line(21,8,21,21); Line(21,21,3,21); Line(3,21,3,3);
                    Line(8,3,8,9); Line(8,9,15,9); Line(15,9,15,3); Ring(12,15,2.5f); break;
                case StudioIcon.Close: Line(5,5,19,19); Line(19,5,5,19); break;
                case StudioIcon.Add: Line(3,12,21,12); Line(12,3,12,21); break;
                case StudioIcon.Book:
                    Line(3,4,12,6); Line(12,6,21,4); Line(3,4,3,18); Line(21,4,21,18);
                    Line(3,18,12,20); Line(12,20,21,18); Line(12,6,12,20); break;
                case StudioIcon.Back: Line(4,12,20,12); Line(4,12,11,5); Line(4,12,11,19); break;
                case StudioIcon.Settings:
                    Ring(12,12,8); Ring(12,12,3);
                    for(int i=0;i<16;i+=2) Segment(new Vector2(12,12)+Arc[i]*8,new Vector2(12,12)+Arc[i]*10,2.5f);
                    break;
                case StudioIcon.Arrow: Line(8,5,15,12); Line(15,12,8,19); break;
                case StudioIcon.Diamond: Line(12,3,21,12); Line(21,12,12,21); Line(12,21,3,12); Line(3,12,12,3); Ring(12,12,2); break;
                case StudioIcon.Map:
                    Line(2,6,9,3); Line(9,3,15,6); Line(15,6,22,3); Line(22,3,22,18);
                    Line(22,18,15,21); Line(15,21,9,18); Line(9,18,2,21); Line(2,21,2,6);
                    Line(9,3,9,18); Line(15,6,15,21); break;
            }
            mesh = null;
        }

        internal static void DrawSurface(VertexHelper mesh, UnityEngine.Rect r, Color color,
            float radius, bool shade, bool rim, bool fade)
        {
            void Add(Vector2 v, Color c) => mesh.AddVert(v,c,Vector2.zero);
            float rad = Mathf.Min(radius, Mathf.Min(r.width,r.height)*.5f);
            int n = rad > 0 ? 20 : 4;
            var half = r.size*.5f;
            Add(r.center, fade ? new Color(color.r,color.g,color.b,color.a*.5f) : color);
            for (int i=0; i<n; i++)
            {
                int corner=i/(n/4);
                var signs = new Vector2(corner==0||corner==3 ? 1 : -1, corner<2 ? 1 : -1);
                var v = Vector2.Scale(half-Vector2.one*rad,signs) + Arc[(i-corner)%16]*rad;
                var c = color;
                if (shade) {float t=1+v.y/half.y*.09f; c.r*=t; c.g*=t; c.b*=t;}
                if (fade) c.a *= .5f-.5f*v.x/half.x;
                Add(r.center+v,c);
            }
            for (int i=0; i<n; i++) mesh.AddTriangle(0,1+(i+1)%n,1+i);
            if (!rim) return;
            for(int i=0;i<n;i++)
            {
                var v = new UIVertex();
                mesh.PopulateUIVertex(ref v,i+1);
                var p = (Vector2)v.position-r.center;
                Add(r.center + Vector2.Scale(p,new Vector2(1-1/half.x,1-1/half.y)), new Color(.87f,.88f,.83f,.17f));
                int a=i+1, b=(i+1)%n+1;
                mesh.AddTriangle(a,a+n,b); mesh.AddTriangle(b,a+n,b+n);
            }
        }

        void Ring(float x, float y, float r)
        {
            var c = new Vector2(x,y);
            for(int i=0;i<16;i++) Segment(c+Arc[i]*r,c+Arc[(i+1)%16]*r,1.7f);
        }
        void Line(float x,float y,float a,float b,float w=1.85f) => Segment(new Vector2(x,y),new Vector2(a,b),w);
        void Segment(Vector2 a,Vector2 b,float w)
        {
            a = origin + Vector2.Scale(a, new Vector2(unit,-unit));
            b = origin + Vector2.Scale(b, new Vector2(unit,-unit));
            var along=(b-a).normalized*w*unit*.5f;
            var normal=new Vector2(-along.y,along.x);
            var edge=normal.normalized*(.48f/canvas.scaleFactor);
            var inner=normal-edge;
            var outer=normal+edge;
            int i=mesh.currentVertCount;
            Add(a-along+inner,color); Add(b+along+inner,color); Add(b+along-inner,color); Add(a-along-inner,color);
            mesh.AddTriangle(i,i+1,i+2); mesh.AddTriangle(i+2,i+3,i);
            var clear=color;
            clear.a=0;
            Add(a-along+outer,clear); Add(b+along+outer,clear); Add(b+along-outer,clear); Add(a-along-outer,clear);
            mesh.AddTriangle(i+4,i+5,i+1); mesh.AddTriangle(i+1,i,i+4);
            mesh.AddTriangle(i+3,i+2,i+6); mesh.AddTriangle(i+6,i+7,i+3);
        }
        void Add(Vector2 v, Color c) => mesh.AddVert(v,c,Vector2.zero);
    }
}
