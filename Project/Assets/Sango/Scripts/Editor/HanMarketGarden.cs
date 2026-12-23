using UnityEngine;
using static UnityEngine.Mathf;
using S = Sango.EditorTools.HanCityAtlas.Surface;

namespace Sango.EditorTools
{
    internal sealed partial class HanCityMesh
    {
        void Stall(float x,float z,float yaw,float width,S cloth,S goods,float height=3.58f)
        {
            Place(x,.24f,z,yaw,()=>{
                Shade(0,0,0,width,4.13f,height,cloth);
                Block(0,.03f,-.61f,width*.9f,1.07f,1.97f,Wicker,S.Planks);
                for(int i=-1;i<=1;i++)
                {
                    float px=i*width*.267f;
                    if(goods==ClayJar)
                        Vessel(px,1.1f,-.6f,.54f+.08f*i,i<0?S.Jade:ClayJar);
                    else
                    {
                        Block(px,1.11f,-.62f,width*.236f,.41f,1.61f,Cedar,goods,-.13f);
                        if(goods==Silver)
                        {
                            Beam(new Vector3(px-.38f,1.66f,-1.22f),new Vector3(px+.31f,1.66f,.01f),.3f,Silver);
                            Block(px-.38f,1.62f,-1.26f,.46f,.15f,.32f,S.Steel,Silver);
                        }
                        else Boulder(px,1.51f,-.6f,.61f,.46f,goods);
                    }
                }
                Lantern(-width*.47f,height+.71f,-2.17f,.47f);
                Vessel(width*.39f,.05f,1.18f,.71f,Hoops,Grain);
            });
        }

        void Market(string id)
        {
            // 小市散摊围巷。二级增加带灯门架和伞市。三级是临街双层铺楼，保留前排摊贩。
            bool big=id=="4695", town=id=="market_3", fish=id=="4697", covert=id=="4699";
            Patch(-.33f,.18f,.23f,18.53f,17.7f,covert?Grass:Soil,S.Loess,.3f,.15f);
            if(covert)
            {
                Place(-2.65f,.19f,3.85f,-14,()=>Hut(0,0,0,9.5f,5.32f,2.39f,CharcoalTile,Hoops));
                Stall(2.68f,-1.02f,-18,8.33f,Indigo,ClayJar,3.11f);
                Cart(-4.08f,-4.79f,33,Cinder);
                Grove(6.56f,4.38f,1.22f);
                for(int i=0;i<3;i++) Cargo(4.16f+i*1.31f,.15f,-5.31f-i*.39f,1.39f);
                Stockade(1.62f,false,new Vector2(-8,3),new Vector2(-6,7),new Vector2(4,8));
                return;
            }
            if(fish)
            {
                Place(2.21f,.03f,2.68f,12,()=>Block(0,0,0,11.3f,.25f,7.47f,Cedar,S.Planks));
                Stall(-2.66f,1.7f,-15,9.12f,LakeSilk,Silver,4.11f);
                Stall(4.45f,-4.16f,15,5.98f,BlueSilk,Silver);
                // 晾鱼架，尾鳍与鱼身用独立银鳞、青背面。
                Place(5.06f,.25f,3.57f,28,()=>{
                    for(int s=-1;s<=1;s+=2) Block(s*2.37f,0,0,.26f,5.56f,.26f,Cedar,S.Bronze);
                    Block(0,4.98f,0,5.55f,.26f,.28f,S.Timber,Cedar);
                    for(int i=-2;i<=2;i++)
                    {
                        float y=4.94f-.21f*(i%2);
                        Block(i,y-.59f,0,.11f,.61f,.16f,S.Dark);
                        Block(i,y-1.07f,0,.31f,.53f,.22f,S.Steel,Silver,-.38f);
                        Block(i,y-2.71f,0,.48f,1.66f,.3f,Silver,S.Steel,-.14f);
                    }
                });
                for(int i=0;i<3;i++)
                    Vessel(-5.84f+i*2.31f,.18f,-4.31f-.87f*(i%2),1.14f,Wicker,Water);
                Umbrella(-5.08f,4.27f,-4.09f,2.42f,BlueSilk);
                return;
            }

            if (town || big)
            {
                Place(-.97f,.18f,4.18f,big?10:-5,()=>{
                    Hall(0,0,0,13.84f,6.83f,3.41f,big?S.Clay:PearlTile);
                    if(town) Pavilion(0,5.35f,0,9.29f,2.17f,5.11f,1.8f,PearlTile,S.Loft,true);
                    for(int s=-1;s<=1;s+=2)
                        Standard(s*6.68f,.05f,-2.56f,town?6.63f:4.84f,s==1?Pennant:JadeBanner);
                });
                Stall(-4.11f,-3.48f,18,7.11f,Linen,Grain);
                Stall(4.4f,-3.76f,-13,6.65f,Linen,ClayJar);
                Umbrella(.75f,4.22f,-6.47f,2.43f);
                if(big)
                {
                    Umbrella(6.56f,5.68f,-.19f,2.39f,Parasol);
                    Umbrella(-6.58f,5.32f,-.33f,2.23f,Linen);
                }
                else
                {
                    Block(5.31f,.15f,2.18f,.28f,8.66f,.28f,Cedar,S.Bronze);
                    Block(5.88f,8.43f,2.18f,2.33f,.22f,.26f,Cedar,S.Bronze);
                    for(int j=0;j<3;j++) Lantern(6.49f,8.53f-j*1.57f,2.18f,.62f);
                }
            }
            else if (id=="4703")
            {
                Place(-2.63f,.19f,4.64f,-8,()=>Hut(0,0,0,10.16f,5.75f,3.28f,PearlTile,S.Hall));
                Stall(5.49f,2.48f,67,6.8f,Linen,Sack);
                Stall(-5.27f,-2.06f,-56,6.32f,Linen,ClayJar);
                Cart(3.58f,-4.49f,12,Grain);
                Umbrella(4.47f,5.12f,-4.04f,3.15f,Linen);
                Umbrella(1.14f,3.97f,-4.97f,2.32f);
                Standard(-1.83f,.23f,-6.8f,7.24f,Pennant);
                Block(-2.77f,7.09f,-6.8f,2.05f,.22f,.23f,Cedar,S.Bronze);
                for(int i=0;i<3;i++) Lantern(-3.22f,7.16f-1.49f*i,-6.81f,.61f);
            }
            else
            {
                Stall(-3.51f,4.19f,-12,7.61f,Linen,ClayJar);
                Stall(4.75f,1.99f,42,6.68f,Linen,Grain);
                Stall(-4.23f,-3.58f,-22,6.01f,Linen,Sack,2.84f);
                Cart(2.69f,-4.65f,14,Grain);
                for(int i=0;i<3;i++) Vessel(-.46f+i*.99f,.21f,1.53f+.88f*i,.68f);
            }
        }

