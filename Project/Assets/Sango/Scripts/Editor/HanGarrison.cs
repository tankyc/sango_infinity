using UnityEngine;
using static UnityEngine.Mathf;
using S = Sango.EditorTools.HanCityAtlas.Surface;

namespace Sango.EditorTools
{
    internal sealed partial class HanCityMesh
    {
        bool Garrison(string id)
        {
            switch (id)
            {
                case "4304": case "4310": case "4312": case "4308": Fort(id); break;
                case "4487": case "lianlulou": Watch(id=="lianlulou"); break;
                case "tulei_p": case "wall": WallPost(id=="wall"); break;
                case "tulei_n": case "wall_n": WallLink(id=="wall_n"); break;
                case "taigutai": Drum(); break;
                case "junyuetai": Chimes(); break;
                case "toushitai": Sling(); break;
                case "4284": case "4294": case "4298": case "4447":
                case "tulei_building": case "wall_building":
                case "taigutai_create": case "taigutai_broken":
                case "junyuetai_create": case "junyuetai_broken":
                case "toushitai_broken": Scaffold(id); break;
                default: return false;
            }
            return true;
        }

        void Fort(string id)
        {
            bool camp=id=="4304", keep=id=="4312", tribal=id=="4308";
            if (camp || tribal)
            {
                Patch(0,.29f,0,19.28f,18.98f,Soil,S.Loess,.34f,.068f);
                Stockade(tribal?2.94f:2.14f,true,new Vector2(-1.88f,-7.73f),new Vector2(-6,-7),new Vector2(-8.5f,-3.8f),
                    new Vector2(-8.17f,4.53f),new Vector2(-4,8),new Vector2(4.86f,8),new Vector2(8.35f,4.13f),
                    new Vector2(8.09f,-3.61f),new Vector2(6,-7.28f),new Vector2(1.91f,-7.74f));
                for(int s=-1;s<=1;s+=2) Block(1.97f*s,.16f,-7.73f,.46f,3.94f,.52f,Cedar,S.Bronze);
                Block(0,3.41f,-7.73f,5.36f,.44f,.51f,S.Timber,Cedar);
                if(tribal)
                {
                    for(int i=0;i<3;i++)
                    {
                        float x=i==0?-2.64f:4.04f,z=i==0?1.74f:i==1?-2.32f:4.28f,r=i==0?3.54f:2.24f;
                        Round(new Vector3(x,.23f,z),Vector3.up*r*.92f,r,r*.95f,Canvas,Cedar,12);
                        Round(new Vector3(x,.23f+r*.92f,z),Vector3.up*r*.87f,r*1.13f,.36f,Reed,S.Bronze,12);
                        Block(x,.22f,z-r,1.42f,r*.87f,.31f,S.Gate,RedSilk);
                    }
                    Standard(-5.33f,.31f,-4.42f,6.98f,Indigo);
                }
                else
                {
                    Sentry(4.52f,.27f,4.31f,5.35f,false);
                    Place(-3.61f,.22f,2.73f,-13,()=>Shade(0,0,0,6.39f,5.12f,3.44f,Canvas));
                    Cart(-3.11f,-3.39f,-8,Straw);
                    for(int i=-1;i<=1;i++) DrillDummy(4.7f,-2.43f+i*1.89f,68,false);
                }
                return;
            }

            float h=keep?3.83f:2.96f;
            S walls=keep?S.Loess:S.Rock;
            Patch(0,.48f,0,19.64f,19.64f,Soil,S.Rock,.44f,.02f,-.83f,16,.39f);
            // 砦由木望台控制两侧，城塞用夯土墙、无顶角台和居中的瓦顶门楼。
            for(turn=0;turn<4;turn++)
            {
                if(turn==0)
                {
                    for(int s=-1;s<=1;s+=2) Block(s*4.87f,.48f,-7.31f,5.39f,h,1.73f,walls,S.Walk,.32f);
                    Block(0,.48f,-7.31f,5.06f,.62f,1.79f,S.Rock,S.Granite);
                    Block(0,.48f,-7.04f,4.76f,h-.19f,1.35f,S.Gate);
                    ArchFace(-8.23f,1.74f,.27f,h-.98f,.86f,h+.27f,2.46f);
                    Block(0,h+.27f,-7.26f,5.27f,.51f,1.93f,S.Timber,S.Planks);
                    if(keep) Pavilion(0,h+.77f,-7.22f,6.36f,1.51f,3.95f,1.18f,S.Steel,S.Loft);
                    continue;
                }
                Block(0,.48f,-7.31f,16.21f,h,1.72f,walls,S.Walk,.28f);
                if(keep) Battlements(0,h+.48f,-7.61f,10.22f,5);
            }
            turn=0;
            for(int i=-1;i<=1;i+=2)
            for(int j=-1;j<=1;j+=2)
            {
                float x=i*6.86f,z=j*6.87f;
                if(!keep)
                {
                    Sentry(x,.46f,z,j==1?5.7f:4.78f,i<0&&j>0);
                    continue;
                }
                Block(x,.41f,z,4.04f,h+1.11f,3.98f,S.Rock,S.Walk,.46f);
                Block(x,1.5f+h,z,3.86f,.66f,3.86f,S.Slits,S.Planks);
                for(int k=-1;k<=1;k+=2)
                    for(int t=-1;t<=1;t+=2)
                        Block(x+1.33f*k,2.15f+h,z+1.33f*t,.93f,.95f,.93f,walls,S.Walk,.15f);
            }
            if(keep)
            {
                Block(0,.48f,1.91f,9.22f,1.75f,6.83f,S.Rock,S.Walk,.45f);
                Hall(0,2.23f,1.91f,10.41f,7.22f,2.76f,S.Steel);
                Pavilion(0,6.89f,1.91f,7.41f,1.91f,5.21f,1.69f,S.Ink,S.Loft,true);
                Steps(0,2.34f,-1.4f,3.45f,3.42f);
            }
            else
            {
                Hut(-.48f,.47f,3.44f,8.49f,5.56f,3.52f,S.Clay);
                Place(-4.57f,.46f,-1.28f,78,()=>Shade(0,0,0,5.59f,3.18f,2.72f,Reed));
                Stock(4.17f,.46f,-1.74f,2.78f,1.76f,4.73f,Straw);
                Standard(2.74f,.46f,.87f,6.45f,Pennant);
            }
        }

