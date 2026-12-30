using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using IO = System.IO.Path;
using Disk = System.IO.File;

namespace Sango.Core.San11
{
    // Keys 0..243 are game IDs. 244/245 are editor slots for the extra LINK
    // entries. 1000+n selects a flat picture and 2000+n is a user composition.
    [Serializable]
    internal sealed class EffectDesign
    {
        [Serializable]
        internal sealed class Layer
        {
            public int source = -1, image, columns = 1, rows = 1;
            public string png;
            public bool hidden, additive, fullImage;
            public float width = 100, height = 100, x, y, angle, spin, delay, life = 1, motion = 1, fps = 12;
            // Optional editor burst parameters. Zero values keep older saves unchanged.
            public int particles;
            public float launchSpeed, spread, gravity, growth;
            public Color tint = Color.white;
            public Layer Copy() => (Layer)MemberwiseClone();
        }

        public int version = 1, key;
        public bool applied;
        public List<Layer> layers = new();

        public float Duration
        {
            get
            {
                float time = .1f;
                foreach (var item in layers)
                    if (!item.hidden) time = Mathf.Max(time,item.delay + item.life);
                return time;
            }
        }

        public void Validate(int expected, int sources)
        {
            Data.Check(version == 1 && key == expected && layers != null && layers.Count > 0 && layers.Count <= 64,
                "特效文件的版本、编号或图层数无效");
            foreach (var l in layers)
            {
                Data.Check(l != null && l.source >= -1 && l.source < sources &&
                    (l.image >= -1 && l.image <= 32 || l.image >= 1000 && l.image < 1347 ||
                     l.source >= 0 && l.image > 32 && l.image < 1000) &&
                    (string.IsNullOrEmpty(l.png) || Guid.TryParseExact(l.png,"N",out _)), "图层或贴图无效");
                Data.Check(l.columns >= 1 && l.columns <= 16 && l.rows >= 1 && l.rows <= 16 &&
                    l.fps >= 0 && l.fps <= 120 && l.delay >= 0 && l.delay <= 30 && l.life > 0 && l.life <= 30 &&
                    Mathf.Abs(l.x) <= 100000 && Mathf.Abs(l.y) <= 100000 && Mathf.Abs(l.angle) <= 360 &&
                    Mathf.Abs(l.spin) <= 1440 && Mathf.Abs(l.motion) <= 10 && l.width > 0 && l.width <= 100000 &&
                    l.height > 0 && l.height <= 100000, "图层参数越界");
                for (int i=0; i<4; i++) Data.Check(l.tint[i]>=0 && l.tint[i]<=1, "颜色越界");
                Data.Check(l.particles>=0 && l.particles<=32 && l.spread>=0 && l.spread<=360 &&
                    Mathf.Abs(l.launchSpeed)<=100000 && Mathf.Abs(l.gravity)<=100000 &&
                    l.growth>=-1 && l.growth<=3, "粒子参数越界");
            }
        }
    }

    internal sealed class EffectLibrary
    {
        [Serializable] internal sealed class Entry { public string file=""; public int link=-1, group=-1, flag=0; }
        [Serializable] internal sealed class Flat { public int effect=-1, row=0; }
        [Serializable] internal sealed class Catalog
        {
            public Entry[] effects=Array.Empty<Entry>();
            public Flat[] flats=Array.Empty<Flat>();
        }
        internal readonly Catalog Index;
        internal readonly string Root;
        const string EffectFolder = "Effect/San11Effects";
        readonly string archive, loose;
        Data? atlas;
        static Catalog catalog;
        // Saves and playback live on the Unity main thread. A revision also
        // invalidates a cached miss in a long-lived map or workshop preview.
        static readonly uint[] revisions=new uint[2100];
        internal static uint Revision(int key) => ValidKey(key) ? revisions[key] : 0;
        internal static string SaveRoot => IO.Combine(Sango.Path.CustomEditRootPath ?? Application.persistentDataPath,"San11Effects");

        internal EffectLibrary(string assets = null, string root = null)
        {
            Root = root ?? SaveRoot;
            Index = catalog ??= JsonUtility.FromJson<Catalog>(Resources.Load<TextAsset>("San11EffectIndex").text);
            Data.Check(Index.effects.Length == 246 && Index.flats.Length == 347,"特效索引");
            if (assets != null)
            {
                archive = IO.Combine(assets,"san11pkres.bin");
                loose = IO.Combine(assets,EffectFolder);
            }
        }

