using UnityEngine;
using static UnityEngine.Mathf;
using S = Sango.EditorTools.HanCityAtlas.Surface;

namespace Sango.EditorTools
{
    // 原关卡和港口的预制体已有转向。这里统一以网格本地坐标建模，关道沿 Z 轴，泊位向 +Z 开口。
    internal sealed partial class HanCityMesh
    {
        internal void BuildMinorPass(Mesh mesh) => Pass(mesh, true);
        internal void BuildPass(Mesh mesh) => Pass(mesh, false);

        void Battlements(float x, float y, float z, float length, int count)
        {
            S facing = South ? S.Pickets : earth;
            S cap = South ? S.Timber : S.Walk;
            Block(x,y,z,length,.68f,.76f,facing,cap);
            float step = length/count;
            for (int i=0; i<count; ++i)
                Block(x+(i+.5f-count*.5f)*step,y+.68f,z,step*.62f,Frontier ? 1.17f : .96f,
                    .84f,facing,cap,.12f);
        }

        void Pass(Mesh mesh, bool minor)
        {
            turn = 1;
            float centreHeight = minor ? 5.25f : 6.66f;
            float wallTop = minor ? 4.38f : Highland ? 5.9f : 5.35f;
            float deck = minor ? 5.22f : 6.65f;
            float baseH = Highland ? 3.18f : Frontier ? 1.15f : 1.95f;
            S stone = Highland ? S.Granite : S.Rock;
            for (int side=-1; side<=1; side+=2)
            {
                // 外端嵌入山坡，墙身两面都有垛口。外台不设屋顶，留出旗位和射界。
                float end = side*24.35f;
                Block(end,-1.35f,0,11.3f,baseH+1.35f,8.92f,stone,S.Granite,.34f);
                Block(end,baseH,0,10.86f,deck-baseH-.42f,8.5f,earth,null,.94f);
                Block(end,deck-.42f,0,10.24f,.42f,7.94f,stone,S.Walk);
                for (int j=-1; j<=1; j+=2)
                    Battlements(end,deck,j*3.44f,10.16f,Frontier ? 4 : 5);
                float flank = end+side*4.64f;
                Block(flank,deck,0,.82f,.68f,6.13f,earth,S.Walk);
                for (int j=-1; j<=1; ++j)
                    Block(flank,deck+.68f,j*2.06f,.84f,.96f,1.32f,earth,S.Walk,.12f);

                float x = 14.08f*side;
                Block(x,-1.32f,0,12.14f,baseH+1.32f,6.2f,stone,S.Granite,.33f);
                Block(x,baseH,0,11.78f,wallTop-baseH-.34f,5.76f,earth,null,.67f);
                Block(x,wallTop-.34f,0,11.6f,.34f,5.25f,stone,S.Walk);
                for (int j=-1; j<=1; j+=2)
                    Battlements(x,wallTop,j*2.19f,10.48f,Frontier ? 4 : 5);

                // 两扇深木门置于厚墙内，门外无附柱，背面同样可从山道辨认。
                float pier = 6.84f*side;
                Block(pier,-1.4f,0,5.66f,baseH+1.4f,8.98f,stone,S.Granite,.24f);
                Block(pier,baseH,0,5.36f,centreHeight-baseH-.56f,8.7f,earth,null,.47f);
                Block(side*2.28f,.16f,0,4.4f,centreHeight-.72f,6.49f,S.Gate);
            }

            Block(0,-1.24f,0,8.4f,1.4f,8.9f,stone,S.Road);
            Block(0,.15f,0,8.87f,centreHeight-.71f,5.95f,S.Dark);
            Block(0,centreHeight-.56f,0,18.74f,.56f,8.63f,stone,S.Walk);
            S roof = South ? S.Ink : tile;
            float span = minor ? 11.56f : 14.05f;
            Block(0,centreHeight,0,span-.54f,.38f,6.92f,S.Timber,S.Planks);
            Pavilion(0,centreHeight+.37f,0,span,minor ? 1.96f : 2.5f,7.68f,
                Highland ? 2.68f : 2.22f,roof,S.Loft,!minor);
            for (int j=-1; j<=1; j+=2)
                Block(0,centreHeight+.38f,j*3.31f,span-.82f,.63f,.24f,S.Rail,S.Timber);

            WriteMesh(mesh);
        }