        void Watch(bool crossbow)
        {
            Patch(0,.24f,0,18.49f,18.32f,Grass,S.Loess);
            Stockade(1.51f,true,new Vector2(-2,-7.45f),new Vector2(-7,-6),new Vector2(-8,3),
                new Vector2(-6,7),new Vector2(5.48f,8),new Vector2(8.43f,3),new Vector2(7,-6),new Vector2(2,-7.45f));
            // 原型的多塔轮廓。箭楼用错落的敞台，连弩楼在四座石墩上各设一具弩机。
            int n=crossbow?4:3;
            for(int i=0;i<n;i++)
            {
                float x=crossbow?(i%2==0?-4:4):i==0?0:i==1?-4.62f:4.62f;
                float z=crossbow?(i<2?3.61f:-3.23f):i==0?3.72f:-2.68f;
                float h=(i==0 || (crossbow&&i==1))?9.04f:6.85f;
                Place(x,.16f,z,x*3.74f,()=>{
                    if(!crossbow)
                    {
                        Sentry(0,0,0,h,false);
                        for(int s=-1;s<=1;s+=2)
                        {
                            Block(0,1.21f,1.51f*s,2.95f,h-1.56f,.23f,S.Pickets,S.Timber);
                            Block(1.51f*s,1.21f,0,.28f,h-1.56f,2.96f,S.Pickets,S.Timber);
                        }
                        for(int k=-1;k<=1;k+=2)
                            Block(1.46f*k,h+.24f,-1.45f,.49f,1.92f,.51f,Cedar,S.Bronze);
                        return;
                    }
                    Block(0,-.31f,0,5.65f,h+.31f,5.48f,S.Rock,S.Walk,1.55f);
                    Block(0,h-.44f,0,4.72f,.81f,4.61f,S.Bracket,S.Planks);
                    Block(0,h+.32f,0,3.91f,.72f,3.98f,S.Slits,S.Walk);
                });
                if(crossbow) Moving("Ballista"+i,new Vector3(x,h+1.15f,z),()=>Place(x,.16f,z,0,()=>{
                    Block(0,h+.97f,0,.91f,.78f,5.13f,Cedar,S.Timber);
                    for(int s=-1;s<=1;s+=2)
                    {
                        var tip=new Vector3(s*2.22f,h+1.97f,-.56f);
                        Beam(new Vector3(0,h+1.82f,-1.78f),tip,.37f,S.Bronze);
                        Beam(tip,new Vector3(0,h+1.76f,1.84f),.13f,S.Dark);
                    }
                    Block(0,h+1.77f,-.38f,.27f,.26f,6.28f,Cedar,Silver);
                }));
            }
            if(!crossbow) Standard(0,9.39f,4.61f,4.19f,Pennant);
        }

