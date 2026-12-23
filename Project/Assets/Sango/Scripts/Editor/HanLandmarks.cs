using UnityEngine;
using static UnityEngine.Mathf;
using S = Sango.EditorTools.HanCityAtlas.Surface;

namespace Sango.EditorTools
{
    internal sealed partial class HanCityMesh
    {
        // 阴阳鱼与鱼眼共用一层盘面，按相接的弧线分色，避免俯视缩小时贴面闪烁。
        void TaijiDisc()
        {
            const int steps=16;
            const float radius=3.37f, edge=3.51f, rim=3.72f;
            var top=Vector3.up*.56f;
            int Add(Vector3 p,S s) => Vertex(p,s,.5f+p.x/(2*rim),.5f+p.z/(2*rim));
            for(int x=-1;x<=1;x+=2)
            for(int z=-1;z<=1;z+=2)
            {
                void Triangle(int a,int b,int c)
                {
                    triangles.Add(a);
                    triangles.Add(x==z?b:c);
                    triangles.Add(x==z?c:b);
                }
                void Strip(Vector3 a,Vector3 b,Vector3 c,Vector3 d,S s)
                {
                    int start=Add(a,s), end=Add(c,s);
                    Triangle(start,Add(b,s),end);
                    if(a!=d) Triangle(start,end,Add(d,s));
                }

                S body=x>0?WhiteStone:BlackStone, eye=x>0?BlackStone:WhiteStone, tail=z>0?WhiteStone:BlackStone;
                Vector3 Ray(float angle) => new Vector3(x*Cos(angle),0,z*Sin(angle));
                var axis=Vector3.right*x;
                var center=top+axis*(radius*.5f);
                int hub=Add(center,eye);
                var pupil=center+axis*(radius*.16f);
                var inner=top+axis*radius;
                for(int i=1;i<=steps;i++)
                {
                    // 外圈走过一象限时，内圈恰好走过半圆。两端取精确轴向以闭合接缝。
                    float angle=i*(PI*.5f/steps);
                    var next=i==steps?Vector3.forward*z:Ray(angle);
                    var arc=i==steps?Vector3.left*x:Ray(2*angle);
                    var nextPupil=center+arc*(radius*.16f);
                    var nextInner=center+arc*(radius*.5f);
                    Triangle(hub,Add(nextPupil,eye),Add(pupil,eye));
                    Strip(pupil,nextPupil,nextInner,inner,body);
                    Strip(inner,nextInner,top+next*radius,top+axis*radius,tail);
                    Strip(top+axis*radius,top+next*radius,top+next*edge,top+axis*edge,BlackStone);
                    var a=Vector3.up*.45f+axis*rim;
                    var b=Vector3.up*.45f+next*rim;
                    Strip(top+axis*edge,top+next*edge,b,a,S.Bronze);
                    if(x!=z) (a,b)=(b,a);
                    Face(a-Vector3.up*.27f,a,b,b-Vector3.up*.27f,S.Rock);
                    axis=next;
                    pupil=nextPupil;
                    inner=nextInner;
                }
            }
        }

