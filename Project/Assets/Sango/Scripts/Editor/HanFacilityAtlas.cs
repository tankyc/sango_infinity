using System.IO;
using UnityEngine;
using static UnityEngine.Mathf;

namespace Sango.EditorTools
{
    // 8 × 8 图集。前四行沿用汉末城池的墙、瓦、门和梁柱，后四行给作物、棚布和器物。
    internal static class HanFacilityAtlas
    {
        const int Cell = 256, Size = Cell * 8, Pad = 14;
        // 这些材质的 UV 本来只使用约半格高度。上下各放一块，保留四周扩边和单张 2K 图集。
        const int Split = 52, Extra = 64, Half = Cell/2;

        internal static Vector2 UV(HanCityAtlas.Surface surface, float u, float v)
        {
            int id=(int)surface;
            if (id<Split)
            {
                Vector2 p=HanCityAtlas.UV(surface,u,v);
                return new Vector2(p.x,p.y*.5f);
            }
            int cell=id<Extra ? id : Split+id-Extra;
            float x=cell%8*Cell+Lerp(Pad+.5f,Cell-Pad-.5f,u);
            float y=cell/8*Cell+(id<Extra?0:Half)+Lerp(Pad+.5f,Half-Pad-.5f,v);
            return new Vector2(x/Size,y/Size);
        }

        // 沿用城池瓦垄、瓦当与风化纹理，只换底色。依次为市楼、外交府、船坞、计略府、马厩、工房和冶炉。
        static readonly int[] RoofColors={0x687075,0x926d32,0x284c62,0x49384c,0x35553e,0x7d502d,0x353237};
        static Color Dye(int c) => new Color32((byte)(c >> 16), (byte)(c >> 8), (byte)c, 255);
        static float Noise(float x, float y) => PerlinNoise(x+12.71f,y+8.14f)-.5f;
        static float Repeat(float x) => x - Floor(x);
        static float Joint(float x) => Abs(Repeat(x+.5f)-.5f);