        void Terrace(float x,float z,float yaw,float w,float d,float y,S crop)
        {
            Place(x,0,z,yaw,()=>{
                Patch(0,y,0,w,d,Soil,Soil,.37f,.065f,-.48f,16,.57f);
                Patch(0,y+.22f,0,w-.63f,d-.58f,crop,Grass,.27f,.044f,y-.15f,16,.61f);
                int rows=RoundToInt(w*.74f);
                for(int i=0;i<rows;i++)
                {
                    float px=((i+.5f)/rows-.5f)*(w-1.94f);
                    float extent=(d-1.68f)*(.48f-.1f*Abs(px/w));
                    // 连续起伏的穗层有完整的高光面，缩远后仍能保留成片的稻色。
                    Vector3 Row(int j,int k)
                    {
                        float t=j/6f;
                        float height=crop==Seedlings?.37f:.64f;
                        float crest=1-.19f*k*k+.14f*Sin(j*3+i*7);
                        return new Vector3(px+.19f*Sin(PI*t)+.224f*k,
                            y+.16f+height*crest*Sin(.21f+t*2.72f),extent*(2*t-1));
                    }
                    for(int j=0;j<6;j++)
                    for(int k=-2;k<2;k++)
                        Face(Row(j,k),Row(j+1,k),Row(j+1,k+1),Row(j,k+1),k==0 ? (crop==Seedlings ? Paddy : Grain) : crop);
                }
            });
        }