        internal static bool ValidKey(int key) => (uint)key < 246 || key >= 1000 && key < 1347 ||
            key >= 2000 && key < 2100;

        internal string FileName(int key)
        {
            Data.Check(ValidKey(key),"特效编号");
            return IO.Combine(Root,$"fx_{key:D4}.json");
        }

        static byte[] Bounded(string path, int max)
        {
            var file = new FileInfo(path);
            if (file.Length <= 0 || file.Length > max) throw new InvalidDataException("文件长度无效 " + file.Name);
            return System.IO.File.ReadAllBytes(path);
        }

        // One lazy LINK reader per visible page, including mixed loose / archive installs.
        internal sealed class ThumbnailPage : IDisposable
        {
            San11Archive pack;
            internal Data Read(string archive,int link,string magic) =>
                (pack ??= new San11Archive(archive)).Read(link,magic);
            public void Dispose() => pack?.Dispose();
        }

        Data Read(string file, int link, string magic, ThumbnailPage page=null)
        {
            // Resolve each file so a partial mod can inherit the remaining assets.
            string path = loose == null ? Sango.Path.FindFileExact("Assets/"+EffectFolder+"/"+file) : IO.Combine(loose,file);
            if (System.IO.File.Exists(path))
            {
                var bytes = Bounded(path,8<<20);
                for (int i=0; i<magic.Length; ++i)
                    Data.Check(bytes.Length > i && bytes[i] == magic[i],file);
                return new Data(bytes);
            }
            string packPath = archive ?? Sango.Path.FindFileExact("Assets/san11pkres.bin");
            if (string.IsNullOrEmpty(packPath)) throw new FileNotFoundException("缺少 san11pkres.bin", "Assets/san11pkres.bin");
            if (page!=null) return page.Read(packPath,link,magic);
            using var pack = new San11Archive(packPath);
            return pack.Read(link,magic);
        }

        internal List<San11Effects.Layer> Sources(int key, EffectDesign saved=null)
        {
            Data.Check(ValidKey(key),"特效编号");
            if (key >= 1000 || saved!=null && !saved.layers.Exists(l=>l.source>=0))
                return new List<San11Effects.Layer>();
            return San11Effects.Decode(Definition(key));
        }

        internal Data Definition(int key)
        {
            var e = Index.effects[key];
            return Read(e.file,e.link,"KSEF0131");
        }

        internal Data Atlas => atlas ??= Read("effect.wft",124,"WFTX0010");

        internal EffectDesign Original(int key, List<San11Effects.Layer> sources)
        {
            var doc = new EffectDesign { key=key };
            if (key >= 1000)
            {
                int w=160,h=160;
                if (key < 2000) FlatData(key-1000).Picture(-1,out w,out h,out _,out _);
                doc.layers.Add(new EffectDesign.Layer { image=key<2000 ? key : -1, width=w, height=h, fullImage=true });
                return doc;
            }
            for (int i=0; i<sources.Count; ++i)
            {
                var s = sources[i];
                float life = .08f;
                foreach (var p in s.Particles) life = Mathf.Max(life,p.Life);
                doc.layers.Add(new EffectDesign.Layer {
                    source=i, image=s.Image, additive=s.Blend==1, tint=s.Color, life=life,
                    width=s.Type==6 ? Mathf.Abs(s.Height)*.25f : Mathf.Abs(s.Width), height=Mathf.Abs(s.Height)
                });
            }
            doc.Validate(key,sources.Count);
            return doc;
        }

        internal List<int> SavedKeys()
        {
            var keys=new List<int>();
            if (!System.IO.Directory.Exists(Root)) return keys;
            foreach (string file in System.IO.Directory.EnumerateFiles(Root,"fx_*.json"))
            {
                string name=IO.GetFileNameWithoutExtension(file);
                if (name.Length==7 && int.TryParse(name.Substring(3),out int key) &&
                    ValidKey(key) && name==$"fx_{key:D4}") keys.Add(key);
            }
            keys.Sort();
            return keys;
        }