        // 方木、船舷及斜撑。封住两端，临水侧和桥下都能看到实心断面。
        void Beam(Vector3 start, Vector3 end, float size, S surface)
        {
            Vector3 along = (end-start).normalized;
            Vector3 r = Vector3.Cross(along, Abs(along.y)>.95f ? Vector3.forward : Vector3.up).normalized;
            Vector3 s = Vector3.Cross(r,along);
            Vector3 Offset(int i)
            {
                i &= 3;
                return (r*(i==0 || i==3 ? -1 : 1) + s*(i<2 ? -1 : 1))*(size*.5f);
            }
            Vector3 A(int i) => start+Offset(i);
            Vector3 B(int i) => end+Offset(i);
            for (int i=0; i<4; ++i) Face(A(i),B(i),B(i+1),A(i+1),surface);
            Face(A(0),A(1),A(2),A(3),surface);
            Face(B(0),B(3),B(2),B(1),surface);
        }

        const float Quay = 1.22f;

        void Cargo(float x, float y, float z, float size)
        {
            // 浅色草包和交叉绑带，与深色桥面分开。
            Block(x,y,z,size,.84f*size,size,S.Thatch,S.Thatch,.11f);
            for (int i=-1; i<=1; i+=2)
                Block(x+i*.28f*size,y,z,.11f,.85f*size,size+.04f,S.Timber,S.Timber);
            Block(x,y,z,size+.04f,.86f*size,.12f,S.Timber,S.Timber);
        }

        void Jetty(int side)
        {
            float x = 6.4f*side;
            Block(x,Quay-.58f,3.7f,7.2f,.58f,12.6f,S.Timber,S.Planks);
            // 在岸边有落差的水道上架设长桩，外侧留出系缆柱。
            for (int i=0; i<4; ++i)
            {
                float z = -2.32f+i*3.95f;
                Block(x,.29f,z,7.17f,.38f,.5f,S.Timber);
                for (int k=-1; k<=1; k+=2)
                {
                    float px = x+k*2.92f;
                    Block(px,-9.9f,z,.48f,11.92f,.48f,S.Timber,S.Thatch);
                    Block(px,1.68f,z,.55f,.18f,.55f,S.Dark,S.Timber);
                    if (i<3)
                        Beam(new Vector3(px,-2.02f,z),new Vector3(px,.5f,z+3.95f),.26f,S.Timber);
                }
            }
            // 靠外沿的短栏，内侧留给船只装卸。
            for (int i=0; i<2; ++i)
                Block(side*9.32f,Quay,-.345f+3.95f*i,.25f,.7f,3.54f,S.Rail,S.Timber);
        }

        void Storehouses()
        {
            // 部分港口岸线退至仓房后方，驳岸石基须从最低水位以下砌起。
            S stone = Highland ? S.Granite : S.Rock;
            for (int level=1; level<=3; ++level)
                Block(0,-.25f-level*1.8f,-6.3f,20,1.8f,7.4f,stone);
            for (int side=-1; side<=1; side+=2)
                Block(6.4f*side,-.25f,-6.3f,7.2f,Quay+.25f,7.4f,stone,S.Walk);

            // 两座建筑之间留一条坡道，中央泊位一直通到岸边。
            Block(0,-.25f,-5.03f,5.6f,Quay+.25f,4.86f,stone,S.Walk);
            var low = new Vector3(-2.8f,.06f,-10);
            var top = new Vector3(-2.8f,Quay,-7.46f);
            var span = new Vector3(5.6f,0,0);
            Face(low,top,top+span,low+span,S.Stairs);
            Face(low+Vector3.down*.31f,low,low+span,low+span+Vector3.down*.31f,S.Rock);

            // 岸上仓房，两面都留大门。望楼底层架空，便于搬运。
            Block(-5.72f,Quay,-6.08f,7.95f,.53f,6.66f,South ? S.Pickets : S.Granite,S.Planks);
            Pavilion(-5.72f,Quay+.53f,-6.08f,8.43f,2.82f,6.78f,
                South || Highland ? 2.42f : 1.95f,tile,South ? S.Pickets : S.House);
            Block(-5.72f,Quay+.51f,-6.08f,2.74f,2.65f,5.16f,S.Gate);
            for (int i=-1; i<=1; i+=2)
                for (int j=-1; j<=1; j+=2)
                    Block(6.36f+i*2.25f,Quay,-5.43f+j*2.22f,.42f,2.54f,.42f,South ? S.Timber : S.Red);

            Block(6.36f,Quay+2.5f,-5.43f,6.08f,.68f,6.02f,S.Rail,S.Planks);
            Pavilion(6.36f,Quay+3.18f,-5.43f,6.74f,1.85f,6.33f,
                Highland ? 2.28f : 1.82f,South ? S.Pine : tile,S.Loft);
            Cargo(6.1f,Quay,-4.44f,1.78f);
            Cargo(-6.93f,Quay,1.42f,2.09f);
            Cargo(-4.84f,Quay,1.42f,1.83f);
            Cargo(-6.93f,Quay+1.76f,1.42f,1.54f);
            Cargo(7.71f,Quay,5.85f,1.61f);
            Cargo(7.71f,Quay,3.97f,1.71f);
        }

