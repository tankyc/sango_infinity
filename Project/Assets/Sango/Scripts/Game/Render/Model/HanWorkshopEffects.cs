using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using static UnityEngine.Mathf;

namespace Sango.Render.Model
{
    // 由设施的可见性控制器驱动。每座可见设施合成一张动态网格，粒子按时间求值，
    // 恢复显示时无需补算中间帧，也不会消耗战斗或地图的随机数。
    public sealed class HanWorkshopEffects
    {
        enum Activity { None, Furnace, Mint, Woodwork, Shipyard, Granary, Farm, Stable, Brazier, Shrine, Garden, Pond }

        static Activity Kind(string id)
        {
            switch (id)
            {
                case "4612": case "4709": case "forge_3": return Activity.Furnace;
                case "4636": return Activity.Mint;
                case "4616": case "workshop_2": case "workshop_3": return Activity.Woodwork;
                case "4638": case "shipyard_2": case "shipyard_3": return Activity.Shipyard;
                case "4614": return Activity.Granary;
                case "4626": case "4705": case "farm_3": case "4701": return Activity.Farm;
                case "4618": case "4711": case "stable_3": return Activity.Stable;
                case "4665": return Activity.Brazier;
                case "shrine": case "ancestral_hall": return Activity.Shrine;
                case "4675": case "4685": return Activity.Garden;
                case "4680": return Activity.Pond;
                default: return Activity.None;
            }
        }

        public static bool Supports(string id) => Kind(id) != Activity.None;

        readonly Transform root;
        readonly string id;
        readonly Activity activity;
        Mesh mesh;
        MeshRenderer renderer;
        bool visible = true, hasGeometry, disposed;
        Vector3 right, up;
        float t;

        static Material material;
        static int users;
        // SetVertices 等会复制数据到各自的 Mesh。主线程依次构建，所有设施复用同一套暂存区。
        static readonly List<Vector3> positions = new List<Vector3>(512);
        static readonly List<Color32> colors = new List<Color32>(512);
        static readonly List<int> triangles = new List<int>(1280);

        public HanWorkshopEffects(Transform root, string id)
        {
            this.root = root;
            this.id = id;
            activity = Kind(id);
        }

        public void SetVisible(bool value)
        {
            if (visible == value) return;
            visible = value;
            if (renderer) renderer.enabled = value && hasGeometry;
        }

        bool Prepare()
        {
            if (!material)
            {
                var shader = Shader.Find("Sango/Particles/Alpha Blended");
                if (!shader || !shader.isSupported) shader = Shader.Find("Sprites/Default");
                if (!shader || !shader.isSupported) return false;
                material = new Material(shader) { name = "Han workshop particles", hideFlags = HideFlags.DontSave };
                if (material.HasProperty("_InvFade")) material.SetFloat("_InvFade", 6f);
            }
            if (!mesh)
            {
                mesh = new Mesh { name = "Han workshop activity", hideFlags = HideFlags.DontSave };
                mesh.MarkDynamic();
                users++;
            }
            if (!renderer)
            {
                var node = new GameObject("Workshop effects") { layer = HanFacilityMotion.EffectsLayer, hideFlags = HideFlags.DontSave };
                node.transform.SetParent(root, false);
                node.AddComponent<MeshFilter>().sharedMesh = mesh;
                renderer = node.AddComponent<MeshRenderer>();
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.lightProbeUsage = LightProbeUsage.Off;
                renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
                renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            }
            renderer.sharedMaterial = material;
            return true;
        }

        static void Release(UnityEngine.Object resource)
        {
            if (!resource) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(resource);
            else UnityEngine.Object.DestroyImmediate(resource);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (renderer)
            {
                renderer.enabled = false;
                Release(renderer.gameObject);
            }
            if (ReferenceEquals(mesh, null)) return;
            Release(mesh);
            if (--users == 0)
            {
                Release(material);
                material = null;
            }
        }

        // 和烘焙器相同，把临街 -Z 方向旋到地图 +X。
        static Vector3 P(float x,float y,float z) => new Vector3(-z,y,x);

        // 与行人图集的木匠落锤帧对齐，错开相邻地块的作业节奏。
        static float WorkCycle(Transform root, float time)
        {
            Vector3 pos = root.position;
            return Repeat(time / 1.2f + (pos.x * .117f + pos.z * .063f), 1f);
        }

