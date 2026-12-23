using UnityEngine;
using static UnityEngine.Mathf;
using S = Sango.EditorTools.HanCityAtlas.Surface;

namespace Sango.EditorTools
{
    internal sealed partial class HanCityMesh
    {
        void DrillDummy(float x,float z,float angle,bool target)
        {
            Place(x,.24f,z,angle,()=>{
                Block(0,0,0,.31f,3.44f,.31f,Cedar,Cedar);
                if(target)
                {
                    Beam(new Vector3(0,.05f,1.15f),new Vector3(0,2.83f,0),.23f,Cedar);
                    Round(new Vector3(0,2.86f,.21f),Vector3.back*.47f,1.32f,1.31f,Reed,Target,14);
                    Beam(new Vector3(-.11f,2.71f,-.24f),new Vector3(.44f,3.35f,-2.02f),.12f,Silver);
                }
                else
                {
                    Block(0,2.58f,0,2.26f,.28f,.28f,Cedar,Cedar);
                    Round(new Vector3(0,1.47f,0),Vector3.up*1.52f,.42f,.68f,Reed,Straw,7);
                    Round(new Vector3(0,2.04f,0),Vector3.up*.22f,.59f,.61f,Lacquer,Reed,7);
                    Round(new Vector3(0,3.05f,0),Vector3.up*.83f,.38f,.44f,Sack,Cedar,7);
                }
            });
        }

        void Sentry(float x,float y,float z,float h,bool roof)
        {
            for(int s=-1;s<=1;s+=2)
            {
                for(int j=-1;j<=1;j+=2)
                    Block(x+s*1.4f,y,z+j*1.4f,.42f,h,.42f,Cedar,S.Timber);
                Beam(new Vector3(x+s*1.4f,y,z-1.4f),new Vector3(x+s*1.4f,y+h,z+1.4f),.27f,Cedar);
                Beam(new Vector3(x-1.4f,y,z+s*1.4f),new Vector3(x+1.4f,y+h,z+s*1.4f),.27f,S.Timber);
            }
            Block(x,y+h-.33f,z,4.08f,.53f,3.97f,S.Bracket,S.Planks);
            for(int s=-1;s<=1;s+=2)
            {
                Block(x+s*1.83f,y+h+.18f,z,.28f,1.33f,3.76f,S.Rail,S.Red);
                Block(x,y+h+.18f,z+s*1.81f,3.75f,1.33f,.26f,S.Rail,S.Red);
            }
            if(roof)
            {
                for(int i=-1;i<=1;i+=2)
                    for(int j=-1;j<=1;j+=2) Block(x+1.5f*i,y+h,z+1.49f*j,.25f,2.25f,.25f,Cedar);
                Roof(x,y+h+2.54f,z,4.61f,4.48f,1.31f,S.Steel);
            }
        }

