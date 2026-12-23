using System;
using UnityEngine;
using static UnityEngine.Mathf;
using S = Sango.EditorTools.HanCityAtlas.Surface;

namespace Sango.EditorTools
{
    internal sealed partial class HanCityMesh
    {
        // 扩展图集的后四行，与 HanFacilityAtlas.Paint 对应。
        const S RedSilk=(S)32, BlueSilk=(S)33, Canvas=(S)34, Indigo=(S)35, Leather=(S)36;
        const S Grain=(S)37, Seedlings=(S)38, Soil=(S)39, Coals=(S)40;
        const S DrumSkin=(S)41, Coin=(S)42, Target=(S)43, Pennant=(S)44, JadeBanner=(S)45;
        const S Cedar=(S)46, Water=(S)47, Hoops=(S)48, Parasol=(S)49, Straw=(S)50;
        const S Coal=(S)51, Grass=(S)52, Silver=(S)53, ClayJar=(S)54;
        internal const S WhiteStone=(S)64, BlackStone=(S)65, Linen=(S)66, Paddy=(S)75;
        const S PearlTile=(S)67;
        const S GoldTile=(S)68, IndigoTile=(S)69, PlumTile=(S)70, PineTile=(S)71;
        const S AmberTile=(S)72, CharcoalTile=(S)73, Verdigris=(S)74;
        bool isFacility;
        System.Collections.Generic.List<HanFacilityPart> parts;

        internal void BuildFacility(string name, Mesh mesh, System.Collections.Generic.List<HanFacilityPart> moving=null)
        {
            isFacility = true;
            parts=moving;
            if (!Settlement(name) && !Garrison(name) && !FieldSupplies(name) && !Landmark(name))
                throw new ArgumentException("Unknown facility " + name);
            WriteMesh(mesh);
        }

        // 枢轴按建模坐标填写。导出时把连续的三角面移到局部网格，静态层不保留重影。
        void Moving(string name, Vector3 pivot, Action draw, string parent=null)
        {
            int start=vertices.Count, index=triangles.Count;
            draw();
            if(parts==null) return;
            var origin=new Vector3(-pivot.z,pivot.y,pivot.x);
            int count=vertices.Count-start, length=triangles.Count-index;
            var positions=vertices.GetRange(start,count);
            var faces=triangles.GetRange(index,length);
            for(int i=0;i<count;i++) positions[i]-=origin;
            for(int i=0;i<length;i++) faces[i]-=start;
            var mesh=new Mesh();
            mesh.SetVertices(positions);
            mesh.SetUVs(0,uv.GetRange(start,count));
            mesh.SetTriangles(faces,0);
            mesh.RecalculateNormals();
            parts.Add(new HanFacilityPart {name=name, parent=parent, origin=origin, mesh=mesh});
            vertices.RemoveRange(start,count);
            uv.RemoveRange(start,count);
            triangles.RemoveRange(index,length);
        }

        void Pad(float w, float d, float y, S surface, S side=S.Rock)
        {
            Block(0,-.88f,0,w,.88f+y,d,side,surface,.47f);
        }

        void Steps(float x, float y, float z, float w, float run)
        {
            var a=new Vector3(x-w*.5f,.03f,z-run);
            var b=new Vector3(x-w*.5f,y+.02f,z);
            var across=Vector3.right*w;
            Face(a,b,b+across,a+across,S.Stairs);
            var foot=new Vector3(b.x,.01f,b.z);
            Face(a,foot,b,b,S.Rock);
            Face(a+across,b+across,b+across,foot+across,S.Rock);
        }

        void Hut(float x, float y, float z, float w, float d, float h, S tiles, S front=S.House)
        {
            Block(x,y,z,w*.83f,h,d*.8f,front);
            if (w>=7.8f) Block(x,y,z-d*.397f,Min(2.46f,w*.25f),h*.84f,.24f,S.Gate,S.Timber);
            Block(x,y+h-.07f,z,w*.9f,.33f,d*.86f,S.Bracket,S.Dark,-.21f);
            Roof(x,y+h+.42f,z,w,d,Clamp(d*.31f,1.15f,2.38f),tiles);
        }