        void WallPost(bool stone)
        {
            if (!stone)
            {
                Patch(0,4.57f,0,7.91f,7.56f,Soil,S.RedEarth,2.41f,.03f,-1.28f,11);
                for(int k=0;k<9;k++)
                {
                    float t=2*PI*k/9;
                    Boulder(3.27f*Cos(t),-.18f,3.17f*Sin(t),.91f,.89f+.4f*Cos(t),Soil);
                }
                return;
            }
            Block(0,-2.91f,0,6.32f,8.18f,6.26f,S.Rock,S.Walk,.81f);
            for(int j=0;j<3;j++) Block(0,1.06f+j*1.34f,0,6.12f-.15f*j,.17f,6.12f-.15f*j,S.Granite,S.Rock);
            Block(0,5.22f,0,5.93f,.54f,5.83f,S.Granite,S.Walk);
            for (int i=-1;i<=1;i+=2)
                for (int j=-1;j<=1;j+=2)
                    Block(2.18f*i,5.76f,2.11f*j,1.32f,1.09f,1.36f,S.Rock,S.Walk,.18f);
        }

        void WallLink(bool stone)
        {
            // BuildingRender 以发起地块中心为原点，转向后负 X 正好指向相邻地块。
            turn=1;
            Block(-11.2f,-1.17f,0,22.4f,stone ? 5.39f : 4.68f,stone ? 5.35f : 5.63f,
                  stone ? S.Rock : S.RedEarth,stone ? S.Walk : Soil,stone ? .48f : 1.77f);
            if(!stone)
                for(int s=-1;s<=1;s+=2)
                    for(int j=0;j<6;j++)
                        Block(-4.17f-j*2.76f,-.37f,s*2.26f,.46f,3.26f,.43f,Bark,S.Timber);
            if (stone)
                for (int s=-1;s<=1;s+=2)
                    for(int i=0;i<7;i++)
                        Block(-3.93f-2.42f*i,4.22f,s*2.09f,1.56f,.91f,.69f,S.Granite,S.Walk,.13f);
            turn=0;
        }

        void DaisBase(float y, S textile)
        {
            Round(Vector3.down*.71f,Vector3.up*1.78f,9.74f,9.13f,S.Rock,S.Walk,8);
            Round(Vector3.up*1.07f,Vector3.up*.09f,8.25f,8.25f,S.RedEarth,Carpet,8);
            Block(0,1.07f,.76f,12.12f,y-1.07f,10.84f,S.RedEarth,S.Planks,1.23f);
            Block(0,y-.19f,.76f,11.84f,.39f,10.37f,S.Bracket,textile);
            for(int j=0;j<7;j++)
                Block(0,-.1f,-8.31f+j*.64f,4.39f,1.16f+(j+1)*(y-.86f)/7,.67f,S.Rock,S.Granite);
            for(int s=-1;s<=1;s+=2)
            {
                Block(s*4.19f,1.16f,-4.66f,3.81f,y-1.27f,.23f,textile,S.Bronze);
                Lantern(s*5.68f,y+.12f,-4.88f,.56f);
            }
            for (int s=-1;s<=1;s+=2)
                Block(s*5.53f,y+.19f,.76f,.48f,1.35f,9.98f,S.Rail,S.Red);
        }

