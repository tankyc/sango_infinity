using Sango.Render;
using UnityEngine;

namespace Sango.EditorTools
{
    // Keyed two-dimensional poses. Parts are painted in the viewing order of
    // each AIMG direction. Outgoing and returning strokes have different poses.
    internal sealed partial class SpecialSoldierArt : San11SpriteRaster
    {
        const int Gold=0xf8bc4d,Light=0xffebaa,Iron=0xa1bfd1,White=0xfff6d7,
            Leather=0x793c25,Skin=0xd88a56,Face=0xffc17a;
        readonly int id,body,trim,accent,dark,glint,lining;
        readonly bool rider,elephant;
        int step,row,count,dx,dy,bob,swing,pulse,drive,lean,wave;
        bool rear,side;
        public SpecialSoldierArt(int type,int coat,int metal,int silk)
        {
            id=type;
            body=coat;trim=metal;accent=silk;
            dark=Shade(body,.54f);glint=Shade(body,1.52f);lining=Shade(accent,.52f);
            elephant=id==24;
            rider=elephant || id==18 || id==21 || id==22;
        }
        int At(params int[] pose)=>pose[Mathf.RoundToInt(step*(pose.Length-1f)/Mathf.Max(1,count-1))];
        internal Tile Paint(int motion,int facing,int key,San11SoldierSheet.Key[] keys)
        {
            Clear();
            row=motion;step=key;count=keys.Length;
            rear=facing>=2 && facing<=4;
            side=facing!=0 && facing!=3;
            dx=side?1:0;dy=rear?-1:1;
            // Use the actual six-way source key envelope for foot rise and
            // timing. Do not change the duration of short or held keys.
            float Sole(int i)=>keys[i].size.y*.5f-keys[i].center.y;
            int rise=Mathf.Clamp(Mathf.RoundToInt(Sole(key)-Sole(0)),-3,3);
            swing=row==1?At(-1,0,1,0):0;
            bob=row==1 ? At(0,-2,0,-1)+rise/2 : 0;
            wave=row==1?At(-1,2,1,-2):At(0,1,-1,2,-2,0);
            pulse=row==2 ? (count==6?At(0,-1,4,2,1,0):count==8?At(0,-1,1,4,2,1,0,0):At(0,4,2,1,0)) :
                row==3 ? At(0,1,3,4,1,0) : row==4 ? At(-2,-3,-1,0) : 0;
            drive=row==2 ? pulse*2 : row==4 ? pulse : 0;
            lean=dx*(drive+(row==5 ? At(0,-3,-5,-4,-2,0) : 0));
            int hip=elephant?-49:rider?-29:-15;
            if(rider)bob+=row==1?At(0,-1,1,-2):0;
            if(row==4)bob+=At(2,5,3,0);
            if(row==5)bob+=At(0,-3,-4,0,2,0);
            if(row==6)bob+=At(0,-3,0,5,10,13);
            if(row==7)bob+=3;
            hip+=bob;
            if(rider) Mount();
            else
            {
                Boot(-1,hip);
                Boot(1,hip);
            }
            int x=lean/2, neck=hip-10+Mathf.Max(0,pulse)/2;
            int ax=x+dx*4,ay=neck+5+wave/2;
            int reach=dx*(8+drive);
            if(row==3) reach=dx*(7+pulse*2);
            int hand=lean+reach,hy=neck+4+dy*(drive/3)+wave/2;
            if(row==5) hy-=At(3,14,19,17,9,0);
            if(row==2 && (id==20 || id==23 || id==15)) hy+=At(-9,-6,1,4,3,0);
            if(!rear) Mantle(x,hip,neck);
            if((id==15 || id==23) && side && row!=2)hand-=15;
            if(id==20 && side)hand-=9;
            Arm(lean-dx*2+(side?0:7),neck,ax+(side?1:10),ay+1,false);
            if(rear) Weapon(hand,hy,ax,ay);
            Armour(x,hip,neck);
            if(!rear && rider) SaddleLeg(x,hip);
            Helmet(lean+dx,neck-6);
            if(rear) Mantle(x,hip,neck);
            Arm(lean+(side?-4:-6),neck,hand-(side?0:7),hy,true);
            if(rider) Foreground();
            if(!rear) Weapon(hand,hy,ax,ay);
            return Finish(facing>=4);
        }