        public void Tick(Camera camera, float time)
        {
            if (disposed || !visible || !camera || !root || activity == Activity.None) return;
            if ((!renderer || !material) && !Prepare()) return;
            var view = camera.transform;
            right = root.InverseTransformDirection(view.right);
            up = root.InverseTransformDirection(view.up);
            Vector3 pos = root.position;
            t = time + Repeat(pos.x * .163f + pos.z * .073f, 13f);
            positions.Clear();
            colors.Clear();
            triangles.Clear();

            switch (activity)
            {
                case Activity.Furnace:
                    Kiln(-4.67f, -1.58f, id == "4612" ? 6.44f : 8.71f, 1f);
                    if (id != "4612") Kiln(5.07f, 3.77f, id == "4709" ? 6.31f : 9.48f, .9f);
                    if (id == "forge_3") Kiln(-.57f, 5.55f, 6.11f, .7f);
                    Soft(P(1.72f,1,-5.61f), 3.14f, 1.35f, new Color(1,.46f,.06f,.48f+.19f*Sin(t*9)));
                    Scatter(P(1.72f,1,-5.61f), Repeat(t*.87f,1), true);
                    break;
                case Activity.Mint:
                    Kiln(-5.65f,-.03f,8.33f,.86f);
                    Kiln(5.93f,1.64f,6.33f,.8f);
                    // 钱模与五摞铜钱依次反光。
                    float step = Repeat(t*2.37f, 9);
                    int i = FloorToInt(step);
                    if (i < 6)
                        Glint(i == 0 ? P(-1.21f,1.39f,-5.13f) : P(2.88f+i*.82f,.91f+i*.44f,-2.95f-i*.65f),
                            Sin(PI*(step-i)));
                    break;
                case Activity.Woodwork:
                case Activity.Shipyard:
                    Scatter(activity == Activity.Woodwork ? P(6.46f,.89f,-3.98f) : P(-3.73f,.61f,-6.66f),
                        WorkCycle(root,time)*2.1f, false);
                    break;
                case Activity.Granary:
                    Birds(P(-3.64f,11.5f,2.94f), P(3.07f,9.85f,1.45f));
                    Chaff(P(-4.2f,1.65f,-5.15f));
                    break;
                case Activity.Farm:
                    Chaff(P(-4.1f,id == "4705" || id == "farm_3" ? 1.52f : 1.1f,-3.67f));
                    if (id == "farm_3")
                    {
                        Ripple(P(6.94f,.34f,6.65f),1.02f);
                        Splash(P(5.32f,.36f,6.65f));
                    }
                    else if (id == "4705") Ripple(P(.47f,.34f,-4.13f),.42f);
                    else Birds(P(3.23f,.87f,-4.1f), P(5.36f,1.27f,2.63f));
                    break;
                case Activity.Stable:
                    Ripple(P(-4.37f,1.39f,-5.19f),.75f);
                    float dust = Repeat(t*.35f,1);
                    Soft(P(-.85f+dust,.61f+dust,-2.41f),1.34f*dust,.8f*dust,
                        new Color(.9f,.72f,.48f,.43f*Sin(PI*dust)));
                    break;
                case Activity.Brazier:
                    for (int x=-1; x<=1; x+=2)
                    for (int z=-1; z<=1; z+=2)
                        Fire(P(x*5.31f,4.49f,z*5.47f),.68f);
                    break;
                case Activity.Shrine:
                    for (int side=-1; side<=1; side+=2)
                    {
                        var basePoint=P(side*2.96f,3.21f,-3.22f);
                        Fire(basePoint,.57f);
                        Smoke(basePoint,.53f);
                    }
                    break;
                case Activity.Garden:
                    Leaves(id == "4675" ? P(6.43f,5.52f,-2.07f) : P(1.86f,4.05f,-.46f));
                    break;
                case Activity.Pond:
                    Leaves(P(-6.81f,4.61f,-.94f));
                    Ripple(P(4.92f,.44f,-3.6f),1.54f);
                    Ripple(P(-1.29f,.44f,-2.26f),1.21f);
                    break;
            }

            hasGeometry = triangles.Count != 0;
            if (renderer.enabled != hasGeometry) renderer.enabled = hasGeometry;
            if (!hasGeometry) return;
            mesh.Clear();
            mesh.SetVertices(positions);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles,0,false);
            mesh.bounds = new Bounds(Vector3.up * 9, new Vector3(24,24,24));
        }

