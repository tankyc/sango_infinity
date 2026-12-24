using UnityEngine;
using static UnityEngine.Mathf;

namespace Sango.EditorTools
{
    // 只在编辑器烘焙。每格四边留出同色扩边，避免斜视和缩小后相邻色块渗入。
    internal static class HanCityAtlas
    {
        internal enum Surface
        {
            Ink, Steel, Clay, Jade, Pine, Thatch, Eave, Ridge,
            Loess, Ochre, Lime, RedEarth, Rock, Granite, Walk, Court,
            Red, Timber, Bronze, Dark, Plaster, Rail, Bracket, Gate,
            Hall, Loft, House, Slits, Planks, Stairs, Pickets, Road,
            // 32–75 为独立的设施图集编号。城内景物复用横向构件纹样两侧的空白带。
            Elm=76, Willow, Pond, Loam, Canvas, Awning
        }

        const int Tile = 256, Pad = 14, Columns = 8, Rows = 4;

        const int Band=76;
        static readonly Surface[] BandTiles = { Surface.Eave, Surface.Ridge, Surface.Rail };

        // 横向构件按实际长宽比取样。若给矮墙/窗格套满正方形 UV，远景会过早切到低分辨率 mip。
        static float Aspect(Surface s)
        {
            switch (s)
            {
                case Surface.Rail: case Surface.Ridge: case Surface.Bracket: case Surface.Eave: return .16f;
                case Surface.Hall: case Surface.House: case Surface.Loft: case Surface.Rock: return .28f;
                case Surface.Slits: case Surface.Pickets: return .36f;
                case Surface.Gate: case Surface.Court: case Surface.Road: case Surface.Stairs: return 1;
                default: return .52f;
            }
        }

        internal static Vector2 UV(Surface surface, float u, float v)
        {
            if (surface>=Surface.Elm)
            {
                int slot=(int)surface-(int)Surface.Elm;
                int cell=(int)BandTiles[slot/2];
                float x=cell%Columns*Tile+Lerp(Pad+.5f,Tile-Pad-.5f,u);
                float y=cell/Columns*Tile+slot%2*(Tile-Band)+Lerp(Pad+.5f,Band-Pad-.5f,v);
                return new Vector2(x/(Columns*Tile),y/(Rows*Tile));
            }
            float edge = (Pad + .5f) / Tile;
            v = .5f + (v-.5f)*Aspect(surface);
            return new Vector2(((int)surface % Columns + Lerp(edge, 1-edge, u)) / Columns,
                               ((int)surface / Columns + Lerp(edge, 1-edge, v)) / Rows);
        }

