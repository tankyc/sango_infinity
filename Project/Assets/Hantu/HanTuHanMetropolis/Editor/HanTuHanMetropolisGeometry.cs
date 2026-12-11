using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

public static partial class HanTuHanMetropolisBuild
{
    enum Surface
    {
        Granite, Foundation, Capstone, Avenue, Earth,
        Plaster, Timber, TimberRed, Lattice, Slate, BrownTile, OchreTile,
        Ridge, Iron, Brass, Linen, Umber, Plant, Foliage
    }

    sealed class Section
    {
        readonly List<Vector3> positions = new List<Vector3>();
        readonly List<Vector3> normals = new List<Vector3>();
        readonly List<Vector2> uv = new List<Vector2>();
        readonly List<Vector2> textureLayer = new List<Vector2>();
        readonly List<int> indices = new List<int>();

        public void Quad(Surface surface, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal,
            Vector2? mapA = null, Vector2? mapB = null, Vector2? mapC = null, Vector2? mapD = null)
        {
            int index = positions.Count;
            var transformed = new[] {a,b,c,d}.Select(p => frame.MultiplyPoint3x4(p)).ToArray();
            Vector3 n = frame.MultiplyVector(normal).normalized;
            positions.AddRange(transformed);
            normals.AddRange(Enumerable.Repeat(n,4));
            for (int i = 0; i < 4; i++)
            {
                Vector2? authored = i == 0 ? mapA : i == 1 ? mapB : i == 2 ? mapC : mapD;
                uv.Add(authored ?? WorldUV(surface, transformed[i], n));
                textureLayer.Add(new Vector2((int)surface,0));
            }
            if (Vector3.Dot(Vector3.Cross(b-a,c-a),normal)>0)
                indices.AddRange(new[] {index,index+1,index+2,index,index+2,index+3});
            else
                indices.AddRange(new[] {index,index+2,index+1,index,index+3,index+2});
        }

        public Mesh Save(string name)
        {
            var mesh = new Mesh {
                name = name,
                indexFormat = positions.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16
            };
            mesh.SetVertices(positions);
            mesh.SetNormals(normals);
            mesh.SetUVs(0,uv);
            mesh.SetUVs(1,textureLayer);
            mesh.SetTriangles(indices,0,true);
            return mesh;
        }
    }

    static readonly Dictionary<string, Section> sections = new Dictionary<string, Section>();
    static readonly float[] signs = {-1,1};
    static Section drawing;
    static Matrix4x4 frame = Matrix4x4.identity;

    static Vector3 P(float x, float y, float z) => new Vector3(x,y,z);

    static Vector2 WorldUV(Surface s, Vector3 p, Vector3 n)
    {
        if (Mathf.Abs(n.y) > .7f)
            return new Vector2(p.x / 4f,p.z / 3.2f);
        float horizontal = Mathf.Abs(n.z) > Mathf.Abs(n.x) ? p.x : p.z;
        if (s == Surface.Timber || s == Surface.TimberRed || s == Surface.Lattice)
            return new Vector2(horizontal*.48f,p.y/3.1f);
        return new Vector2(horizontal/4f,p.y/2.42f);
    }

    static void Part(string name, Action paint)
    {
        Section prior = drawing;
        if (!sections.TryGetValue(name,out drawing)) sections[name] = drawing = new Section();
        try {paint();}
        finally {drawing = prior;}
    }

    static void Place(float x, float z, float heading, Action paint)
    {
        Matrix4x4 prior = frame;
        frame *= Matrix4x4.TRS(P(x,0,z), Quaternion.Euler(0,heading,0), Vector3.one);
        try {paint();}
        finally {frame = prior;}
    }

    static void Box(Surface surface, float x, float y, float z, float width, float height, float depth)
    {
        float left=x-width*.5f, right=x+width*.5f, near=z-depth*.5f, far=z+depth*.5f, top=y+height;
        drawing.Quad(surface,P(left,y,near),P(right,y,near),P(right,top,near),P(left,top,near),Vector3.back);
        drawing.Quad(surface,P(right,y,near),P(right,y,far),P(right,top,far),P(right,top,near),Vector3.right);
        drawing.Quad(surface,P(right,y,far),P(left,y,far),P(left,top,far),P(right,top,far),Vector3.forward);
        drawing.Quad(surface,P(left,y,far),P(left,y,near),P(left,top,near),P(left,top,far),Vector3.left);
        drawing.Quad(surface,P(left,top,near),P(right,top,near),P(right,top,far),P(left,top,far),Vector3.up);
        drawing.Quad(surface,P(right,y,near),P(left,y,near),P(left,y,far),P(right,y,far),Vector3.down);
    }

    static Vector3[] Ring(float y,float w,float d) =>
        new[]{P(-w*.5f,y,-d*.5f),P(w*.5f,y,-d*.5f),P(w*.5f,y,d*.5f),P(-w*.5f,y,d*.5f)};

