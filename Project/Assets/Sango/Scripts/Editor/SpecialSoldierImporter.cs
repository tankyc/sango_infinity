using System;
using System.Collections.Generic;
using System.IO;
using Sango.Render;
using UnityEditor;
using UnityEngine;
using static Sango.EditorTools.San11TroopImporter;

namespace Sango.EditorTools
{
    public static class SpecialSoldierImporter
    {
        internal readonly struct Style
        {
            internal readonly int id,source,coat,metal,silk;
            internal readonly string label,name;
            internal string Prefix=>"Specials/"+name;
            internal string Model=>San11TroopLibrary.Root+Prefix+".prefab";
            internal Style(int id,string label,string name,int source,int coat,int metal,int silk)
            {
                this.id=id;this.label=label;this.name=name;this.source=source;
                this.coat=coat;this.metal=metal;this.silk=silk;
            }
        }
        internal static readonly Style[] Styles={
            new Style(15,"陷阵营","XianZhen",3,0x3c4144,0xcd9b59,0xd63723),
            new Style(16,"青州兵","QingZhou",2,0x255280,0xb7c1bb,0xf2bd37),
            new Style(17,"白毦兵","BaiEr",2,0xc4d2cf,0xf1ead1,0x377599),
            new Style(18,"虎豹骑","HuBao",5,0xc87a28,0xe6b35a,0xbb281e),
            new Style(19,"大戟士","DaJi",2,0x573954,0xcfa569,0xad5481),
            new Style(20,"虎卫军","HuWei",3,0x932c1f,0xd39d48,0xed461b),
            new Style(21,"白马义从","BaiMa",5,0x2c7889,0xc6ebdd,0x53bdbe),
            new Style(22,"西凉铁骑","XiLiang",5,0x435462,0xa7c6ca,0xc9321f),
            new Style(23,"藤甲兵","TengJia",3,0x925323,0xe5b05d,0x60824a),
            new Style(24,"象兵","Xiang",5,0xa62e2b,0xe7b24e,0x339089),
            new Style(25,"无当飞军","WuDang",4,0x3e6143,0xbaba78,0x9eb04e),
            new Style(26,"锦帆军","JinFan",4,0x226675,0xf1b753,0xcd352c),
        };
        internal static San11MapUnit Load(Style style)=>
            AssetDatabase.LoadAssetAtPath<GameObject>(Root+style.Prefix+".prefab")?.GetComponent<San11MapUnit>();

        [MenuItem("Sango/部队表现/生成特殊兵种二维序列帧")]
        public static void GenerateAll()=>Generate(15,26);

        public static void Generate(int first,int last)
        {
            var library=AssetDatabase.LoadAssetAtPath<San11TroopLibrary>(Root+"Catalog.asset");
            if (!library || library.version!=2) throw new InvalidOperationException("请先导入本体部队动画。");
            string folder=Root+"Specials";
            if(!AssetDatabase.IsValidFolder(folder))
                AssetDatabase.CreateFolder(Root.TrimEnd('/'),"Specials");
            foreach(var s in Styles)
                if (s.id>=first && s.id<=last) Bake(s,library);
        }

        sealed class Frame
        {
            internal int track,key,x,y;
            internal float end;
            internal San11SpriteRaster.Tile tile;
        }

        static void Bake(Style style,San11TroopLibrary library)
        {
            var basis=library.Unit(style.source);
            var source=basis.sheet;
            var art=new SpecialSoldierArt(style.id,style.coat,style.metal,style.silk);
            var sheet=ScriptableObject.CreateInstance<San11SoldierSheet>();
            sheet.cycle=source.cycle;
            sheet.entry=source.entry;
            sheet.pixelSize=style.source==5 ? .066f : .052f;
            sheet.tracks=new San11SoldierSheet.Track[source.tracks.Length];
            var frames=new List<Frame>();
            for(int i=0;i<sheet.tracks.Length;i++)
            {
                var keys=source.tracks[i].keys;
                sheet.tracks[i].keys=new San11SoldierSheet.Key[keys.Length];
                for(int j=0;j<keys.Length;j++)
                    frames.Add(new Frame{track=i,key=j,end=keys[j].end,tile=art.Paint(i/6,i%6,j,keys)});
            }
            var atlas=Atlas(style,frames,sheet);
            var material=new Material(source.material){mainTexture=atlas,enableInstancing=true};
            sheet.material=Save(material,style.Prefix+".mat");
            var saved=Save(sheet,style.Prefix+"Frames.asset");
            Prefab<San11MapUnit>(style.Prefix,u=>{
                u.library=library;
                u.troopType=style.source;
                u.replaces=basis.replaces;
                u.sheet=saved;
                if(style.id==24) { u.maxFigures=13;u.rankSpacing=2.15f; }
            });
            Debug.Log($"特殊兵种 {style.id} {style.label} · {frames.Count} 帧 · {atlas.width}×{atlas.height}",saved);
        }

        static Texture2D Atlas(Style style,List<Frame> frames,San11SoldierSheet sheet)
        {
            const int gap=3;
            frames.Sort((a,b)=>{
                int size=b.tile.h.CompareTo(a.tile.h);
                if(size!=0)return size;
                return a.track==b.track?a.key.CompareTo(b.key):a.track.CompareTo(b.track);
            });
            int w=1024,x=gap,y=gap,row=0;
            foreach(var frame in frames)
            {
                if(x+frame.tile.w+gap>w){x=gap;y+=row+gap;row=0;}
                frame.x=x;frame.y=y;
                row=Math.Max(row,frame.tile.h);x+=frame.tile.w+gap;
            }
            int h=Mathf.NextPowerOfTwo(y+row+gap);
            if(h>2048)throw new InvalidOperationException("Sprite atlas overflow");
            var colors=new Color32[w*h];
            foreach(var f in frames)
            {
                var t=f.tile;
                for(int i=0;i<t.h;i++)
                    Array.Copy(t.colors,i*t.w,colors,(h-f.y-1-i)*w+f.x,t.w);
                // PNG is upright. The shared quad maps its top edge to the first UV pair.
                sheet.tracks[f.track].keys[f.key]=new San11SoldierSheet.Key{
                    end=f.end,center=t.center,size=new Vector2(t.w,t.h),
                    uv=new Vector4((f.x+.5f)/w,1-(f.y+.5f)/h,(f.x+t.w-.5f)/w,1-(f.y+t.h-.5f)/h)
                };
            }
            string path=Root+style.Prefix+".png";
            var atlas=new Texture2D(w,h,TextureFormat.RGBA32,false);
            try
            {
                atlas.SetPixels32(colors);
                atlas.Apply(false);
                File.WriteAllBytes(path,atlas.EncodeToPNG());
            }
            finally { UnityEngine.Object.DestroyImmediate(atlas); }
            AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
            var importer=(TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType=TextureImporterType.Default;
            importer.textureCompression=TextureImporterCompression.Uncompressed;
            importer.npotScale=TextureImporterNPOTScale.None;
            importer.wrapMode=TextureWrapMode.Clamp;
            importer.filterMode=FilterMode.Bilinear;
            importer.mipmapEnabled=false;
            importer.alphaIsTransparency=true;
            importer.maxTextureSize=2048;
            importer.SaveAndReimport();
            var texture=AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if(!texture || texture.width!=w || texture.height!=h)
                throw new InvalidDataException(path);
            return texture;
        }
    }
}
