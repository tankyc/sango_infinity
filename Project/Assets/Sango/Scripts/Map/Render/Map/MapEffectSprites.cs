using System;
using System.Collections.Generic;
using Sango.Core.San11;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sango.Render
{
    // WFTX rows are already in source order. Share one dynamic mesh per atlas
    // page and blend mode across all visible points. No per-site GameObjects.
    internal sealed class MapEffectSprites : IDisposable
    {
        readonly EffectLibrary library;
        readonly Shader shader;
        readonly Dictionary<int,Texture2D> pages=new();
        readonly Dictionary<int,Sheet> sheets=new();
        readonly Dictionary<int,List<San11Effects.Layer>> templates=new();
        internal int Submissions { get; private set; }
        internal int Quads { get; private set; }

        sealed class Sheet
        {
            readonly List<Vector3> positions=new(128);
            readonly List<Vector2> texcoords=new(128);
            readonly List<Color32> colors=new(128);
            readonly List<int> indices=new(192);
            readonly Mesh mesh;
            readonly Material material;

            public Sheet(Shader shader,Texture2D tex,bool additive)
            {
                mesh=new Mesh { name="Map effects", hideFlags=HideFlags.HideAndDontSave };
                mesh.MarkDynamic();
                material=new Material(shader) { mainTexture=tex,renderQueue=3010,hideFlags=HideFlags.HideAndDontSave };
                material.SetColor("_Tint",Color.white);
                material.SetVector("_Frame",new Vector4(0,0,1,1));
                material.SetInt("_Dst",(int)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
            }

            public void Add(Vector3 p,Vector3 halfRight,Vector3 halfUp,Vector4 uv,Color color)
            {
                int i=positions.Count;
                positions.Add(p-halfRight-halfUp);
                positions.Add(p+halfRight-halfUp);
                positions.Add(p+halfRight+halfUp);
                positions.Add(p-halfRight+halfUp);
                texcoords.Add(new Vector2(uv.x,uv.w));
                texcoords.Add(new Vector2(uv.z,uv.w));
                texcoords.Add(new Vector2(uv.z,uv.y));
                texcoords.Add(new Vector2(uv.x,uv.y));
                color.a*=.5f; // San11Effects.cginc doubles the resulting alpha.
                Color32 c=color;
                for (int j=0;j<4;j++) colors.Add(c);
                indices.Add(i); indices.Add(i+1); indices.Add(i+2);
                indices.Add(i); indices.Add(i+2); indices.Add(i+3);
            }

            public bool Flush(Camera camera,int layer)
            {
                if (positions.Count==0) return false;
                mesh.Clear();
                mesh.SetVertices(positions);
                mesh.SetUVs(0,texcoords);
                mesh.SetColors(colors);
                mesh.SetTriangles(indices,0);
                Graphics.DrawMesh(mesh,Matrix4x4.identity,material,layer,camera,0,null,ShadowCastingMode.Off,false,null,LightProbeUsage.Off);
                positions.Clear(); texcoords.Clear(); colors.Clear(); indices.Clear();
                return true;
            }

            public void Free()
            {
                San11Renderer.Free(mesh);
                San11Renderer.Free(material);
            }
        }

        internal MapEffectSprites(EffectLibrary library)
        {
            this.library=library;
            shader=Resources.Load<Shader>("San11EffectWorld");
            if (!shader || !shader.isSupported) throw new InvalidOperationException("地图特效着色器不可用");
        }

        internal List<San11Effects.Layer> Layers(int id)
        {
            if (templates.TryGetValue(id,out var value)) return value;
            try { value=library.Sources(id); }
            catch (Exception e) { Debug.LogWarning($"跳过地图特效 {id} · {e.Message}"); }
            return templates[id]=value;
        }

        internal void Sprite(int image,Vector3 p,Vector3 width,Vector3 height,Vector4 uv,Color tint,bool add=false)
        {
            if (tint.a<.005f || Quads>=4096 || (uint)image>=32) return;
            int key=image+(add ? 32 : 0);
            if (!sheets.TryGetValue(key,out var sheet))
            {
                if (!pages.TryGetValue(image,out var tex))
                {
                    try { tex=library.Texture(0,new EffectDesign.Layer { image=image },null); }
                    catch (Exception e) { Debug.LogWarning($"跳过地图特效贴图 {image} · {e.Message}"); }
                    pages[image]=tex;
                }
                if (!tex) return;
                sheets.Add(key,sheet=new Sheet(shader,tex,add));
            }
            sheet.Add(p,width*.5f,height*.5f,uv,tint);
            ++Quads;
        }

        internal void Flush(Camera camera,int layer)
        {
            Submissions=0;
            foreach (var sheet in sheets.Values) if (sheet.Flush(camera,layer)) ++Submissions;
        }

        internal void Begin() => Quads=Submissions=0;

        public void Dispose()
        {
            foreach (var sheet in sheets.Values) sheet.Free();
            foreach (var tex in pages.Values) San11Renderer.Free(tex);
            pages.Clear();
            templates.Clear();
            sheets.Clear();
        }
    }
}
