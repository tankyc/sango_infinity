using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using static UnityEngine.Mathf;

namespace Sango.Render.Model
{
    // 一次齐射或支援波纹合并成一张临时网格。只在首次发射时分配，随建筑回池隐藏。
    internal sealed class HanBattleEffects
    {
        static Material material;
        static int owners;
        readonly Transform root;
        List<Vector3> points;
        List<Color32> colors;
        List<int> indices;
        MeshRenderer renderer;
        Mesh mesh;
        Vector3 view;
        Matrix4x4 local;

        internal HanBattleEffects(Transform root) => this.root=root;

        internal void Begin(Camera camera)
        {
            view=camera?camera.transform.forward:Vector3.down;
            local=root.worldToLocalMatrix;
            if (points==null)
            {
                points=new List<Vector3>(864);
                colors=new List<Color32>(864);
                indices=new List<int>(1296);
            }
            points.Clear();
            colors.Clear();
            indices.Clear();
        }

        internal void Streak(Vector3 a,Vector3 b,float width,Color color)
        {
            var r=Vector3.Cross(view,b-a).normalized*width*.5f;
            Quad(local.MultiplyPoint3x4(a-r),local.MultiplyPoint3x4(a+r),
                 local.MultiplyPoint3x4(b+r),local.MultiplyPoint3x4(b-r),color);
        }

        internal void Arrow(Vector3 p,Vector3 dir,bool heavy)
        {
            float length=heavy?4.5f:3.2f;
            Vector3 tail=p-dir*length;
            var fin=Vector3.Cross(view,dir).normalized*(heavy?.27f:.18f);
            Vector3 L(Vector3 v) => local.MultiplyPoint3x4(v);
            var head=p-dir*(heavy?.93f:.68f);
            var glow=new Color(1,.76f,.39f,.74f);
            Quad(L(tail-fin),L(tail+fin),L(head+fin*.53f),L(head-fin*.53f),Color.clear,glow);
            Streak(tail+dir*.45f,head,heavy?.15f:.11f,new Color(.94f,.67f,.35f,.97f));
            Quad(L(head-fin),L(head+fin),L(p),L(p),new Color(1,.95f,.79f,1));
            Quad(L(tail-fin*.74f),L(tail+fin*.74f),L(tail+dir*.82f),L(tail+dir*.82f),glow);
        }

        void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Color32 col,Color32? end=null)
        {
            int i=points.Count;
            points.Add(a);points.Add(b);points.Add(c);points.Add(d);
            colors.Add(col);colors.Add(col);colors.Add(end??col);colors.Add(end??col);
            indices.Add(i);indices.Add(i+1);indices.Add(i+2);
            indices.Add(i);indices.Add(i+2);indices.Add(i+3);
        }

        static Vector3 Ray(float a) => new Vector3(Cos(a),0,Sin(a));

        void Ring(Vector3 center,float radius,float width,Color col, bool segmented=false)
        {
            for(int i=0;i<48;i++)
            {
                if(segmented && i%6==5) continue;
                var l=Ray(PI*i/24);
                var r=Ray(PI*(i+1)/24);
                var inner=radius-width*.68f;
                Quad(center+l*inner,center+r*inner,center+r*radius,center+l*radius,Color.clear,col);
                Quad(center+l*radius,center+r*radius,center+r*(radius+width),center+l*(radius+width),col,Color.clear);
            }
        }

        internal void Impact(Vector3 target,float u,bool heavy)
        {
            float size=heavy?1:.53f;
            var center=target+Vector3.up*.42f;
            Ring(local.MultiplyPoint3x4(center),size*(1+9*Sqrt(u)),size*(1-u),
                new Color(1,.78f,.51f,.84f*(1-u)));
            for(int i=0;i<(heavy?24:11);i++)
            {
                float h=2.4f+1.9f*Sin(i*3.6f);
                var speed=Ray(i*2.4f)*(6+2*Cos(i*1.8f));
                Vector3 Path(float t) => center+size*(speed*t+Vector3.up*(4*h*t*(1-t)));
                var color=i%3==0?new Color(.29f,.23f,.18f):new Color(.96f,.78f,.54f);
                color.a=(1-u)*.86f;
                Streak(Path(Max(0,u-.15f)),Path(u),size*(1-u)*.74f,color);
            }
        }

        internal void Signal(float s,string id)
        {
            bool maze=id=="stone_maze", drum=id=="taigutai";
            Color c=maze?new Color(1,.87f,.59f):drum?new Color(1,.39f,.11f):new Color(.44f,1,.84f);
            for(int i=0;i<2;i++)
            {
                float t=(s-.22f*i)/.78f;
                if(t<=0 || t>=1) continue;
                c.a=.87f*Sin(PI*t);
                Ring(Vector3.up*(maze?.75f:1.3f+t*1.6f),3+t*9,.28f+.26f*(1-t),c,maze);
            }
            for(int i=0;i<(maze?8:16);i++)
            {
                float t=Repeat(s*1.8f+i*.347f,1);
                var p=root.position+Ray(i*PI/4+.32f)*(maze?7:5)+Vector3.up*(1+t*(maze?6:10));
                c.a=Sin(PI*s)*Sin(PI*t);
                var v=Vector3.up*(maze?.98f:.65f);
                var w=Vector3.Cross(view,Vector3.up).normalized*.21f;
                Quad(local.MultiplyPoint3x4(p-v),local.MultiplyPoint3x4(p+w),
                     local.MultiplyPoint3x4(p+v),local.MultiplyPoint3x4(p-w),c);
            }
        }

        internal void Flush()
        {
            if(points.Count==0){Hide();return;}
            if (!material)
            {
                var shader=Shader.Find("Sango/Particles/Alpha Blended");
                if(!shader || !shader.isSupported) shader=Shader.Find("Sprites/Default");
                if(!shader) return;
                material=new Material(shader){name="Han battle effects",hideFlags=HideFlags.DontSave};
            }
            if(!mesh)
            {
                var obj=new GameObject("Han battle effects"){layer = HanFacilityMotion.EffectsLayer,hideFlags=HideFlags.DontSave};
                obj.transform.SetParent(root,false);
                mesh=new Mesh { name="Arrow volley and impact",hideFlags=HideFlags.DontSave };
                mesh.MarkDynamic();
                obj.AddComponent<MeshFilter>().sharedMesh=mesh;
                renderer=obj.AddComponent<MeshRenderer>();
                renderer.sharedMaterial=material;
                renderer.shadowCastingMode=ShadowCastingMode.Off;
                renderer.receiveShadows=false;
                renderer.lightProbeUsage=LightProbeUsage.Off;
                renderer.reflectionProbeUsage=ReflectionProbeUsage.Off;
                owners++;
            }
            mesh.Clear();
            mesh.SetVertices(points);
            mesh.SetColors(colors);
            mesh.SetTriangles(indices,0);
            renderer.enabled=true;
        }

        internal void Hide(){ if(renderer) renderer.enabled=false; }

        internal void Dispose()
        {
            if (renderer) UnityEngine.Object.Destroy(renderer.gameObject);
            if (ReferenceEquals(mesh,null)) return;
            UnityEngine.Object.Destroy(mesh);
            if(--owners==0) UnityEngine.Object.Destroy(material);
        }
    }
}
