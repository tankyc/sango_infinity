using UnityEngine;
using static UnityEngine.Mathf;
using S = Sango.EditorTools.HanCityAtlas.Surface;

namespace Sango.EditorTools
{
    internal sealed partial class HanCityMesh
    {
        // 县城留出操练场。低矮的单进官署、两座粮仓和围栏与府城的台榭区分开。
        void CountyYard()
        {
            float y = Highland || Frontier ? 1.9f : 1.22f;
            Block(0,.3f,4,15.9f,y-.3f,10.3f,earth,S.Walk,.52f);
            for (int i = 0; i < 3; i++)
                Block(0,.3f,-3.75f+i,5.6f,(y-.3f)*(i+1)/3f,1.08f,S.Granite,S.Walk);
            Pavilion(0,y,4,14.1f,3.22f,8.86f,South ? 4.28f : 2.93f,tile,S.Hall,true);
            for (int s = -1; s <= 1; s += 2)
            {
                Ward(11.4f*s,11.55f,9.8f,5.1f,2.3f,South ? S.Thatch : tile);
                Ward(12.44f*s,-10.55f,8.68f,5.85f,2.35f,Frontier ? S.Timber : tile);
                Block(9.98f*s,.31f,1.42f,.46f,1.46f,12,S.Pickets,S.Timber);
                Block(13.27f*s,.31f,-4.49f,6.98f,1.46f,.42f,S.Pickets,S.Timber);
                // 晒场边堆粮，留直通衙署的中轴。
                for (int i = 0; i < 3; i++)
                {
                    float z = i*3.25f-1.51f;
                    Block(13.6f*s,.31f,z,3.36f,1.37f,2.78f,S.Timber,S.Planks);
                    Roof(13.6f*s,1.79f,z,3.83f,3.08f,1.12f,S.Thatch);
                }
            }
        }

        // 大城的主殿之外加第二道院墙、后寝、阙楼和两侧夹道。
        void UpperWard()
        {
            for (int s = -1; s <= 1; s += 2)
            {
                Block(9.23f*s,.32f,1.18f,.72f,4.06f,17.38f,earth,S.Granite,.17f);
                Block(9.23f*s,4.38f,1.18f,.87f,.45f,17.57f,S.Red,S.Ridge);
                Block(6.35f*s,.32f,-8.38f,5.85f,3.87f,.75f,earth,S.Walk);
                Block(6.35f*s,4.19f,-8.38f,6,.48f,.91f,S.Red,S.Ridge);
                Block(6.39f*s,.31f,-6.58f,4.53f,4.21f,4.08f,Highland ? S.Granite : earth,S.Walk,.76f);
                if (damage == 2 && s < 0)
                    Wreck(6.39f*s,4.52f,-6.58f,4.35f,3.96f);
                else
                    Pavilion(6.39f*s,4.52f,-6.58f,4.86f,2.15f,4.49f,1.72f,tile,S.Loft);
            }
            Block(0,.33f,9.1f,17.96f,2.48f,1.05f,earth,S.Granite);
            Pavilion(0,2.81f,9.55f,12.52f,2.5f,3.4f,1.7f,tile,S.Hall);
        }

