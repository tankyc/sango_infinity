using UnityEngine;

public static partial class HanTuHanMetropolisBuild
{
    const float SideWallX=18.08f, FrontWallZ=20.07f, CrossStreetZ=-4.35f;
    const float CourtEntryZ=1.06f, RearStreetZ=17.7f;

    static void Rampart(float start,float end,float depth=2.36f,float top=3.36f)
    {
        float width=end-start;
        float x=(end+start)*.5f;
        Place(x,0,0,()=>Plinth(Surface.Granite,.16f,top,width,depth,width,depth-.39f));
        Box(Surface.Foundation,x,.04f,0,width,.30f,depth+.21f);
        Box(Surface.Capstone,x,top-.15f,0,width,.21f,depth-.25f);
        Box(Surface.Granite,x,top,-depth*.5f+.235f,width,.24f,.29f);
        int count=Mathf.FloorToInt(width/.96f);
        for(int i=0;i<count;i++)
            Box(Surface.Capstone,start+(i+.5f)*width/count,top+.23f,-depth*.5f+.235f,
                .49f,.43f,.34f);
    }

    static void Gate(float width,float depth,float height,Surface roof,bool triple=false)
    {
        float mainHalf=triple?1.48f:1.51f;
        float pier=triple?.47f:0;
        float sideWidth=triple?1.60f:0;
        float last=mainHalf+pier+sideWidth;
        float fullHeight=height+.37f;
        Box(Surface.Foundation,0,height,0,width,fullHeight-height,depth);
        Box(Surface.Capstone,0,fullHeight-.09f,0,width+.34f,.24f,depth+.36f);
        foreach(float side in signs)
        {
            float shoulderWidth=width*.5f-last;
            float x=side*(last+shoulderWidth*.5f);
            Box(Surface.Granite,x,.08f,0,shoulderWidth,height-.08f,depth);
            Box(Surface.Foundation,x,.07f,0,shoulderWidth,.17f,depth+.11f);
            if(triple)
            {
                Box(Surface.Foundation,side*(mainHalf+pier/2),.09f,0,pier,height-.09f,depth);
                Box(Surface.Granite,side*(mainHalf+pier+sideWidth/2),height-.50f,0,sideWidth,.50f,depth);
            }
        }
        foreach(float facade in signs)
        {
            float z=facade*(depth*.5f+.03f);
            Box(Surface.Capstone,0,height,z,mainHalf*2+.43f,.19f,.22f);
            foreach(float side in signs)
            {
                Box(Surface.Capstone,side*(mainHalf+.13f),.11f,z,.25f,height-.11f,.20f);
                if(!triple) continue;
                Box(Surface.Capstone,side*(mainHalf+pier+sideWidth*.5f),height-.50f,z,sideWidth+.29f,.16f,.22f);
                Box(Surface.Capstone,side*(last+.13f),.11f,z,.25f,height-.61f,.20f);
            }
        }
        Hall(fullHeight+.23f,width-.52f,depth-.04f,triple?1.85f:1.26f,triple?1.68f:.92f,
            triple?5:3,roof,true);
        if(triple)
        {
            Box(Surface.Timber,0,fullHeight+1.35f,-depth*.5f-.16f,1.79f,.48f,.12f);
            Box(Surface.Brass,0,fullHeight+1.40f,-depth*.5f-.23f,1.56f,.38f,.03f);
        }
    }

    static void Watchtower(float peak)
    {
        Box(Surface.Foundation,0,.08f,0,4.68f,.37f,4.68f);
        Plinth(Surface.Granite,.34f,4.50f,4.53f,4.53f,3.65f,3.65f);
        Box(Surface.Capstone,0,4.43f,0,3.89f,.29f,3.89f);
        foreach(float s in signs)
        {
            Box(Surface.Iron,s*.69f,2.95f,-2.045f,.19f,.71f,.10f);
            Box(Surface.Iron,s*.69f,2.95f,2.045f,.19f,.71f,.10f);
            Box(Surface.Iron,2.045f,2.95f,s*.69f,.10f,.71f,.19f);
            Box(Surface.Iron,-2.045f,2.95f,s*.69f,.10f,.71f,.19f);
        }
        Box(Surface.Timber,0,4.67f,0,4.45f,.24f,4.45f);
        Rail(4.89f,4.12f,4.12f,Surface.TimberRed);
        SquarePosts(4.92f,6.56f,3.22f,3.22f,2,Surface.TimberRed);
        foreach(float side in signs)
        {
            Box(Surface.Lattice,0,5.22f,side*.87f,1.66f,1.42f,.12f);
            Box(Surface.Timber,side*.84f,5.22f,0,.12f,1.42f,1.77f);
            for(int i=-4;i<=4;i++)
                Box(Surface.TimberRed,i*.163f,5.20f,side*.96f,.064f,1.48f,.065f);
        }
        Hip(6.78f,4.52f,4.52f,1.98f,.70f,Surface.Slate,.04f);
        Box(Surface.Timber,0,7.12f,0,2.34f,.98f,2.34f);
        Box(Surface.Timber,0,8.06f,0,3.70f,.28f,3.70f);
        Rail(8.34f,3.44f,3.44f,Surface.TimberRed);
        SquarePosts(8.35f,10.22f,2.78f,2.78f,2,Surface.TimberRed);
        // The upper fighting gallery stays open on all four sides.
        Hip(10.45f,4.37f,4.37f,1.98f,peak-10.45f-.195f,Surface.Slate,.055f);
    }

