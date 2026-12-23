using UnityEngine;

namespace Sango.Render.Model
{
    public sealed partial class HanPedestrians
    {
        const int Cell = 32, Frames = 8, Width = Cell * Frames;
        const int Ink = 0x271e24, Hair = 0x37303a, Skin = 0xf5bc80, SkinShade = 0xb96e46;
        const int Straw = 0xe6af53, Flax = 0xffdc8e, Bamboo = 0x965332;

        // 每排一种职业。像素单位的鞋底保持在第 0 行，摆臂与迈腿反相。
        static Texture2D CreateAtlas()
        {
            var pixels = new Color32[Width * Width];
            for (int f = 0; f < Frames; f++)
            {
                Paint(pixels, f, Role.Carrier, 0x376591, 0x284467, 0x8eb2c8);
                Paint(pixels, f, Role.Trader, 0xb3412a, 0x762933, 0xfc8154);
                Paint(pixels, f, Role.Customer, 0x379783, 0x25566a, 0x80d0ba);
                Paint(pixels, f, Role.Farmer, 0xb27a38, 0x854128, 0xffcf75);
                Paint(pixels, f, Role.Guard, 0x405a7d, 0x263040, 0x9cabb2);
                Paint(pixels, f, Role.Scholar, 0xe3d8be, 0x7c868f, 0xfff8df);
                Paint(pixels, f, Role.Worker, 0x657e88, 0x3f4255, 0xacc8ca);
                Paint(pixels, f, Role.Carpenter, 0xaa5d35, 0x65343a, 0xe89d59);
            }
            var atlas = new Texture2D(Width, Width, TextureFormat.RGBA32, false) {
                name = "Han pedestrians 8x8", hideFlags = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp
            };
            atlas.SetPixels32(pixels);
            atlas.Apply(false, true);
            return atlas;
        }

