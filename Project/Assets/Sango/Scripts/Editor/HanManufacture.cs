using UnityEngine;
using static UnityEngine.Mathf;
using S = Sango.EditorTools.HanCityAtlas.Surface;

namespace Sango.EditorTools
{
    internal sealed partial class HanCityMesh
    {
        void Kiln(float x,float z,float h,float radius)
        {
            var p=new Vector3(x,.16f,z);
            Round(p,Vector3.up*2.21f,radius,radius*.84f,S.Rock,Cinder,10);
            Round(p+Vector3.up*2.19f,Vector3.up*1.11f,radius*.85f,radius*.55f,S.RedEarth,Cinder,10);
            Round(p+Vector3.up*3.28f,Vector3.up*(h-3.28f),radius*.54f,radius*.38f,Cinder,Coals,10);
            foreach(float t in new[]{.04f,.58f,1f})
                Round(p+Vector3.up*Lerp(3.21f,h,t),Vector3.up*.27f,radius*(.62f-.16f*t),
                    radius*(.62f-.16f*t),Cinder,t==1f?Coals:S.RedEarth);
            Block(x,.23f,z-radius*.88f,radius*.86f,1.63f,.84f,Coals,Cinder,.27f);
            for(int i=-1;i<=1;i+=2)
                Block(x+i*.46f*radius,.18f,z-radius*.9f,.42f,1.83f,.93f,S.Rock,S.Granite);
        }

        void Furnace(string id)
        {
            bool mint=id=="4636", large=id=="forge_3", improved=id=="4709"||large;
            Patch(-1,.21f,1,17.38f,16.43f,Soil,S.Loess);
            if(mint)
            {
                Hall(.04f,.23f,4.27f,10.61f,6.31f,3.67f,S.Jade);
                Kiln(-5.65f,-.03f,8.33f,2.78f);
                Kiln(5.93f,1.64f,6.33f,2.62f);
                Patch(0,.88f,-4.37f,9.32f,7.1f,S.Planks,Cedar,.23f,.04f);
                Round(new Vector3(0,.89f,-4.2f),Vector3.up*.38f,2.72f,2.64f,S.Bronze,Coin,18);
                for(int i=0;i<5;i++)
                    Round(new Vector3(3.7f+i*.82f,.22f,-3.6f-i*.65f),Vector3.up*(.96f+i*.44f),.78f,.78f,S.Bronze,Coin);
                Standard(-4.32f,.27f,-5.23f,5.8f,JadeBanner);
                return;
            }
            Kiln(-4.67f,-1.58f,improved?8.71f:6.44f,3.27f);
            // 露天浇铸沟从炉口引向橙红色铁水池，留出焦炭、铁砧和风箱的操作面。
            Place(.94f,0,-5.57f,6,()=>{
                Patch(0,.73f,0,8.32f,5.16f,Cinder,S.Rock,.36f,.03f);
                Patch(0,.78f,0,7.3f,4.27f,Coals,S.Dark,.18f,.02f,.63f);
                Block(-4.35f,.25f,0,3.12f,.55f,1.43f,Cinder,Coals);
                for(int i=0;i<3;i++) Block(-1.97f+.94f*i,.79f,0,.41f,.21f,3.43f,S.Dark,Silver);
            });
            if (improved)
            {
                Kiln(5.07f,3.77f,large?9.48f:6.31f,2.93f);
                if(large)
                {
                    Kiln(-.57f,5.55f,6.11f,2.21f);
                    Place(-5.31f,.22f,4.03f,78,()=>Hut(0,0,0,7.72f,5.41f,3.73f,CharcoalTile));
                    var axle=new Vector3(1,3.41f,.27f);
                    Moving("Flywheel",axle,()=>Wheel(axle,2.91f,Cinder));
                    for(int i=-1;i<=1;i+=2) Block(1,.17f,.27f+i*.91f,.42f,3.36f,.39f,Cedar,S.Bronze);
                }
                else Place(-2.77f,.16f,4.62f,-9,()=>Hut(0,0,0,9.86f,5.1f,3.16f,CharcoalTile));
            }
            else Place(.67f,.16f,4.27f,13,()=>Hut(0,0,0,11.73f,5.61f,2.77f,CharcoalTile));
            for(int i=0;i<5;i++) Boulder(6.25f+1.37f*Sin(i*2),.07f,-2.13f+i*.65f,1.21f,1.36f+.36f*i,Cinder);
            Block(3.37f,.17f,-1.61f,1.75f,1.33f,1.55f,Bark,S.Planks);
            Block(3.37f,1.5f,-1.61f,2.03f,.74f,1.06f,Cinder,Silver,-.51f);
            Beam(new Vector3(2.27f,2.34f,-1.83f),new Vector3(4.28f,2.61f,-1.6f),.19f,Cedar);
            Block(4.17f,2.21f,-1.61f,.52f,.64f,1.19f,Cinder,Silver);
        }