        static int Vertex(Vector3 point, Color color)
        {
            positions.Add(point);
            colors.Add(color);
            return positions.Count-1;
        }

        static void Tri(int a,int b,int c)
        {
            triangles.Add(a);
            triangles.Add(b);
            triangles.Add(c);
        }

        void Diamond(Vector3 p, Vector3 w, Vector3 h, Color color)
        {
            int n = Vertex(p-w,color);
            Vertex(p+h,color);
            Vertex(p+w,color);
            Vertex(p-h,color);
            Tri(n,n+1,n+2);
            Tri(n,n+2,n+3);
        }

        static readonly Vector2[] rim = {
            Vector2.right, new Vector2(.707f,.707f), Vector2.up, new Vector2(-.707f,.707f),
            Vector2.left, new Vector2(-.707f,-.707f), Vector2.down, new Vector2(.707f,-.707f)
        };

        // 透明边缘的顶点色扇面，炉火、浮尘、烟团在同一材质中绘制。
        void Soft(Vector3 p,float w,float h,Color color)
        {
            int center=Vertex(p,color);
            color.a=0;
            for (int i=0;i<rim.Length;i++)
            {
                Vertex(p+right*(w*rim[i].x)+up*(h*rim[i].y),color);
                Tri(center,center+1+i,center+1+(i+1)%rim.Length);
            }
        }

        void Glint(Vector3 p, float k)
        {
            var glint=new Color(1,.94f,.62f,.95f*k);
            Soft(p,1.27f*k,1.27f*k,glint);
            Diamond(p,right*(.15f*k),up*k,glint);
            Diamond(p,right*(.89f*k),up*(.15f*k),glint);
        }

        void Kiln(float x,float z,float height,float scale)
        {
            var p=P(x,height+.43f,z);
            Smoke(p,scale);
            Fire(p,scale);
            // 炉膛在窑脚，明暗随高处火舌变化。
            Soft(P(x,1.24f,z-2.88f*scale-.54f),1.6f*scale,1.33f,
                new Color(1,.38f,.04f,.65f+.21f*Sin(11*t+x)));
        }

        void Fire(Vector3 p,float scale)
        {
            float phase=t*11+p.z;
            float pulse=.5f+.3f*Sin(phase)+.2f*Sin(phase*1.61f);
            var position=p+up*(.43f*scale);
            Soft(position,(1.89f+pulse)*scale,(1.56f+pulse)*scale,new Color(1,.3f,.02f,.67f));
            for (int i=-1;i<=1;i++)
            {
                float f=phase+i*2.5f;
                var tip=position+scale*(right*(i*.49f+.18f*Sin(f))+up*(.49f+.24f*Cos(f)));
                Diamond(tip,right*(.46f*scale),scale*(up*(.84f+.36f*Cos(f))+right*.17f),
                    new Color(1,.38f+.29f*pulse,.05f,.84f));
            }
            Soft(position,.96f*scale,1.28f*scale,new Color(1,1,.63f,.94f));
            for (int i=0;i<3;i++)
            {
                float u=Repeat(1.28f*t+.37f*i+p.z*.23f,1);
                var spark=p+scale*(Vector3.up*(1.45f+3.07f*u)+right*(.71f*Sin(5*u+i*4)+u));
                Diamond(spark,right*.112f,up*.29f,new Color(1,.79f,.26f,1-u));
            }
        }

        void Smoke(Vector3 p,float scale)
        {
            for (int i=0;i<8;i++)
            {
                float u=Repeat(.33f*t+i*.125f+p.z*.06f,1);
                float curl=t*2+i*2.4f;
                var drift=P(3.16f*u*u+.51f*Sin(curl),.8f+u*8.97f,.68f*Cos(curl*.67f));
                float radius=scale*(1.21f+1.42f*u);
                float gray=.29f+.57f*u;
                Soft(p+drift*scale,radius,radius*.92f,new Color(gray,gray*.97f,gray*.94f,.61f*(1-u)));
            }
        }