        // 完整墙身在缺口两侧终止，断面由分段残墙、外翻的夯土和碎石组成。
        void Breach(float x, float z, float span)
        {
            float gap = Min(span*.82f, damage == 1 ? 7.95f : turn == 0 && x > 0 ? 6.17f : 12.7f);
            float side = (span-gap)*.5f;
            float bias = side * (x > 0 ? .29f : -.31f);
            for (int s = -1; s <= 1; s += 2)
                WallSection(x+s*(gap+side)*.5f+bias*.5f,z,side-s*bias);
            x += bias;

            var random = new System.Random(741 + turn*195 + RoundToInt(x*17));
            float Rand(float min, float max) => Lerp(min,max,(float)random.NextDouble());
            // 每段前后错落，剥掉夯土墙皮后露出深色的断面。共用端点，斜视时缝隙不会透光。
            float[] profile = damage == 1
                ? new[] { 1f, .78f, .38f, .49f, .26f, .61f, 1f }
                : new[] { 1f, .46f, .18f, .07f, .23f, .16f, .84f, 1f };
            int n = profile.Length-1;
            Vector3 low = new Vector3(x-gap*.5f,-.74f,z-1.47f);
            Vector3 front = low + Vector3.up*(wall+.74f);
            Vector3 depth = Vector3.forward*2.94f, back = front+depth;
            for (int i = 1; i <= n; i++)
            {
                float px = x + gap*(i/(float)n-.5f);
                var next = new Vector3(px,-.74f,z-1.47f);
                var a = new Vector3(px,wall*profile[i],z-1.47f);
                var b = a + depth;
                if (i != n)
                {
                    a.z -= Rand(.06f,.42f);
                    b.y += Rand(-.17f,.46f);
                    b.x += Rand(-.3f,.3f);
                }
                Face(low,front,a,next,i == 1 || i == n ? earth : S.Rock);
                Face(front,back,b,a,i == 3 ? S.Dark : S.Rock);
                Face(next+depth,b,back,low+depth,S.Rock);
                // 断墙上残留倾翻的垛砖，明亮的断口和下方的焦痕分开。
                for (int j = 0; j < 2; j++)
                {
                    float along = Rand(.18f,.82f), across = Rand(.05f,.42f)+.5f*j;
                    Vector3 p = Vector3.Lerp(Vector3.Lerp(front,a,along),Vector3.Lerp(back,b,along),across);
                    var tilt = Quaternion.Euler(Rand(-31,31),Rand(-44,44),Rand(-36,36));
                    Vector3 u = tilt*Vector3.right*Rand(.44f,.82f), v = tilt*Vector3.forward*Rand(.37f,.66f);
                    Vector3 top = p+tilt*Vector3.up*Rand(.31f,.86f);
                    Vector3 bottom = p-Vector3.up*.56f;
                    Vector3 a1=top-u-v, b1=top+u-v, c1=top+u+v, d1=top-u+v;
                    Face(a1,d1,c1,b1,(i+j)%3 == 0 ? S.Granite : S.Walk);
                    Face(bottom-u-v,a1,b1,bottom+u-v,earth);
                    Face(bottom+u-v,b1,c1,bottom+u+v,S.Rock);
                    Face(bottom+u+v,c1,d1,bottom-u+v,earth);
                    Face(bottom-u+v,d1,a1,bottom-u-v,S.Rock);
                }
                low = next;
                front = a;
                back = b;
            }
            for (int i = 0; i < 7; i++)
            {
                float px = x+Rand(-.48f,.48f)*gap;
                float pz = z + (i%2 == 0 ? -Rand(1.26f,turn%2 == 0 ? 1.62f : 1.89f) : Rand(1.39f,2.66f));
                var center = new Vector3(px,.01f,pz);
                var r = Quaternion.Euler(Rand(-18,18),Rand(-41,41),Rand(-32,32));
                Vector3 u = r*Vector3.right*Rand(.38f,.85f), v = r*Vector3.forward*Rand(.31f,.59f);
                Vector3 up = center+Vector3.up*Rand(.7f,1.86f);
                Vector3 a=center-u-v, b=center+u-v, c=center+u+v, d=center-u+v;
                Face(a,up,up,b,S.Rock);
                Face(b,up,up,c,S.Granite);
                Face(c,up,up,d,S.Rock);
                Face(d,up,up,a,i%2 == 0 ? S.Walk : earth);
            }
        }

        // 烧塌的坊舍保留半堵残墙、焦木立柱和倒伏屋梁。所有残件仍烘焙在同一个子网格里。
        void Wreck(float x, float y, float z, float w, float d)
        {
            Block(x,y,z,w*.91f,.24f,d*.86f,S.Rock,S.Dark);
            Block(x,y+.22f,z+d*.33f,w*.81f,1.33f,.53f,S.Rock,S.Granite,.14f);
            Block(x-w*.38f,y+.23f,z,.56f,1.92f,d*.69f,earth,S.Rock,.18f);
            for (int i = 0; i < 4; i++)
            {
                float px = x+w*(i-1.5f)*.223f;
                Block(px,y+.21f,z-d*.31f,.38f,i == 0 ? 2.85f : i == 2 ? .72f : 1.55f,.39f,S.Dark,S.Timber);
                Block(px,y+.22f,z,w*.23f,.54f+.2f*(i%3),d*.52f,S.Rock,i%2 == 0 ? S.Ink : S.Granite,.43f);
            }
            // 一片歪斜的屋面仍靠在残墙上。
            float l=x-w*.42f, r=x+w*.03f;
            Face(new Vector3(l,y+1.69f,z-d*.38f), new Vector3(l,y+2.28f,z+d*.38f),
                new Vector3(r,y+1.56f,z+d*.38f), new Vector3(r,y+.8f,z-d*.38f),S.Dark);
            for (int i = 0; i < 2; i++)
            {
                Vector3 a = new Vector3(x-w*.29f,y+1.87f,z+(i == 0 ? -.32f : .26f)*d);
                Vector3 b = new Vector3(x+w*.37f,y+1.08f,z+(i == 0 ? .12f : -.24f)*d);
                Vector3 cross = Vector3.forward*.44f;
                Face(a,a+cross,b+cross,b,S.Timber);
                Face(a-Vector3.up*.32f,a,b,b-Vector3.up*.32f,S.Dark);
            }
        }
    }
}
