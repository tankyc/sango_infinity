using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.Mathf;
using S = Sango.EditorTools.HanCityAtlas.Surface;

namespace Sango.EditorTools
{
    /// <summary>城池以正门朝 -Z 建模，写入网格时转到地图的 +X。尺寸与原来的 40 × 45 地块对齐。</summary>
    internal sealed partial class HanCityMesh
    {
        internal enum Style { Hebei = 1, Central, Liang, Jiangdong, Shu, Nanzhong, Capital }

        readonly List<Vector3> vertices = new List<Vector3>();
        readonly List<Vector2> uv = new List<Vector2>();
        readonly List<int> triangles = new List<int>();
        readonly Style style;
        readonly int size, damage;
        readonly S tile, earth;
        readonly float wall;
        bool Frontier => style == Style.Liang;
        bool South => style == Style.Nanzhong;
        bool River => style == Style.Jiangdong;
        bool Highland => style == Style.Shu;

        internal HanCityMesh(Style style, int size = 2, int damage = 0)
        {
            this.style = style;
            this.size = size;
            this.damage = damage;
            switch (style)
            {
                case Style.Hebei: tile = S.Steel; earth = S.Loess; wall = 5.1f; break;
                case Style.Liang: tile = S.Clay; earth = S.Ochre; wall = 5.45f; break;
                case Style.Jiangdong: tile = S.Jade; earth = S.Lime; wall = 3.8f; break;
                case Style.Shu: tile = S.Pine; earth = S.RedEarth; wall = 4.4f; break;
                case Style.Nanzhong: tile = S.Thatch; earth = S.RedEarth; wall = 3.6f; break;
                default: tile = S.Ink; earth = S.Loess; wall = 4.5f; break;
            }
        }

        // 沿城墙转向，以便在四面复用同一段墙、门及楼阁。
        int turn;
        int Vertex(Vector3 p, S s, float u, float v)
        {
            switch (turn & 3)
            {
                case 0: vertices.Add(new Vector3(-p.z,p.y,p.x)); break;
                case 1: vertices.Add(p); break;
                case 2: vertices.Add(new Vector3(p.z,p.y,-p.x)); break;
                default: vertices.Add(new Vector3(-p.x,p.y,-p.z)); break;
            }
            uv.Add(isFacility ? HanFacilityAtlas.UV(s,u,v) : HanCityAtlas.UV(s,u,v));
            return vertices.Count-1;
        }

        void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d, S s,
                  float inset=0, float topInset=0, float bottom=0, float top=1)
        {
            int i = Vertex(a,s,inset,bottom);
            Vertex(b,s,topInset,top);
            if (b != c)
            {
                Vertex(c,s,1-topInset,top);
                triangles.Add(i); triangles.Add(i+1); triangles.Add(i+2);
            }
            if (c == d) return;
            int j = Vertex(d,s,1-inset,bottom);
            triangles.Add(i); triangles.Add(j-1); triangles.Add(j);
        }

        // 四角从临街左下开始。上层收分形成夯土墙、台榭与庑殿顶。
        static Vector3 Corner(float x, float y, float z, float w, float d, int n)
        {
            n &= 3;
            return new Vector3(x+(n==0 || n==3 ? -w : w)*.5f, y, z+(n<2 ? -d : d)*.5f);
        }

        void Block(float x, float y, float z, float w, float h, float d,
                   S side, S? cap=null, float taper=0)
        {
            Vector3 Low(int i) => Corner(x,y,z,w,d,i);
            Vector3 High(int i) => Corner(x,y+h,z,w-taper,d-taper,i);
            for (int i=0; i<4; ++i)
                Face(Low(i),High(i),High(i+1),Low(i+1),side);
            if (cap.HasValue) Face(High(0),High(3),High(2),High(1),cap.Value);
        }