        void Boot(int leg,int hip)
        {
            int forward=leg*swing;
            int mid=leg*(side?3:5)+lean/3;
            int x=leg*(side?2:5)+dx*forward*6+dx*leg*(row==2?4:1);
            int y=(step==1 && leg<0 || step==3 && leg>0) && row==1 ? -4:0;
            y+=forward*dy*2;
            if(row==6)y+=At(0,-3,-1,0,0,0);
            int joint=mid+dx*2+dx*forward*3;
            int knee=(hip+y)/2;
            Edge(mid,hip,joint,knee,5,leg>0?body:dark);
            Edge(joint,knee,x,y-2,4,0x38293a);
            Line(joint-2,knee-1,joint+1,knee,0x937251);
            Line(x-2,y-5,x+2,y-6,0xbb9c69);
            Box(x-2,y-3,5,4,Ink);
            Box(x-2+dx,y-2,6,2,0x674635);
            Dot(x+dx+1,y-2,0xb99059);
        }


        // Bronze ties and lamellae are shared across the helmets and shoulder guards.
        int plate=>id==17 ? 0x98afb4 : id==22 ? 0x4f6570 : id==19 ? 0x554253 : 0x37383a;
        int silk=>id==16 || id==26 || id==23 || id==25 ? body : accent;
        const int Bronze=0xc6924b, Black=0x29242a;
        void Lames(int x,int y,int w,int rows,int c)
        {
            int light=Shade(c,1.7f),shade=Shade(c,.57f);
            Box(x-w-1,y-1,2*w+3,3*rows+2,Ink);
            for(int j=0;j<rows;j++)
            {
                int p=y+3*j;
                Box(x-w,p,w*2+1,2,c);
                Box(x-w,p+2,w*2+1,1,shade);
                for(int k=-w;k<w;k+=4)
                {
                    Dot(x+k,p,shade);
                    Dot(x+k+1,p,light);
                    if(k+2<=w)Dot(x+k+2,p,light);
                    if(k+3<=w)Dot(x+k+3,p+1,j%2==0?Bronze:shade);
                }
            }
        }
        void Streamer(int x,int y,int length,int drop,int c)
        {
            int k=x-length/2,end=x-length,mid=y+drop/2+wave;
            int tail=y+drop+wave*2;
            Line(x,y,k,mid,Shade(c,.66f),4);
            Line(k,mid,end,tail,Shade(c,.66f),3);
            Line(x,y-1,k,mid-1,c,3);
            Line(k,mid-1,end,tail-2,c,2);
            Line(x-1,y-2,k,mid-2,Shade(c,1.42f));
        }
        void Mantle(int x,int hip,int neck)
        {
            if(id==16 || id==21 || id==19 || id==26 || id==22)
            {
                // Narrow flying sash at the collar, split skirt at the waist.
                Streamer(x-4,neck,side?14:11,4,id==26?Gold:accent);
                Streamer(x-5,hip-1,side?9:6,7,id==16?body:accent);
            }
            if(id==26)
            {
                int end=x-(side?15:9)+wave;
                Poly(0x81261e,x-5,neck-1,x+4,neck+1,x-3,hip+9,end-2,hip+6);
                for(int i=0;i<3;i++)
                {
                    int m=end+i*4;
                    Line(x-4+i,neck+1,m,hip+6,accent,3);
                    Line(m-1,hip+2,m+1,hip+3,Gold);
                    Box(m-1,hip+6,3,3,Gold);
                    Dot(m,hip+9,Light);
                }
            }
            if(id==25 || id==26 || id==21)
            {
                int q=x-(side?7:5);
                for(int k=-1;k<=1;k++)
                {
                    int f=q+k*3;
                    Line(q,neck+6,f-3,neck-6,Gold);
                    Line(f-3,neck-6,f-4,neck-9,id==25?White:trim,2);
                }
                Edge(q+2,hip,q-2,neck,4,Leather);
                Line(q-4,neck,q+1,neck-1,Bronze,2);
            }
        }

        void Armour(int x,int hip,int neck)
        {
            int w=side?6:8;
            bool reed=id==23 || id==25;
            int c=reed?body:plate;
            // Coat hem and overlapping cross-collar under the armour.
            Poly(dark,x-w-3,hip+8,x-w+1,hip-4,x+w-1,hip-4,x+w+3,hip+8);
            Line(x-w-2,hip+6,x+w+1,hip+6,body,3);
            if(id!=16 && id!=26)
            {
                for(int k=-1;k<=1;k++)
                {
                    int sx=x+(w-1)*k;
                    Lames(sx,hip,2,2,c);
                    Box(sx-2,hip+5,5,1,reed?trim:body);
                }
            }
            else
            {
                Line(x-4,hip,x-6,hip+6,glint,2);
                Line(x+3,hip,x+6,hip+6,glint,2);
                if(id==26)Line(x-w-1,hip+5,x+w,hip+5,Gold);
            }
            Edge(x,hip-3,lean,neck,w*2-2,dark);
            Box(lean-w,neck-1,w*2+1,7,body);
            Line(lean+4,neck-1,lean-2,neck+5,trim,2);
            Line(lean-4,neck-1,lean+3,neck+5,silk,3);
            Line(lean-4,neck,lean+2,neck+6,White);
            if(id!=26)Lames(x,neck+4,w-1,2,c);
            if(reed)
                for(int j=-1;j<=1;j++)Line(x+j*4-2,neck+3,x+j*4+2,hip-2,trim);
            Line(x-w,hip-1,x+w,hip-1,Leather,3);
            Line(x-w,hip-2,x+w,hip-2,id==26?Gold:accent);
            Box(x+dx*3-1,hip-2,3,3,Bronze);
            Dot(x+dx*3,hip-1,Black);
        }

