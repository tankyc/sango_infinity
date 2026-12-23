using UnityEngine;
using static UnityEngine.Mathf;
using S = Sango.EditorTools.HanCityAtlas.Surface;

namespace Sango.EditorTools
{
    internal sealed partial class HanCityMesh
    {
        const S Reed=(S)55, Lacquer=(S)56, Carpet=(S)57, Moss=(S)58, Sack=(S)59,
                Bark=(S)60, Wicker=(S)61, LakeSilk=(S)62, Cinder=(S)63;

        // 局部坐标允许单独摆转摊位、船台、屋舍和器械。写入后的顶点已经把 -Z 转为地图 +X。
        void Place(float x,float y,float z,float yaw,System.Action draw,float scale=1)
        {
            int start=vertices.Count;
            draw();
            var rotation=Quaternion.Euler(0,yaw,0);
            var offset=new Vector3(-z,y,x);
            for(int i=start;i<vertices.Count;i++) vertices[i]=offset+rotation*(vertices[i]*scale);
        }

        // 起伏的地脚与散石共用收分轮廓。顶部按平面投影，土纹、田畦不会向中心收束。
        void Patch(float x,float y,float z,float w,float d,S top,S side,float slope=.55f,
                   float rough=.12f,float bottom=-.83f,int count=15,float power=.73f)
        {
            float Shape(float t) => Sign(t)*Pow(Abs(t),power);
            int Add(Vector3 p) => Vertex(p,top,.5f+(p.x-x)/w,.5f+(p.z-z)/d);
            int center=Add(new Vector3(x,y,z));
            float seed=x*5.23f+z*2.91f+w;
            Vector3 Edge(int i,float inset,float height)
            {
                float a=(i%count)*2*PI/count;
                float size=.5f-rough*(.53f+.28f*Cos(a*3+seed)+.19f*Sin(a*7-seed));
                return new Vector3(x+Shape(Cos(a))*size*(w-inset),height,z+Shape(Sin(a))*size*(d-inset));
            }
            for(int i=0;i<count;i++) Add(Edge(i,slope,y));
            for(int i=0;i<count;i++)
            {
                triangles.Add(center); triangles.Add(center+1+(i+1)%count); triangles.Add(center+1+i);
                Face(Edge(i,0,bottom),Edge(i,slope,y),Edge(i+1,slope,y),Edge(i+1,0,bottom),side);
            }
        }

        void Boulder(float x,float y,float z,float r,float height,S rock=S.Rock)
        {
            Vector3 Rim(int i,float h,float scale)
            {
                float a=i%7*(2*PI/7);
                float q=r*scale*(.87f+.13f*Cos(a*3+x+z));
                return new Vector3(x+q*Cos(a)+r*.16f*h,y+height*h,z+q*Sin(a)*.88f);
            }
            for(int i=0;i<7;i++)
            {
                var a=Rim(i,.61f,.86f); var b=Rim(i+1,.61f,.86f);
                Face(Rim(i,0,1),a,b,Rim(i+1,0,1),rock);
                var c=Rim(i,.93f,.49f); var d=Rim(i+1,.93f,.49f);
                Face(a,c,d,b,i%3==0 ? S.Granite : rock);
                var peak=Rim(0,1,0);
                Face(c,peak,peak,d,rock);
            }
        }

        void Vessel(float x,float y,float z,float r,S side=ClayJar,S content=S.Dark)
        {
            var p=new Vector3(x,y,z);
            Round(p,Vector3.up*r*.86f,r*.61f,r,side,side,9);
            Round(p+Vector3.up*r*.86f,Vector3.up*r*.79f,r,.56f*r,side,side,9);
            Round(p+Vector3.up*r*1.65f,Vector3.up*r*.23f,.63f*r,.68f*r,S.Timber,content,9);
        }

        void Lantern(float x,float y,float z,float r=.53f)
        {
            Block(x,y-r*2.46f,z,.12f,2.5f*r,.12f,S.Timber);
            var p=new Vector3(x,y-r*1.97f,z);
            Round(p,Vector3.up*r*.78f,.54f*r,r,Lacquer,Lacquer);
            Round(p+Vector3.up*r*.78f,Vector3.up*r*.78f,r,.54f*r,Lacquer,S.Bronze);
            Round(p-Vector3.up*.11f,Vector3.up*.16f,.55f*r,.56f*r,S.Bronze,S.Red,8);
        }

