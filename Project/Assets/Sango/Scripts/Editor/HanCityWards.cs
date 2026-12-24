using UnityEngine;
using static UnityEngine.Mathf;
using S = Sango.EditorTools.HanCityAtlas.Surface;

namespace Sango.EditorTools
{
    internal sealed partial class HanCityMesh
    {
        // 街坊共用街角落点和朝向，坍塌后不挪动地基。布篷、车马等单独处理破损。
        void Ward(float x,float z,float yaw,float w,float d,System.Action<float,float> draw,int breaksAt=3)
        {
            Place(x,0,z,yaw,() =>
            {
                if (damage>=breaksAt) Wreck(0,.3f,0,w,d);
                else draw(w,d);
            });
        }

        // 粮舍用贯通两端的屋脊，山墙露出三角梁架。江南架空仓底，蜀地用木板压顶。
        void Granary(float w,float d)
        {
            float floor=South || River ? 1.32f : .71f;
            S cover=Highland || River ? S.Planks : style==Style.Capital ? S.Clay : S.Thatch;
            float eave=floor+1.85f, peak=eave+(South || Highland ? 2.17f : River ? 1.19f : 1.57f);
            for(int i=-1;i<=1;i++)
            for(int j=-1;j<=1;j+=2)
                Block(i*w*.37f,.3f,j*d*.31f,.47f,floor-.27f,.47f,S.Timber);
            Block(0,floor-.14f,0,w*.87f,.27f,d*.77f,S.Timber,S.Planks);
            Block(0,floor,0,w*.79f,1.93f,d*.66f,Frontier ? earth : S.Pickets,S.Timber);
            Block(0,floor,-d*.34f,w*.23f,1.72f,.17f,S.Planks);
            for(int s=-1;s<=1;s+=2)
            {
                float edge=-s*d*.5f, l=-s*w*.5f, r=-l;
                var a=new Vector3(l,eave,edge);
                var b=new Vector3(l,peak,0);
                var c=new Vector3(r,peak,0);
                var f=new Vector3(r,eave,edge);
                Face(a,b,c,f,cover);
                Face(a-Vector3.up*.28f,a,f,f-Vector3.up*.28f,cover);
                float x=s*w*.395f;
                var tip=new Vector3(x,peak,0);
                Face(new Vector3(x,eave,edge),tip,tip,new Vector3(x,eave,-edge),S.Plaster);
                for(int j=-1;j<=1;j+=2)
                {
                    Beam(new Vector3(x,eave,j*d*.49f),new Vector3(x,peak+.36f,-j*.42f),.19f,S.Timber);
                    float px=j*w*.266f;
                    Beam(new Vector3(px,eave+.04f,edge),new Vector3(px,peak+.06f,0),.105f,S.Timber);
                }
                Block(x,eave-.12f,0,.19f,.23f,d*.84f,S.Timber);
            }
            Block(0,peak-.05f,0,w+.1f,.24f,.42f,S.Timber,cover);
            if(Highland)
                for(int i=-1;i<=1;i+=2)
                    for(int j=-1;j<=1;j+=2)
                        Boulder(i*w*.31f,eave+.34f,j*d*.39f,.47f,.51f,S.Granite);
            for(int i=0;i<3;i++) Block(0,.3f,-.52f*d+i*.29f,w*.25f,(i+1)*(floor-.27f)/3,.31f,S.Timber,S.Planks);
        }