        void Drum()
        {
            DaisBase(3.46f,RedSilk);
            for (int s=-1;s<=1;s+=2)
            {
                Block(3.45f*s,3.66f,.91f,.62f,7.77f,.62f,S.Red,S.Bronze);
                Beam(new Vector3(3.45f*s,3.76f,-2.33f),new Vector3(3.45f*s,7.31f,.91f),.44f,Cedar);
            }
            for(int s=-1;s<=1;s+=2)
            {
                Place(s*4.21f,1.11f,-5.66f,17*s,()=>{
                    for(int j=-1;j<=1;j+=2) Block(j*.86f,0,0,.25f,2.44f,.26f,Cedar,S.Bronze);
                    Round(new Vector3(0,1.83f,.44f),Vector3.back*1.24f,1.33f,1.22f,Lacquer,DrumSkin,14);
                });
                Beam(new Vector3(0,4.02f,-3.54f),new Vector3(s*1.69f,5.61f,-3.13f),.24f,Sack);
            }
            Block(0,10.66f,.91f,8.96f,.63f,.84f,S.Bracket,S.Bronze);
            Block(0,6.87f,.91f,7.91f,.39f,.51f,S.Bronze,S.Timber);
            for(int s=-1;s<=1;s+=2)
            {
                Round(new Vector3(0,7.14f,.91f),Vector3.forward*(s*1.55f),3.22f,2.74f,S.Red,DrumSkin,16);
                var grip=new Vector3(1.72f*s,4.47f,-3.08f);
                Moving(s<0?"MalletL":"MalletR",grip,()=>{
                    var tip=new Vector3(1.01f*s,7.32f,-1.94f);
                    Beam(grip,tip,.25f,S.Timber);
                    Round(tip-Vector3.forward*.32f,Vector3.forward*.72f,.49f,.46f,Lacquer,S.Bronze);
                });
            }
        }

        void Chimes()
        {
            DaisBase(2.61f,Verdigris);
            for(int s=-1;s<=1;s+=2)
                Block(s*4.8f,2.81f,1.57f,.57f,6.96f,.57f,Verdigris,S.Bronze);
            for(int row=0;row<2;row++)
            {
                float y=6.03f+2.64f*row;
                Block(0,y,1.57f,10.68f,.46f,.72f,S.Bracket,S.Bronze);
                Moving("Bells"+row,new Vector3(0,y,1.57f),()=>{
                for(int i=0;i<5;i++)
                {
                    float h=2.28f-i*.19f-row*.27f;
                    float x=-3.63f+i*1.8f;
                    Block(x,y-.46f,1.57f,.21f,.59f,.24f,Cedar);
                    Round(new Vector3(x,y-h,1.57f),Vector3.up*(h-.25f),.81f-i*.043f,.37f,
                        i%2==0 ? Verdigris : S.Bronze,S.Bronze,8);
                    Round(new Vector3(x,y-h,1.57f),Vector3.up*.18f,.84f-i*.043f,.74f-i*.043f,S.Bronze,Verdigris,8);
                }
                });
            }
            for(int s=-1;s<=1;s+=2)
                Round(new Vector3(s*3.42f,4.31f,-1.99f),Vector3.back*.97f,1.26f,1.19f,S.Red,DrumSkin);
        }