        void Workshop(int tier)
        {
            Patch(0,.27f,0,18.63f,17.46f,Soil,S.Loess);
            Stockade(1.71f,false,new Vector2(-3,-8),new Vector2(-8,-6),new Vector2(-8,5),
                new Vector2(-5,8),new Vector2(6,7),new Vector2(8,4));
            Place(-3.44f,.25f,4.52f,-9,()=>Hut(0,0,0,9.19f,5.31f,tier==1?2.69f:3.48f,AmberTile));
            Hoist(3.98f,.24f,4.51f);
            // 工房按工序从轮毂与辐条、轮舆车架发展到整台有顶的冲车。
            Place(-.93f,.25f,-2.43f,-13,()=>{
                if(tier==1)
                {
                    Place(-1.09f,.48f,0,0,()=>{
                        int start=vertices.Count;
                        Wheel(Vector3.zero,3.41f,Cedar,12);
                        for(int i=start;i<vertices.Count;i++) vertices[i]=Quaternion.Euler(0,0,-90)*vertices[i];
                    });
                    Wheel(new Vector3(3.63f,1.98f,.39f),1.93f);
                }
                else
                {
                    for(int i=-1;i<=1;i+=2)
                    {
                        for(int j=-1;j<=1;j+=2)
                        {
                            Wheel(new Vector3(i*3.41f,1.74f,j*2.54f),1.73f,Cinder);
                            Beam(new Vector3(3.41f*i,2.11f,2.08f*j),new Vector3(i*2.11f,6.47f,j*1.52f),.51f,Cedar);
                        }
                        Block(0,2.03f,2.11f*i,10.45f,.53f,.5f,Cedar,S.Timber);
                        Block(0,6.27f,1.51f*i,6.74f,.46f,.44f,Cedar,S.Red);
                    }
                    Block(0,1.87f,0,9.01f,.47f,4.34f,Cedar,S.Planks);
                    if(tier==3)
                    {
                        Roof(0,6.94f,0,10.14f,5.13f,1.75f,AmberTile);
                        for(int i=-1;i<=1;i+=2) Block(2.1f*i,4.21f,0,.28f,2.36f,.34f,S.Dark);
                        Block(.98f,3.39f,0,11.33f,1.16f,1.37f,Bark,Cedar);
                        Block(6.52f,3.25f,0,1.43f,1.46f,1.54f,Cinder,Silver);
                    }
                }
            });
            for(int j=0;j<3;j++)
                Beam(new Vector3(5.54f+j*.82f,.48f,-5.68f),new Vector3(6.06f+j*.82f,.57f,1.67f-j),.66f,Bark);
            Vessel(-6.91f,.23f,-4.91f,.94f,Wicker,Sack);
        }