        // Validate references against the actual template list at playback
        // construction. A self-contained design needs no KSEF file at all.
        internal EffectDesign Load(int key, int sources=96, bool backup=false)
        {
            var name=FileName(key)+(backup ? ".bak" : "");
            if (!Disk.Exists(name)) return null;
            var bytes=Bounded(name,256<<10);
            EffectDesign doc;
            try { doc=JsonUtility.FromJson<EffectDesign>(System.Text.Encoding.UTF8.GetString(bytes)); }
            catch (ArgumentException e) { throw new InvalidDataException("作品文件损坏",e); }
            Data.Check(doc!=null,"作品文件为空");
            doc.Validate(key,key>=1000 ? 0 : sources);
            return doc;
        }

        internal void Save(EffectDesign doc, int sources, Dictionary<string,byte[]> pending)
        {
            doc.Validate(doc.key,doc.key>=1000 ? 0 : sources);
            string target = FileName(doc.key);
            var json=System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(doc,true));
            Data.Check(json.Length<=256<<10,"作品文件过大");
            var additions=new Dictionary<string,byte[]>();
            foreach (var l in doc.layers)
            {
                if (string.IsNullOrEmpty(l.png)) continue;
                var name = IO.Combine(Root,l.png+".png");
                if (Disk.Exists(name) || additions.ContainsKey(name)) continue;
                if (pending==null || !pending.TryGetValue(l.png,out var bytes)) throw new FileNotFoundException("找不到导入的贴图");
                CheckPng(bytes);
                additions.Add(name,bytes);
            }
            System.IO.Directory.CreateDirectory(Root);
            string backup=null;
            if (Disk.Exists(target))
            {
                // A repair must never replace the last good backup with bad JSON.
                try { Load(doc.key,sources>0 ? sources : 96); backup=target+".bak"; }
                catch (InvalidDataException) { backup=target+".damaged"; }
            }
            var created=new List<string>();
            try
            {
                foreach (var pair in additions)
                {
                    Write(pair.Key,pair.Value,null);
                    created.Add(pair.Key);
                }
                Write(target,json,backup);
                unchecked { ++revisions[doc.key]; }
            }
            catch
            {
                // Only files created by this save. Other slots can share PNGs.
                foreach (var name in created)
                    try { Disk.Delete(name); }
                    catch (IOException e) { Debug.LogWarning(e.Message); }
                throw;
            }
        }