        // 环形构件共用侧面与端面，筒仓、鼓面、钱模和靶心只占一份网格。
        void Round(Vector3 center, Vector3 axis, float bottom, float top, S side, S lid, int count=10)
        {
            var u=Abs(axis.normalized.x)>.99f ? Vector3.up : Vector3.right;
            var v=Vector3.Cross(u,axis.normalized);
            Vector3 Ray(int i) => u*Cos(2*PI*i/count)+v*Sin(2*PI*i/count);
            int Cap(Vector3 p) => Vertex(center+axis+top*p,lid,.5f+.5f*Vector3.Dot(p,u),.5f+.5f*Vector3.Dot(p,v));
            int hub=Cap(Vector3.zero);
            for (int i=0; i<count; i++)
            {
                Vector3 a=Ray(i), b=Ray(i+1);
                Face(center+bottom*a,center+axis+top*a,center+axis+top*b,center+bottom*b,side);
                triangles.Add(hub); triangles.Add(Cap(b)); triangles.Add(Cap(a));
            }
        }

        void Standard(float x, float y, float z, float h, S cloth)
        {
            Block(x,y,z,.22f,h,.22f,S.Timber,S.Bronze);
            Block(x,y+h-.32f,z,2.06f,.19f,.27f,S.Bronze,S.Bronze);
            Block(x,y+h-3.02f,z-.14f,1.51f,2.76f,.11f,cloth);
        }

        void Fence(float x, float y, float z, float span, float h, bool alongZ=false)
        {
            void Timber(float offset, float bottom, float length, float height, float depth) =>
                Block(x+(alongZ ? 0 : offset),bottom,z+(alongZ ? offset : 0),
                    alongZ ? depth : length,height,alongZ ? length : depth,Cedar,S.Timber);
            for (int s=-1; s<=1; s++)
                Timber(s*span*.48f,y,.31f,h,.31f);
            Timber(0,y+h*.62f,span,.27f,.26f);
        }

        void Stock(float x,float y,float z,float w,float h,float d,S top)
        {
            Block(x,y,z,w,h,d,S.Planks,top,.12f);
            Block(x,y+h-.08f,z,w+.12f,.13f,d+.12f,Cedar,top);
        }

        // 四角拉高，布面下垂，沿布边做出连续的短帘和三角系绳。
        void Shade(float x,float y,float z,float w,float d,float h,S fabric)
        {
            Vector3 Point(int i,int j)
            {
                float u=i/6f,v=j/4f;
                float lift=.95f*Pow(Abs(2*u-1),2)+.34f*Cos(v*PI*2)+.32f*v+.27f*u;
                return new Vector3(x+w*(u-.5f),y+h+lift,z+d*(v-.5f));
            }
            for(int i=0;i<6;i++)
            {
                for(int j=0;j<4;j++)
                {
                    var a=Point(i,j);var b=Point(i,j+1);var c=Point(i+1,j+1);var e=Point(i+1,j);
                    Face(a,b,c,e,fabric,0,0,j*.25f,(j+1)*.25f);
                    Face(e,c,b,a,fabric);
                }
                var left=Point(i,0); var right=Point(i+1,0);
                var drop=Vector3.down*(i%2==0?.61f:.44f);
                Face(left+drop,left,right,right+drop,i%2==1 || fabric==Linen ? fabric : Reed);
            }
            for(int i=0;i<=6;i+=6)
            for(int j=0;j<=4;j+=4)
            {
                var top=Point(i,j);
                var post=new Vector3(top.x,y,top.z);
                Beam(post,top+Vector3.up*.24f,.22f,Cedar);
                Beam(post+Vector3.up*(h*.68f),Point(i==0?1:5,j),.12f,S.Timber);
            }
        }

        void Yard(float y,S walls, float h)
        {
            Block(0,y,7.74f,16.12f,h,.59f,walls,S.Walk);
            for (int s=-1;s<=1;s+=2)
            {
                Block(s*7.78f,y,0,.62f,h,15.5f,walls,S.Walk);
                Block(s*5.13f,y,-7.73f,5.94f,h,.64f,walls,S.Walk);
            }
        }

        void Hoist(float x, float y, float z)
        {
            for (int s=-1;s<=1;s+=2)
                Block(x+s*.82f,y,z,.49f,4.72f,.49f,Cedar,S.Timber);
            Beam(new Vector3(x-2.89f,y+3.52f,z),new Vector3(x+3.88f,y+6.28f,z),.43f,S.Timber);
            Block(x+3.61f,y+2.14f,z,.14f,3.98f,.14f,S.Dark);
            Block(x+3.61f,y+.97f,z,1.53f,1.29f,1.28f,Hoops,S.Planks);
        }
    }
}
