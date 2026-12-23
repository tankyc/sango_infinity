namespace Sango.EditorTools
{
    internal sealed partial class SpecialSoldierArt
    {
        int hide=>id==21?0xf0f4f7:id==22?0x734c44:id==24?0x98a0ae:0x47303a;
        int mane=>id==21?0xaac4d9:0x241e2b;
        int lift=>row==4 ? At(-5,-4,1,0) : row==2 ? At(0,-3,1,-1,0) : bob/2;

        void Mount()
        {
            int y=elephant?-32+lift:-20+lift;
            int width=elephant?(side?30:20):(side?20:10);
            int h=elephant?18:11;
            int tail=-dx*(width-2);
            int tip=tail-(side?10:4)+3*wave;
            if(!rear)Tail(tail,y,tip);
            for(int i=-1;i<=1;i+=2)
            for(int j=-1;j<=1;j+=2)
            {
                int leg=side ? i*(width-7)+j*3 : j*(elephant?11:6)+i;
                int trot=row==1?At(-1,0,1,0):0;
                int kick=trot*j*(elephant?3:6);
                int ankle=leg+dx*kick;
                int foot=side?j*2:i*dy*3;
                if(row==1 && (step+(i+1)+(j+1)/2)%4==1) foot-=elephant?3:6;
                if(row==4 && i==1)foot+=lift*2;
                int c=j==-1?Shade(hide,.63f):hide;
                if(elephant)
                {
                    Edge(leg,y+9,ankle,foot-3,10,c);
                    Box(ankle-5,foot-5,11,3,Shade(c,.68f));
                    Box(ankle-5,foot-2,11,3,c);
                    for(int t=-1;t<=1;t++)Box(ankle+3*t-1,foot-1,2,2,White);
                    Line(leg-4,y+10,ankle-4,foot-7,Shade(c,1.16f),2);
                }
                else
                {
                    int knee=(leg+ankle)/2+dx*i*3;
                    Edge(leg,y+2,knee,-8+foot/2,5,c);
                    Edge(knee,-8+foot/2,ankle,foot-2,3,Shade(c,.78f));
                    Line(knee-1,-9+foot/2,ankle-1,foot-3,c);
                    Box(ankle-2,foot-2,5,3,Ink);
                    Line(ankle-2,foot-3,ankle+1,foot-3,trim);
                }
            }
            Oval(0,y,width,h,Shade(hide,.54f));
            Oval(0,y-2,width,h-2,hide);
            Oval(-width/2,y-h/2,width/3,3,Shade(hide,1.22f));
            if(!rear) HeadOfMount(y);
            if(elephant)
            {
                // A stepped carmine howdah and a textile with gold sawtooth edging.
                int n=side?17:13;
                Box(-n-1,y-16,n*2+3,26,Ink);
                Box(-n,y-16,n*2+1,25,body);
                Box(-n,y-14,n*2+1,4,accent);
                for(int j=-1;j<=1;j++)
                {
                    int m=j*(n-5);
                    Poly(Gold,m-5,y+5,m,y-1,m+5,y+5,m,y+12);
                    Poly(accent,m-3,y+5,m,y+1,m+3,y+5,m,y+9);
                    Box(m-1,y+10,3,5,Gold);
                }
                Box(-n-2,y-19,n*2+5,5,Leather);
                Box(-n-2,y-19,n*2+5,2,Gold);
                for(int k=-1;k<=1;k+=2)Edge(k*n,y-17,k*n,y-24,2,Gold);
            }
            else
            {
                // Rectangular saddlecloth and rear strap, without a pointed crest.
                int n=side?12:8;
                Edge(-width+2,y-6,-n+3,y+4,2,Leather);
                Edge(n-2,y+3,width-2,y-4,2,Leather);
                Box(-n-1,y-10,n*2+3,19,Ink);
                Box(-n,y-9,n*2+1,17,body);
                if(id==18)
                {
                    for(int i=-2;i<=2;i++)
                    {
                        int m=i*4;
                        Poly(Black,m-1,y-7,m+2,y-7,m-2,y+3);
                        Poly(Black,m+2,y+1,m+2,y+8,m-1,y+8);
                    }
                    Line(-n,y+7,n,y+7,trim);
                    for(int i=-1;i<=1;i++)Box(i*(n-2)-1,y+8,3,3,accent);
                }
                if(id==22)
                {
                    Lames(0,y-6,n,5,plate);
                    for(int k=-1;k<=1;k+=2)
                    {
                        Lames(k*(width-3),y-4,3,4,plate);
                        Line(k*n,y-6,k*n,y+7,accent,2);
                    }
                    Line(-n,y+8,n,y+8,Bronze);
                }
                if(id==21)
                {
                    for(int i=-1;i<=1;i++)
                    {
                        int m=i*6;
                        Line(m-3,y+6,m,y+2,trim,2);
                        Line(m,y+2,m+3,y+6,accent,2);
                    }
                    Line(-n,y+7,n,y+7,White);
                }
                Box(-n-2,y-9,n*2+4,3,Leather);
                Line(-n-1,y-7,n+1,y-7,Bronze);
            }
            if(rear) HeadOfMount(y);
        }
        void Tail(int x,int y,int end)
        {
            int ny=y+(elephant?21:15);
            Edge(x,y-3,end,ny-4,elephant?1:4,mane);
            Line(x-1,y-3,end-2,ny-5,Shade(mane,1.6f),2);
            Poly(mane,end-3,ny-6,end+2,ny-6,end-1-wave,ny+2);
        }

        void SaddleLeg(int x,int y)
        {
            for(int k=-1;k<=(side?-1:1);k+=2)
            {
                int start=side?-3:k*5;
                int shoe=side?1:k*8;
                Edge(start,y,shoe+dx*3,y+5,5,dark);
                Edge(shoe+dx*3,y+5,shoe,y+11,4,Leather);
                Edge(shoe,y+11,shoe+3,y+11,2,Ink);
                Box(shoe-2,y+12,6,1,Gold);
            }
        }

        void HeadOfMount(int y)
        {
            if(rear && !side)return;
            int x=dx*((elephant?27:19)+swing+drive/3);
            int h=y-(elephant?4:10)+dy*3+(row==1?At(0,2,-1,-2):0);
            if(elephant)
            {
                ElephantHead(x,h);
                return;
            }
            int muzzle=x+dx*7;
            int color=id==22?body:hide;
            Edge(x-dx*6,y,x,h,12,color);
            Poly(mane,x-8,h-6,x+2,h-6,x-dx*5,y+3,x-12,y-4);
            Oval(x,h,8,8,color);
            for(int i=-1;i<=1;i+=2)
            {
                int ex=x+i*5;
                Poly(Ink,ex-2,h-4,ex+i*2,h-13,ex+2,h-4);
                Line(ex,h-5,ex+i,h-10,hide,2);
            }
            Edge(x+dx*2,h-1,muzzle,h+9,8,color);
            Oval(muzzle,h+9,5,3,mane);
            Dot(muzzle+2,h+9,Ink);
            Line(x-6,h-3,muzzle-4,h+6,trim,2);
            Line(muzzle-4,h+6,muzzle+4,h+5,Leather,2);
            Line(muzzle-3,h+7,x-dx*15,h+4,Leather);
            if(id==22)
            {
                Lames(x-4,h+3,4,3,plate);
                Line(x-5,h-5,x+5,h-5,Iron,2);
                Line(x+dx*4,h-4,muzzle,h+4,trim,3);
                Streamer(x-2,h-5,7,-1,accent);
            }
            if(id==18)
            {
                Box(x-6,h-5,13,4,Gold);
                for(int i=-1;i<=1;i++)Line(x+i*3,h-5,x+i*3+2,h,Ink,2);
            }
            for(int i=-1;i<=1;i+=2)
            {
                int e=x+(side?0:i*4);
                Box(e-1,h,3,2,Ink);
                Dot(e+1,h,Light);
            }
            Oval(x+dx*3,h-4,2,2,Bronze);
            Line(x-5,h-2,x-4,h+4,Leather,2);
            Box(x-6,h+3,4,3,Bronze);
            Line(x-5,h+6,x-5+wave,h+11,accent,3);
        }

        void ElephantHead(int x,int h)
        {
            int width=side?12:15;
            Oval(x,h,width,14,hide);
            for(int k=-1;k<=1;k+=2)
            {
                if(side && k>0)continue;
                int ex=x+k*(width-2),ey=h+wave;
                Oval(ex,ey,10,14,Shade(hide,.55f));
                Oval(ex,ey-2,9,12,hide);
                Oval(ex-1,ey,6,9,0xb48783);
                Line(ex-6,ey-9,ex,ey-12,0xc6c5be,2);
            }
            int nose=x+dx*8;
            Oval(nose,h,10,13,Shade(hide,1.08f));
            int bend=row==2?pulse*4:wave*2;
            int tip=nose+dx*(13+bend/2)+wave*2,ty=h+29-bend;
            int joint=nose+(side?6:0);
            Edge(nose,h+6,joint,h+19-bend/2,7,hide);
            Edge(joint,h+19-bend/2,tip,ty,5,hide);
            Edge(tip,ty,tip+2,ty-5,4,hide);
            for(int i=0;i<3;i++)
                Line(nose-2+dx*i,h+10+i*2,nose+3+dx*i,h+9+i*2,Shade(hide,.68f));
            for(int k=-1;k<=1;k+=2)
            {
                int start=nose+k*6;
                int end=start+(side?14:k*8);
                Edge(start,h+7,end,h+13,4,0xffdc92);
                Line(start,h+6,end,h+11,White,2);
                Poly(White,end-2,h+11,end+2,h+15,end+(side?6:k*4),h+4);
                Box(start-3,h+1,5,3,Ink);
                Dot(start,h+1,White);
            }
            Poly(Gold,nose-12,h-10,nose+11,h-10,nose,h+4);
            Poly(body,nose-10,h-10,nose+9,h-10,nose,h);
            Line(nose-10,h-10,nose+9,h-10,Gold,3);
            Oval(nose,h-5,3,3,accent);
            Dot(nose-1,h-6,White);
        }
        void Foreground()
        {
            int y=elephant?-32+lift:-20+lift;
            if(rear) Tail(-dx*(elephant?26:17),y,-dx*(elephant?32:25)+wave*2);
            else HeadOfMount(y);
        }
    }
}