        void Arm(int x,int y,int hand,int h,bool near)
        {
            int e=(x+hand)/2-1,ey=(y+h)/2+3;
            Edge(x,y,e,ey,5,near?body:dark);
            Edge(e,ey,hand,h,3,near?Leather:dark);
            Line(e-2,ey-1,e+1,ey+1,near?trim:body);
            if(id!=16 && id!=26)
            {
                Lames(x,y-1,3,2,id==23 || id==25?body:plate);
                Line(x-3,y-2,x+3,y-2,id==17?White:body,2);
                Line(x-3,y+4,x+3,y+4,id==18 || id==20?Gold:trim);
            }
            else
            {
                Line(x-3,y-1,x+2,y,glint,2);
                Line(x-3,y+1,x+2,y+2,id==26?Gold:trim);
            }
            Oval(hand,h,2,2,Skin);
            Line(hand-1,h-1,hand+1,h-1,Face);
        }
        void Feather(int x,int y,int w,int h,int color)
        {
            int ex=x+w,ey=y-h;
            Poly(Shade(color,.52f),x-2,y,x+2,y,ex+2,ey+4,ex,ey,ex-2,ey+3);
            Line(x,y-1,ex,ey+1,color,2);
            Line(x+1,y-3,ex+1,ey+1,Shade(color,1.35f));
        }

        void Helmet(int x,int y)
        {
            bool scarf=id==16 || id==26 || id==24;
            bool hat=id==23 || id==25;
            int f=x+dx*2;
            Oval(x,y,6,6,Black);
            if(!rear)
            {
                Box(f-4,y-2,9,7,Skin);
                Box(f-3,y-2,8,6,Face);
                for(int i=side?1:-1;i<=1;i+=2)
                {
                    int eye=f+2*i;
                    Line(eye-i,y,eye+i,y-1,Ink);
                    Dot(eye,y+1,Ink);
                    Dot(eye+i,y,White);
                }
                Dot(f+dx*4,y+1,Face);
                Line(f-2,y+3,f+2,y+3,0x783d2f);
                if(id==15 || id==20 || id==22 || id==19 || id==24)
                {
                    Line(f-2,y+2,f+2,y+2,Black);
                    Poly(Black,f-3,y+4,f+3,y+4,f+dx,y+8);
                }
            }
            if(scarf)
            {
                // Wrapped kerchief with a bound hair knot and two tails.
                int band=id==24?0x8c2933:accent;
                Oval(x-2,y-8,3,3,Black);
                Box(x-4,y-8,6,2,band);
                Oval(x,y-5,6,3,Shade(band,.78f));
                Line(x-6,y-4,x+6,y-5,band,4);
                Line(x-6,y-3,x+6,y-5,Shade(band,1.45f));
                Streamer(x-5,y-4,side?12:9,5,band);
                Streamer(x-5,y-4,side?8:6,8,band);
                if(id==26)Box(f,y-5,3,3,Gold);
                return;
            }
            if(hat)
            {
                int w=id==23?11:9;
                Poly(dark,x-w,y-2,x,y-11,x+w,y-2,x+5,y,x-4,y);
                Poly(body,x-w,y-2,x,y-11,x+5,y-3);
                for(int i=-2;i<=2;i++) Line(x,y-10,x+i*4,y-2,i%2==0?trim:glint);
                Line(x-w,y-2,x+w,y-2,trim,2);
                if(id==25)
                {
                    Feather(x-3,y-6,-8+wave,8,accent);
                    Feather(x-2,y-6,-4+wave,10,White);
                }
                return;
            }

            // Rounded iron cap, cheek pieces and a laced neck curtain.
            if(rear)Lames(x,y-1,6,3,plate);
            else
            {
                Lames(x-5,y-1,side?2:1,3,plate);
                if(!side)Lames(x+5,y-1,1,3,plate);
            }
            Oval(x,y-4,7,5,plate);
            for(int i=-1;i<=1;i++)
                Line(x+i*2,y-8,x+i*5,y-4,Shade(plate,1.65f));
            Line(x-6,y-3,x+6,y-3,Black,2);
            Line(x-6,y-4,x+6,y-4,id==17?White:Bronze);
            for(int i=-1;i<=1;i++)Dot(x+i*5,y-3,Gold);
            if(!rear)Box(f-1,y-5,3,3,trim);
            int a=x-1;
            if(id==17)
            {
                for(int i=-2;i<=2;i++)
                    Feather(a,y-8,i*3-3+wave,13-Mathf.Abs(i)*2,i%2==0?White:0xcce1e2);
            }
            else if(id==21)
            {
                Feather(a,y-8,-10+wave,7,White);
                Feather(a,y-8,-6+wave,10,White);
            }
            else
            {
                // Silk horsehair tufts hang away from the cap.
                int length=id==22?15:id==18?8:12;
                int c=id==18?0xd88624:accent;
                Streamer(a,y-11,length,4,c);
                Line(a-3,y-11,a-length+3,y-4+wave,Shade(c,.8f),2);
                Line(a-2,y-12,a-length+2,y-11+wave,Shade(c,1.33f));
                Oval(a-3,y-12,3,2,c);
                Line(a-4,y-13,a-2,y-13,Shade(c,1.6f));
            }
            Box(a-2,y-10,5,2,Bronze);
            Box(a-1,y-11,3,1,Gold);
        }