        static void Write(string target, byte[] bytes,string backup)
        {
            string tmp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Disk.WriteAllBytes(tmp,bytes);
                if (backup!=null) Disk.Replace(tmp,target,backup);
                else Disk.Move(tmp,target);
            }
            finally { if (Disk.Exists(tmp)) Disk.Delete(tmp); }
        }

        Data FlatData(int n,ThumbnailPage page=null)
        {
            Data.Check((uint)n<347,"平面贴图");
            return Read($"effect_tex{n:D3}.wft",369+n,"WFTX0010",page);
        }

        internal Color32[] FlatPixels(int n,out int w,out int h) => FlatData(n).Pixels(out w,out h,-1);

        // 414430 writes the name/label and its backing into separate rows.
        void Scratch(Color32[] pixels, int effect, int w, int h)
        {
            int kind = effect >= 132 && effect <= 137 ? 129 + (effect-129)%3 : effect;
            int n = Array.FindIndex(Index.flats, e=>e.effect==kind && e.row==0);
            if (n < 0) return;
            void Copy(int number)
            {
                var src = FlatPixels(number,out int width,out int height);
                int row = Index.flats[number].row;
                Data.Check(width<=w && row+height<=h, "平面贴图区域");
                for (int y=0; y<height; ++y) Array.Copy(src,y*width,pixels,(y+row)*w,width);
            }
            Copy(n);
            if (n<=86) Copy(119);
            else if (n<=118 || n>=193 && n<=196) Copy(120);
            else if (n>=197 && n<=323) Copy(324);
            else if (effect>=132 && effect<=137) Copy(effect<135 ? 345 : 346);
        }

        static Vector2Int PngSize(byte[] bytes)
        {
            Data.Check(bytes!=null && bytes.Length>=33 &&
                BitConverter.ToUInt32(bytes,0)==0x474e5089 && BitConverter.ToUInt32(bytes,4)==0x0a1a0a0d &&
                BitConverter.ToUInt32(bytes,8)==0x0d000000 && BitConverter.ToUInt32(bytes,12)==0x52444849,"PNG 格式");
            return new Vector2Int(System.Net.IPAddress.NetworkToHostOrder(BitConverter.ToInt32(bytes,16)),
                System.Net.IPAddress.NetworkToHostOrder(BitConverter.ToInt32(bytes,20)));
        }

        static void CheckPng(byte[] bytes)
        {
            var size=PngSize(bytes);
            Data.Check(bytes.Length<=20<<20 && size.x is >0 and <=2048 && size.y is >0 and <=2048,"PNG 尺寸");
        }

        // Read dimensions before allocating a full-size Unity texture. JPEG
        // marker lengths include the length field itself, but not the marker.
        static Vector2Int ImageSize(byte[] b)
        {
            if (b.Length>=24 && b[0]==137) return PngSize(b);
            if (b.Length>=54 && b[0]=='B' && b[1]=='M')
            {
                int height=BitConverter.ToInt32(b,22);
                return new Vector2Int(BitConverter.ToInt32(b,18),height==int.MinValue ? 0 : Math.Abs(height));
            }
            int Big16(int p) => b[p]*256+b[p+1];
            if (b.Length>=12 && Big16(0)==0xffd8)
            {
                int p=2;
                while (p<b.Length && b[p]==255)
                {
                    while (p<b.Length && b[p]==255) ++p;
                    if (p+3>b.Length) break;
                    int marker=b[p++], length=Big16(p);
                    if (length<2 || p+length>b.Length || marker==0xda || marker==0xd9) break;
                    if (marker is >=0xc0 and <=0xc2 && length>=8) return new Vector2Int(Big16(p+5),Big16(p+3));
                    p+=length;
                }
            }
            throw new InvalidDataException("无法读取图片尺寸，请选择 PNG、JPEG 或 BMP 图片");
        }

        internal static byte[] ImportPng(string path,out Vector2Int size)
        {
            byte[] bytes=Bounded(path,32<<20);
            size=ImageSize(bytes);
            int maxPixels=(Application.isMobilePlatform ? 16 : 32)<<20;
            Data.Check(size.x is >0 and <=8192 && size.y is >0 and <=8192 && (long)size.x*size.y<=maxPixels,
                "图片过大或尺寸无效，请缩小后再导入");
            // Mobile pickers already return an oriented, size-limited PNG. Its
            // first and only full decode happens when binding it for preview.
            if (bytes[0]==137 && bytes.Length<=20<<20 && size.x<=2048 && size.y<=2048) return bytes;
            var source=new Texture2D(2,2,TextureFormat.RGBA32,false);
            if (!source.LoadImage(bytes,false)) { San11Renderer.Free(source); throw new InvalidDataException("无法解码图片"); }
            try
            {
                size=new Vector2Int(source.width,source.height);
                return source.EncodeToPNG();
            }
            finally { San11Renderer.Free(source); }
        }

        internal Texture2D Texture(int key, EffectDesign.Layer l, Dictionary<string,byte[]> pending,ThumbnailPage page=null)
        {
            if (!string.IsNullOrEmpty(l.png))
            {
                Data.Check(Guid.TryParseExact(l.png,"N",out _),"贴图名称");
                var bytes = pending != null && pending.TryGetValue(l.png,out var png)
                    ? png : Bounded(IO.Combine(Root,l.png+".png"),20<<20);
                CheckPng(bytes);
                var tex = new Texture2D(2,2,TextureFormat.RGBA32,false) { wrapMode=TextureWrapMode.Clamp };
                try
                {
                    if (!tex.LoadImage(bytes,true)) throw new InvalidDataException("PNG 无法解码");
                    return tex;
                }
                catch { San11Renderer.Free(tex); throw; }
            }
            if (l.image==-1) return Texture2D.whiteTexture;
            int w,h;
            Color32[] pixels;
            if (l.image>=1000) pixels = FlatData(l.image-1000,page).Pixels(out w,out h,-1,page!=null);
            else
            {
                // Some templates in 69..71 point outside this atlas. Keep the
                // index visible and editable instead of silently substituting art.
                if (l.image>32) return null;
                pixels=Atlas.Pixels(out w,out h,l.image,page!=null);
                if (l.image==32) Scratch(pixels,key,w,h);
            }
            var texture = new Texture2D(w,h,TextureFormat.RGBA32,false) { wrapMode=TextureWrapMode.Clamp };
            texture.SetPixels32(pixels);
            texture.Apply(false,true);
            return texture;
        }
    }
}