        bool Landmark(string id)
        {
            switch(id)
            {
                case "stone_maze":
                    Patch(0,.21f,0,18.21f,18.21f,Soil,S.Loess);
                    TaijiDisc();
                    for(int i=0;i<8;i++)
                        Place(0,0,0,45*i,()=>{
                            for(int j=-1;j<=1;j++)
                                Boulder(1.69f*j,.16f,7.43f,1.12f,j==0?4.78f:2.66f,S.Granite);
                            Boulder(.84f,.15f,4.77f,1.04f,2.19f);
                        });
                    break;
                case "bandit_camp":
                    Patch(0,.41f,0,18.45f,17.9f,Soil,S.Loess);
                    Stockade(2.93f,true,new Vector2(-2,-7),new Vector2(-6,-5),new Vector2(-8,3),new Vector2(-5,7),
                        new Vector2(4,8),new Vector2(7,5),new Vector2(8,-5),new Vector2(3,-7));
                    Place(-1.91f,.36f,2.78f,-11,()=>Hut(0,0,0,9.56f,5.56f,3.42f,S.Thatch,Hoops));
                    Sentry(5.43f,.23f,-4.62f,5.83f,false);
                    Shade(-3.82f,.24f,-2.26f,5.64f,3.83f,2.36f,Indigo);
                    Vessel(1.51f,.29f,-2,1.38f,Cinder,Coals);
                    break;
                case "rockfall":
                    for(int i=-2;i<=2;i++)
                    {
                        Boulder(i*2.97f,-.51f,2.46f+Sin(i*3),3.08f,5.68f+Cos(i*2)*2.73f);
                        Boulder(i*2.52f,-.26f,-1.72f,2.51f,3.96f+Sin(i*3));
                    }
                    Stockade(2.21f,false,new Vector2(-7,1),new Vector2(-5,-4),new Vector2(5,-4),new Vector2(7,1));
                    break;
                case "levee":
                    for(int i=-2;i<=2;i++)
                    {
                        Block(3.74f*i,-1.38f,i*i*.53f,4.21f,5.83f,7.48f,S.Rock,Soil,1.08f);
                        for(int j=-1;j<=1;j+=2)
                            Block(3.74f*i,-1.4f,i*i*.53f+3.23f*j,.65f,6.98f,.72f,Cedar,S.Timber);
                    }
                    Block(0,4.42f,0,6.16f,.57f,4.61f,Cedar,S.Planks);
                    Wheel(new Vector3(0,6.41f,.79f),1.64f);
                    break;
                case "ford":
                    for(int i=-4;i<=4;i++)
                    {
                        Boulder(i*1.82f,-.76f,Sin(i)*1.64f,1.71f,1.68f,S.Granite);
                        Boulder(i*1.88f,-.54f,Sin(i)*1.64f+2.76f,1.27f,1.13f);
                    }
                    break;
                case "crags":
                    Boulder(-2.22f,-1.02f,.42f,7.38f,14.74f);
                    Boulder(4.22f,-1,1.23f,5.17f,9.14f);
                    for(int i=-1;i<=1;i++) Boulder(i*4.06f,-.87f,-4.31f,3.01f,4.33f+Sin(i),Moss);
                    Grove(5.83f,-2.32f,1.07f);
                    break;
                case "frontier_wall":
                    for(int i=-1;i<=1;i+=2)
                        Place(5.31f*i,0,1.24f,i*17,()=>{
                            Block(0,-.84f,0,7.71f,5.84f,4.98f,S.Loess,S.Walk,.7f);
                            Battlements(0,5,-1.72f,7.23f,4);
                        });
                    Block(0,-.93f,0,7.45f,8.14f,7.22f,S.Rock,S.Walk,1.12f);
                    Block(0,7.16f,0,6.64f,.96f,6.6f,S.Slits,S.Granite);
                    for(int s=-1;s<=1;s+=2) Battlements(0,8.1f,s*2.99f,6.48f,4);
                    break;
                case "relics":
                    Patch(0,.48f,0,18.19f,17.91f,Moss,S.Rock);
                    Wreck(-1.19f,.43f,-1.17f,12.43f,10.71f);
                    for(int i=0;i<4;i++)
                        Block(-6+i*3.87f,.43f,5.81f,1.37f,4.77f+Sin(i*5)*2.43f,1.56f,S.Rock,S.Granite,.38f);
                    Grove(6.68f,-3.42f,1.29f);
                    break;
                case "shrine": case "ancestral_hall":
                    bool grand=id=="ancestral_hall";
                    Patch(0,1.15f,1.34f,18.48f,15.98f,S.Walk,S.Rock,.75f,.06f);
                    Hall(0,1.15f,2.33f,grand?15.45f:10.62f,8.49f,4.02f,grand?S.Steel:S.Jade);
                    if(grand) Pavilion(0,7.31f,2.33f,10.14f,2.76f,6.56f,2.06f,S.Ink,S.Hall,true);
                    for(int s=-1;s<=1;s+=2)
                    {
                        if(grand) Standard(s*5.49f,1.11f,-3.96f,7.64f,Pennant);
                        else Grove(s*6.29f,-1.83f,1.36f);
                        Vessel(s*2.96f,1.16f,-3.22f,1.09f,S.Bronze,Coals);
                    }
                    Steps(0,1.29f,-4.15f,4.42f,4.53f);
                    break;
                default: return false;
            }
            return true;
        }
    }
}
