using UnityEngine;
using static UnityEngine.Mathf;
using S = Sango.EditorTools.HanCityAtlas.Surface;

namespace Sango.EditorTools
{
    internal sealed partial class HanCityMesh
    {
        bool Settlement(string id)
        {
            switch (id)
            {
                case "4622": Plot(); break;
                case "4624": Worksite(); break;
                case "4610": case "market_3": case "4703": case "4695": case "4697": case "4699": Market(id); break;
                case "4626": case "farm_3": case "4705": case "4701": Farm(id); break;
                case "4608": case "barracks_3": case "4707": case "4690": Barracks(id); break;
                case "4612": case "forge_3": case "4709": case "4636": Furnace(id); break;
                case "4618": case "4711": case "stable_3": Stable(id=="4618" ? 1 : id=="4711" ? 2 : 3); break;
                case "4616": case "workshop_2": case "workshop_3": Workshop(id=="4616" ? 1 : id=="workshop_2" ? 2 : 3); break;
                case "4638": case "shipyard_2": case "shipyard_3": Shipyard(id=="4638" ? 1 : id=="shipyard_2" ? 2 : 3); break;
                case "4614": Granary(); break;
                case "4665": case "4670": case "4675": case "4680": case "4685": Court(id); break;
                default:
                    if (id.EndsWith("_site") || id.EndsWith("_frame")) TradeSite(id);
                    else return false;
                    break;
            }
            return true;
        }

        void Plot()
        {
            // Cell.CreateInteriorModel 已经抬高 0.7。外圈借高度混合淡入地表，桩脚埋入地面。
            var center = new Vector3(-.46f,.19f,.48f);
            Vector3 Rim(int i, float radius, float h)
            {
                float a = (i%11)*2*PI/11;
                return new Vector3(Cos(a)*radius*(1+.17f*Sin(4*a)),h,Sin(a)*radius*.82f);
            }
            // 整片地表共用平面纹理坐标，避免每个扇形重复泥土纹理。
            int Earth(Vector3 p) => Vertex(p,Soil,.5f+p.x/20,.5f+p.z/16);
            int hub=Earth(center);
            for(int i=0;i<11;i++)
            {
                Earth(Rim(i,5.6f,.174f));
                Earth(Rim(i,8.16f,.01f));
            }
            for(int i=0;i<11;i++)
            {
                int a=hub+1+2*i, b=hub+1+2*((i+1)%11);
                triangles.Add(a); triangles.Add(hub); triangles.Add(b);
                triangles.Add(a+1); triangles.Add(a); triangles.Add(b);
                triangles.Add(a+1); triangles.Add(b); triangles.Add(b+1);
            }
            for (int s=-1;s<=1;s+=2)
            {
                Block(s*6.6f,-1.05f,6.7f,.44f,2.28f,.44f,Cedar,S.Planks);
                Block(s*6.6f,-1.05f,-6.7f,.44f,2.05f,.44f,Cedar,S.Planks);
            }
            Block(-4.5f,.46f,6.7f,4.65f,.35f,.27f,S.Timber,S.Planks);
        }

        void Stack(float x, float y, float z, float r, float h)
        {
            Round(new Vector3(x,y,z),Vector3.up*h,r,r*.96f,S.Thatch,Cedar,8);
            Round(new Vector3(x,y+h,z),Vector3.up*r,r*1.16f,.23f,Straw,Straw,8);
        }

        // 马厩前的枣骝马。分截面收出胸、腹、臀，前后腿错开，避免侧视时重合。
        void Horse(S coat)
        {
            var p=Vector3.zero;
            float[] x={-1.69f,-1.1f,.46f,1.22f,1.62f};
            float[] y={2.35f,2.39f,2.31f,2.37f,2.34f};
            float[] r={.46f,.86f,.74f,.88f,.46f};
            Vector3 Ring(int i,int j)
            {
                float a=2*PI*(j%6)/6;
                return p+new Vector3(x[i],y[i]+Cos(a)*r[i],Sin(a)*r[i]*.89f);
            }
            for(int j=0;j<6;j++)
            {
                for(int i=0;i<4;i++)
                    Face(Ring(i,j),Ring(i,j+1),Ring(i+1,j+1),Ring(i+1,j),coat);
                Face(Ring(0,j),p+new Vector3(x[0],y[0],0),p+new Vector3(x[0],y[0],0),Ring(0,j+1),coat);
                Face(Ring(4,j+1),p+new Vector3(x[4],y[4],0),p+new Vector3(x[4],y[4],0),Ring(4,j),coat);
            }
            for (int s=-1;s<=1;s+=2)
            {
                Beam(p+new Vector3(-1.12f,2.16f,.38f*s),p+new Vector3(-1.23f+s*.27f,0,.42f*s),.28f,Coal);
                var joint=p+new Vector3(1.33f+s*.18f,1.16f,.45f*s);
                Beam(p+new Vector3(1.07f,2.23f,.37f*s),joint,.43f,coat);
                Beam(joint,p+new Vector3(1.18f+s*.39f,0,.44f*s),.26f,Coal);
            }
            Beam(p+new Vector3(-1.23f,2.44f,0),p+new Vector3(-1.97f,3.91f,0),.84f,coat);
            Beam(p+new Vector3(-1.94f,3.91f,0),p+new Vector3(-2.99f,3.36f,0),.65f,Leather);
            Beam(p+new Vector3(-1.04f,3.04f,0),p+new Vector3(-1.78f,4.26f,0),.38f,Coal);
            for(int side=-1;side<=1;side+=2)
            {
                Beam(new Vector3(-1.95f,3.99f,side*.21f),new Vector3(-1.82f,4.52f,side*.27f),.15f,coat);
                Block(-2.24f,3.86f,side*.33f,.15f,.12f,.08f,S.Dark);
                Block(.06f,2.44f,side*.69f,1.51f,.58f,.16f,S.Red,S.Bronze);
            }
            Block(0,2.98f,0,1.58f,.27f,1.32f,S.Red,Leather);
            Beam(p+new Vector3(1.57f,2.56f,0),p+new Vector3(2.18f,.82f,0),.39f,Coal);
        }

    }
}