        // 临街布肆，屋面从四根挑杆间下垂。货案、罐子和垂帘留在篷下。
        void Bazaar(float w,float d)
        {
            bool torn=damage==2;
            float width=w*.8f;
            float offset=-w*.075f;
            Vector3 Cloth(int i,int j)
            {
                float t=i/6f, f=j/3f;
                float y=2.53f+.78f*Pow(t*2-1,2)+.39f*f+.16f*Cos(2*PI*f);
                if(torn) y=Lerp(1.02f,y,t*t);
                return new Vector3(offset+width*(t-.5f),y,d*(f*.8f-.32f));
            }
            for(int i=0;i<6;i++)
            {
                for(int j=0;j<3;j++)
                    Face(Cloth(i,j),Cloth(i,j+1),Cloth(i+1,j+1),Cloth(i+1,j),torn ? S.Canvas : S.Awning,0,0,j/3f,(j+1)/3f);
                var a=Cloth(i,0);var b=Cloth(i+1,0);
                var drop=Vector3.down*(i%2==0 ? .38f : .51f);
                Face(a+drop,a,b,b+drop,i%2==0 ? S.Red : S.Plaster);
            }
            for(int i=0;i<=6;i+=6)
            for(int j=0;j<=3;j+=3)
            {
                var p=Cloth(i,j);
                Block(p.x,.3f,p.z,.17f,p.y-.03f,.17f,torn ? S.Dark : S.Timber,S.Bronze);
            }
            Block(offset,.31f,-d*.29f,width*.78f,.69f,1.07f,S.Planks,S.Timber);
            for(int i=-1;i<=1;i++)
                Block(offset+i*width*.25f,1,-d*.29f,width*.21f,.28f,.85f,S.Timber,i==0 ? S.Thatch : S.Red,.08f);
            Vessel(w*.424f,.3f,.14f,.51f,S.RedEarth);
            Cargo(w*.39f,.31f,-1.12f,.92f);
            if(torn) Beam(new Vector3(-w*.44f,.49f,-d*.42f),new Vector3(w*.13f,1.15f,-d*.26f),.18f,S.Dark);
        }

        // 官舍保留本地的瓦色，檐下接一段窄院，避免每间都重复门楼形制。
        void Lodging(float w,float d)
        {
            bool raised=size==3;
            float h=raised ? .91f : .38f;
            Block(-.08f*w,.3f,0,w*.7f,h,d*.8f,Highland ? S.Granite : earth,S.Walk,.18f);
            Pavilion(-.08f*w,.3f+h,0,w*.83f,raised ? 2.26f : 1.86f,d,South ? 2.09f : 1.33f,tile,raised ? S.Loft : S.House,raised);
            Block(-.08f*w,.3f,-d*.44f,w*.32f,h*.51f,d*.2f,S.Granite,S.Walk);
            Block(w*.45f,.3f,0,.32f,1.28f,d*.81f,earth,tile);
            Block(w*.35f,.3f,d*.38f,w*.23f,1.28f,.34f,earth,tile);
            Vessel(w*.35f,.3f,-.63f,.41f,S.RedEarth);
        }

        // 窑作坊的木披棚偏在一侧，另一侧露出收口的圆窑和陶器。
        void Pottery(float w,float d)
        {
            float left=-w*.49f, right=w*.045f, depth=d*.43f;
            var a=new Vector3(left,2.46f,-depth); var b=new Vector3(left,3.58f,depth);
            var across=Vector3.right*(right-left);
            Face(a,b,b+across,a+across,S.Planks);
            for(int i=0;i<2;i++)
            {
                Vector3 end=across*i;
                Beam(a+end,b+end,.21f,S.Timber);
                Block(left+end.x,.3f,-depth,.23f,2.17f,.23f,S.Timber);
                Block(left+end.x,.3f,depth,.23f,3.27f,.23f,S.Timber);
            }
            Beam(a,a+across,.19f,S.Timber);
            Block((left+right)*.5f,.3f,depth-.08f,right-left,3.18f,.34f,S.Pickets);
            Cargo(left+1.1f,.31f,-.54f,1.15f);
            float x=w*.286f;
            var p=new Vector3(x,.3f,.47f);
            Round(p,Vector3.up*1.18f,1.51f,1.39f,S.Rock,S.Timber);
            Round(p+Vector3.up*1.18f,Vector3.up*1.55f,1.39f,.68f,S.RedEarth,S.Dark);
            Round(p+Vector3.up*2.73f,Vector3.up*.88f,.71f,.57f,S.Ochre,S.Walk);
            Round(p+Vector3.up*3.62f,Vector3.up*.045f,.38f,.38f,S.Rock,S.Dark);
            Block(x,.33f,-.945f,.86f,.88f,.27f,S.Dark,S.Rock);
            Vessel(x+.97f,.31f,-1.26f,.51f,S.RedEarth);
            Vessel(-.49f,.31f,-1.41f,.38f,S.Ochre);
        }

