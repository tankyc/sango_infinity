using UnityEngine;
using static UnityEngine.Mathf;

namespace Sango.EditorTools
{
    // 在编辑器中绘制四季林木图集。每个树种固定种子，四季共用枝干、树冠位置与轮廓。
    internal sealed class WoodlandAtlas
    {
        internal enum Kind { Pine, Fir, Oak, Maple, Bamboo, Willow, Fan, Banana,
                             Brush, Shrub, Reed, Elm, PineTop, OakTop, MapleTop, BrushTop }
        const int Cell = 128, Side = 4 * Cell, Pad = 5;
        readonly Color32[] pixels = new Color32[Side * Side];
        readonly int season;
        System.Random random;
        int ox, oy;
        Color leaf;
        static readonly Color Bark = Rgb(0x493829);
        static readonly int[,] Palette = {
            {0x385644,0x30513e,0x56563a,0x475752}, // 松针
            {0x3e5d50,0x395548,0x545e48,0x4b5c5c},
            {0x637846,0x476438,0x966939,0x706651}, // 栎、榆
            {0x778349,0x526c3c,0xac4626,0x795c47}, // 枫
            {0x708348,0x506d42,0x89804a,0x68745b}, // 竹
            {0x869349,0x617a3c,0xb08b44,0x887859}, // 柳
            {0x4d713b,0x3d693b,0x686d36,0x51604d},
            {0x678142,0x4a7338,0x87803a,0x656c47},
            {0x536a3e,0x435f3d,0x93603a,0x737064},
            {0x758347,0x5a743e,0xad7840,0x756953},
            {0x8c8b55,0x73783c,0xac8b54,0x978364},
            {0x586f44,0x435d40,0xb48a3e,0x796c59}
        };

        WoodlandAtlas(int season) { this.season = season; }
        static Color Rgb(int c) => new Color32((byte)(c >> 16),(byte)(c >> 8),(byte)c,255);
        float Range(float a, float b) => Lerp(a,b,(float)random.NextDouble());
        static Vector2 Point(float x, float y) => new Vector2(x,y);

        // 每个图块内缩一个像素，外缘的透明留白交给导入器扩色。
        internal static Vector2 UV(Kind kind, float u, float v)
        {
            int id = (int)kind;
            return new Vector2((id%4*Cell+1+126*u)/Side, (id/4*Cell+1+126*v)/Side);
        }

        void Dot(Vector2 p, float w, float h, Color tint)
        {
            int left = Max(Pad,FloorToInt(p.x-w)), right = Min(Cell-1-Pad,CeilToInt(p.x+w));
            int bottom = Max(Pad,FloorToInt(p.y-h)), top = Min(Cell-1-Pad,CeilToInt(p.y+h));
            for (int y=bottom; y<=top; ++y)
            for (int x=left; x<=right; ++x)
            {
                float a=(x-p.x)/w, b=(y-p.y)/h;
                if (a*a+b*b > 1) continue;
                Color c = tint * (.94f + .14f*b - .07f*a);
                c.a = 1;
                pixels[ox+x+(oy+y)*Side] = c;
            }
        }

        void Stroke(Vector2 a, Vector2 b, float start, float end, Color c)
        {
            int n = Max(1,CeilToInt((a-b).magnitude));
            for (int i=0; i<=n; i++)
            {
                float t = (float)i/n, r = Lerp(start,end,t);
                Dot(Vector2.Lerp(a,b,t),r,r,c);
            }
        }

        // 用深色叶团打底，前景小簇上缘加受光的笔触。
        void Leaves(Vector2 p, float w, float h, float value)
        {
            Color tint = leaf*value;
            Dot(p,w*.83f,h*.79f,tint*.65f);
            for (int i=0; i<36; i++)
            {
                float a=Range(0,PI*2), r=Sqrt(Range(0,1)), u=r*Cos(a), v=r*Sin(a);
                var q = p+Point(u*w,v*h);
                float size = Range(.12f,.33f);
                float light = .92f+.21f*v-.13f*u+Range(-.17f,.19f);
                Color c = tint * light;
                if (season==3 && v>.49f)
                    c = Color.Lerp(c,Rgb(0xbec4be),.53f);
                Dot(q,Max(1,w*size),Max(1,h*size),c);
                Dot(q+Point(-1,h*size*.65f),Max(1,w*size*.52f),1,c*1.23f);
            }
        }

        void Conifer(bool slim)
        {
            Stroke(Point(64,3),Point(64,115),3,1,Bark);
            for (int row=0; row<9; row++)
            {
                float y = 33+row*9.6f;
                float span = (slim?39:46)*(1-row*.105f);
                for (int side=-1;side<=1;side+=2)
                {
                    var p=Point(64,y+Range(-2,2));
                    var tip=p+Point(side*span*Range(.72f,1.06f),-span*.26f);
                    Stroke(p,tip,1.6f,.75f,Bark);
                    for (int j=0;j<4;j++)
                    {
                        var q=Vector2.Lerp(tip,p,j*.25f);
                        Leaves(q,4+span*.15f,3+span*.09f,.73f+.045f*row+Range(-.11f,.11f));
                    }
                }
                Leaves(Point(64,y+3),6+span*.25f,6,.84f+row*.041f);
            }
        }