    static void Gallery(float w,float d,Surface tile)
    {
        Box(Surface.Foundation,0,.09f,0,w+.30f,.28f,d+.37f);
        SquarePosts(.36f,2.30f,w,d,4,Surface.TimberRed);
        Box(Surface.Timber,0,.37f,d*.45f,w,.45f,.19f);
        Hip(2.49f,w+.76f,d+.82f,w*.67f,.79f,tile,.045f);
    }

    static void WardSide(float length)
    {
        Box(Surface.Foundation,0,.08f,0,length,.21f,.68f);
        Box(Surface.Plaster,0,.27f,0,length,1.04f,.49f);
        Box(Surface.Timber,0,1.28f,0,length,.12f,.58f);
        Box(Surface.Slate,0,1.39f,0,length+.19f,.12f,.75f);
        int count=Mathf.RoundToInt(length/2.3f);
        for(int i=0;i<=count;i++)
        {
            float x=(i/(float)count-.5f)*length;
            Box(Surface.Foundation,x,.12f,0,.30f,1.37f,.67f);
            Box(Surface.Capstone,x,1.49f,0,.41f,.10f,.75f);
        }
    }

    static void Pot(float x,float z,float r)
    {
        Ends(Surface.Umber,P(x,.12f,z),P(x,.28f,z),r*.74f);
        Ends(Surface.Umber,P(x,.28f,z),P(x,.61f,z),r);
        Ends(Surface.Brass,P(x,.63f,z),P(x,.70f,z),r*.78f);
        Ends(Surface.Lattice,P(x,.70f,z),P(x,.71f,z),r*.50f);
    }

    static void Tree(float x,float z,float height)
    {
        Box(Surface.Capstone,x,.09f,z,1.41f,.15f,1.31f);
        Box(Surface.Earth,x,.24f,z,1.20f,.035f,1.11f);
        Ends(Surface.Plant,P(x,.27f,z),P(x-.09f,height*.73f,z+.06f),.101f,5);
        foreach(float s in signs)
        {
            Ends(Surface.Plant,P(x-.04f,height*.51f,z),P(x+s*.52f,height*.79f,z+s*.24f),.054f,5);
            Place(x+s*.47f,z+s*.30f,s*25,()=>
            {
                Plinth(Surface.Foliage,height*.72f,height*.88f,.70f,.60f,1.18f,.99f);
                Plinth(Surface.Foliage,height*.88f,height*.99f,1.18f,.99f,.35f,.42f);
            });
        }
        Place(x-.13f,z+.15f,38,()=>
        {
            Plinth(Surface.Foliage,height*.80f,height*.94f,1.07f,.98f,1.52f,1.34f);
            Plinth(Surface.Foliage,height*.94f,height*1.08f,1.52f,1.34f,.44f,.52f);
        });
    }

    static void MarketStall(float x,float z,float angle,Surface cloth)
    {
        Place(x,z,angle,()=>
        {
            foreach(float a in signs) foreach(float b in signs)
                Box(Surface.Timber,a*1.05f,.10f,b*.66f,.11f,1.27f,.11f);
            Box(Surface.Timber,0,.60f,0,2.10f,.15f,1.14f);
            Box(Surface.Timber,0,1.31f,0,.12f,.39f,1.52f);
            foreach(float s in signs)
            {
                var a=P(0,1.69f,-.84f);
                var b=P(s*1.25f,1.34f,-.84f);
                var c=P(s*1.25f,1.34f,.84f);
                var d=P(0,1.69f,.84f);
                drawing.Quad(cloth,a,b,c,d,Vector3.up);
                drawing.Quad(cloth,d,c,b,a,Vector3.down);
                Box(cloth,s*1.25f,1.18f,0,.055f,.16f,1.68f);
                Box(Surface.Linen,s*.49f,.74f,0,.45f,.23f,.31f);
            }
        });
    }

