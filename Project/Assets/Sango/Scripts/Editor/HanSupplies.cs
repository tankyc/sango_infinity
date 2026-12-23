using UnityEngine;
using static UnityEngine.Mathf;
using S = Sango.EditorTools.HanCityAtlas.Surface;

namespace Sango.EditorTools
{
    internal sealed partial class HanCityMesh
    {
        bool FieldSupplies(string id)
        {
            switch (id)
            {
                case "4576": case "4574": case "4572":
                case "4556": case "4554": case "4552":
                    Cache(id=="4576" || id=="4556" ? 1 : id=="4574" || id=="4554" ? 2 : 3,
                          id[2]=='5');
                    break;
                case "4582": case "4580": case "4584": case "4562": case "4564":
                    Baskets(id=="4582" || id=="4562" ? 1 : id=="4584" ? 3 : 2,id[2]=='6');
                    break;
                case "4578": case "4558": RiverSkiff(id=="4558"); break;
                default: return false;
            }
            return true;
        }

        void Cache(int rank, bool building)
        {
            Patch(.15f,.48f,-.21f,11.23f,10.36f,Soil,S.Loess,.17f,.135f);
            for(int j=-2;j<=2;j++)
                Block(.29f*Sin(j*4),.24f,j*1.36f,7.16f+.74f*Cos(j*3),.28f,1.27f,Bark,S.Planks);
            for(int j=0;j<4;j++)
                Boulder(-3.64f+j*2.19f,.1f,3.73f+.63f*Sin(j*3),.77f,1.13f,Cinder);
            if (building)
            {
                Stock(-1.27f,.52f,.86f,3.22f,1.3f,3.36f,rank==1 ? Straw : Coal);
                if(rank>1)
                    for(int s=-1;s<=1;s+=2)
                        Beam(new Vector3(s*2.34f,.52f,2.82f),new Vector3(s*2.34f,3.34f,-.73f),.43f,Cedar);
                Block(1.38f,.52f,-1.29f,1.94f,.78f,3.84f,Hoops,Cedar);
                return;
            }
            if(rank==1)
            {
                Stack(-.15f,.52f,.37f,2.73f,1.57f);
                for(int j=-1;j<=1;j+=2)
                    Vessel(2.69f*j,.46f,-1.87f,.99f,ClayJar,Coals);
            }
            else if (rank==2)
            {
                for(int i=-1;i<=1;i++)
                    Beam(new Vector3(-2.64f,.58f,2.12f*i),new Vector3(2.82f,4.71f,i*1.47f),1.16f,Cedar);
                for(int j=-1;j<=1;j+=2)
                    Beam(new Vector3(2.13f,.57f,2.12f*j),new Vector3(-2.41f,4.37f,1.47f*j),.77f,Bark);
                Vessel(0,.56f,-1.67f,1.11f,ClayJar,Coals);
                Fence(0,.52f,-3.09f,6.42f,2.53f);
                Fence(0,.52f,3.09f,6.42f,2.53f);
            }
            else
            {
                // 业火种用两架交叉的薪捆和朱色油瓮，避免在远景中看成小屋。
                for(int s=-1;s<=1;s+=2)
                {
                    for(int k=-1;k<=1;k++)
                        Beam(new Vector3(s*3.54f,.57f,k*1.56f),new Vector3(-s*.87f,5.22f,k*1.56f),1.05f,Cedar);
                    Block(s*2.31f,2.28f,0,.54f,.59f,6.05f,S.Red,S.Red);
                    Round(new Vector3(s*2.03f,.52f,-3.06f),Vector3.up*1.88f,1.02f,.78f,ClayJar,Coals,8);
                }
                Block(0,4.76f,0,1.68f,.67f,5.62f,Hoops,Straw);
            }
            Block(0,.56f,-2.92f,2.49f,1.36f,.38f,Pennant,S.Bronze);
        }

        void FireBall(Vector3 center, float radius, S wrapping)
        {
            // 四层八边形球体，底面和顶面收成单点。
            Vector3 Point(int i,int j)
            {
                if (j==0 || j==4) return center+Vector3.up*(j==0 ? -radius : radius);
                float angle=(i%8)*PI/4, latitude=(j-2)*PI/4;
                return center+radius*new Vector3(Cos(angle)*Cos(latitude),Sin(latitude),Sin(angle)*Cos(latitude));
            }
            for(int i=0;i<8;i++)
            for(int j=0;j<4;j++)
            {
                var a=Point(i,j);
                var b=Point(i,j+1);
                var c=Point(i+1,j+1);
                var d=Point(i+1,j);
                Face(a,b,c,j==0 ? c : d,j==3 ? S.Dark : wrapping);
            }
        }

        void Baskets(int rank,bool building)
        {
            Patch(0,.23f,.54f,13.3f,11.84f,Soil,S.Loess);
            for(int j=-2;j<=2;j++) Block(j*2,.19f,0,1.87f,.31f,9.02f+.77f*Cos(j*2),Cedar,S.Planks);
            for(int j=-1;j<=1;j+=2) Beam(new Vector3(2.01f*j,.39f,-2.71f),new Vector3(2.43f*j,.11f,-6.62f),.38f,Cedar);
            // 压低前沿，靠背用斜撑挡住球堆。不同级别用麻绳、深褐与红布包裹。
            for(int s=-1;s<=1;s+=2)
            {
                Block(s*4.48f,.49f,0,.53f,1.39f,8.68f,Cedar,S.Timber);
                if(!building)
                    Beam(new Vector3(s*4.42f,1.16f,-1.68f),new Vector3(s*4.42f,3.41f,3.81f),.49f,Cedar);
            }
            Block(0,.49f,3.93f,8.66f,building ? 1.8f : 3.12f,.67f,Hoops,Cedar);
            Block(0,.49f,-4.08f,9.04f,.93f,.45f,rank==1 ? Cedar : S.Red,S.Timber);
            S rope=rank==1 ? S.Rock : rank==2 ? Coal : ClayJar;
            int n=building ? rank : rank+2;
            for(int i=0;i<n;i++)
            {
                Vector3 p=new Vector3(i%2==0 ? -1.98f : 1.98f,2.39f,i<2 ? 1.81f : -1.96f);
                if(i==2 && rank==1) p.x=0;
                if(i==4) p=new Vector3(0,5.02f,0);
                FireBall(p,1.92f,rope);
            }
        }

        void RiverSkiff(bool building)
        {
            turn=1;
            if(building)
            {
                Block(0,-.6f,0,12.66f,1.09f,5.6f,Cedar,S.Planks);
                for(int i=-1;i<=1;i+=2)
                    for (int j=-1;j<=1;j+=2)
                        Block(i*5.5f,-6.22f,j*2.23f,.58f,7.15f,.58f,Cedar,S.Planks);
            }
            turn=0;
            Place(0,building?.52f:-.76f,0,90,()=>{
                Hull(0,building?1:2);
                if(!building)
                {
                    for(int i=-1;i<=1;i++)
                    {
                        Block(i*3.02f,2.4f,0,2.81f,1.89f,3.42f,Hoops,i==0?RedSilk:Straw,.38f);
                        for(int s=-1;s<=1;s+=2)
                            Block(i*3.02f+.81f*s,4.12f,0,.21f,.24f,3.18f,Cedar,S.Timber);
                    }
                    for(int s=-1;s<=1;s+=2) Vessel(s*5.54f,3.13f,0,1.03f,ClayJar,Coals);
                }
            },.89f);
        }
    }
}