        void Sling()
        {
            Round(Vector3.down*.72f,Vector3.up*1.81f,9.67f,9.22f,S.Rock,S.Planks,10);
            // 台基和备弹固定。旋台以局部 +X 为前方，负载端在后，短臂下悬配重。
            Moving("Turntable",Vector3.zero,()=>{
                Round(Vector3.up*1.1f,Vector3.up*.34f,5.18f,5.12f,Cedar,Hoops,16);
                for(int s=-1;s<=1;s+=2)
                {
                    Place(3.65f*s,3.19f,1.12f,90,()=>Wheel(Vector3.zero,1.57f));
                    Beam(new Vector3(3.04f*s,8.02f,0),new Vector3(4.22f*s,1.08f,-5.25f),.13f,Reed);
                    Block(s*3.03f,1.09f,0,1.21f,.76f,12.63f,Cedar,S.Timber);
                    for(int j=-1;j<=1;j+=2)
                    {
                        Beam(new Vector3(s*3.03f,1.79f,j*4.76f),new Vector3(s*3.03f,8.58f,0),.72f,Cedar);
                        Beam(new Vector3(s*3.03f,1.84f,j*5.92f),new Vector3(s*3.03f,3.64f,j*3.33f),.34f,S.Bronze);
                    }
                    Block(0,1.18f,s*4.71f,8.26f,.51f,.71f,S.Timber,S.Red);
                    Round(new Vector3(s*3.31f,8.27f,0),Vector3.right*s*.79f,.71f,.61f,S.Bronze,Cedar,12);
                }
                Block(0,7.84f,0,8.39f,.86f,.89f,S.Bronze,Cedar);
            });
            var axle=new Vector3(0,8.27f,0);
            var cradle=new Vector3(0,4.79f,6.38f);
            var pin=new Vector3(0,10.35f,-3.82f);
            Moving("Arm",axle,()=>{
                Beam(cradle,pin,.86f,S.Timber);
                for(int i=-2;i<=2;i++)
                {
                    var p=Vector3.Lerp(cradle,pin,.5f+i*.172f);
                    Beam(p,p+(pin-cradle).normalized*.26f,1.03f,i==1?S.Bronze:Sack);
                }
                Block(0,4.64f,6.38f,2.67f,.58f,2.44f,Leather,Cinder,-.31f);
                // 回摆时托板底面朝向镜头。
                Vector3 Underside(int i) => Corner(0,4.64f,6.38f,2.67f,2.44f,i);
                Face(Underside(0),Underside(1),Underside(2),Underside(3),Cedar);
                for(int s=-1;s<=1;s+=2)
                {
                    Beam(new Vector3(s*1.28f,5.17f,6.45f),new Vector3(0,6.17f,3.86f),.16f,Reed);
                    Block(s*1.29f,5.11f,6.38f,.21f,.44f,2.44f,S.Bronze,Cedar);
                }
            },"Turntable");
            Moving("Weight",pin,()=>{
                // 配重最低处仍高于转盘，避免挥臂时穿过台座。
                Block(0,8.17f,-3.82f,3.42f,1.62f,2.48f,Hoops,S.Granite,.32f);
                Vector3 Bottom(int i) => Corner(0,8.17f,-3.82f,3.42f,2.48f,i);
                Face(Bottom(0),Bottom(1),Bottom(2),Bottom(3),Cedar);
                for(int s=-1;s<=1;s+=2)
                {
                    Beam(pin,new Vector3(s*1.25f,9.76f,-3.82f),.26f,S.Bronze);
                    Block(s*1.12f,8.1f,-3.82f,.23f,1.77f,2.53f,S.Dark,S.Bronze);
                }
            },"Arm");
            // 弹丸在空中翻滚，因此封闭底面，不使用埋在地里的地形石块。
            var load=new Vector3(0,6.25f,6.38f);
            Moving("Payload",load,()=>{
                Vector3 Point(int i,int j)
                {
                    if(j==0) return load-Vector3.up*1.08f;
                    if(j==5) return load+Vector3.up*1.31f;
                    float a=(i%10)*PI/5, b=j*PI/5;
                    float r=1.46f*Sin(b)*(1+.09f*Sin(a*3+j));
                    return load+new Vector3(Cos(a)*r,.11f-1.21f*Cos(b),Sin(a)*r*.93f);
                }
                for(int i=0;i<10;i++)
                {
                    Face(Point(i+1,1),Point(i,0),Point(i,0),Point(i,1),S.Rock);
                    for(int j=1;j<4;j++)
                        Face(Point(i,j),Point(i,j+1),Point(i+1,j+1),Point(i+1,j),S.Granite);
                    Face(Point(i,4),Point(i,5),Point(i,5),Point(i+1,4),S.Granite);
                }
            },"Arm");
            for (int i=0;i<3;i++)
                Round(new Vector3(-8.01f,1.09f,-2.21f+i*2.21f),Vector3.up*1.72f,1.14f,.71f,S.Rock,S.Granite,7);
        }