    static void Design()
    {
        sections.Clear();
        frame=Matrix4x4.identity;
        float w=originalVisual.size.x,d=originalVisual.size.z;
        Part("Ground/Embedded Stone Footing",()=>Plinth(Surface.Foundation,FootingBottom,originalVisual.min.y,w-6.20f,d-6.20f,w-.35f,d-.35f));
        Part("Ground/Courts",()=>
        {
            Box(Surface.Foundation,0,originalVisual.min.y,0,w,.066f,d);
            Box(Surface.Earth,0,.066f,0,w-.34f,.045f,d-.34f);
            Box(Surface.Avenue,0,.111f,(-d/2+CourtEntryZ)/2,3.47f,.051f,d/2+CourtEntryZ);
            Box(Surface.Avenue,0,.111f,CrossStreetZ,w-.13f,.050f,3.28f);
            Box(Surface.Avenue,0,.111f,RearStreetZ,33.70f,.051f,2.24f);
            Box(Surface.Avenue,0,.111f,(d/2+RearStreetZ)/2,3.26f,.051f,d/2-RearStreetZ);
            foreach(float s in signs)
            {
                Box(Surface.Avenue,s*12.75f,.111f,7.48f,1.53f,.052f,20.53f);
                Box(Surface.Avenue,s*2.04f,.112f,-11.75f,.24f,.058f,12.45f);
                Box(Surface.Avenue,s*10.42f,.112f,-11.10f,11.84f,.031f,10.06f);
                Box(Surface.Avenue,s*2.72f,.112f,-21.13f,1.64f,.054f,2.21f);
            }
        });
        Part("Defences/South",()=>Place(0,-FrontWallZ,0,()=>
        {
            Rampart(-18.6f,-5.18f); Rampart(5.18f,18.6f);
            Gate(10.36f,3.10f,3.51f,Surface.BrownTile,true);
        }));
        Part("Defences/North",()=>Place(0,FrontWallZ,180,()=>
        {
            Rampart(-18.6f,-2.86f); Rampart(2.86f,18.6f);
            Gate(5.72f,2.93f,3.05f,Surface.Slate);
        }));
        foreach(float side in signs)
        {
            Part(side>0?"Defences/East":"Defences/West",()=>
                Place(side*SideWallX,CrossStreetZ,side>0?-90:90,()=>
                {
                    float low=side>0?-16.25f:-24.95f,high=side>0?24.95f:16.25f;
                    Rampart(low,-2.83f); Rampart(2.83f,high);
                    Gate(5.66f,2.63f,2.96f,Surface.BrownTile);
                }));
            Part(side>0?"Defences/Southeast Bastion":"Defences/Southwest Bastion",()=>
                Place(side*18.1f,-19.85f,0,()=>
                {
                    float outer=Mathf.Min(3.79f,(originalVisual.max.x-18.1f)*2-.015f);
                    Box(Surface.Foundation,0,.08f,0,outer,.28f,3.82f);
                    Plinth(Surface.Granite,.32f,3.96f,outer,3.77f,3.1f,3.12f);
                    Box(Surface.Capstone,0,3.89f,0,3.37f,.27f,3.39f);
                    foreach(float s in signs)
                    {
                        Box(Surface.Granite,0,4.16f,s*1.46f,3.37f,.31f,.30f);
                        Box(Surface.Granite,s*1.54f,4.16f,0,.30f,.31f,3.38f);
                        for(int i=-1;i<=1;i++)
                            Box(Surface.Capstone,i*1.15f,4.46f,s*1.46f,.47f,.29f,.30f);
                    }
                }));
            Part(side>0?"Landmarks/Northeast Arrow Tower":"Landmarks/Northwest Arrow Tower",()=>
                Place(side*16.75f,18.64f,side<0?180:0,()=>Watchtower(originalVisual.max.y)));
        }
        Part("Landmarks/Inner Ward Gate",()=>Place(0,CourtEntryZ,0,()=>
        {
            Place(-6.08f,0,0,()=>WardSide(7.86f));
            Place(6.08f,0,0,()=>WardSide(7.86f));
            foreach(float side in signs)
            {
                Box(Surface.Foundation,side*1.89f,.075f,0,.57f,.28f,1.08f);
                Box(Surface.TimberRed,side*1.89f,.30f,0,.34f,2f,.34f);
                Box(Surface.Timber,side*1.89f,2.18f,0,.61f,.27f,.52f);
            }
            Box(Surface.Timber,0,2.35f,0,4.36f,.26f,.66f);
            Hip(2.59f,5.08f,1.93f,2.89f,.83f,Surface.Slate,.048f);
        }));
        Part("Landmarks/Terraced Prefectural Hall",()=>
        {
            Box(Surface.Avenue,0,.111f,8.73f,19.95f,.055f,15.30f);
            Place(0,10.72f,0,()=>
            {
                Box(Surface.Foundation,0,.15f,0,14.9f,.27f,10.7f);
                Plinth(Surface.Granite,.40f,1.21f,14.76f,10.56f,14.40f,10.20f);
                Box(Surface.Capstone,0,1.18f,0,14.59f,.19f,10.43f);
                Plinth(Surface.Granite,1.35f,2.06f,12.75f,8.49f,12.47f,8.21f);
                Box(Surface.Capstone,0,2.02f,0,12.58f,.18f,8.33f);
                Steps(0,-7.32f,5.48f,.16f,1.21f,2.17f,6);
                Steps(0,-5.11f,4.18f,1.37f,.83f,1.03f,5);
                foreach(float s in signs)
                {
                    Box(Surface.Capstone,s*2.95f,.18f,-6.22f,.35f,.64f,2.14f);
                    Box(Surface.Capstone,s*2.26f,1.38f,-4.69f,.31f,.47f,1.14f);
                    Place(s*5.01f,-1.05f,90,()=>
                    {
                        Box(Surface.Capstone,0,2.22f,0,5.87f,.24f,.48f);
                    });
                }
                Hall(2.21f,11.37f,6.28f,3.47f,2.82f,5,Surface.OchreTile,true);
            });
        });
        foreach(float side in signs)
        {
            Part(side>0?"Courtyards/East Colonnade":"Courtyards/West Colonnade",()=>
            {
                Place(side*9.1f,9.53f,90,()=>Gallery(10.55f,1.70f,Surface.BrownTile));
                Place(side*5.94f,3.20f,0,()=>Tree(0,0,2.08f));
                Place(side*11.12f,14.93f,0,()=>Tree(0,0,2.22f));
                Place(side*9.94f,5.76f,90,()=>WardSide(9.42f));
            });
        }
        Part("Courtyards/West Market Ward",()=>
        {
            Place(-10.7f,-16.12f,180,()=>Hall(.41f,8.71f,3.85f,1.98f,1.16f,3,Surface.BrownTile,true));
            Place(-15.07f,-10.21f,90,()=>Gallery(6.35f,2.16f,Surface.Slate));
            MarketStall(-8.01f,-10.04f,90,Surface.Umber);
            MarketStall(-11.71f,-8.89f,0,Surface.Linen);
            Pot(-8.04f,-13.19f,.43f); Pot(-9.16f,-13.11f,.27f); Pot(-12.93f,-12.91f,.31f);
            Tree(-5.03f,-15.05f,2.04f);
            Place(-10.78f,-7.01f,0,()=>WardSide(11.34f));
        });
        Part("Courtyards/East Garrison Ward",()=>
        {
            Place(10.95f,-15.93f,180,()=>Hall(.47f,10.04f,4.34f,2.16f,1.28f,5,Surface.Slate,true));
            Place(15.02f,-10.02f,-90,()=>Gallery(6.69f,2.14f,Surface.BrownTile));
            Place(9.68f,-9.24f,0,()=>
            {
                Box(Surface.Earth,0,.13f,0,5.38f,.04f,3.63f);
                foreach(float side in signs)
                {
                    Box(Surface.Timber,side*1.35f,.17f,-.76f,.17f,1.21f,.17f);
                    Box(Surface.Brass,side*1.35f,.89f,-.89f,.62f,.52f,.09f);
                    Box(Surface.TimberRed,side*1.35f,1.00f,-.95f,.33f,.29f,.03f);
                }
            });
            Tree(5.43f,-14.85f,2.18f);
            Place(10.85f,-7.01f,0,()=>WardSide(11.12f));
        });
        Part("Courtyards/Filing Office and Granary",()=>
        {
            Place(-15.10f,6.22f,90,()=>Hall(.40f,6.68f,3.34f,1.85f,1.08f,3,Surface.BrownTile,true));
            Place(15.20f,5.43f,-90,()=>Hall(.43f,6.91f,3.24f,2.08f,1.05f,3,Surface.Slate,true));
            Place(-15.07f,12.54f,90,()=>Hall(.59f,4.18f,3.19f,1.87f,.98f,3,Surface.Slate,false));
            Place(15.08f,12.12f,-90,()=>Hall(.52f,4.42f,3.07f,1.92f,.90f,3,Surface.BrownTile,true));
            Pot(13.3f,9.15f,.36f);Pot(-13.55f,9.71f,.34f);
        });
    }
}