        static Color Paint(int id, float u, float v)
        {
            float x = 2*u-1, y = 2*v-1;
            float radius = Sqrt(x*x+y*y);
            float angle = Atan2(y,x);
            Color flax = Dye(0xcbb389), iron = Dye(0x302b2b), brass = Dye(0xbd893b);
            float grain = 1+.27f*Noise(u*43,v*41)+.21f*Noise(u*5,v*6);
            if (id <= 36)
            {
                // 棚布保留窄镶边和帛缝。远景主要依靠整块明暗和色相区分市肆。
                Color cloth = Dye(id==32 ? 0xa33121 : id==33 ? 0x295f76 : id==34 ? 0xa38559 :
                                  id==35 ? 0x242433 : 0x99552e);
                if (v<.035f || v>.965f) cloth=iron;
                else if (Abs(v-.095f)<.026f || Abs(v-.905f)<.026f) cloth=flax;
                else if ((id==32 || id==33) && Joint(u*6)<.075f) cloth=Color.Lerp(cloth,flax,.72f);
                return cloth * grain * (.89f+.10f*Sin(u*12*PI)-.19f*Pow(Abs(x),4));
            }
            if (id == 37 || id == 38 || id == 75)
            {
                // 谷穗、田沟及小畦之间的暗部。分垄纹理在远景 mip 中仍有明暗。
                float row = u*7+.09f*Noise(9*u,5*v);
                float furrow = Joint(row);
                Color crop = Dye(id==37 ? 0x9f8732 : id==38 ? 0x647e36 : 0x8f8e39);
                float clump = Noise(35*u,21*v);
                float seeds = Noise(86*u,53*v);
                float edge = Clamp01(Min(1-Abs(x),1-Abs(y))*12);
                return Color.Lerp(Dye(id==37 ? 0x715825 : 0x3e572b),crop*(.85f+.41f*clump+.53f*seeds+furrow*.59f),
                    edge*SmoothStep(0,1,furrow*6.7f)) * grain;
            }
            if (id == 39)
                return Dye(0x675139)*(grain+.4f*Noise(13*u,13*v)+.11f*Sin(u*60));
            if (id == 40)
            {
                float ring = Max(Abs(x),Abs(y));
                float flame = (.95f-ring+.21f*Noise(u*9,v*6));
                return Color.Lerp(Dye(0x45251e),Color.Lerp(Dye(0xc9491d),Dye(0xffca57),
                    SmoothStep(0,1,flame)),Clamp01(flame*3))*grain;
            }
            if (id == 41 || id == 42 || id == 43)
            {
                // 皮鼓、铜钱模、练兵箭靶。
                if (radius>.87f) return (radius>.93f ? iron : brass)*grain;
                if (id==42) return (Max(Abs(x),Abs(y))<.28f ? iron : brass)*grain;
                if (id==43) return (radius<.18f || Abs(radius-.58f)<.075f ? Dye(0xa4392a) : flax)*grain;
                if (Abs(radius-.75f)<.038f || radius<.10f) return Dye(0x773421);
                return flax*grain*(1-.27f*radius);
            }
            if (id == 44 || id == 45)
            {
                Color lacquer = Dye(id==44 ? 0x922b1e : 0x305650);
                if (Abs(y)>.91f || Abs(x)>.89f) return iron;
                if (Abs(Abs(y)-.76f)<.048f || Abs(Abs(x)-.76f)<.048f) return brass;
                float diamond = Abs(x)+Abs(y);
                if (Abs(diamond-.48f)<.065f || diamond<.19f) return flax*grain;
                return lacquer*grain;
            }
            if (id == 46) return Dye(0x66462d)*(grain+.25f*Noise(55*u,7*v));
            if (id == 47) return Dye(0x40767d)*(grain+.08f*Sin(62*v+4*Sin(14*u)));
            if (id == 48) return (Joint(u*6)<.08f ? iron : Dye(0x966531)) * grain;
            if (id == 49) return (Joint(angle*1.91f)<.08f ? brass : Dye(0x932e23))*grain;
            if (id == 50) return Dye(0x987538)*(grain+.15f*Sin(148*u+4*Noise(u,12*v)));
            if (id == 51) return Dye(0x403425)*grain;
            if (id == 52) return Dye(0x466230)*(grain+.34f*Noise(17*u,16*v));
            if (id == 53) return Dye(0xb3b5a0)*(grain+.13f*Sin(58*v+13*u));
            if (id == 54) return Dye(0x733825)*(grain+.13f*Sin(34*u));
            if (id == 55) return Dye(0x907042)*(grain+.34f*Noise(14*u,29*v)+.22f*Sin(81*v+3*Sin(u*7)));
            if (id == 56) return Dye(0x77311e)*(grain+.24f*Sin(12*u*PI))*(1-.32f*Abs(y));
            if (id == 57)
            {
                float pattern=Cos(8*angle+4*radius);
                if(Abs(radius-.81f)<.035f || (radius<.72f && pattern>0 && radius>.21f)) return brass*grain;
                return Dye(0x54201c)*grain;
            }
            if (id == 58) return Dye(0x435734)*(grain+.58f*Noise(6*u,9*v)+.37f*Noise(45*u,37*v));
            if (id == 59) return Dye(0x938268)*(grain+.22f*Noise(51*u,13*v)+.17f*Sin(u*96));
            if (id == 60) return Dye(0x734e36)*(grain+.18f*Sin(36*u+Noise(9*u,7*v)*2));
            if (id == 61) return (Joint(u*7)<.055f || Joint(v*5)<.075f ? iron : Dye(0x8c7049))*grain;
            if (id == 62) return (Abs(y)>.84f ? flax : Dye(0x256b84))*grain;
            if (id == 63) return Dye(0x433d37)*(grain+.61f*Noise(6*u,7*v)+.56f*Noise(43*u,31*v));
            if (id == 64 || id == 65)
                return Dye(id==64 ? 0xa09f96 : 0x17191e)*(.55f+.45f*grain+.1f*Noise(6*u,7*v));
            if (id == 66)
            {
                // 白麻布的暗折、细缝与朱边随棚架弧度起伏，大面积白底留出日照余量。
                if (Abs(y)>.93f) return Dye(0x7a3124)*grain;
                if (Abs(y)>.89f || Abs(x)>.965f) return Dye(0x73634e)*grain;
                return Dye(0xa6a59f)*(.54f+.42f*grain+.058f*Cos(PI*x)-.16f*Pow(Abs(x),6));
            }
            if (id>=67 && id<=73) return HanCityAtlas.Roof(Dye(RoofColors[id-67]),u,v);
            if (id==74) return Dye(0x315b50)*(grain+.18f*Noise(7*u,9*v)+.12f*Cos(39*u));
            throw new InvalidDataException("Unknown facility surface " + id);
        }

        internal static byte[] Bake(string cityTexture)
        {
            var city = new Texture2D(2,2,TextureFormat.RGBA32,false);
            var atlas = new Texture2D(Size,Size,TextureFormat.RGB24,false);
            try
            {
                if (!city.LoadImage(System.IO.File.ReadAllBytes(cityTexture)) || city.width!=2048 || city.height!=1024)
                    throw new InvalidDataException(cityTexture);
                var src=city.GetPixels32();
                var pixels=new Color32[Size*Size];
                for (int y=0; y<Size; y++)
                for (int x=0; x<Size; x++)
                {
                    if (y<Size/2)
                    {
                        pixels[x+y*Size]=src[x+y*Size];
                        continue;
                    }
                    int id=x/Cell+y/Cell*8;
                    float u=Clamp01((x%Cell-Pad)/(float)(Cell-2*Pad-1));
                    float v;
                    if (id>=Split)
                    {
                        if (y%Cell>=Half) id=Extra+id-Split;
                        v=Clamp01((y%Half-Pad)/(float)(Half-2*Pad-1));
                    }
                    else v=Clamp01(.5f+((y%Cell-Pad)/(float)(Cell-2*Pad-1)-.5f)/.52f);
                    Color color=Paint(id,u,v);
                    color.a=1;
                    pixels[x+y*Size]=color;
                }
                atlas.SetPixels32(pixels);
                return atlas.EncodeToPNG();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(city);
                UnityEngine.Object.DestroyImmediate(atlas);
            }
        }
    }
}