    static void Plinth(Surface surface,float low,float high,float width,float depth,float upperWidth,float upperDepth)
    {
        var lower=Ring(low,width,depth);
        var upper=Ring(high,upperWidth,upperDepth);
        for (int i=0;i<4;i++)
        {
            int j=(i+1)%4;
            Vector3 normal=Vector3.Cross(upper[i]-lower[i],lower[j]-lower[i]).normalized;
            drawing.Quad(surface,lower[i],lower[j],upper[j],upper[i],normal);
        }
        drawing.Quad(surface,upper[0],upper[1],upper[2],upper[3],Vector3.up);
    }

    static void Ends(Surface surface,Vector3 a,Vector3 b,float radius,int sides=8,bool capStart=true,bool capEnd=true)
    {
        Vector3 axis=(b-a).normalized;
        Vector3 reference=Mathf.Abs(axis.y)>.95f?Vector3.forward:Vector3.up;
        Vector3 one=Vector3.Cross(axis,reference).normalized;
        Vector3 two=Vector3.Cross(axis,one).normalized;
        for (int i=0;i<sides;i++)
        {
            float a0=i*Mathf.PI*2/sides,a1=(i+1)*Mathf.PI*2/sides;
            Vector3 pa=one*Mathf.Cos(a0)+two*Mathf.Sin(a0),pb=one*Mathf.Cos(a1)+two*Mathf.Sin(a1);
            drawing.Quad(surface,a+pa*radius,a+pb*radius,b+pb*radius,b+pa*radius,(pa+pb).normalized);
            if(capStart)drawing.Quad(surface,a,a+pa*radius,a+pb*radius,a,-axis);
            if(capEnd)drawing.Quad(surface,b,b+pb*radius,b+pa*radius,b,axis);
        }
    }

    static void Rail(float y,float width,float depth,Surface surface)
    {
        foreach(float side in signs)
        {
            Box(surface,0,y+.46f,side*depth*.5f,width,.11f,.12f);
            Box(surface,side*width*.5f,y+.46f,0,.12f,.11f,depth);
            Box(surface,0,y+.08f,side*depth*.5f,width,.08f,.085f);
            Box(surface,side*width*.5f,y+.08f,0,.085f,.08f,depth);
            for(int i=0;i<=8;i++)
            {
                Box(surface,(i/8f-.5f)*width,y,side*depth*.5f,.11f,.60f,.11f);
                if(i>0 && i<8)
                    Box(surface,side*width*.5f,y,(i/8f-.5f)*depth,.11f,.60f,.11f);
            }
        }
    }

    static void Hip(float eaves,float width,float depth,float ridge,float height,Surface tile,float corner=.09f)
    {
        float[] edge = {0,.29f,.55f,.78f,1};
        float[] profile = {0,.192f,.409f,.664f,1};
        Vector3 Vertex(int side,int row,float unit)
        {
            float w=Mathf.Lerp(width,ridge,edge[row])*.5f;
            float d=Mathf.Lerp(depth,.12f,edge[row])*.5f;
            float u=2*unit-1;
            float y=eaves+profile[row]*height+corner*Mathf.Pow(Mathf.Abs(u),4)*Mathf.Pow(1-edge[row],2);
            switch(side)
            {
                case 0:return P(u*w,y,-d);
                case 1:return P(w,y,u*d);
                case 2:return P(-u*w,y,d);
                default:return P(-w,y,-u*d);
            }
        }

        for(int side=0;side<4;side++)
        {
            Vector3 outside=side==0?Vector3.back:side==1?Vector3.right:side==2?Vector3.forward:Vector3.left;
            float eaveLength=side%2==0?width:depth;
            int strips = Mathf.CeilToInt(eaveLength/1.1f);
            for(int strip=0;strip<strips;strip++)
            {
                float first=(float)strip/strips, next=(float)(strip+1)/strips;
                var a=Vertex(side,0,first);
                var b=Vertex(side,0,next);
                Vector3 lip=Vector3.up*.14f;
                drawing.Quad(Surface.Ridge,a-lip,b-lip,b,a,outside);
                drawing.Quad(Surface.Timber,a-lip,b-lip,b-lip-outside*.46f,a-lip-outside*.46f,Vector3.down);
                float v=0;
                for(int row=0;row<edge.Length-1;row++)
                {
                    a=Vertex(side,row,first);
                    b=Vertex(side,row,next);
                    var c=Vertex(side,row+1,next);
                    var d=Vertex(side,row+1,first);
                    Vector3 normal=Vector3.Cross(d-a,b-a).normalized;
                    if(normal.y<0) normal=-normal;
                    float u0=first*eaveLength/1.75f,u1=next*eaveLength/1.75f;
                    float run=(Vector3.Distance(a,d)+Vector3.Distance(b,c))*.5f/1.25f;
                    drawing.Quad(tile,a,b,c,d,normal,new Vector2(u0,v),new Vector2(u1,v),
                        new Vector2(u1,v+run),new Vector2(u0,v+run));
                    v+=run;
                }
            }

            for(int row=0;row<edge.Length-1;row++)
            {
                var a=Vertex(side,row,0)+Vector3.up*.025f;
                var b=Vertex(side,row+1,0)+Vector3.up*.025f;
                Ends(Surface.Ridge,a,b,.075f,5,false,false);
            }
            int rafters=Mathf.RoundToInt(eaveLength/.47f);
            for(int i=1;i<rafters;i++)
            {
                Vector3 end=Vertex(side,0,(float)i/rafters)-Vector3.up*.137f;
                Ends(Surface.TimberRed,end,end-outside*.39f,.054f,5,true,false);
            }
        }
        Box(Surface.Ridge,0,eaves+height-.02f,0,ridge+.26f,.18f,.24f);
        foreach(float s in signs) Box(Surface.Ridge,s*(ridge*.5f+.065f),eaves+height+.105f,0,.16f,.09f,.22f);
    }

