using System;
using UnityEngine;

namespace Sango.EditorTools
{
    // A transparent pixel canvas. Coordinates are relative to the foot pivot,
    // positive Y points down. The atlas stores each trimmed cell with its own pivot.
    internal abstract class San11SpriteRaster
    {
        const int W=200, H=166, X=100, Y=128;
        protected const int Ink=0x171623;
        readonly int[] canvas=new int[W*H];
        int left,right,top,bottom;
        protected void Clear()
        {
            Array.Clear(canvas,0,canvas.Length);
            left=top=999;right=bottom=-999;
        }
        protected void Dot(int x,int y,int color)
        {
            if(x<=1-X || x>=W-X-2 || y<=1-Y || y>=H-Y-2)
                throw new InvalidOperationException($"Sprite extends outside its canvas at {x},{y}");
            canvas[(Y+y)*W+X+x]=color;
            if(x<left)left=x;
            if(x>right)right=x;
            if(y<top)top=y;
            if(y>bottom)bottom=y;
        }
        protected void Box(int x,int y,int w,int h,int color)
        {
            for(int i=0;i<h;i++)
                for(int j=0;j<w;j++) Dot(x+j,y+i,color);
        }
        protected void Oval(int x,int y,int rx,int ry,int color)
        {
            for(int i=-ry;i<=ry;i++)
            {
                int r=(int)((rx+.35f)*Mathf.Sqrt(1-i*i/((ry+.23f)*(ry+.23f))));
                Box(x-r,y+i,2*r+1,1,color);
            }
        }
        protected void Line(int x,int y,int endX,int endY,int color,int thickness=1)
        {
            int dx=endX-x,dy=endY-y,count=Math.Max(Math.Abs(dx),Math.Abs(dy));
            if(count==0) { Dot(x,y,color);return; }
            for(int k=0;k<=count;k++)
            {
                int px=x+Mathf.RoundToInt((float)k*dx/count), py=y+Mathf.RoundToInt((float)k*dy/count);
                Box(px-thickness/2,py-thickness/2,thickness,thickness,color);
            }
        }
        protected void Edge(int x,int y,int ex,int ey,int width,int color)
        {
            Line(x,y,ex,ey,Ink,width+2);
            Line(x,y,ex,ey,color,width);
        }

        readonly int[] intersections=new int[48];
        protected void Poly(int color,params int[] points)
        {
            int last=points.Length-2,lo=points[1],hi=lo;
            for(int i=3;i<points.Length;i+=2){lo=Math.Min(lo,points[i]);hi=Math.Max(hi,points[i]);}
            for(int y=lo;y<hi;y++)
            {
                int count=0;
                for(int i=0,j=last;i<=last;j=i,i+=2)
                {
                    int a=points[i+1],b=points[j+1];
                    if((a>y)==(b>y))continue;
                    intersections[count++]=points[i]+Mathf.RoundToInt((float)(y-a)*(points[j]-points[i])/(b-a));
                }
                Array.Sort(intersections,0,count);
                for(int i=0;i<count;i+=2)
                    for(int x=intersections[i];x<=intersections[i+1];x++) Dot(x,y,color);
            }
        }
        protected static int Shade(int rgb,float factor)
        {
            int C(int b)=>Math.Min(255,(int)((b&255)*factor));
            return C(rgb>>16)<<16|C(rgb>>8)<<8|C(rgb);
        }

        internal struct Tile
        {
            public int w,h;
            public Vector2 center;
            public Color32[] colors;
        }
        protected Tile Finish(bool mirror)
        {
            int w=right-left+3,h=bottom-top+3;
            var tile=new Tile{w=w,h=h,center=new Vector2((left+right)*.5f*(mirror?-1:1),-(top+bottom)*.5f),
                colors=new Color32[w*h]};
            for(int y=0;y<h;y++)
            for(int x=0;x<w;x++)
            {
                int i=(Y+y+top-1)*W+X+left-1+x;
                int c=canvas[i];
                if(c==0 && (canvas[i-1]|canvas[i+1]|canvas[i-W]|canvas[i+W])!=0) c=Ink;
                if(c!=0)tile.colors[y*w+(mirror?w-1-x:x)]=new Color32((byte)(c>>16),(byte)(c>>8),(byte)c,255);
            }
            return tile;
        }
    }
}