        void Barge()
        {
            // 默认地图的水面比港口基准低约 4.5，船底下探，船头与船尾向上收起。
            const float water = -4.5f;
            float[] stations = { -.45f, 1.32f, 6.8f, 8.54f, 9.76f };
            float[] breadth = { 1.08f, 1.81f, 1.81f, 1.22f, .39f };
            float[] sheer = { .69f, .08f, .11f, .48f, .99f };
            Vector3 Rim(int i,int sign) => new Vector3(sign*breadth[i],water+1.56f+sheer[i],stations[i]);
            Vector3 Keel(int i,int sign) => new Vector3(sign*breadth[i]*.61f,water-1.24f+sheer[i],stations[i]);
            int last = stations.Length-1;
            for (int i=0; i<last; ++i)
            {
                int j = i+1;
                Face(Keel(i,1),Rim(i,1),Rim(j,1),Keel(j,1),S.Planks);
                Face(Keel(j,-1),Rim(j,-1),Rim(i,-1),Keel(i,-1),S.Planks);
                Face(Rim(i,-1),Rim(j,-1),Rim(j,1),Rim(i,1),S.Planks);
                for (int side=-1; side<=1; side+=2)
                    Beam(Rim(i,side),Rim(j,side),.26f,S.Red);
            }
            Face(Keel(0,-1),Rim(0,-1),Rim(0,1),Keel(0,1),S.Timber);
            Face(Keel(last,1),Rim(last,1),Rim(last,-1),Keel(last,-1),S.Timber);

            // 船首系在内沿的两根桩上，船尾以登船梯接岸。
            var step = new Vector3(-.92f,Quay,-2.6f);
            var foot = new Vector3(-.92f,Rim(0,1).y,-.45f);
            var width = Vector3.right*1.84f;
            Face(step,foot,foot+width,step+width,S.Stairs);
            Beam(step,foot,.17f,S.Timber);
            Beam(step+width,foot+width,.17f,S.Timber);
            for (int side=-1; side<=1; side+=2)
                Beam(Rim(last,side),new Vector3(side*3.48f,1.63f,9.53f),.105f,S.Timber);

            // 船尾篷舱，弧面以竹箍分段。船帆向泊位内收，避免穿入码头。
            Block(0,water+1.64f,2.64f,2.68f,1.47f,3.16f,S.Pickets,S.Timber);
            Vector3 Hood(int k,float z) => new Vector3(-1.54f*Cos(k*PI/6),
                water+2.78f+1.36f*Sin(k*PI/6),z);
            for (int k=0; k<6; ++k)
                Face(Hood(k,.91f),Hood(k,4.34f),Hood(k+1,4.34f),Hood(k+1,.91f),S.Thatch);
            for (int i=0; i<2; ++i)
            {
                float z = i==0 ? .91f : 4.34f;
                for (int k=0; k<6; ++k)
                {
                    int a = i==0 ? k : 6-k, b = i==0 ? k+1 : 5-k;
                    Vector3 mid = new Vector3(0,water+2.78f,z);
                    Face(Hood(a,z),Hood(b,z),Hood(b,z),mid,S.Timber);
                }
            }
            Block(0,water+1.6f,5.84f,.21f,10.17f,.21f,S.Timber,S.Bronze);
            Vector3 Sail(int k,int sign)
            {
                float t = k/4f;
                float x = sign*(1.95f-.48f*t);
                return new Vector3(x,.06f+6.02f*t+.22f*x,5.84f+.9f*Sin(t*PI)-.52f*x);
            }
            for (int k=0; k<=4; ++k)
            {
                Beam(Sail(k,-1),Sail(k,1),.125f,S.Timber);
                if (k==4) break;
                Face(Sail(k,-1),Sail(k+1,-1),Sail(k+1,1),Sail(k,1),S.Plaster,0,0,k*.25f,(k+1)*.25f);
                Face(Sail(k,1),Sail(k+1,1),Sail(k+1,-1),Sail(k,-1),S.Plaster,0,0,k*.25f,(k+1)*.25f);
            }
        }

        internal void BuildPort(Mesh mesh)
        {
            turn = 1;
            Jetty(-1);
            Jetty(1);
            Storehouses();
            Barge();
            WriteMesh(mesh);
        }
    }
}
