using UnityEngine;
using static UnityEngine.Mathf;
using S = Sango.EditorTools.HanCityAtlas.Surface;

namespace Sango.EditorTools
{
    internal sealed partial class HanCityMesh
    {
        // 沿街的控制点给出中心和全宽，转弯处共用一对边点。正门至台阶留出车马道。
        void Lane(float y, params (float x, float z, float width)[] path)
        {
            Vector3 At(int i) => new Vector3(path[i].x, y, path[i].z);
            Vector3 left = default, right = default;
            for (int i=0; i<path.Length; ++i)
            {
                Vector3 dir = At(Min(i+1,path.Length-1)) - At(Max(i-1,0));
                Vector3 edge = Vector3.Cross(Vector3.up,dir.normalized) * (path[i].width*.5f);
                Vector3 l = At(i)-edge, r = At(i)+edge;
                if (i>0) Face(left,l,r,right,S.Road);
                left=l;
                right=r;
            }
        }

        void CountyHall()
        {
            Block(0,.3f,2,15.5f,.94f,10.5f,Highland ? S.Granite : earth,S.Walk,.5f);
            for (int i=0; i<4; ++i)
                Block(0,.3f,-5.27f+i*.62f,4.83f,.24f*(i+1),.66f,S.Granite,S.Walk);
            Pavilion(0,1.24f,2,14,3.13f,8.6f,South ? 4.1f : 2.85f,tile,S.Hall,true);
            for (int i=-1; i<=1; i+=2)
                Block(i*4.96f,1.24f,-2.8f,4.93f,.75f,.42f,S.Rail,S.Red);
        }

        void ShadeTree(float x,float z,float scale)
        {
            // 树冠用深浅两色分出向阳面，枝干与树冠一并烘入原城池网格。
            Place(x,.31f,z,x*37,() =>
            {
                Beam(Vector3.zero,new Vector3(-.2f,3.54f,0),.32f,S.Timber);
                Beam(new Vector3(-.11f,1.5f,0),new Vector3(1.12f,2.6f,.27f),.21f,S.Timber);
                void Crown(float dx,float dy,float dz,float r)
                {
                    var p = new Vector3(dx,dy,dz);
                    Round(p,Vector3.up*(r*.64f),r*.43f,r,S.Elm,S.Elm,7);
                    Round(p+Vector3.up*(r*.64f),Vector3.up*(r*.78f),r,r*.48f,S.Willow,S.Willow,7);
                }
                Crown(-.82f,2.18f,-.53f,1.27f);
                Crown(.88f,2.07f,.31f,1.14f);
                Crown(-.3f,2.94f,.22f,1.54f);
            },scale);
        }

        void Courtyard(float side)
        {
            // 近水的院落有池岸和小栈桥。北方留出堆粮的夯土地，山城用石坡收边。
            float x=12.43f*side;
            Patch(x,.36f,-2.41f,9.14f,8.06f,S.Loam,earth,.34f,.09f,.3f);
            if (River || style==Style.Capital)
            {
                Patch(x,.44f,-2.41f,8.46f,6.57f,S.Pond,S.Granite,.49f,.09f,.36f,21,.92f);
                Place(x+side*2.15f,0,-3.31f,14*side,() =>
                {
                    Block(0,.54f,0,3.39f,.22f,1.56f,S.Timber,S.Planks);
                    for (int i=-1; i<=1; i+=2)
                        Block(-side*1.48f,.35f,i*.68f,.24f,.92f,.24f,S.Timber);
                });
            }
            else if (Frontier || style==Style.Hebei)
            {
                for (int i=0; i<3; ++i)
                {
                    var p=new Vector3(x+side*(i-1)*2.17f,.35f,-1.74f-(i==0 ? 1.1f : 0));
                    Round(p,Vector3.up*1.94f,1,1.03f,S.Pickets,S.Planks);
                    Round(p+Vector3.up*1.94f,Vector3.up*1.21f,1.26f,.14f,S.Thatch,S.Timber);
                }
            }
            else
            {
                Round(new Vector3(x,.36f,-2.4f),Vector3.up*.84f,1.12f,1.08f,S.Rock,S.Walk);
                Round(new Vector3(x,1.2f,-2.4f),Vector3.up*.05f,.74f,.74f,S.Granite,S.Dark);
                for (int i=-1; i<=1; i+=2)
                    Block(x+i*1.02f,.37f,-2.4f,.21f,2.22f,.25f,S.Timber);
                Block(x,2.52f,-2.4f,2.98f,.22f,.31f,S.Timber);
            }
            if (Highland || River || South)
                for (int i=0; i<4; ++i)
                    Boulder(x-side*(i-1),.31f,-5.36f+.32f*Sin(i*4),.87f,Highland ? 1.7f+.74f*Cos(i*2) : .9f);
            if (!Frontier) ShadeTree(15.56f*side,-.23f,South ? 1.23f : .96f);
        }