        // A ji has a forward point and a single transverse blade (卜字戟).
        // Rotate both with the shaft so the hooked blade follows the strike.
        void PoleHead(int x,int y,int vx,int vy,int length,int hook,int sign)
        {
            float s=1f/Mathf.Max(1,Mathf.Sqrt(vx*vx+vy*vy));
            int X(int d,int n)=>x+Mathf.RoundToInt((vx*d-vy*n*sign)*s);
            int Y(int d,int n)=>y+Mathf.RoundToInt((vy*d+vx*n*sign)*s);
            void Stroke(int a,int b,int c,int d,int w,int color)=>
                Line(X(a,b),Y(a,b),X(c,d),Y(c,d),color,w);
            Stroke(-3,0,length-2,0,3,Iron);
            Stroke(0,0,length,0,2,White);
            Stroke(-4,-1,-4,1,2,Bronze);
            if(hook>0)
            {
                Stroke(0,0,1,hook-1,3,Iron);
                Stroke(1,0,2,hook,1,White);
                Poly(Iron,X(2,hook-2),Y(2,hook-2),X(4,hook+1),Y(4,hook+1),X(-1,hook),Y(-1,hook));
                Stroke(1,hook,4,hook+1,1,White);
                Stroke(0,-1,0,1,2,Bronze);
            }
        }
        void Lance(int x,int y,bool fork)
        {
            int ex=x+(side?(fork?11:16):-4),ey=y-(fork?26:20);
            if(row==2 || row==3)
            {
                ex=x+(side?At(14,25,24,19,16):6);
                ey=y+At(-14,dy*8,dy*5,-7,-17);
            }
            if(row==5){ex=x+dx*5;ey=y-20;}
            if(id==22){ex+=dx*2;ey-=5;}
            int bx=x-(ex-x)/2,by=y-(ey-y)/2;
            Edge(bx,by,ex,ey,2,id==19?0x782923:0x783e21);
            Line(bx,by-1,ex,ey-1,0xdca867);
            PoleHead(ex,ey,ex-x,ey-y,fork?11:9,fork?10:0,1);
            if(!fork)
            {
                int c=id==18 || id==16?0xcc3421:accent;
                Streamer(ex-1,ey+2,9,4,c);
                Line(ex-2,ey+1,ex+1,ey+1,Bronze,2);
            }
            Box(x-1,y-1,3,3,Skin);
        }
        void Shield(int x,int y,bool reed)
        {
            int w=side?8:10;
            if(reed)
            {
                Oval(x,y,w+1,11,Ink);
                for(int k=0;k<9;k++)
                    Oval(x,y,w-k,10-k,k%2==0?0xeaba5b:0x945326);
                for(int k=-1;k<=1;k++)
                {
                    Line(x,y,x+k*(w-2),y-7,0x724320);
                    Line(x,y,x+k*(w-2),y+7,0x724320);
                }
                Line(x-w+1,y,x+w-1,y,Leather);
                Oval(x,y,4,4,0x6c321c);
                Oval(x,y,3,3,Gold);
                Dot(x-1,y-1,White);
                return;
            }
            // Tall lacquered shield with raised central rib and paired cloud scrolls.
            for(int i=0;i<=2;i++)
            {
                int a=w-i,b=14-i;
                Poly(i==0?Ink:i==1?accent:Black,x-a,y-b+2,x-a+2,y-b,x,y-b+2,x+a-2,y-b,x+a,y-b+2,
                    x+a-1,y+1,x+a,y+b-1,x-a,y+b-1,x-a+1,y+1);
            }
            for(int k=-1;k<=1;k+=2)
            {
                int m=x+k*(w-4);
                for(int j=-1;j<=1;j+=2)
                {
                    int h=y+j*6;
                    Line(x+k,y+j*2,m+k,h,accent,2);
                    Line(m+k,h,m,h+2*j,accent,2);
                    Line(m,h+2*j,m-2*k,h+2*j,accent,2);
                    Dot(m-k,h,Gold);
                    Box(m-1,y+10*j,3,1,Bronze);
                }
            }
            Line(x,y-12,x,y+12,0x893223,2);
            Line(x,y-10,x,y+10,Bronze);
            Oval(x,y,2,2,Gold);
            Dot(x,y,Black);
        }
        void Hook(int x,int y,int sign,int reach)
        {
            int ex=x+sign*reach,ey=y-13+drive;
            Edge(x-sign*2,y+4,ex,ey,2,Leather);
            PoleHead(ex,ey,ex-x,ey-y,6,6,sign);
            Box(x-1,y-1,3,3,Skin);
        }