        // 沿龙骨定七道肋位，两端上翘收尖。船坞、火船和施工现场共用同一副船型。
        void Hull(float y,int tier)
        {
            float[] x={-8.13f,-6.23f,-3.7f,0,3.7f,6.33f,8.41f};
            float[] width={.32f,1.96f,2.41f,2.51f,2.39f,1.73f,.16f};
            float[] rise={1.88f,.63f,.09f,0,.13f,.82f,2.23f};
            Vector3 Rib(int i,int side,float t) => new Vector3(x[i]*(.86f+.14f*t),y+rise[i]+2.83f*t,
                side*width[i]*(.36f+.64f*t));
            for(int i=0;i<7;i++)
            {
                for(int s=-1;s<=1;s+=2)
                {
                    var a=Rib(i,s,0);var b=Rib(i,s,1);
                    Beam(a,b,.29f,S.Timber);
                    if (i==6) continue;
                    int l=s<0?i:i+1, r=s<0?i+1:i;
                    // 一级仅安装下部船板，上部露出肋骨。内衬留出板厚，避免正反面重叠时出现黑片。
                    float t=tier==0?.26f:tier==1?.54f:1;
                    Vector3 Lining(int k,float u) => Rib(k,s,u)+new Vector3(0,.06f,-s*Min(.15f,width[k]*.29f));
                    Face(Rib(l,s,0),Rib(l,s,t),Rib(r,s,t),Rib(r,s,0),Bark);
                    Face(Lining(r,0),Lining(r,t),Lining(l,t),Lining(l,0),S.Planks);
                    Face(Rib(l,s,t),Lining(l,t),Lining(r,t),Rib(r,s,t),Cedar);
                    Beam(b,Rib(i+1,s,1),.28f,tier>1?S.Red:Cedar);
                    if(tier>0) Beam(Rib(i,s,.56f),Rib(i+1,s,.56f),.21f,Cedar);
                }
                Beam(Rib(i,1,.83f),Rib(i,-1,.83f),.24f,Cedar);
                if(i<6) Face(Rib(i,-1,.06f),Rib(i,1,.06f),Rib(i+1,1,.06f),Rib(i+1,-1,.06f),Reed);
                if(i<6 && tier>1) Face(Rib(i,-1,.84f),Rib(i,1,.84f),Rib(i+1,1,.84f),Rib(i+1,-1,.84f),S.Planks);
            }
        }

        void Shipyard(int tier)
        {
            Patch(-1,.19f,3.33f,16.73f,9.16f,Soil,S.Loess);
            Place(-4.28f,.17f,4.81f,9,()=>Hut(0,0,0,7.89f,4.77f,2.91f,IndigoTile));
            Hoist(3.68f,.19f,4.67f);
            Place(.07f,0,-2.44f,-11,()=>{
                for(int i=-2;i<=2;i++)
                {
                    Block(2.73f*i,-.32f,0,.63f,.99f,7.52f,Cedar,S.Planks);
                    for(int s=-1;s<=1;s+=2)
                        Beam(new Vector3(i*2.73f,.51f,s*3.49f),new Vector3(i*2.73f,2.76f,s*1.23f),.34f,S.Red);
                }
                Hull(.64f,tier);
                if(tier>1)
                {
                    Block(-.11f,3,0,.33f,tier==2?5.28f:8.67f,.35f,Cedar,S.Bronze);
                    Block(0,tier==2?7.45f:10.81f,0,8.46f,.25f,.29f,Cedar,S.Timber);
                    if(tier==2)
                    {
                        Block(0,6.84f,0,7.54f,.64f,.71f,Hoops,Linen);
                        Hut(-3.14f,3.13f,0,4.23f,3.26f,1.48f,IndigoTile);
                    }
                    else
                    {
                        for(int s=-1;s<=1;s+=2)
                            Beam(new Vector3(0,11.13f,0),new Vector3(s*6.71f,4.48f,.21f),.13f,Sack);
                        for(int j=0;j<5;j++)
                        {
                            Vector3 Point(int k,int side) => new Vector3(side*(4.11f-.17f*k),4.51f+1.27f*k,-.23f-1.44f*Sin(PI*k/5));
                            var a=Point(j,-1);var b=Point(j+1,-1);var c=Point(j+1,1);var d=Point(j,1);
                            Face(a,b,c,d,j==3?RedSilk:Linen);
                            var lining=Vector3.forward*.1f;
                            Face(d+lining,c+lining,b+lining,a+lining,j==3?RedSilk:Linen);
                            Beam(a,d,.12f,Cedar);
                        }
                        Standard(-5.53f,3.71f,0,4.79f,Pennant);
                    }
                }
            });
            for(int i=-1;i<=1;i++) Block(-3.73f,.03f,-7.32f+i*.66f,8.87f,.54f,.55f,Cedar,Bark);
        }
    }
}