        static Color Pigment(int rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
        static float Fract(float x) => x - Floor(x);
        static float Joint(float x) => Abs(Fract(x + .5f) - .5f);
        static float Noise(float u, float v) => PerlinNoise(19.2f + u, 5.4f + v) - .5f;

        // 地图日照会显著提亮朝上的瓦面和铺地。以灰瓦、土色为主，脊饰保留旧铜色。
        static readonly Color[] Tiles = {
            Pigment(0x303940), Pigment(0x3b4a55), Pigment(0x67483b),
            Pigment(0x304a49), Pigment(0x2f413a), Pigment(0x846b47)
        };
        static readonly Color[] Earth = {
            Pigment(0xad956f), Pigment(0xbf915a), Pigment(0xa6a28f), Pigment(0x986c51)
        };

        internal static Color Roof(Color pigment, float u, float v, bool thatch=false)
        {
            float groove = Fract(u * 20);
            float rib = SmoothStep(0, 1, 1 - Abs(groove-.34f)*4);
            float row = Fract(v*10 + .12f*Noise(24*u, 4*v));
            float tint = 1 + Noise(Floor(u*20), Floor(v*10))*.31f;
            float light = .73f + .36f*Sin(PI*v) + rib*.53f - .35f*Exp(-75*Pow(groove-.59f,2));
            if (row < .09f) light *= .68f;
            if (row > .92f) light += .13f;
            if (v < .065f)
            {
                float d = Vector2.Distance(new Vector2(groove, v*14), new Vector2(.48f,.47f));
                light = d < .14f || Abs(d-.36f)<.053f ? 1.65f : .7f;
            }
            if (thatch)
                light = .95f + .8f*Noise(u*85,v*3) + .11f*Cos(37*v) + .16f*Sin(u*472);
            // 屋面留出成片的风化色差，缩到战略地图时仍能看到明暗起伏。
            float dust = SmoothStep(0,1,Noise(u*5,v*4)+.35f*Noise(u*14,v*12)+.27f);
            Color clay = Color.Lerp(pigment,Pigment(0x756e5b),dust*.35f);
            return clay * (tint * light * (1-.31f*Pow(v,5)));
        }

        static Color Wall(Surface s, float u, float v)
        {
            // 版筑层线、夯窝和雨蚀。墙脚压暗，墙头与女墙下缘留一道阴影。
            float strata = v*11 + .18f*Noise(u*5, v*3) + .13f*Noise(u*30, v*12);
            float stain = Noise(u*16,v*2) + Noise(u*71,v*3)*.5f;
            float tone = .56f + .45f*SmoothStep(0,1,v*1.8f) + .22f*stain;
            tone += .18f*Noise(u*7, Floor(strata)) + .13f*Noise(u*80, v*30);
            if (Fract(strata)<.12f) tone -= .14f;
            if (Joint(u*7+.5f)<.048f && Joint(v*3+.42f)<.033f) tone *= .53f;
            float damp = Clamp01(.67f-1.5f*v+stain*.46f);
            Color earth = Color.Lerp(Earth[s-Surface.Loess],Pigment(0x5a5850),damp);
            return earth * (tone * (1-.40f*Pow(v,8)) * (1-.16f*Pow(Abs(2*u-1),7)));
        }

        static Color Stone(Surface s, float u, float v)
        {
            if (s == Surface.Court)
            {
                // 一张贴图横跨整城。小块旧砖半埋在夯土中，留出墙根的阴影。
                float rows=v*39+.17f*Noise(u*19,v*17);
                float bricks=u*26+.5f*Floor(rows)+.12f*Noise(u*21,v*14);
                float wear=SmoothStep(0,1,.38f+1.62f*Noise(u*6,v*7));
                float value=.94f+.37f*Noise(u*7,v*9)+.31f*Noise(u*38,v*35)+.18f*Noise(u*130,v*118);
                if (Joint(rows)<.08f || Joint(bricks)<.045f) value*=1-.27f*wear;
                else value+=wear*.27f*Noise(Floor(bricks),Floor(rows));
                float edge=Min(Min(u,1-u),Min(v,1-v));
                value*=.5f+.5f*SmoothStep(0,1,edge*5);
                return Color.Lerp(Pigment(0x776751),Pigment(0x6e675b),wear)*value;
            }
            bool paving = s == Surface.Walk || s == Surface.Road;
            float y = v * (paving ? 10 : 4) + .09f*Noise(u*14, v*11);
            float x = u * (paving ? 6 : 8) + Floor(y)*.5f + .14f*Noise(u*9,v*4);
            float light = .96f + .32f*Noise(Floor(x),Floor(y)) + .26f*Noise(u*15,v*18);
            if (Joint(y)<.057f || Joint(x)<.034f) light *= .58f;
            else if (Fract(y)>.90f || Fract(x)<.05f) light += .12f;
            if (s == Surface.Road) return Pigment(Abs(u-.5f)>.45f ? 0x554e43 : 0x92836b)*light;
            if (!paving) light *= .49f + .60f*v;
            return Pigment(s==Surface.Rock ? 0x605c53 : s==Surface.Granite ? 0x7e8079 : 0x8d8574)*light;
        }

        // 每扇城门五块厚板。板缝与铁箍保留足够的宽度，缩到地图尺度仍能辨认。
        static Color GateTimber(float u, float v)
        {
            float board = Floor(5*u);
            float x = Fract(5*u);
            float seam = Min(x,1-x);
            float band = Abs(Abs(v-.5f)-.277f);
            float light = 1 - .54f*Pow(v,6) - .38f*Pow(1-v,5);
            if (band < .034f)
            {
                // 素铁横箍，受光上沿和下缘投影。
                float bevel = band>.026f ? (v>.5f)==(Abs(v-.5f)>.277f) ? 1.65f : .5f : 1;
                return Pigment(0x292625)*(light*bevel*(1+.19f*Noise(32*u,6*v)));
            }

            float dx = x-.48f-.4f*Noise(board*3,17);
            float dy = (v-.49f-.68f*Noise(board,9))*8;
            float knot = Sqrt(dx*dx+dy*dy);
            float fiber = x+.068f*Noise(u*17,v*4)+.19f*Exp(-3*knot);
            float tone = .98f+.49f*Noise(board*7,5)+.33f*Noise(14*fiber,3*v+board);
            tone += .15f*Sin(fiber*64+3*Noise(u*17,v*9));
            tone -= .52f*Exp(-knot*12);
            if (seam<.047f) tone *= .32f;
            else if (x<.1f) tone += .26f;
            if (band<.052f) tone *= .65f;
            return Pigment(0x674530)*(tone*light);
        }

        static Color Woodwork(Surface s, float u, float v)
        {
            Color red = Pigment(0x853c2b), gold = Pigment(0x977345), shade = Pigment(0x272322);
            Color wood = Pigment(0x5f4331), ivory = Pigment(0xb9ad91);
            float grain = 1 + .2f*Noise(u*65,v*4) + .14f*Noise(u*130,v*8);
            float x = Fract(u*6);
            switch (s)
            {
                case Surface.Red: return red*grain;
                case Surface.Timber: return wood*grain;
                case Surface.Bronze: return gold*(.8f+.21f*v);
                case Surface.Dark: return shade;
                case Surface.Plaster: return ivory*(1-.26f*Pow(v,3));
                case Surface.Planks:
                    // 桥板表面日晒褪色，板缝与两端受潮发暗。
                    float board = Floor(u*10);
                    float wear = .93f + .31f*Noise(board*3,7) + .32f*Noise(u*13,v*4);
                    float wet = .19f*Pow(Abs(v*2-1),3);
                    return Pigment(0x67513c)*(grain*(wear-wet)*(Joint(u*10)<.05f ? .50f : 1));
                case Surface.Stairs: return Pigment(0x837c6e)*(.66f+.44f*Fract(v*9));
                case Surface.Eave:
                    if (v>.87f || Abs(v-.28f)<.055f) return gold;
                    if (v<.24f) return shade;
                    return (Joint(u*19)<.26f ? red : wood)*grain;
                case Surface.Ridge:
                    if (v>.75f || v<.11f) return shade;
                    return (Abs(Abs(x-.5f)*1.23f-Abs(v-.43f))<.08f ? gold : wood);
                case Surface.Rail:
                    if (v>.83f || v<.13f) return gold;
                    if (Abs(v-.67f)<.09f || Joint(u*10)<.1f) return red;
                    return shade;
                case Surface.Bracket:
                    if (v>.88f || v<.1f) return red;
                    if (Abs(x-.5f)<Floor(v*4)*.105f+.09f)
                        return Fract(v*4)<.24f ? gold : red;
                    return shade;
                case Surface.Pickets:
                    if (Abs(v-.28f)<.08f || Abs(v-.78f)<.07f) return shade;
                    return wood*(grain*(.66f+.78f*Sin(PI*Fract(u*15))));
                case Surface.Slits:
                    return Joint(u*4+.5f)<.067f && Abs(v-.51f)<.27f ? shade : Pigment(0x99805f)*grain;
            }
            // 阁楼的柱网、栏杆、窗棂及檐下阴影都合在一个面片上。
            float bay = Fract(u*(s==Surface.House ? 3 : 5));
            float post = Min(bay, 1-bay);
            Color paint = s==Surface.House ? wood : red;
            if (post<.075f) return (v<.1f || v>.87f ? gold : paint)*grain;
            if (v<.12f || v>.86f || Abs(v-.31f)<.034f) return paint*.76f;
            if (v<.29f) return s==Surface.Loft ? wood : ivory*.78f;
            if (s==Surface.Loft) return shade;
            if (post<.18f || v>.77f || v<.39f) return ivory*.94f;
            if (Joint(bay*7)<.089f || Joint(v*6)<.072f) return s==Surface.Hall ? gold : wood;
            return shade;
        }

        static Color BandColor(Surface surface,float u,float v)
        {
            float tint=1+.29f*Noise(u*18,v*5)+.22f*Noise(u*52,v*16);
            if(surface==Surface.Canvas || surface==Surface.Awning)
            {
                bool market=surface==Surface.Awning;
                float seam=Joint(u*(market ? 5 : 3));
                float edge=Min(v,1-v);
                Color cloth=Pigment(market ? 0xbcb29a : 0x987449);
                if(edge<.053f || Abs(edge-.105f)<.012f) cloth=Pigment(market ? 0x923c28 : 0x583728);
                return cloth*tint*(.84f+.16f*Sin(PI*v))*(seam<.032f ? .66f : 1);
            }
            if(surface==Surface.Pond)
                return Pigment(0x3d6159)*(tint+.075f*Sin(44*v+3*Sin(18*u)));
            if(surface==Surface.Loam)
                return Pigment(0x736345)*(tint+.12f*Noise(u*116,v*25));
            return Pigment(surface==Surface.Elm?0x395335:0x596c38)*tint*(.65f+.48f*v);
        }

        internal static byte[] Bake()
        {
            int width = Columns*Tile, height = Rows*Tile;
            var pixels = new Color32[width*height];
            for (int y=0; y<height; ++y)
            for (int x=0; x<width; ++x)
            {
                var id = (Surface)(x/Tile + y/Tile*Columns);
                float u = Clamp01((x%Tile-Pad)/(float)(Tile-2*Pad-1));
                float v = Clamp01((y%Tile-Pad)/(float)(Tile-2*Pad-1));
                v = Clamp01(.5f+(v-.5f)/Aspect(id));
                Color c;
                int row=y%Tile;
                int band=(row<Band || row>=Tile-Band) ? System.Array.IndexOf(BandTiles,id) : -1;
                if (band>=0)
                {
                    int half=row>=Tile-Band ? 1 : 0;
                    v=Clamp01((row-half*(Tile-Band)-Pad)/(float)(Band-2*Pad-1));
                    c=BandColor(Surface.Elm+band*2+half,u,v);
                }
                else if (id <= Surface.Thatch) c = Roof(Tiles[(int)id],u,v,id==Surface.Thatch);
                else if (id >= Surface.Loess && id <= Surface.RedEarth) c = Wall(id,u,v);
                else if ((id >= Surface.Rock && id <= Surface.Court) || id==Surface.Road) c = Stone(id,u,v);
                else if (id==Surface.Gate) c = GateTimber(u,v);
                else c = Woodwork(id,u,v);
                if (id==Surface.Hall || id==Surface.Loft || id==Surface.House)
                    c *= 1 - .58f*Pow(v,3) - .16f*Pow(Abs(2*u-1),4);
                c *= 1 + .26f*Noise(u*123,v*121) + .24f*Noise(u*4,v*5) + .13f*Noise(u*12,v*16);
                c.a = 1;
                pixels[x+y*width] = c;
            }
            var atlas = new Texture2D(width,height,TextureFormat.RGB24,false);
            atlas.SetPixels32(pixels);
            byte[] png = atlas.EncodeToPNG();
            UnityEngine.Object.DestroyImmediate(atlas);
            return png;
        }
    }
}
