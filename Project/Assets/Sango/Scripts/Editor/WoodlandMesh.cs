using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.Mathf;
using K = Sango.EditorTools.WoodlandAtlas.Kind;

namespace Sango.EditorTools
{
    // 一格为一组树，交错树冠和俯视冠面合为一个网格，整片林地按种类实例化。
    internal sealed class WoodlandMesh
    {
        readonly List<Vector3> vertices = new List<Vector3>();
        readonly List<Vector3> normals = new List<Vector3>();
        readonly List<Vector2> uv = new List<Vector2>();
        readonly List<int> triangles = new List<int>();
        System.Random random;
        float Rand(float low, float high) => Lerp(low,high,(float)random.NextDouble());

        void Panel(Vector3 bottom, Vector3 top, Vector3 span, Vector3 normal, K kind)
        {
            int index = vertices.Count;
            vertices.Add(bottom-span);
            vertices.Add(top-span);
            vertices.Add(top+span);
            vertices.Add(bottom+span);
            // 两面使用同一片树冠的近似法线，避免相交处出现明暗割裂。
            normal = (Vector3.up+normal*.13f).normalized;
            for (int i=0;i<4;i++) normals.Add(normal);
            uv.Add(WoodlandAtlas.UV(kind,0,0));
            uv.Add(WoodlandAtlas.UV(kind,0,1));
            uv.Add(WoodlandAtlas.UV(kind,1,1));
            uv.Add(WoodlandAtlas.UV(kind,1,0));
            triangles.Add(index); triangles.Add(index+1); triangles.Add(index+2);
            triangles.Add(index); triangles.Add(index+2); triangles.Add(index+3);
        }

        void Crown(Vector3 apex, Vector3 edge, Vector3 right, Vector3 forward, K kind)
        {
            int start=vertices.Count;
            vertices.Add(apex);
            normals.Add(Vector3.up);
            uv.Add(WoodlandAtlas.UV(kind,.5f,.5f));
            for (int i=0;i<4;i++)
            {
                float u=i<2 ? -1 : 1, v=i==0 || i==3 ? -1 : 1;
                Vector3 offset = u*right+v*forward;
                vertices.Add(edge+offset);
                normals.Add((Vector3.up+offset.normalized*.34f).normalized);
                uv.Add(WoodlandAtlas.UV(kind,u*.5f+.5f,v*.5f+.5f));
                triangles.Add(start);
                triangles.Add(start+1+i);
                triangles.Add(start+1+(i+1)%4);
            }
        }

        void Tree(Vector3 root, K kind, float height, float width)
        {
            float yaw=Rand(0,2*PI);
            var right=new Vector3(Cos(yaw),0,Sin(yaw));
            var forward=Vector3.Cross(right,Vector3.up);
            float radius=width*.5f;
            bool low = kind==K.Shrub || kind==K.Brush || kind==K.Reed;
            var bottom = root - Vector3.up*(low ? .62f : 1.45f);
            var top = root + Vector3.up*height;
            float lift=Rand(.29f,.52f);
            Panel(bottom,top+forward*radius*.23f,right*radius,
                  (forward+Vector3.up*lift).normalized,kind);
            Panel(bottom,top-right*radius*.23f,forward*radius,
                  (-right+Vector3.up*lift).normalized,kind);
            if (kind==K.Reed || kind==K.Bamboo || kind==K.Fan || kind==K.Banana) return;
            if (kind==K.Pine || kind==K.Fir)
            {
                var center=root+Vector3.up*height*.46f;
                var across=(forward+Vector3.up*.14f)*radius*.73f;
                Panel(center-across,center+across,right*radius*.73f,Vector3.up,K.PineTop);
                return;
            }
            float r=radius*(low ? 1.25f : 1.07f);
            Crown(top,root+Vector3.up*height*(low ? .42f : .60f),right*r,forward*r,
                low ? K.BrushTop : kind==K.Maple ? K.MapleTop : K.OakTop);
        }

        void Grove(int count, float h, float width, params K[] mix)
        {
            // 黄金角错开相邻树干。地块朝向和缩放仍由原地图控制。
            float start=Rand(0,2*PI);
            for(int i=0;i<count;i++)
            {
                float radius = 9f*Sqrt((i+.23f)/count);
                float a = start+i*2.4f+Rand(-.17f,.17f);
                var p = new Vector3(Cos(a)*radius,0,Sin(a)*radius);
                float size = Rand(.76f,1.11f);
                K kind = mix[i%mix.Length];
                Tree(p,kind,h*size,width*size*Rand(.91f,1.11f));
            }
        }

        internal void Build(int id, Mesh mesh)
        {
            random=new System.Random(871+id*69);
            switch(id)
            {
                case 5: Grove(9,4.2f,6.7f,K.Brush,K.Shrub,K.Reed); break;
                case 6: Grove(8,4.3f,7.8f,K.Brush,K.Shrub,K.Brush); break;
                case 7: Grove(11,12,7.6f,K.Pine,K.Fir,K.Pine,K.Pine,K.Elm,K.Fir,K.Pine); break;
                case 8: Grove(9,12,7.1f,K.Fir,K.Pine,K.Fir); break;
                case 9: Grove(9,10,8,K.Oak,K.Fan,K.Willow,K.Oak,K.Bamboo); break;
                case 10: Grove(9,6.2f,7,K.Fan,K.Banana,K.Bamboo); break;
                case 11: Grove(9,8.5f,7,K.Banana,K.Bamboo,K.Oak); break;
                case 12: Grove(10,12.5f,8.3f,K.Fan,K.Banana,K.Bamboo,K.Oak); break;
                case 13: Grove(9,10.5f,8.5f,K.Elm,K.Oak,K.Maple); break;
                case 14: Grove(6,6.4f,5.6f,K.Fir,K.Pine); break;
                case 95: Grove(12,10,5.7f,K.Bamboo); break;
                case 96: Grove(7,9.3f,8.1f,K.Willow); break;
                case 97: Grove(8,10,8.1f,K.Maple); break;
                default: throw new System.ArgumentOutOfRangeException(nameof(id));
            }
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0,uv);
            mesh.SetTriangles(triangles,0);
            // 为 GPU 风摆预留边界。
            Bounds bounds = mesh.bounds;
            bounds.Expand(new Vector3(2,0,2));
            mesh.bounds=bounds;
        }
    }
}