        void Broadleaf(bool weeping)
        {
            var fork = Point(62,53);
            Stroke(Point(64,4),fork,4.3f,2.7f,Bark);
            for (int i=0;i<10;i++)
            {
                float x=Range(-42,42);
                var tip=Point(64+x,Range(76,103)-Abs(x)*.38f);
                Stroke(fork+Point(0,Range(-18,0)),tip,2.4f,.8f,Bark);
                Stroke(tip,tip+Point(Range(-12,12),14),1,.65f,Bark);
            }
            for (int row=0;row<4;row++)
            {
                int n=6-row;
                for (int i=0;i<n;i++)
                {
                    float x=(i-(n-1)*.5f)*15+Range(-4,4);
                    var p=Point(64+x,(weeping?68:58)+row*(weeping?11:15)+Range(-5,4));
                    Leaves(p,Range(11,16),Range(10,15),.74f+row*.14f+Range(-.12f,.12f));
                    if (!weeping) continue;
                    for(int j=0;j<6;j++)
                    {
                        var a=p+Point(Range(-11,11),0);
                        float len=Range(26,52);
                        for(int k=0;k<13;k++)
                        {
                            float t=k/12f;
                            Dot(a+Point(3*Sin(3*t)+Range(-1,1),-len*t),1.8f-t,3,
                                leaf*(1.18f-t*.4f+Range(-.18f,.16f)));
                        }
                    }
                }
            }
        }

        void Bamboo(bool grass)
        {
            for(int stalk=0;stalk<(grass?24:7);stalk++)
            {
                var root=Point(64+Range(-20,20),5);
                var top=Point(64+Range(-38,38),Range(63,116));
                Stroke(root,top,grass?1.9f:1.6f,.75f,leaf*.74f);
                if (grass)
                {
                    Stroke(Vector2.Lerp(root,top,.75f),top,2,.66f,leaf*1.34f);
                    continue;
                }
                for (int j=2;j<=8;j++)
                {
                    var p=Vector2.Lerp(root,top,j/8f);
                    Dot(p,2.2f,1,leaf*.5f);
                    for(int k=0;k<12;k++)
                    {
                        var tip=p+Point(Range(-22,22),Range(-9,10));
                        Stroke(p,tip,1.95f,.52f,leaf*Range(.56f,1.27f));
                    }
                }
            }
        }

        void Palm(bool banana)
        {
            var heart=Point(64,banana?46:74);
            Stroke(Point(59,4),heart,4,2.8f,Bark);
            for(int i=0;i<15;i++)
            {
                float length=Range(36,54), rise=Range(22,48);
                for(int k=0;k<=25;k++)
                {
                    float t=k/25f;
                    var p=heart+Point((i%2==0?-1:1)*length*t*(1-i*.046f),
                        rise*Sin(t*1.95f)-t*t*(banana?47:60)+i*t*2.6f);
                    float w=Sin(PI*t)*10;
                    Stroke(p,p+Point((i%2==0?-1:1)*w*.45f,-w),banana?2.5f:1.15f,.65f,
                        leaf*(.57f+i*.045f+Range(-.15f,.16f)));
                    Dot(p,1,1,leaf*1.32f);
                }
            }
        }

        void Paint(Kind kind)
        {
            int id=(int)kind;
            ox=id%4*Cell; oy=id/4*Cell;
            random=new System.Random(733+id*91);
            int group=id>=12 ? new[]{0,2,3,8}[id-12] : id;
            leaf=Rgb(Palette[group,season]);
            switch(kind)
            {
                case Kind.Pine: case Kind.Fir: Conifer(kind==Kind.Fir); break;
                case Kind.Oak: case Kind.Elm: case Kind.Willow: case Kind.Maple:
                    Broadleaf(kind==Kind.Willow); break;
                case Kind.Bamboo: case Kind.Reed: Bamboo(kind==Kind.Reed); break;
                case Kind.Fan: case Kind.Banana: Palm(kind==Kind.Banana); break;
                default:
                    for(int i=0;i<23;i++)
                    {
                        float r=44*Sqrt(1-i/23f), a=i*2.4f;
                        Leaves(Point(64+Cos(a)*r,64+Sin(a)*r*.93f),Range(10,17),Range(10,16),.73f+i*.019f);
                    }
                    break;
            }
        }

        internal static byte[] Bake(int season)
        {
            var atlas = new WoodlandAtlas(season);
            foreach (Kind k in System.Enum.GetValues(typeof(Kind))) atlas.Paint(k);
            var image=new Texture2D(Side,Side,TextureFormat.RGBA32,false);
            image.SetPixels32(atlas.pixels);
            var result=image.EncodeToPNG();
            UnityEngine.Object.DestroyImmediate(image);
            return result;
        }
    }
}