        void Farm(string id)
        {
            bool army=id=="4701", rich=id=="farm_3", level=id=="4705"||rich;
            Terrace(-4.1f,-3.67f,-13,8.71f,8.59f,level?.8f:.39f,Paddy);
            Terrace(4.62f,-4.66f,9,7.65f,6.22f,.34f,Seedlings);
            Terrace(4.84f,2.03f,-9,7.29f,6.07f,level?1.24f:.56f,Paddy);
            if(!level && !army)
            {
                Place(-4.25f,.06f,3.82f,16,()=>{
                    Hut(0,0,0,6.88f,4.93f,2.05f,S.Thatch,S.House);
                    Block(0,0,-2.06f,1.59f,1.87f,.26f,S.Gate,Cedar);
                });
                Stack(.32f,0,4.48f,1.37f,1.41f);
                Stack(-.68f,0,7.06f,1.07f,.97f);
                return;
            }
            Place(-4.36f,0,4.57f,10,()=>{
                Patch(0,.94f,0,8.35f,6.86f,Grass,S.Loess);
                Hut(0,.94f,0,7.07f,5.21f,army?3.45f:2.64f,army?S.Ink:S.Thatch);
                if(army) Hut(0,5.91f,0,5.42f,3.86f,1.72f,S.Steel,S.Slits);
            });
            if(army)
            {
                Stockade(2.11f,true,new Vector2(-8,2),new Vector2(-7,7),new Vector2(2,8),new Vector2(8,6),new Vector2(9,-2));
                Standard(-6.68f,.61f,.95f,6.66f,Pennant);
                Standard(6.86f,1.17f,5.86f,6.02f,Pennant);
                Stack(.61f,0,5.66f,1.83f,2.79f);
            }
            else if (rich)
            {
                // 引水木槽、辐条和水斗横跨溪沟，较远时仍能读出水车的镂空圆形。
                Block(3.02f,-.33f,6.82f,11.45f,.61f,2.75f,Soil,Water);
                for(int i=-1;i<=1;i+=2)
                    Block(3.52f,.26f,6.61f+i*1.43f,.55f,3.66f,.43f,Cedar,S.Bronze);
                Moving("Waterwheel",new Vector3(3.52f,3.73f,6.61f),()=>{
                    for(int i=-1;i<=1;i+=2)
                        Wheel(new Vector3(3.52f,3.73f,6.61f+i*.79f),3.44f,Cedar,12);
                    for(int i=0;i<12;i++)
                    {
                        float t=PI*i/6;
                        Block(3.52f+3.38f*Cos(t),3.49f+3.38f*Sin(t),6.61f,.57f,.51f,1.92f,Reed,Cedar);
                    }
                });
                Block(3.52f,3.55f,6.61f,.39f,.42f,3.93f,S.Timber,S.Bronze);
                Stack(-1.23f,0,2.64f,1.46f,2.27f);
            }
            else
            {
                Stack(.64f,.14f,5.69f,1.55f,2.11f);
                Stack(4.24f,.12f,6.69f,2.13f,3.21f);
                Stockade(1.23f,false,new Vector2(-8,3),new Vector2(-6,8),new Vector2(3,8));
                Block(.47f,-.18f,-2.61f,.89f,.46f,10.96f,Soil,Water);
            }
        }

        void Granary()
        {
            Patch(0,.24f,0,18.6f,18.37f,Soil,S.Loess,.48f,.079f);
            Stockade(2.26f,true,new Vector2(-2,-8),new Vector2(-6,-7),new Vector2(-8,-4),
                new Vector2(-8,4),new Vector2(-5,7),new Vector2(4,8),new Vector2(8,5),new Vector2(8,-4),new Vector2(4,-8));
            for(int i=0;i<2;i++)
            {
                float x=i==0?-3.64f:3.07f,z=i==0?2.94f:1.45f,h=i==0?7.31f:5.66f;
                Round(new Vector3(x,.22f,z),Vector3.up*1.11f,3.12f,2.89f,S.Rock,S.Planks,12);
                Round(new Vector3(x,1.31f,z),Vector3.up*h,2.55f,2.83f,Hoops,Reed,14);
                for(int k=0;k<4;k++)
                    Round(new Vector3(x,1.49f+h*.29f*k,z),Vector3.up*.18f,2.65f+.079f*k,2.65f+.079f*k,Cedar,Reed,14);
                Round(new Vector3(x,1.31f+h,z),Vector3.up*2.86f,3.55f,.31f,Straw,S.Bronze,14);
                Block(x,1.36f,z-2.64f,1.82f,2.54f,.39f,S.Gate,S.Timber);
                Steps(x,1.37f,z-2.76f,1.86f,2.16f);
            }
            Cart(.24f,-5.39f,17,Sack);
            for(int i=0;i<3;i++) Vessel(-5.42f+1.39f*i,.19f,-4.38f-i*.68f,.76f,Wicker,Grain);
        }
    }
}