        static void Paint(Color32[] pixels, int frame, Role role, int coat, int shade, int light)
        {
            int origin = frame * Cell + 15 + (int)role * Cell * Width;
            bool hammer = role == Role.Carpenter;
            bool laden = role == Role.Carrier;
            bool hat = laden || role == Role.Farmer;
            bool longRobe = role == Role.Scholar || role == Role.Customer;
            float angle = frame * Mathf.PI / 4;
            int stride = hammer ? 2 : Mathf.RoundToInt(3 * Mathf.Cos(angle));
            int bob = hammer ? (frame == 0 || frame == 7 ? -1 : 0) : (frame % 4 == 2 ? 1 : 0);
            int h = 13 + bob;

            void Box(int x, int y, int w, int height, int rgb)
            {
                var color = new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
                for (int i = 0; i < height; i++)
                for (int j = 0; j < w; j++)
                    pixels[origin + x + j + (i + y) * Width] = color;
            }

            void Stroke(int x, int y, int tx, int ty, int size, int color)
            {
                int n = Mathf.Max(1, Mathf.Max(Mathf.Abs(tx - x), Mathf.Abs(ty - y)));
                for (int i = 0; i <= n; i++)
                    Box(x + Mathf.RoundToInt((tx - x) * i / (float)n) - size / 2,
                        y + Mathf.RoundToInt((ty - y) * i / (float)n) - size / 2, size, size, color);
            }

            void Leg(int direction)
            {
                int x = direction * stride;
                int lift = hammer ? 0 : Mathf.RoundToInt(2 * Mathf.Max(0, Mathf.Sin(angle) * direction));
                int knee = x / 2 + lift;
                Stroke(0, 6 + bob, knee, 4 + lift, 4, Ink);
                Stroke(knee, 4 + lift, x, 2 + lift, 3, Ink);
                Stroke(knee, 4 + lift, x, 2 + lift, 1, direction > 0 ? 0xb89267 : 0x766453);
                Box(x-1, lift, 4, 2, Ink);
                Box(x+2, lift+1, 1, 1, Bamboo);
            }

            Leg(-1);
            Leg(1);
            int farHand = hammer ? 4 : 1 + stride;
            Stroke(1,h-1,farHand,h-4,4,Ink);
            Stroke(1,h-1,farHand,h-4,2,shade);
            Box(farHand,h-5,2,2,SkinShade);
            // 交领、宽袍下摆、束带和衣褶。
            int hem = longRobe ? 2 : 4;
            Box(-4,h-8,8,9,Ink);
            Box(-3,h-5,6,6,coat);
            Box(-3,h-5,2,5,shade);
            Box(-4,hem+bob,9,7-hem,Ink);
            Box(-3,hem+1+bob,7,7-hem,coat);
            Box(-3,hem+1+bob,2,7-hem,shade);
            Box(2,hem+1+bob,1,7-hem,light);
            Stroke(-2,h,1,h-3,1,Flax);
            Stroke(2,h,0,h-4,1,0xffecd2);
            Box(-3,h-5,6,2,Ink);
            Box(2,h-5,2,1,Straw);
            if (role == Role.Guard)
            {
                Box(-3,h-4,6,4,shade);
                for (int i = -2; i <= 2; i+=2) Box(i,h-3,1,2,light);
                Box(-4,h-5,8,1,0xd84a27);
                Stroke(-3,h-6,-6,h-10,2,Ink);
            }
            if (role == Role.Worker || role == Role.Trader)
            {
                Box(-6,h-5,4,6,Ink);
                Box(-5,h-4,3,4,role == Role.Trader ? Straw : Bamboo);
                Box(-5,h-2,3,1,Flax);
            }

            // 发髻、耳鬓、眉眼和鼻梁，人物以向右的侧身姿态绘制。
            int lean = hammer && bob < 0 ? 2 : 0;
            Box(-3+lean,h+1,7,7,Ink);
            Box(-4+lean,h+3,8,4,Ink);
            Box(-3+lean,h+4,5,3,Hair);
            Box(-1+lean,h+2,5,4,SkinShade);
            Box(lean,h+2,4,3,Skin);
            Box(3+lean,h+3,2,1,Skin);
            Box(2+lean,h+4,1,1,Ink);
            Box(-2+lean,h+3,2,2,SkinShade);
            Box(1+lean,h+1,2,1,SkinShade);
            if (hat)
            {
                Box(-7,h+5,15,2,Ink);
                Box(-6,h+6,13,1,Flax);
                Box(-5,h+7,10,1,Bamboo);
                Box(-4,h+7,8,2,Straw);
                Box(-2,h+9,4,1,Flax);
                Box(-4,h+7,2,1,Bamboo);
                Box(0,h+8,3,1,Flax);
            }
            else
            {
                Box(-3+lean,h+7,4,3,Ink);
                Box(-2+lean,h+9,2,1,Hair);
                Box(-3+lean,h+7,4,1,role == Role.Customer ? 0xf25c38 : light);
                if (role == Role.Guard)
                {
                    Box(-4,h+5,9,3,shade);
                    Box(-3,h+7,6,1,light);
                    Box(-2,h+8,4,2,0xdc482c);
                }
                if (hammer || role == Role.Worker)
                    Box(-4+lean,h+5,8,1,0xf7e1b2);
            }

            if (laden)
            {
                // 挑担两侧箩筐略有时间差。
                Box(-11,h,23,2,Ink);
                Box(-11,h+1,23,1,Straw);
                for (int side = -1; side <= 1; side += 2)
                {
                    int x = side * 11;
                    int top = 8 + Mathf.RoundToInt(Mathf.Sin(angle) * side);
                    Stroke(x,h,x-2,top,1,Bamboo);
                    Stroke(x,h,x+2,top,1,Bamboo);
                    Box(x-3,top-3,7,4,Ink);
                    Box(x-2,top-4,5,3,Ink);
                    Box(x-2,top-3,5,3,Bamboo);
                    Box(x-3,top,7,1,Flax);
                    Box(x-2,top-2,5,1,Straw);
                    Box(x-1,top+1,3,1,side < 0 ? 0xb65428 : 0x779e43);
                }
                Stroke(-2,h-1,4,h-2,4,shade);
                Stroke(-2,h,4,h-1,2,light);
                Box(4,h-1,2,2,Skin);
            }
            else if (hammer)
            {
                // 落锤为第 0 帧，短促下砸后再缓慢提起。
                float rise = Mathf.Clamp01((frame - 1) / 4f);
                if (frame == 7) rise = .41f;
                int handY = 8 + Mathf.RoundToInt(7 * rise);
                int handX = 6 - Mathf.RoundToInt(3 * rise);
                int headX = 11 - Mathf.RoundToInt(8 * rise * rise);
                int headY = 6 + Mathf.RoundToInt(16 * rise);
                Stroke(-2,h-1,handX,handY,4,Ink);
                Stroke(-2,h-1,handX,handY,3,light);
                Stroke(handX,handY,headX,headY,2,Bamboo);
                Box(headX-2,headY-1,5,3,Ink);
                Box(headX-2,headY+1,5,1,0xacb4b0);
                Box(handX-1,handY-1,3,2,Skin);
            }
            else
            {
                int handX = -1 - stride;
                int handY = h - 6 + Mathf.Abs(stride) / 2;
                Stroke(-2,h-1,handX,handY+1,5,Ink);
                Stroke(-2,h-1,handX,handY+1,4,coat);
                Stroke(-2,h,handX,handY+2,1,light);
                Box(handX-1,handY-1,2,2,Skin);
            }
        }
    }
}