    static void Steps(float x,float z,float width,float footY,float rise,float run,int count)
    {
        for(int i=0;i<count;i++)
        {
            float level=rise*(i+1)/count;
            float depth=run*(count-i)/count;
            Box(Surface.Capstone,x,footY+level-rise/count,z+run-depth/2,width,rise/count,depth);
        }
    }

    static void SquarePosts(float floor,float top,float width,float depth,int bays,Surface surface)
    {
        foreach(float side in signs)
        {
            for(int i=0;i<=bays;i++)
            {
                float x=(i/(float)bays-.5f)*width,z=side*depth/2;
                Box(Surface.Capstone,x,floor,z,.53f,.14f,.53f);
                Box(surface,x,floor+.14f,z,.27f,top-floor-.14f,.27f);
                Box(Surface.Timber,x,top-.22f,z,.51f,.22f,.44f);
                Box(surface,x,top-.07f,z,.72f,.15f,.54f);
            }
            Box(Surface.Timber,0,top-.02f,side*depth/2,width+.46f,.25f,.26f);
            Box(Surface.Timber,side*width/2,top-.02f,0,.26f,.25f,depth+.50f);
        }
    }

    static void Window(float x,float y,float z,float w,float h)
    {
        Box(Surface.Timber,x,y,z,w+.15f,h+.14f,.13f);
        Box(Surface.Lattice,x,y+.06f,z-.081f,w,h,.049f);
        for(int i=1;i<5;i++)
            Box(Surface.TimberRed,x+w*(i/5f-.5f),y+.06f,z-.118f,.055f,h,.034f);
        Box(Surface.TimberRed,x,y+h*.56f,z-.13f,w,.053f,.04f);
    }

    static void Hall(float floor,float w,float d,float height,float rise,int bays,Surface tile,bool porch)
    {
        float wallFront=-d*.5f+(porch?.66f:.11f);
        float wallBack=d*.5f-.15f;
        Box(Surface.Capstone,0,floor-.12f,0,w+.43f,.12f,d+.39f);
        Box(Surface.Plaster,0,floor+.03f,(wallFront+wallBack)/2,w-.13f,height-.10f,wallBack-wallFront);
        Box(Surface.Timber,0,floor+.03f,wallFront,w-.07f,.26f,.12f);
        for(int i=0;i<bays;i++)
        {
            float bayWidth=w/bays;
            float x=(i+.5f)*bayWidth-w/2;
            if(i==bays/2)
            {
                Box(Surface.Timber,x,floor+.05f,wallFront-.07f,bayWidth*.76f,height*.81f,.17f);
                Box(Surface.TimberRed,x,floor+.10f,wallFront-.172f,bayWidth*.64f,height*.73f,.06f);
                Box(Surface.Iron,x,floor+.10f,wallFront-.216f,.04f,height*.72f,.03f);
                foreach(float s in signs)
                    Ends(Surface.Brass,P(x+s*.12f,floor+height*.32f,wallFront-.219f),
                        P(x+s*.12f,floor+height*.32f,wallFront-.245f),.072f,8);
            }
            else Window(x,floor+height*.31f,wallFront-.01f,bayWidth*.65f,height*.42f);
        }
        foreach(float s in signs)
            Box(Surface.TimberRed,s*(w*.5f-.025f),floor+.04f,.03f,.11f,height-.12f,d-.42f);
        SquarePosts(floor,floor+height,w,d,bays,Surface.TimberRed);
        Hip(floor+height+.17f,w+1.03f,d+1.18f,w*.55f,rise,tile);
    }
}