        // 军帐以短脊和斜拉的篷布区别于民居。上沿束绳，正面两扇帐帘分开。
        void Garrison(float w,float d)
        {
            float width=w*.71f, x=-w*.12f, eave=1.58f, h=3.87f;
            for(int i=0;i<4;i++)
            {
                var a=Corner(x,eave,0,width,d,i); var b=Corner(x,eave,0,width,d,i+1);
                var c=Corner(x,h,0,width*.45f,0,i); var f=Corner(x,h,0,width*.45f,0,i+1);
                Face(a,c,f,b,S.Canvas);
                if(i!=0) Face(a-Vector3.up*1.28f,a,b,b-Vector3.up*1.28f,S.Canvas);
                Beam(a,c,.11f,S.Timber);
            }
            Block(x,h-.06f,0,width*.56f,.15f,.21f,S.Timber,S.Red);
            Block(x,.3f,-.46f*d,width*.45f,1.31f,.09f,S.Dark);
            for(int s=-1;s<=1;s+=2)
            {
                float outer=x+s*width*.5f;
                var a=new Vector3(outer,eave,-d*.5f);
                var b=new Vector3(x,eave,-d*.5f);
                var c=new Vector3(x+s*width*.17f,.31f,-d*.52f);
                var f=new Vector3(outer,.31f,-d*.5f);
                if(s<0) Face(f,a,b,c,S.Canvas); else Face(c,b,a,f,S.Canvas);
                Beam(c,b,.11f,S.Red);
                Block(x+s*width*.226f,.31f,0,.17f,4.03f,.17f,S.Timber,S.Bronze);
            }
            // 兵器架留在帐外，枪头与横枋从地图镜头仍能看清。
            for(int i=-1;i<=1;i++)
            {
                var p=new Vector3(w*.362f,.3f,i*1.03f);
                var q=p+new Vector3(.49f,2.97f,.33f);
                Beam(p,q,.14f,S.Timber);
                Round(q,Vector3.up*.65f,.24f,.026f,S.Granite,S.Walk,5);
            }
            Block(w*.39f,1.69f,0,.21f,.18f,3.17f,S.Timber);
        }

        void Stores(float w,float d)
        {
            if(Frontier || style==Style.Hebei)
            {
                // 粮场已放圆仓的北地，门后改为带垛口的露天守台。
                Block(0,.3f,0,w,2.71f,d,earth,S.Walk,.46f);
                Block(0,3,0,w-.25f,.27f,d-.25f,S.Rock,S.Walk);
                for(int i=-2;i<=2;i++)
                    Block(i*w*.197f,3.27f,d*.348f,.72f,.76f,.55f,earth,S.Walk);
                Block(0,3.27f,-d*.34f,w-.67f,.61f,.29f,S.Rail,S.Timber);
                return;
            }
            for(int i=0;i<2;i++)
            {
                float x=(i-.5f)*w*.49f, h=i==0 ? 2.32f : 1.77f;
                var p=new Vector3(x,.3f,i==0 ? .31f : -.44f);
                Round(p,Vector3.up*h,1.18f,1.21f,S.Pickets,S.Planks);
                Round(p+Vector3.up*h,Vector3.up*1.47f,1.52f,.14f,S.Thatch,S.Timber);
                Round(p+Vector3.up*h*.67f,Vector3.up*.15f,1.25f,1.25f,S.Timber,S.Timber);
            }
        }

        // 临水长廊只有一侧封板，屋面以下可以直接看穿到对岸。
        void Gallery(float w,float d)
        {
            float span=w*.43f;
            Block(0,.68f,0,w*.94f,.32f,d*.74f,S.Timber,S.Planks);
            for(int i=0;i<=3;i++)
            for(int j=-1;j<=1;j+=2)
            {
                float x=Lerp(-span,span,i/3f);
                Block(x,.3f,j*d*.28f,.26f,2.86f,.26f,S.Red,S.Timber);
                Block(x,2.79f,j*d*.28f,.43f,.37f,.47f,S.Bracket,S.Red,-.21f);
            }
            Block(0,1,d*.29f,w*.88f,.84f,.24f,S.Rail,S.Red);
            Roof(0,3.19f,0,w,d*.83f,South ? 1.7f : 1.17f,style==Style.Capital ? S.Jade : tile);
            if(South) Block(-w*.29f,1,0,w*.28f,2.03f,d*.54f,S.Pickets);
            if(style==Style.Capital)
                for(int i=-1;i<=1;i+=2)
                    Block(i*span*.65f,1,-d*.27f,w*.26f,.77f,.23f,S.Rail,S.Bronze);
            Block(0,.3f,-d*.43f,w*.28f,.37f,.91f,S.Granite,S.Walk);
        }