        // 檐口微举，转角处的椽与垂脊共用端点，庑殿顶的中段保持平直。
        void Eaves(Vector3 a, Vector3 b, Vector3 c, Vector3 d, S roof, float trim,
                   float t, float fascia, float lift)
        {
            var down = Vector3.down*fascia;
            var up = Vector3.up*lift;
            int cuts = lift>0 ? 3 : 1;
            for (int k=0; k<cuts; ++k)
            {
                float l = k==0 ? 0 : k==1 ? .21f : .79f;
                float r = k==cuts-1 ? 1 : k==0 ? .21f : .79f;
                Vector3 p = Vector3.Lerp(a,d,l), q = Vector3.Lerp(a,d,r);
                Vector3 left = k==0 ? p+up : p;
                Vector3 right = k==cuts-1 ? q+up : q;
                int start = Vertex(left,roof,l,0);
                Vertex(Vector3.Lerp(b,c,l),roof,Lerp(trim,1-trim,l),t);
                Vertex(Vector3.Lerp(b,c,r),roof,Lerp(trim,1-trim,r),t);
                Vertex(right,roof,r,0);
                triangles.Add(start); triangles.Add(start+1); triangles.Add(start+2);
                triangles.Add(start); triangles.Add(start+2); triangles.Add(start+3);
                Face(p+down,left,right,q+down,S.Eave);
            }
        }

        void Roof(float x, float y, float z, float w, float d, float rise, S surface,
                  bool ornate=false)
        {
            float ridge = Max(w*.32f, w-d*.68f);
            float fascia = ornate ? .33f : .23f;
            float lift = ornate ? .39f : w<6 && surface!=S.Thatch ? .14f : 0;
            Vector3 Point(int i, float t) =>
                Corner(x,y+rise*t*(.56f+.44f*t),z,Lerp(w,ridge,t),d*(1-t),i);
            int bands = ornate ? 3 : 2;
            for (int i=0; i<4; ++i)
            {
                Vector3 a = Point(i,0), b = Point(i+1,0);
                for (int j=0; j<bands; ++j)
                {
                    float t = (float)j/bands, next = (float)(j+1)/bands;
                    float trim = (i%2==0 ? 1-ridge/w : 1)*.5f;
                    Vector3 low = Point(i,t), high = Point(i,next);
                    if (j==0)
                        Eaves(a,high,Point(i+1,next),b,surface,trim*next,next,fascia,lift);
                    else
                        Face(low,high,Point(i+1,next),Point(i+1,t),surface,trim*t,trim*next,t,next);
                    if (ornate)
                    {
                        // 垂脊在两坡间有实际宽度，沿屋面的折线分段。
                        var offset = new Vector3(-Sign(a.z-z),0,Sign(a.x-x))*.123f;
                        if (j==0) low.y += lift;
                        var up = Vector3.up*.032f;
                        Face(low-offset+up,high-offset+up,high+offset+up,low+offset+up,S.Bronze);
                    }
                }
            }
            Vector3 under = Vector3.down*fascia;
            Face(Point(0,0)+under,Point(1,0)+under,Point(2,0)+under,Point(3,0)+under,S.Dark);
            float r = ornate ? .49f : .30f;
            Block(x,y+rise-.09f,z,ridge+r,r,r*1.6f,S.Ridge,ornate ? S.Bronze : S.Ridge);
            if (ornate)
                for (int i=-1; i<=1; i+=2)
                {
                    Block(x+i*ridge*.5f,y+rise+.27f,z,.45f,.58f,.57f,S.Timber,S.Bronze,-.16f);
                    Block(x+i*(ridge*.5f+.20f),y+rise+.74f,z,.62f,.28f,.61f,S.Bronze,S.Bronze,.14f);
                }
        }

        void Pavilion(float x, float y, float z, float w, float h, float d, float pitch,
                      S roof, S front, bool grand=false)
        {
            float body = grand ? .78f : .74f;
            Block(x,y,z,w*body,h,d*body,front);
            Block(x,y+h-.08f,z,w*.88f,.48f,d*.88f,S.Bracket,S.Dark,-.27f);
            if (grand)
            {
                // 朱柱突出墙面，沿面阔分间。
                int bays = w>10 ? 5 : 3;
                for (int i=0; i<=bays; ++i)
                    for (int j=-1; j<=1; j+=2)
                    {
                        float px = x+w*body*((float)i/bays-.5f);
                        Block(px,y,z+j*d*body*.5f,.33f,h,.33f,S.Red);
                        Block(px,y+h-.36f,z+j*d*.42f,.54f,.45f,.64f,S.Red,null,-.23f);
                    }
            }
            Roof(x,y+h+.62f,z,w,d,pitch,roof,grand);
        }