        void Umbrella(float x,float y,float z,float r,S cover=Parasol)
        {
            Block(x,.1f,z,.19f,y,.19f,Cedar);
            var tip=new Vector3(x,y,z);
            Vector3 Edge(int i,float f)
            {
                float a=(i%18)*(PI/9);
                return tip+r*new Vector3(f*Cos(a),-.47f*f+.045f*(i%2)*f,f*Sin(a));
            }
            for(int i=0;i<18;i++)
            {
                var a=Edge(i,.74f); var b=Edge(i+1,.74f);
                var c=Edge(i,1); var d=Edge(i+1,1);
                Face(a,tip,tip,b,cover);
                Face(c,a,b,d,cover);
                Face(c-Vector3.up*.16f,c,d,d-Vector3.up*.16f,i%2==0?S.Bronze:cover);
                if(i%2==0) Beam(tip+Vector3.up*.04f,c,.074f,S.Bronze);
            }
            Block(x,y-.12f,z,.23f,.44f,.23f,S.Red,S.Bronze);
        }

        // 以折线围出牧场或寨栅，木桩按间距略有高低，保留出入口。
        void Stockade(float h,bool solid,params Vector2[] path)
        {
            for(int i=1;i<path.Length;i++)
            {
                var a=path[i-1];var b=path[i];
                Vector3 Along(float t,float y) => new Vector3(Lerp(a.x,b.x,t),y,Lerp(a.y,b.y,t));
                int n=CeilToInt((a-b).magnitude/(solid?.77f:2.56f));
                for(int j=0;j<=n;j++)
                {
                    if(i>1&&j==0) continue;
                    var p=Along((float)j/n,-.19f);
                    float top=h*(.97f+.075f*Sin(p.x*17+p.z*9));
                    float s=solid?.59f:.32f;
                    Block(p.x,p.y,p.z,s,top-p.y,s,j%3==0?Bark:Cedar,S.Timber);
                    Block(p.x,top,p.z,s,.55f,s,Cedar,S.Planks,s*.84f);
                }
                foreach(float f in new[]{.35f,.81f})
                    Beam(Along(0,f*h),Along(1,f*h),solid?.34f:.25f,S.Timber);
            }
        }

        void Wheel(Vector3 p,float r,S rim=Cedar,int spokes=10)
        {
            // 轮缘、辐条与横贯轮毂，沿局部 Z 轴架设。
            Vector3 Ray(int i) => r*new Vector3(Cos(i*2*PI/spokes),Sin(i*2*PI/spokes),0);
            for(int i=0;i<spokes;i++)
            {
                Beam(p+Ray(i),p+Ray(i+1),r*.148f,rim);
                Beam(p,p+Ray(i),r*.097f,Cedar);
            }
            Round(p+Vector3.forward*r*.22f,Vector3.back*r*.44f,r*.25f,r*.23f,S.Timber,S.Bronze,8);
        }

        void Cart(float x,float z,float angle,S load)
        {
            Place(x,0,z,angle,()=>{
                for(int s=-1;s<=1;s+=2)
                {
                    Wheel(new Vector3(0,1.14f,s*1.41f),.99f);
                    Block(0,1.56f,s*1.19f,3.84f,.69f,.21f,Hoops,Cedar);
                    Beam(new Vector3(1.54f,1.44f,s*.89f),new Vector3(4.03f,.37f,s*.73f),.18f,Cedar);
                }
                Block(0,1.14f,0,3.86f,.45f,2.62f,S.Timber,S.Planks);
                for(int i=-1;i<=1;i++)
                    Block(i*1.12f,1.58f,0,1.08f,.91f,1.98f,Wicker,load,.23f);
            });
        }

        void Grove(float x,float z,float size)
        {
            Place(x,.12f,z,0,()=>{
                Beam(Vector3.zero,new Vector3(.44f,3.76f,0),.36f,Bark);
                for(int i=0;i<3;i++)
                {
                    var p=new Vector3((i-1)*1.06f,i==1?3.75f:2.53f+i*.15f,.66f*Cos(i*3));
                    Beam(new Vector3(.14f,1.47f,0),p,.26f,Cedar);
                    Round(p-Vector3.up*.42f,Vector3.up*.65f,.67f,1.37f,Moss,Moss,7);
                    Round(p+Vector3.up*.23f,Vector3.up*1.13f,1.37f,.38f,i==1 ? Grass : Moss,Moss,7);
                }
            },size);
        }

        void Hall(float x,float y,float z,float w,float d,float h,S tiles,float angle=0)
        {
            Place(x,y,z,angle,()=>{
                Block(0,0,0,w*.87f,.47f,d*.87f,S.Rock,S.Walk,.2f);
                Pavilion(0,.47f,0,w,h,d,d*.34f,tiles,S.Hall,true);
                float door=-d*.398f;
                Block(0,.47f,door,w*.24f,h*.89f,.18f,S.Gate,S.Timber);
                for(int s=-1;s<=1;s+=2)
                {
                    Block(s*w*.17f,.47f,door,.27f,h,.27f,S.Red,S.Bronze);
                    Lantern(s*w*.32f,h+.48f,door-.32f,.42f);
                }
                for(int i=0;i<3;i++) Block(0,i*.14f,door-.84f+i*.38f,w*.32f,.17f,.48f,S.Rock,S.Granite);
            });
        }
    }
}
