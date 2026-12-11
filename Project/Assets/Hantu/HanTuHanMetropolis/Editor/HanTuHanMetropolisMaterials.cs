using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

public static partial class HanTuHanMetropolisBuild
{
    static Color32 stoneTone, woodTone, grayTileTone;

    static float Grain(int x,int y)
    {
        unchecked
        {
            uint state=(uint)(13528377+x*374761393+y*668265263);
            state=(state^(state>>13))*1274126177;
            return ((state^(state>>16))&1023)/1023f-.5f;
        }
    }

    static Color32 Offset(Color32 baseline,int r,int g,int b) =>
        new Color32((byte)(baseline.r+r),(byte)(baseline.g+g),(byte)(baseline.b+b),255);

    static Color32 TonalPixel(Surface surface,int x,int y)
    {
        float grain=Grain(x,y);
        float relief=Grain(x/8,y/7)*10+Grain(x/27,y/22)*13+grain*10;
        Color32 tone;
        switch(surface)
        {
            case Surface.Granite:
            case Surface.Foundation:
            case Surface.Capstone:
            case Surface.Avenue:
                int height=surface==Surface.Avenue?32:24;
                int course=y/height;
                int shift=(course&1)*19+(course%3)*2;
                int cellX=(x+shift)%40;
                int cellY=y%height;
                relief+=Grain((x+shift)/40,course)*24;
                if(cellX<1 || cellY<1) relief-=34;
                if(cellX==1 || cellY==1) relief+=12;
                if(cellX==39 || cellY==height-1) relief-=10;
                if(surface==Surface.Avenue) tone=Offset(stoneTone,27,21,10);
                else if(surface==Surface.Granite) tone=Offset(stoneTone,5,7,5);
                else if(surface==Surface.Capstone) tone=Offset(stoneTone,15,14,8);
                else tone=Offset(stoneTone,-6,-5,-8);
                break;
            case Surface.Slate:
            case Surface.BrownTile:
            case Surface.OchreTile:
                int rib=x%16;
                int tile=y%24;
                float round=Mathf.Cos((rib-2)*Mathf.PI*2/16)*18;
                relief=relief*.63f+round+Grain(x/16,y/24)*12;
                if(rib==14 || tile==0) relief-=12;
                if(rib==2 || tile==1) relief+=6;
                if(surface==Surface.Slate) tone=Offset(grayTileTone,-20,-2,21);
                else if(surface==Surface.OchreTile) tone=Offset(grayTileTone,49,38,24);
                else tone=Offset(grayTileTone,13,9,4);
                break;
            case Surface.Timber:
            case Surface.TimberRed:
            case Surface.Lattice:
                relief+=Grain(x/2,y/30)*20+Mathf.Cos((x+Mathf.Cos(y*.07f))*0.44f)*4;
                if(surface==Surface.Timber) tone=Offset(woodTone,10,4,4);
                else if(surface==Surface.TimberRed) tone=Offset(woodTone,35,12,5);
                else tone=Offset(woodTone,-15,-16,-14);
                break;
            case Surface.Earth:
                tone=new Color32(130,120,98,255);
                relief+=Grain(x/2,y/3)*12;
                break;
            case Surface.Plaster:
                tone=new Color32(171,149,119,255);
                relief*=.78f;
                break;
            case Surface.Ridge:
                tone=new Color32(85,76,66,255);
                break;
            case Surface.Iron:
                tone=new Color32(62,61,55,255);
                relief*=.40f;
                break;
            case Surface.Brass:
                tone=new Color32(154,124,71,255);
                relief*=.54f;
                break;
            case Surface.Umber:
                tone=new Color32(139,98,71,255);
                relief+=Mathf.Cos(x*.38f)*4f;
                break;
            case Surface.Linen:
                tone=new Color32(188,165,122,255);
                relief+=Mathf.Cos(x*.38f)*7f;
                break;
            case Surface.Plant:
                tone=new Color32(87,74,57,255);
                break;
            default:
                tone=new Color32(91,107,75,255);
                relief+=Grain(x/2,y/3)*26;
                break;
        }
        byte Channel(byte c)=>(byte)Mathf.Clamp(Mathf.RoundToInt(c+relief),0,255);
        return new Color32(Channel(tone.r),Channel(tone.g),Channel(tone.b),255);
    }

    static Material MakeMaterial(Shader shader)
    {
        const int size=128;
        var surfaces=(Surface[])Enum.GetValues(typeof(Surface));
        var tiles=new Texture2DArray(size,size,surfaces.Length,TextureFormat.RGBA32,true,false)
        {
            name="HanTu Metropolis layered surfaces",
            wrapMode=TextureWrapMode.Repeat,
            filterMode=FilterMode.Trilinear,
            anisoLevel=6
        };
        var pixels=new Color32[size*size];
        foreach(var surface in surfaces)
        {
            for(int y=0;y<size;y++) for(int x=0;x<size;x++)
                pixels[y*size+x]=TonalPixel(surface,x,y);
            tiles.SetPixels32(pixels,(int)surface,0);
        }
        tiles.Apply(true,false);
        WriteAsset(tiles,Generated+"/SurfaceLayers.asset");
        var material=new Material(shader) {name="HanTu Metropolis",enableInstancing=true};
        material.SetTexture("_SurfaceMaps",tiles);
        WriteAsset(material,Generated+"/HanMetropolis.mat");
        return material;
    }


    static void CapturePalette(string path)
    {
        var bundle=AssetBundle.LoadFromFile(path);
        if(!bundle)throw new InvalidOperationException("No SmallCity palette at "+path);
        try
        {
            var prefab=bundle.LoadAsset<GameObject>("Assets/Model/Prefab/HanTu/SmallCity.prefab");
            if(!prefab)throw new InvalidOperationException("SmallCity package contains no SmallCity prefab");
            var surfaces=prefab.GetComponentsInChildren<MeshRenderer>(true);
            Color32 Sample(string name)
            {
                var texture=(Texture2D)surfaces.First(r=>r.name==name).sharedMaterial.GetTexture("_BaseMap");
                var pixels=texture.GetPixels32();
                return new Color32((byte)pixels.Average(p=>p.r),(byte)pixels.Average(p=>p.g),
                    (byte)pixels.Average(p=>p.b),255);
            }
            stoneTone=Sample("Wall"); woodTone=Sample("Wood"); grayTileTone=Sample("Roof");
            Debug.Log($"HAN_PALETTE stone {stoneTone}, wood {woodTone}, tile {grayTileTone}");
        }
        finally {bundle.Unload(true);}
    }
}