        void Curtain(float x, float z, float span)
        {
            // 对面各留一处缺口。重损时两翼也垮塌，门和四角旗台仍能辨识。
            if (damage > 0 && (turn % 2 == 0 && x < 0 ||
                damage == 2 && (turn == 0 || turn == 1 && x <= 0 || turn == 3 && x >= 0)))
            {
                Breach(x, z, span);
                return;
            }
            WallSection(x, z, span);
        }

        void WallSection(float x, float z, float span)
        {
            float baseH = Highland ? 2.1f : River ? 1.7f : .92f;
            Block(x,-.75f,z,span,baseH+.75f,3.38f,S.Rock,S.Granite,.21f);
            Block(x,baseH,z,span,wall-baseH,3.13f,earth,S.Walk,.6f);
            Block(x,wall-.21f,z,span,.33f,2.76f,South ? S.Timber : S.Granite,S.Walk);
            float outer = z-1.02f;
            if (South)
            {
                Block(x,wall+.11f,outer,span,1.29f,.48f,S.Pickets,S.Timber);
                return;
            }
            Block(x,wall+.11f,outer,span,.52f,.62f,earth,S.Walk);
            int n = Max(2,RoundToInt(span/(Frontier ? 2.65f : 2.12f)));
            for (int i=0; i<n; ++i)
            {
                float cx = x + span*((i+.5f)/n-.5f);
                Block(cx,wall+.62f,outer,span/n*.64f,.73f,.7f,earth,S.Walk,.075f);
            }
        }

        void Tower(float x, float z, bool corner)
        {
            float w = corner ? 5.35f : 4.66f;
            float y = corner ? 5.95f : wall+.76f;
            float h = Highland || River ? 1.76f : 1.08f;
            S foot = South ? S.Pickets : S.Rock;
            Block(x,-.78f,z,w,h+.78f,4.95f,foot,S.Granite,.18f);
            Block(x,h,z,w-.2f,y-h-.4f,4.73f,earth,S.Walk,.63f);
            Block(x,y-.41f,z,w-.32f,.41f,4.58f,South ? S.Timber : S.Granite,South ? S.Planks : S.Walk);

            // 空心垛圈围住露天台面，朝城内的一侧留出通道。角墩承接原来的旗杆。
            float dx = (w-1.24f)*.5f, dz = 1.83f;
            float parapet = Frontier ? .93f : .64f;
            float merlon = corner ? .94f : .75f;
            S facing = South ? S.Pickets : earth;
            S cap = South ? S.Timber : S.Walk;
            Block(x,y,z-dz,2*dx+.76f,parapet,.76f,facing,cap);
            Block(x,y+parapet,z-dz,1.12f,merlon,.81f,facing,cap,.09f);
            for (int i=-1; i<=1; i+=2)
            {
                float side = x+i*dx;
                Block(side,y,z+.38f,.76f,parapet,2*dz,facing,cap);
                Block(side,y+parapet,z,.81f,merlon,1.02f,facing,cap,.09f);
                for (int j=-1; j<=1; j+=2)
                    Block(side,y+parapet,z+j*dz,.9f,merlon+.12f,.9f,facing,cap,.09f);
            }
        }