        void InnerCity()
        {
            float side=Highland || River || style==Style.Hebei ? -1 : 1;
            bool large=size==3, small=size==1;
            float scale=small ? .66f : Highland ? .61f : large ? .71f : .675f;
            // 主殿在局部坐标 z=2，抵消台基缩放，保证换规模、地域或受损时脊线都不漂移。
            float hallZ=4.35f-2*scale;
            Place(0,.3f*(1-scale),hallZ,0,() =>
            {
                if (small) CountyHall();
                else Citadel();
            },scale);

            // 侧巷沿主院外缘绕到后门，不穿过正殿。支路止于各坊的敞院。
            float stair=scale*(small ? 5.39f : 9.5f);
            float bend=(small ? 6.67f : 8.04f)*side;
            Lane(.334f,(0,-15.6f,4.73f),(0,-10.9f,4.15f),(0,-6.68f,4.86f),(0,hallZ-stair,scale*4.89f));
            Lane(.358f,(0,-8.48f,2.85f),(4.24f*side,-5.89f,2.37f),(bend,-1.83f,2.11f),
                (bend+.24f*side,7.49f,1.83f),(5.56f*side,10.28f,1.98f),(.61f*side,12.86f,2.12f),(0,15.43f,2.84f));
            Lane(.366f,(-1.12f*side,-7.41f,2.11f),(-7.78f*side,-5.44f,1.87f),(-14.2f*side,-5.85f,1.57f));
            Patch(0,.389f,-7.89f,large ? 8.9f : 7.23f,5.41f,S.Road,S.Loam,.19f,.055f,.3f,14,.68f);

            // 门前仓舍、布肆和后部官舍之间按地域穿插作坊、长廊与军备。
            System.Action<float,float> workshop=Pottery, camp=Garrison, lookout=GardenKiosk;
            if(River || South || style==Style.Capital) workshop=Gallery;
            if(style==Style.Capital) camp=DrumStand;
            if(Frontier || style==Style.Hebei) lookout=DrumStand;
            Ward((small ? -9.4f : -10.47f)*side,Highland ? -11.43f : -10.33f,180+(Highland ? -13 : 8)*side,
                small ? 7.46f : 9.34f,4.67f,Granary,1);
            Ward((small ? 12.62f : 8.88f)*side,small ? -9.49f : -10.66f,(small ? 64 : 168)*side,
                small ? 6.18f : 7.49f,4.46f,Bazaar);
            Ward((small ? -10.19f : -12.13f)*side,small ? 10.77f : large ? 11.94f : 11.43f,
                (small ? -17 : -7)*side,small ? 7.55f : 8.28f,4.21f,Lodging,2);
            Ward((small ? 11.78f : 13.52f)*side,small ? 7.49f : large ? 5.08f : 5.99f,
                (River ? 76 : 98)*side,small ? 6.78f : large ? 8.86f : 7.84f,4.56f,workshop);
            if (!small)
            {
                Ward(-13.82f*side,Highland ? .06f : 1.48f,(large ? -83 : -101)*side,large ? 9.56f : 7.42f,4.58f,camp,1);
                Ward(-4.35f*side,12.28f,5*side,6.1f,3.73f,Stores);
            }
            if (large)
            {
                Ward(10.03f*side,12.65f,2*side,7.72f,3.61f,lookout);
                Ward(15.72f*side,-10.85f,83*side,6.21f,3.72f,TimberYard);
                Block(-5.86f*side,.3f,-2.41f,3.92f,1.17f,.55f,earth,S.Ink);
                Block(-8.04f*side,.3f,-.91f,.53f,1.17f,3.53f,earth,S.Ink);
            }
            Courtyard(side);
            ShadeTree(-15.46f*side,-5.81f,Frontier ? .69f : 1.03f);
            if (!Frontier)
            {
                ShadeTree(-9.57f*side,small ? 1.94f : 6.96f,South ? 1.28f : .97f);
                ShadeTree((large ? 15.41f : 6.97f)*side,12.66f,.84f);
            }
            if (small || South) ShadeTree(-14.11f*side,5.04f,.76f);
        }
    }
}
