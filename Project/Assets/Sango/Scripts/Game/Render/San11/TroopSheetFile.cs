using System;
using UnityEngine;
using static Sango.Workshop.WorkshopData;

namespace Sango.Render
{
    // Portable atlas coordinates start at the top-left. Each track owns its own clock.
    [Serializable]
    internal sealed class TroopSheetFile
    {
        [Serializable] internal struct Frame
        {
            public int x,y,w,h;
            public float centerX,centerY,end;
        }
        [Serializable] internal struct Track { public Frame[] frames; }
        public int width,height;
        public float pixelSize,cycle;
        public Track[] tracks;

        internal static TroopSheetFile From(San11SoldierSheet sheet)
        {
            int w=sheet.material.mainTexture.width,h=sheet.material.mainTexture.height;
            var file=new TroopSheetFile { width=w,height=h,pixelSize=sheet.pixelSize,cycle=sheet.cycle,tracks=new Track[66] };
            for(int i=0;i<66;i++)
            {
                var src=sheet.tracks[i].keys;
                file.tracks[i].frames=Array.ConvertAll(src,k=>new Frame {
                    x=Mathf.RoundToInt(k.uv.x*w-.5f),
                    y=Mathf.RoundToInt((k.uv.y<k.uv.w ? k.uv.y : 1-k.uv.y)*h-.5f),
                    w=Mathf.RoundToInt(k.size.x),h=Mathf.RoundToInt(k.size.y),
                    centerX=k.center.x,centerY=k.center.y,end=k.end
                });
            }
            return file;
        }

        internal void Apply(San11SoldierSheet sheet,Texture texture,bool upright)
        {
            Require(width==texture.width && height==texture.height && tracks?.Length==66,"兵模图集尺寸或轨道数量不匹配");
            Range(pixelSize,.001f,1,"兵模像素比例");
            Range(cycle,.001f,60,"兵模周期");
            var result=new San11SoldierSheet.Track[66];
            int total=0;
            for(int i=0;i<66;i++)
            {
                var group=tracks[i].frames;
                Require(group!=null && (i>=12 || group.Length!=0) && (total+=group.Length)<=8192,"兵模帧表不完整或超过 8192 帧");
                var keys=result[i].keys=new San11SoldierSheet.Key[group.Length];
                float last=0;
                for(int n=0;n<group.Length;n++)
                {
                    var f=group[n];
                    Require(f.x>=0 && f.y>=0 && f.w>0 && f.h>0 && f.x<=width-f.w && f.y<=height-f.h &&
                        f.end>last && f.end<=60 && Mathf.Abs(f.centerX)<=4096 && Mathf.Abs(f.centerY)<=4096,"兵模帧范围或时间错误");
                    last=f.end;
                    float top=(f.y+.5f)/height,bottom=(f.y+f.h-.5f)/height;
                    keys[n]=new San11SoldierSheet.Key { end=f.end,center=new Vector2(f.centerX,f.centerY),size=new Vector2(f.w,f.h),
                        uv=new Vector4((f.x+.5f)/width,upright?1-top:top,(f.x+f.w-.5f)/width,upright?1-bottom:bottom) };
                }
            }
            sheet.tracks=result;
            sheet.cycle=cycle;
            sheet.pixelSize=pixelSize;
        }
    }
}
