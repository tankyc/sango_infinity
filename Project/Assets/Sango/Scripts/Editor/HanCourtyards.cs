using UnityEngine;
using static UnityEngine.Mathf;
using S = Sango.EditorTools.HanCityAtlas.Surface;

namespace Sango.EditorTools
{
    internal sealed partial class HanCityMesh
    {
        void Court(string id)
        {
            switch(id)
            {
                case "4665": // 符节台：八角丹墀、四隅铜鼎与节杖
                    Round(Vector3.down*.55f,Vector3.up*2,9.57f,8.69f,S.Rock,S.RedEarth,8);
                    Round(Vector3.up*1.45f,Vector3.up*1.52f,5.44f,4.83f,S.Loess,S.Walk,8);
                    Hall(0,2.97f,.66f,9.91f,7.04f,3.55f,Reed);
                    for(int j=0;j<9;j++)
                        Block(0,0,-8.84f+.72f*j,3.88f,.36f*(j+1),.76f,S.Rock,S.Granite);
                    for(int i=0;i<4;i++)
                    {
                        float x=i%2==0?-5.31f:5.31f, z=i<2?-5.47f:5.47f;
                        Block(x,1.44f,z,2.03f,.88f,2.03f,S.Rock,S.Granite);
                        Vessel(x,2.31f,z,1.16f,S.Bronze,Coals);
                    }
                    Standard(-3.56f,1.46f,-5.78f,6.72f,JadeBanner);
                    break;
                case "4670": // 军事府：高墙、四隅戍台和阅兵旗阵
                    Patch(0,1.22f,0,19.5f,19.31f,S.Walk,S.Rock,.76f,.02f,-.9f,16,.34f);
                    Yard(1.22f,S.Slits,2.21f);
                    Hall(0,1.22f,2.36f,12.61f,7.35f,3.17f,S.Steel);
                    Pavilion(0,6.3f,2.36f,8.52f,2.16f,5.4f,1.85f,S.Ink,S.Loft,true);
                    for(int i=-1;i<=1;i+=2)
                    {
                        for(int j=-1;j<=1;j+=2)
                        {
                            Block(i*7.03f,1.2f,j*6.88f,3.48f,4.36f,3.35f,S.Rock,S.Walk,.57f);
                            Block(i*7.03f,5.54f,j*6.88f,3.3f,.86f,3.16f,S.Slits,S.Red);
                        }
                        Standard(4.42f*i,1.24f,-4.69f,7.44f,Pennant);
                    }
                    for(int j=0;j<4;j++) Block(0,0,-9.56f+j*.69f,4.12f,.34f*(j+1),.72f,S.Rock,S.Granite);
                    break;
                case "4675": // 人材府：错落讲堂、书案和庭树
                    Patch(0,.52f,0,19.5f,18.91f,S.Walk,S.Loess,.64f,.05f);
                    Hall(-.46f,.52f,4.14f,12.22f,6.56f,3.28f,S.Clay);
                    Place(-5.84f,.47f,-2.61f,87,()=>Hut(0,0,0,8.72f,4.45f,2.46f,S.Clay));
                    Grove(6.43f,-2.07f,1.36f);
                    for(int i=0;i<3;i++)
                    {
                        Block(.33f,.52f,-2.48f-i*1.51f,4.73f,.57f,.98f,Cedar,Reed);
                        Block(1.13f-i,.99f,-2.48f-i*1.51f,1.56f,.29f,.71f,Bark,Sack);
                    }
                    Standard(-3.73f,.44f,-6.87f,5.1f,JadeBanner);
                    break;
                case "4680": // 外交府：水榭、曲桥和宾客车马
                    Patch(0,.31f,0,19.85f,19.45f,Grass,S.Loess,.4f,.07f);
                    Patch(2.16f,.38f,-1.93f,13.42f,10.78f,Water,S.Rock,.54f,.06f,.24f);
                    Hall(-2.21f,.35f,4.17f,12.26f,6.62f,3.15f,GoldTile,11);
                    Place(1.53f,.41f,-3.16f,-25,()=>{
                        for(int i=-4;i<=4;i++)
                        {
                            float y=.79f-.037f*i*i;
                            Block(0,y,i*1.05f,2.88f,.29f,1.09f,Cedar,S.Planks);
                            for(int s=-1;s<=1;s+=2) Block(s*1.36f,y,i*1.05f,.16f,1.06f,1.08f,S.Rail,S.Red);
                        }
                    });
                    Sentry(5.64f,.33f,.81f,1.92f,true);
                    Cart(-4.67f,-4.69f,-18,RedSilk);
                    Grove(-6.81f,-.94f,1.04f);
                    break;
                case "4685": // 计略府：深色曲廊，窄门，偏置高楼
                    Patch(0,.94f,0,19.03f,18.91f,S.Court,S.Rock,.46f,.038f,-.65f,15,.46f);
                    Yard(.92f,S.Lime,2.86f);
                    for(int s=-1;s<=1;s+=2)
                        Place(6.19f*s,.94f,0,90,()=>Hut(0,0,0,14.44f,4.22f,3.16f,PlumTile));
                    Hut(.04f,.94f,5.06f,9.68f,5.5f,3.91f,PlumTile,S.Loft);
                    Pavilion(-2.13f,5.82f,4.83f,6.67f,2.17f,4.4f,1.65f,PlumTile,S.Loft,true);
                    Hut(.04f,.94f,-6.56f,6.92f,3.88f,3.19f,PlumTile,S.Slits);
                    Grove(1.86f,-.46f,.94f);
                    Steps(0,1.06f,-7.49f,3.45f,2.36f);
                    break;
            }
        }