        void Barracks(string id)
        {
            bool school=id=="4690", large=id=="barracks_3", improved=id=="4707"||large;
            Patch(.16f,.29f,.31f,18.42f,18.12f,Soil,S.Loess,.26f,.074f);
            if(school)
            {
                Place(-.46f,.28f,4.81f,-7,()=>Hall(0,0,0,12.76f,5.41f,2.76f,S.Jade));
                for(int i=-1;i<=1;i++) DrillDummy(4.72f*i,.03f-Abs(i)*.74f,-15*i,true);
                for(int i=-1;i<=1;i++) DrillDummy(3.21f*i,-5.88f+.41f*i,12*i,false);
                Stockade(1.45f,false,new Vector2(-8,-6),new Vector2(-8,4),new Vector2(-5,8),new Vector2(6,8),new Vector2(8,3));
                Standard(7.42f,.24f,-4.79f,6.9f,JadeBanner);
                return;
            }
            Stockade(improved?2.06f:1.55f,true,new Vector2(-1,-7.8f),new Vector2(-6,-7.1f),new Vector2(-8.2f,-4),
                new Vector2(-8,5.5f),new Vector2(-5.5f,8),new Vector2(5.9f,8.1f),new Vector2(8.36f,4.53f));
            Place(-4.19f,.28f,1.34f,78,()=>{
                Block(0,0,0,11.53f,1.06f,6.14f,S.Pickets,S.Planks);
                if(large)
                {
                    Hall(0,1.04f,0,11.13f,5.69f,3.1f,S.Steel);
                    Pavilion(0,5.78f,0,7.56f,1.96f,4.33f,1.46f,S.Ink,S.Loft,true);
                }
                else Hut(0,1.06f,0,10.88f,5.92f,improved?3.25f:2.44f,S.Steel);
                Steps(0,1.07f,-2.84f,2.4f,1.55f);
            });
            for(int i=0;i<5;i++)
            {
                float a=(-65+i*32)*Deg2Rad;
                DrillDummy(1.24f+5.57f*Cos(a),-.55f+6.26f*Sin(a),38+i*23,large && i%2==0);
            }
            Standard(-2.37f,.25f,-5.12f,6.41f,Pennant);
            if(improved)
            {
                Sentry(-5.82f,.26f,-5.83f,large?6.16f:4.11f,true);
                if(large) Sentry(5.73f,.24f,6.51f,5.76f,false);
                else Sentry(.27f,.26f,6.38f,4.16f,false);
                Standard(.59f,.23f,4.78f,6.94f,Pennant);
            }
        }

        void Stable(int tier)
        {
            Patch(0,.27f,0,19.48f,18.53f,Grass,S.Loess,.38f,.064f,-.77f,20,.65f);
            Patch(.73f,.33f,-2.29f,12.17f,8.41f,Soil,Grass,.2f,.15f,.24f);
            Stockade(1.69f,false,new Vector2(-1.81f,-7.67f),new Vector2(-6.71f,-6.61f),new Vector2(-8.62f,-2.25f),
                new Vector2(-7.87f,5.43f),new Vector2(-4.54f,8.21f),new Vector2(4.88f,7.95f),
                new Vector2(8.41f,3.22f),new Vector2(8.28f,-3.52f),new Vector2(6.44f,-6.7f),new Vector2(2.19f,-7.89f));
            Place(-2.14f,.28f,4.27f,8,()=>{
                float w=tier==1?9.43f:11.26f;
                if(tier==1) Shade(0,0,0,w,4.99f,3.57f,Verdigris);
                else
                {
                    Block(0,0,2.05f,w-.65f,3.68f,.42f,S.House);
                    Roof(0,4.04f,0,w+.4f,5.85f,1.95f,PineTile,tier==3);
                }
                for(int i=0;i<=3;i++)
                {
                    float x=(i/3f-.5f)*(w-.71f);
                    Block(x,0,0,.26f,1.75f,4.48f,S.Pickets,Cedar);
                    Block(x,0,-2.13f,.26f,3.93f,.31f,Cedar);
                }
            });
            Place(.21f,.33f,-2.56f,19,()=>Horse(ClayJar),1.06f);
            if(tier>=2) Place(4.68f,.33f,.17f,128,()=>Horse(Cinder),.94f);
            if(tier==3)
            {
                Place(-4.08f,.33f,-1.42f,-137,()=>Horse(Sack),.88f);
                Place(5.47f,.25f,4.43f,13,()=>Hut(0,0,0,5.37f,5.66f,4.11f,PineTile));
                for(int s=-1;s<=1;s+=2) Block(s*2,.13f,-7.37f,.43f,4.59f,.45f,S.Red,S.Bronze);
                Roof(0,4.91f,-7.37f,5.98f,2.83f,1.19f,PineTile);
            }
            else
            {
                Stack(4.93f,.27f,4.68f,1.94f,2.31f);
                Stack(-5.76f,.31f,-1.21f,1.47f,1.47f);
            }
            Place(-4.37f,.25f,-5.19f,19,()=>Block(0,0,0,4.24f,1.08f,1.28f,Bark,Water,-.45f));
            if(tier>1) Standard(6.43f,.32f,-4.76f,6.18f,JadeBanner);
        }
    }
}