        // 门洞内外共用同一条弧线。用平面坐标取样，门板与横箍不会随拱顶弯曲。
        void ArchFace(float z, float radius, float course, float spring, float rise, float cap, float edge)
        {
            const int segments = 12;
            const float sill = .34f, seam = .06f;
            Vector3 recess = Vector3.forward * .46f;

            Vector3 Arc(int i, float offset)
            {
                float angle = PI * (i / (float)segments - .5f);
                return new Vector3((radius+offset)*Sin(angle), spring+(rise+offset)*Cos(angle), z);
            }

            // 每段上下沿分别投到同一张贴图上。拱肩用整幅墙面，左右门扇各用一幅木纹。
            void Panel(Vector3 a, Vector3 b, Vector3 c, Vector3 d, S surface,
                       float left, float width, float bottom, float height)
            {
                int Add(Vector3 p) => Vertex(p, surface, (p.x-left)/width, (p.y-bottom)/height);
                int n = Add(a);
                Add(b); Add(c); Add(d);
                triangles.Add(n); triangles.Add(n+1); triangles.Add(n+2);
                triangles.Add(n); triangles.Add(n+2); triangles.Add(n+3);
            }

            float outer = radius + course;
            // 两侧墙面与拱肩连续取样，避免门洞两侧出现竖向拼缝。
            for (int side = -1; side <= 1; side += 2)
            {
                float left = side < 0 ? -edge : outer, right = side < 0 ? -outer : edge;
                Panel(new Vector3(left,1.1f,z), new Vector3(left,cap,z),
                      new Vector3(right,cap,z), new Vector3(right,1.1f,z),
                      earth, -edge, 2*edge, 1.1f, cap-1.1f);
                float x = side*radius;
                left = side < 0 ? -outer : radius;
                right = side < 0 ? -radius : outer;
                Face(new Vector3(left,1.1f,z), new Vector3(left,spring,z),
                     new Vector3(right,spring,z), new Vector3(right,1.1f,z), S.Granite,.43f,.43f);
                var foot = new Vector3(x,1.1f,z);
                var top = new Vector3(x,spring,z);
                if (side < 0) Face(foot,top,top+recess,foot+recess,S.Rock);
                else Face(foot+recess,top+recess,top,foot,S.Rock);
            }

            Vector3 innerA = Arc(0,0), outerA = Arc(0,course);
            for (int i = 1; i <= segments; i++)
            {
                Vector3 innerB = Arc(i,0), outerB = Arc(i,course);
                Panel(outerA, new Vector3(outerA.x,cap,z), new Vector3(outerB.x,cap,z), outerB,
                      earth, -edge, 2*edge, 1.1f, cap-1.1f);
                Face(innerA,outerA,outerB,innerB,S.Granite,.37f,.37f,.29f,.71f);
                Face(innerA,innerB,innerB+recess,innerA+recess,S.Rock);

                Vector3 a = innerA+recess, b = innerB+recess;
                if (i == segments/2) b.x = -seam;
                if (i == segments/2+1) a.x = seam;
                Panel(new Vector3(a.x,sill,a.z), a, b, new Vector3(b.x,sill,b.z),
                      S.Gate, i <= segments/2 ? -radius : seam, radius-seam, sill, spring+rise-sill);
                innerA = innerB;
                outerA = outerB;
            }
        }

        void Gate(float z, bool main)
        {
            const float radius = 3.24f, course = .48f, edge = 6.77f;
            float h = Max(wall+.98f,5.08f);
            float cap = h-.36f, crown = cap-course-.14f;
            float rise = Min(2.68f,(crown-.34f)*.58f), spring = crown-rise;
            Block(0,-.65f,z,2*radius,.99f,4.88f,S.Rock,S.Granite);
            // 门缝后留一层深色背板，斜看也不会透出城内的地面。
            Block(0,.34f,z,.62f,crown-.34f,3.72f,S.Dark);
            for (int i=-1; i<=1; i+=2)
            {
                Block(i*(edge+radius)*.5f,-.78f,z,edge-radius,1.88f,4.88f,S.Rock,S.Granite);
                float x = i*edge, near = z-i*2.36f, far = z+i*2.36f;
                Face(new Vector3(x,1.1f,near), new Vector3(x,cap,near),
                     new Vector3(x,cap,far), new Vector3(x,1.1f,far), earth);
            }
            ArchFace(z-2.36f,radius,course,spring,rise,cap,edge);
            turn += 2;
            ArchFace(-z-2.36f,radius,course,spring,rise,cap,edge);
            turn -= 2;
            Block(0,cap,z,2*edge,.4f,4.78f,S.Rock,S.Walk);

            if (damage == 2 && !main)
            {
                Wreck(0,h+.04f,z,8.4f,4.4f);
                return;
            }
            float width = main ? 9.6f : 8.4f;
            float height = main ? 1.82f : 1.53f;
            Pavilion(0,h+.04f,z+.18f,width,height,4.72f,main ? 1.86f : 1.58f,
                South ? S.Ink : tile,S.Loft,main);
        }