        void Scaffold(string id)
        {
            bool rubble=id=="4294" || id=="4298" || id.EndsWith("_broken");
            bool fort=id=="4284" || id=="4294" || id=="4298";
            bool rampart=id=="wall_building" || id=="tulei_building";
            float h=rampart ? 3.25f : fort ? 4.42f : 7.35f;
            Patch(.02f,.67f,0,18.02f,17.95f,fort ? Soil : S.Planks,S.Rock,.35f,.09f);
            for(int k=0;k<5;k++)
            {
                float t=2*PI*k/5+.39f;
                Boulder(7.63f*Cos(t),0,7.79f*Sin(t),.73f+.25f*Sin(t),1.04f+.49f*Cos(t));
            }
            if (fort) Yard(.67f,id=="4298" ? S.Ochre : S.Rock,rubble ? 1.77f : 2.64f);
            if (rubble)
            {
                for(int i=0;i<3;i++)
                    Beam(new Vector3(-7+i,.71f,4.21f-i*2),new Vector3(-2+i,2.82f-1.1f*i,1.38f-i*3),.48f,Cedar);
                Wreck(-.92f,.67f,.21f,10.58f,8.99f);
                Beam(new Vector3(-6,1.2f,-4.76f),new Vector3(2.9f,2.85f,3.91f),.59f,S.Dark);
                Block(5.22f,.67f,4.52f,2.66f,3.69f,3.82f,S.Rock,S.Granite,.47f);
                if (id=="taigutai_broken")
                    Round(new Vector3(3.42f,2.11f,-4.17f),Vector3.back*1.91f,1.67f,1.48f,S.Red,DrumSkin);
                if (id=="toushitai_broken")
                    Beam(new Vector3(-4.72f,5.52f,4.84f),new Vector3(3.59f,1.07f,-5.76f),.78f,Cedar);
                if (id=="junyuetai_broken")
                    for(int i=0;i<3;i++) Block(4.16f,.67f,-4.83f+i*1.85f,2.24f,1.08f,1.5f,S.Bronze,JadeBanner,.36f);
                return;
            }
            if(rampart)
                Block(0,.66f,0,5.8f,2.39f,5.51f,id=="wall_building" ? S.Rock : S.Ochre,S.Walk,.57f);
            for(int s=-1;s<=1;s+=2)
            {
                for (int j=-1;j<=1;j+=2)
                    Block(s*3.59f,.67f,j*3.37f,.56f,h,.56f,Cedar,S.Timber);
                Block(0,h+.25f,s*3.37f,8.62f,.45f,.67f,S.Timber,S.Planks);
                Beam(new Vector3(s*3.59f,.71f,-3.37f),new Vector3(s*3.59f,h+.31f,3.37f),.38f,Cedar);
            }
            Stock(0,.67f,-5.62f,7.18f,1.05f,1.44f,S.Planks);
            if(id=="taigutai_create")
                Round(new Vector3(4.61f,2.01f,-4.57f),Vector3.back*1.25f,1.46f,1.38f,S.Red,DrumSkin);
            if(id=="junyuetai_create")
                for(int i=-1;i<=1;i++) Block(1.66f*i,.67f,0,1.37f,1.71f,1.49f,S.Bronze,JadeBanner,.33f);
            if(id=="4447") Block(0,h+.71f,0,8.34f,.36f,7.22f,S.Bracket,S.Planks);
        }
    }
}