        void Dao(int x,int y)
        {
            int vx=row==2 ? (side?10:4)+pulse*2 : -4+wave;
            int vy=-20+Mathf.Max(0,pulse)*5;
            int end=x+vx,top=y+vy,bx=x-vx/3,by=y-vy/3;
            Edge(bx,by,x,y,2,Leather);
            Oval(bx,by,2,2,Bronze);
            Dot(bx,by,Ink);
            Line(x,y,end,top,Iron,3);
            Line(x+1,y+1,end+1,top,White);
            Line(end-1,top-1,end+1,top-2,White);
            Box(x-1,y-1,3,3,Bronze);
        }
        void Bow(int x,int y,bool crossbow)
        {
            int draw=row==3?At(0,2,7,6,0,0):1;
            x+=dx*2;
            int w=side?6:9;
            if(crossbow)
            {
                int ex=x+dx*10,ey=y+(side?dy*3:dy*7);
                Edge(x-10,y-3,ex,ey,3,Leather);
                Edge(ex-w,ey+3,ex+w,ey-4,2,Gold);
                Line(ex-w,ey+3,x-4,y-2,Light);
                Line(x-4,y-2,ex+w,ey-4,Light);
                Line(x-6,y-2,ex+dx*5,ey+dy*2,Iron);
                Box(ex-2,ey-2,4,4,trim);
                return;
            }
            int mid=x+5,tail=x-2-draw;
            int high=y-13+wave,low=y+13+wave;
            Line(x-2,high,tail,y,White);
            Line(tail,y,x-2,low,White);
            Edge(x+1,high-2,x-2,high,1,Gold);
            Edge(x-2,high,x+3,y-8,2,0x9f4725);
            Edge(x+3,y-8,mid,y,2,Leather);
            Edge(mid,y,x+3,y+7,2,Leather);
            Edge(x+3,y+7,x-2,low,2,0x9f4725);
            Edge(x-2,low,x+1,low+2,1,Gold);
            Box(mid-1,y-3,3,7,trim);
            if(row!=3 || step<=3)
            {
                Line(tail,y,x+11,y+dy*2,Light);
                Line(x+11,y+dy*2,x+9,y+dy*2-2,White,2);
                Line(tail,y,tail-2,y-2,accent,2);
            }
        }
        void Weapon(int x,int y,int ax,int ay)
        {
            if(!side)x-=7;
            if(id==15 || id==23)
            {
                Dao(x,y);
                Shield(ax+(side?4:8)+drive/2,ay+2,id==23);
            }
            else if(id==20)
            {
                Hook(ax+(side?6:9),ay-2,1,6+pulse);
                Hook(x,y+1,-1,8-pulse);
            }
            else if(id==25 || id==26 || (id==21 && row!=2) || (elephant && row==3))
            {
                if(row==2)Dao(x,y);
                else Bow(x,y,id==25);
            }
            else if(id==21)
            {
                Bow(ax-8,ay,false);
                Dao(x,y);
            }
            else Lance(x,y,id==19);
        }
    }
}