        void Perimeter()
        {
            // 地基向下延伸以贴合有起伏的地形。
            Block(0,-.8f,0,42.7f,1.1f,37.5f,S.Rock,S.Court);
            Block(0,.298f,0,6.38f,.026f,38.4f,S.Rock,S.Road);
            Block(0,.299f,0,39.7f,.019f,3.7f,S.Rock,S.Road);
            for (int i=0; i<4; ++i)
            {
                turn = i;
                if (i%2 == 0)
                {
                    Curtain(-12.15f,-17.32f,11.42f);
                    Curtain(12.15f,-17.32f,11.42f);
                    Gate(-17.32f,i==0);
                    Tower(-19.53f,-17.32f,true);
                    Tower(19.53f,-17.32f,true);
                }
                else
                {
                    if (size == 1) Curtain(0,-19.53f,31.6f);
                    else
                    {
                        Curtain(-9.12f,-19.53f,14.84f);
                        Curtain(9.12f,-19.53f,14.84f);
                        Tower(0,-19.53f,false);
                    }
                }
            }
            turn = 0;
        }

        void Ward(float x, float z, float w, float d, float h, S roof)
        {
            float foundation = River || South ? 1.22f : Highland ? 1.05f : .56f;
            Block(x,.3f,z,w-.73f,foundation-.28f,d-.67f,South ? S.Pickets : S.Rock,
                South || River ? S.Planks : S.Walk);
            if (damage > 0 && (turn == 0 && (x*z < 0 && Abs(z) > 9 || damage == 2 && (Abs(z)>9 || x<0))
                                || damage == 2 && turn == 1 && z < 0))
                Wreck(x,foundation,z,w,d);
            else
                Pavilion(x,foundation,z,w,h,d,South ? 2.24f : d*.32f,roof,S.House);
        }

        void Streets()
        {
            for (int sign=-1; sign<=1; sign+=2)
            {
                S secondary = South ? S.Thatch : Frontier ? S.Timber : S.Ink;
                Ward(9.9f*sign,12f,12.2f,5.05f,1.93f,secondary);
                Ward(10.3f*sign,-12.1f,12.1f,4.62f,2.04f,tile);
                if (River)
                {
                    // 沿街长廊与间隔的横向短进院落。
                    for (int row=-1; row<=1; ++row)
                        Ward(13.32f*sign,row*5.68f,7.6f,4.73f,2.11f,row==0 ? S.Ink : tile);
                }
                else if (Frontier)
                {
                    Block(13.43f*sign,.29f,2.95f,6.4f,3.3f,9.5f,S.Ochre,S.Walk,.7f);
                    Block(13.43f*sign,3.58f,4.4f,5.2f,1.69f,5.1f,S.Slits,S.Loess);
                    Ward(13.45f*sign,-5.42f,7,5.52f,2.12f,tile);
                }
                else
                {
                    // 纵向厢房，巴蜀以高台分层，南中以木栅和高脚仓房围合。
                    turn = 1;
                    Ward(2.4f,-13.46f*sign,11.85f,6.42f,Highland ? 3.35f : 2.28f,tile);
                    turn = 0;
                    Ward(12.62f*sign,-6.52f,8.06f,4.36f,1.96f,secondary);
                }
                if (!River && size == 2)
                    Pavilion(6.37f*sign,.32f,-6.47f,3.56f,1.95f,3.5f,1.12f,secondary,S.Loft);
            }
        }