        // 手锤落下时，木屑或火星受初速度和重力影响向外迸溅。
        void Scatter(Vector3 p,float u,bool sparks)
        {
            if (u>=1) return;
            if (sparks) Glint(p,Max(0,1-u*4));
            else Soft(p+Vector3.up*u,1.39f+u,1.23f+u,new Color(.95f,.78f,.53f,.5f*(1-u)));
            for (int i=0;i<9;i++)
            {
                float a=i*2.4f;
                float lift=(sparks ? 2.14f : 1.47f)+.56f*Sin(2*a);
                Vector3 d=P(Cos(a),0,Sin(a));
                var point=p+d*(u*(1.74f+.45f*Cos(a*7)))+Vector3.up*(4*lift*u*(1-u));
                Vector3 axis=right*Cos(a+u*9)+up*Sin(a+u*9);
                var color=sparks ? new Color(1,.87f-u*.51f,.18f,1-u*u)
                    : new Color(1,.75f,.38f,.94f*(1-u*u));
                Diamond(point,axis*.245f,Vector3.Cross(axis,Vector3.Cross(right,up))*.105f,color);
            }
        }

        void Chaff(Vector3 p)
        {
            for (int i=0;i<8;i++)
            {
                float u=Repeat(t*.48f+i*.125f,1);
                var point=p+P(3.72f*u-1.42f+1.38f*Sin(4*i),.14f+1.74f*u+.4f*Cos(7*u+i),1.64f*Sin(i*2.1f));
                Diamond(point,right*.23f+up*(.15f*Sin(13*u+i)),up*.097f,
                    new Color(1,.91f,.48f,.87f*Sin(PI*u)));
            }
        }

        void Birds(Vector3 start,Vector3 end)
        {
            // 一对小雀先后掠过谷仓或田垄，隔一段时间折返。
            for (int i=0;i<2;i++)
            {
                float f=Repeat(t*.21f-i*.085f,2);
                float u=Min(1,Repeat(f,1)*1.93f);
                float altitude=Sin(PI*u);
                var p=Vector3.Lerp(start,end,f<1?u:1-u)+P(i*.72f,.3f+(3.16f+i*.67f)*altitude,i*.35f);
                var feather=new Color(.19f,.17f,.14f,1);
                Diamond(p,right*.39f,up*.24f,feather);
                if (altitude>.01f)
                {
                    float flap=Sin(t*22+i*3);
                    for (int s=-1;s<=1;s+=2)
                    {
                        var tip=right*(s*.89f)+up*(.16f+.53f*flap);
                        Diamond(p+tip*.5f,tip*.5f,up*.176f,feather);
                    }
                }
            }
        }

        void Leaves(Vector3 p)
        {
            for (int i=0;i<6;i++)
            {
                float u=Repeat(t*.29f+i*.1667f,1);
                float spin=15*u+i*3;
                var point=p+P(.9f*Sin(spin)+1.24f*u,-(p.y-1)*u,1.28f*Cos(6*u+i));
                Diamond(point,right*.25f+up*(.26f*Cos(spin)),up*(.175f*Sin(spin)),
                    new Color(.81f,.65f+.14f*Sin(i),.24f,Sin(PI*u)));
            }
        }

        void Splash(Vector3 p)
        {
            for (int i=0;i<7;i++)
            {
                float u=Repeat(t*1.43f+i*.143f,1);
                var point=p+P(1.83f*u+.42f*Sin(i*3),u*(1-u)*(3.7f+1.59f*Cos(i)),.96f*Sin(i*4));
                Diamond(point,right*.135f,up*.213f,new Color(.78f,.96f,1,1-u*u));
            }
        }

        void Ripple(Vector3 p,float radius)
        {
            for (int ring=0;ring<2;ring++)
            {
                float u=Repeat(t*.65f+ring*.5f+p.z,1);
                var color=new Color(.72f,.94f,1,.74f*Sin(PI*u));
                int first=positions.Count;
                for(int i=0;i<rim.Length;i++)
                {
                    var d=P(rim[i].x,0,rim[i].y);
                    int n=Vertex(p+d*(radius*u),color);
                    Vertex(p+d*(radius*u+.13f),color);
                    int next=first+2*((i+1)%rim.Length);
                    Tri(n,n+1,next+1);
                    Tri(n,next+1,next);
                }
            }
        }
    }
}