        void Worksite()
        {
            Patch(-.24f,.18f,.29f,17.39f,16.71f,Soil,S.Loess,.48f,.09f);
            Stockade(1.41f,false,new Vector2(-7,-5),new Vector2(-8,3),new Vector2(-5,7),new Vector2(4,8));
            Place(-1.22f,.18f,2.43f,8,()=>{
                Block(0,0,0,10.49f,.57f,6.77f,S.Rock,S.Walk);
                for(int j=-1;j<=1;j+=2)
                {
                    for(int i=-1;i<=1;i++) Block(i*4.57f,.49f,j*2.81f,.41f,3.3f,.4f,Cedar,S.Planks);
                    Block(0,3.37f,j*2.81f,10.88f,.38f,.46f,Cedar,S.Timber);
                    Beam(new Vector3(-4.58f,.48f,j*2.81f),new Vector3(-.14f,3.6f,j*2.81f),.31f,Cedar);
                }
            });
            Stock(5.78f,.18f,-4.46f,3.47f,1.41f,3.68f,S.Walk);
            for(int j=0;j<4;j++)
                Beam(new Vector3(-7,.41f,-6.48f+j*.71f),new Vector3(1.63f,.52f,-5.85f+j*.63f),.58f,Cedar);
        }

        void TradeSite(string id)
        {
            bool elevated=id.EndsWith("_frame");
            string trade=id.Substring(0,id.IndexOf('_'));
            if(trade=="sling")
            {
                Patch(0,.52f,0,16.16f,15.7f,S.Planks,Cedar);
                for(int i=-1;i<=1;i+=2)
                {
                    Block(i*2.94f,.52f,0,1.12f,.84f,13.39f,Cedar,S.Timber);
                    Beam(new Vector3(i*2.94f,1.21f,4.79f),new Vector3(i*2.94f,6.15f,-.16f),.62f,Cedar);
                    Boulder(i*5.41f,.42f,-1.93f,1.59f,2.13f);
                }
                Beam(new Vector3(-5.07f,1.05f,-4.46f),new Vector3(4.81f,1.4f,-5.94f),.78f,Cedar);
                return;
            }
            Worksite();
            if(elevated)
            {
                Hoist(4.01f,.43f,4.53f);
                for(int i=-1;i<=1;i+=2)
                    Beam(new Vector3(-5.31f,3.71f,2.94f+i*2.89f),new Vector3(-5.31f,6.25f,2.94f),.34f,Cedar);
                Block(-.94f,5.93f,2.94f,9.89f,.32f,.41f,Cedar,Bark);
            }
            switch(trade)
            {
                case "market": Umbrella(4.81f,4.83f,-3.41f,3.01f,Linen); Cart(-2.58f,-3.11f,-17,Grain); break;
                case "farm": Stack(4.93f,1.64f,-4.62f,1.85f,1.74f); Terrace(-2.42f,-4.46f,4,8.31f,5.41f,1.05f,Seedlings); break;
                case "barracks": DrillDummy(-4.71f,-2.96f,12,false); DrillDummy(-1.42f,-2.44f,-8,false);Standard(4.77f,.4f,-1.89f,5.73f,Pennant);break;
                case "forge": Kiln(5.65f,-3.41f,4.46f,2.87f); break;
                case "stable": Stack(5.64f,1.68f,-4.56f,1.76f,1.43f);Place(-1.73f,.72f,-3.44f,13,()=>Horse(ClayJar));break;
                case "workshop": Wheel(new Vector3(-2.51f,3.07f,-3.34f),2.84f);break;
                case "shipyard": Place(.18f,.91f,-4.61f,5,()=>Hull(0,0),.92f);break;
                default: throw new System.ArgumentException(id);
            }
        }
    }
}