        void Dais(float height)
        {
            Block(0,.3f,2,17.4f,height-.66f,12.75f,Highland ? S.Granite : earth,S.Walk,.86f);
            Block(0,height-.36f,2,17,.36f,12.27f,S.Granite,S.Walk);
            for (int i=-1; i<=1; i+=2)
            {
                Block(i*5.5f,height,-3.83f,5.78f,.68f,.46f,S.Rail,S.Red);
                Block(i*8.13f,height,2,.47f,.68f,11.3f,S.Rail,S.Red);
            }
            Vector3 a = new Vector3(-2.51f,.33f,-9.55f), b = new Vector3(-2.51f,height+.02f,-4.1f);
            Vector3 across = new Vector3(5.02f,0,0);
            Face(a,b,b+across,a+across,S.Stairs);
            var bottom = new Vector3(b.x,.3f,b.z);
            Face(a,bottom,b,b,S.Granite);
            Face(a+across,b+across,b+across,bottom+across,S.Granite);
        }

        void Citadel()
        {
            float y = Highland || Frontier ? 3.86f : River || South ? 1.75f : 2.6f;
            if (size == 3) y += 1.12f;
            Dais(y);
            if (Frontier)
            {
                Block(0,y,2,14.8f,3.45f,9.5f,S.Slits,S.Walk,1.48f);
                Block(0,y+3.43f,2,13.7f,.63f,8.46f,S.Bracket,S.Walk);
                Pavilion(0,y+4.05f,2,11.4f,2.46f,7.6f,2.25f,tile,S.Loft,true);
            }
            else if (South)
            {
                Block(0,y,2,12.48f,1.9f,7.67f,S.Pickets,S.Planks);
                Block(0,y+1.88f,2,15.55f,.9f,9.45f,S.Rail,S.Planks);
                Pavilion(0,y+2.77f,2,16.57f,2.7f,10.23f,5.1f,tile,S.House,true);
            }
            else if (Highland)
            {
                Block(0,y,2,10.6f,2.58f,8.52f,S.Hall,S.Timber);
                Block(0,y+2.56f,2,13.5f,.71f,10.63f,S.Rail,S.Planks);
                Pavilion(0,y+3.26f,2,13.8f,2.45f,9.82f,2.46f,tile,S.Loft,true);
                Pavilion(0,y+6.84f,2,9.5f,2.28f,7.2f,2.24f,S.Ink,S.Hall,true);
            }
            else
            {
                bool capital = style==Style.Capital;
                bool north = style==Style.Hebei;
                float span = capital ? 18.8f : River ? 17.65f : 16.65f;
                Pavilion(0,y,2,span,3.12f,10.84f,2.74f,tile,S.Hall,true);
                float upper = River ? 14.35f : north ? 10.7f : 12.92f;
                Pavilion(0,y+4.22f,2,upper,north ? 3.06f : 2.31f,8.2f,
                    River ? 2.11f : 2.83f,tile,north ? S.Loft : S.Hall,true);
                if (capital && size != 3)
                    Pavilion(0,y+7.8f,2,9.12f,2.08f,6.08f,2.13f,S.Steel,S.Loft,true);
            }
            if (size == 3)
            {
                float deck = y + (Highland ? 10.43f : South ? 8.02f : Frontier ? 7.76f : 7.85f);
                Block(0,deck-.37f,2,10.3f,.69f,7.1f,S.Rail,S.Planks);
                Pavilion(0,deck+.3f,2,10.82f,style == Style.Capital ? 3.2f : 2.43f,7.02f,
                    South ? 3.37f : 2.52f,style == Style.Capital ? S.Steel : tile,S.Loft,true);
            }
        }

        internal void Build(Mesh mesh)
        {
            Perimeter();
            if (size == 1) CountyYard();
            else
            {
                Streets();
                Citadel();
                if (size == 3) UpperWard();
            }
            WriteMesh(mesh);
        }

        void WriteMesh(Mesh mesh)
        {
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetUVs(0,uv);
            mesh.SetTriangles(triangles,0);
            mesh.RecalculateNormals();
        }
    }
}