        // 塞城与河北用战鼓代替园亭。都城把鼓架放在主院一侧，保留池亭。
        void DrumStand(float w,float d)
        {
            Block(0,.3f,0,w*.85f,.85f,d*.91f,S.Rock,S.Walk,.36f);
            Block(0,1.14f,0,w*.79f,.27f,d*.86f,S.Red,S.Planks);
            for(int i=0;i<3;i++)
                Block(0,.3f,-d*.52f+.36f*i,w*.29f,.37f*(i+1),.41f,S.Granite,S.Walk);
            var center=new Vector3(0,3.16f,.06f);
            for(int s=-1;s<=1;s+=2)
            {
                float x=w*.318f*s;
                Block(x,1.4f,0,.31f,3.67f,.31f,S.Red,S.Bronze);
                Beam(new Vector3(x,2.04f,0),new Vector3(s*.52f,3.36f,0),.22f,S.Timber);
                var axis=Vector3.forward*s;
                Round(center,axis*.92f,1.64f,1.48f,S.Red,S.Bronze,14);
                Round(center+axis*.91f,axis*.095f,1.31f,1.29f,S.Dark,S.Plaster,14);
                Round(center+axis,axis*.04f,.23f,.23f,S.Red,S.Red,9);
            }
            Block(0,4.93f,0,w*.79f,.29f,.42f,S.Timber,S.Red);
            for(int i=0;i<2;i++)
                Beam(new Vector3(-1+i*1.43f,1.49f,-d*.37f),new Vector3(-.53f+i*1.43f,1.5f,-.58f),.14f,S.Timber);
        }

        // 园亭的六面攒尖顶、檐角和宝顶共用一圈檐柱。
        void GardenKiosk(float w,float d)
        {
            float x=-w*.12f, r=d*.66f;
            var hub=new Vector3(x,.3f,0);
            Round(hub,Vector3.up*.69f,r*.81f,r*.78f,S.Rock,S.Walk,6);
            var apex=hub+Vector3.up*4.81f;
            Vector3 Ring(int i,float radius,float h)
            {
                float a=i%6*(PI/3);
                return hub+new Vector3(Cos(a)*radius*r,h,Sin(a)*radius*r);
            }
            for(int i=0;i<6;i++)
            {
                var foot=Ring(i,.67f,.68f); var end=Ring(i,.67f,2.93f);
                Beam(foot,end,.22f,S.Red);
                if(i!=4) Beam(Ring(i,.67f,1.34f),Ring(i+1,.67f,1.34f),.19f,S.Red);
                var a=Ring(i,1,2.97f);var b=Ring(i+1,1,2.97f);
                var c=Ring(i,.53f,3.53f);var f=Ring(i+1,.53f,3.53f);
                Face(a,c,f,b,tile);
                Face(c,apex,apex,f,tile);
                Beam(a,b,.16f,S.Timber);
                Beam(a,c,.14f,S.Bronze);
                Beam(c,apex,.13f,S.Bronze);
            }
            Round(apex,Vector3.up*.61f,.27f,.09f,S.Bronze,S.Bronze,6);
            Block(w*.32f,.3f,0,w*.34f,1.14f,.49f,earth,S.Walk);
        }

        void TimberYard(float w,float d)
        {
            for(int i=0;i<3;i++)
            {
                var p=new Vector3(-w*.45f,.71f+i*.68f,d*.23f);
                Round(p,Vector3.right*(w*(.86f-i*.08f)),.42f,.41f,S.Timber,S.Thatch,8);
            }
            for(int i=-1;i<=1;i+=2)
                Block(i*w*.25f,.3f,d*.09f,.24f,2.31f,.32f,S.Timber,S.Bronze);
            Cargo(-w*.28f,.3f,-d*.23f,1.36f);
            Cargo(-.12f,.3f,-d*.26f,1.06f);
            Vessel(w*.32f,.3f,-.61f,.69f,S.RedEarth);
        }
    }
}
