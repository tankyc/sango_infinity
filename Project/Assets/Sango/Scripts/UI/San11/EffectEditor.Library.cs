using System;
using System.Collections.Generic;
using System.IO;
using Sango.Core.San11;
using UnityEngine;
using UnityEngine.UI;

namespace Sango.UI
{
    public sealed partial class EffectEditor
    {
        readonly List<Texture2D> thumbnails=new();

        void Dismiss()
        {
            if (modal) Delete(modal.gameObject);
            modal=null;
            foreach (var t in thumbnails) San11Renderer.Free(t);
            thumbnails.Clear();
        }

        RectTransform Popup(string name,float w,float h)
        {
            End();
            Dismiss();
            modal=Paint(Fill(frame,"Modal"),new Color(0,.016f,.035f,.86f),true);
            var box=Paint(Rect(modal,"Dialog"),Panel,true);
            box.sizeDelta=new Vector2(w,h);
            Paint(Box(box,"Top",0,0,w,3),Accent);
            Label(Box(box,"Prompt",22,6,w-44,64),name,24,Gold,TextAnchor.MiddleLeft);
            return box;
        }

        void Exit() => Confirm(()=>Delete(gameObject));

        void Confirm(Action next)
        {
            End();
            Dismiss();
            if (!dirty) { next(); return; }
            var box=Popup("当前特效有未保存的修改",640,196);
            Button(box,"取消",20,100,180,68,Dismiss);
            Button(box,"放弃修改",214,100,180,68,()=>{ Dismiss(); next(); });
            Button(box,"保存并继续",408,100,212,68,()=>{ Save(); Dismiss(); next(); },true);
        }

        // Custom and flat compositions have no KSEF template dependencies.
        // Copy the composition so a later edit never changes another slot implicitly.
        void BindToPerformance(int page)
        {
            var ids=new List<int>();
            // Keep the existing troop and duel pages in their original order.
            for (int i=0;i<244;i++) if (CanApply(i) && !Sango.Render.MapEffectConfig.Supports(i)) ids.Add(i);
            for (int i=0;i<244;i++) if (Sango.Render.MapEffectConfig.Supports(i)) ids.Add(i);
            var box=Popup("选择演出位置  ·  保存作品并复制到指定编号",940,540);
            Button(box,"返回",810,10,110,56,Dismiss);
            for (int j=0;j<16 && page*16+j<ids.Count;j++)
            {
                int key=ids[page*16+j];
                bool used=System.IO.File.Exists(library.FileName(key));
                Button(box,Name(key)+(used ? "  ·  已编辑" : ""),20+j%4*228,84+j/4*88,216,76,()=>
                {
                    string question=used ? "覆盖并启用 "+Name(key)+" 已有的编辑版本？" : "复制并启用 "+Name(key)+"？";
                    var confirm=Popup(question,660,204);
                    Button(confirm,"取消",34,100,276,68,Dismiss);
                    Button(confirm,"保存并启用",330,100,296,68,()=>
                    {
                        var copy=JsonUtility.FromJson<EffectDesign>(JsonUtility.ToJson(Document));
                        copy.key=key;
                        copy.applied=true;
                        Save();
                        try { library.Save(copy,0,imports); }
                        catch (Exception e) { throw new IOException("原作品已保存，复制失败 · "+e.Message,e); }
                        Dismiss();
                        Status("已保存作品并复制到 "+Name(key)+"，相关演出下次使用新版本");
                    },true);
                });
            }
            Pages(box,page,ids.Count,16,BindToPerformance,452);
        }

        void LayerList(int page)
        {
            var box=Popup("图层  ·  编号越大越靠前",940,540);
            Button(box,"返回",810,10,110,56,Dismiss);
            for (int j=0;j<16;j++)
            {
                int i=page*16+j;
                if (i>=Document.layers.Count) break;
                var l=Document.layers[i];
                string name=!playback.Image(i) ? "缺图" : l.hidden ? "已隐藏" : !string.IsNullOrEmpty(l.png) ? "导入" : l.image<0 ? "纯色" :
                    l.image>=1000 ? Name(l.image) : "图集 "+l.image;
                Button(box,$"{i+1:D2}   {name}",20+j%4*228,84+j/4*88,216,76,()=>{ Dismiss(); Select(i); },i==selected);
            }
            Pages(box,page,Document.layers.Count,16,p=>LayerList(p),452);
        }

        void Pages(RectTransform box,int page,int total,int size,Action<int> open,float y)
        {
            int count=Mathf.Max(1,(total+size-1)/size);
            Button(box,"上一页",20,y,180,64,()=>open((page+count-1)%count)).interactable=count>1;
            var label=Label(Box(box,"Page",206,y,222,64),$"{page+1} / {count} 页 · {total} 项",20,Muted);
            if (count>1)
            {
                var jump=Slider(Box(box,"Jump",432,y+3,292,58),1,count,page+1,
                    v=>label.text=$"{(int)v} / {count} 页 · {total} 项");
                jump.wholeNumbers=true;
                var release=new UnityEngine.EventSystems.EventTrigger.Entry {
                    eventID=UnityEngine.EventSystems.EventTriggerType.PointerUp
                };
                release.callback.AddListener(_=>{ if ((int)jump.value!=page+1) Safe(()=>open((int)jump.value-1)); });
                jump.gameObject.AddComponent<UnityEngine.EventSystems.EventTrigger>().triggers.Add(release);
            }
            Button(box,"下一页",740,y,180,64,()=>open((page+1)%count)).interactable=count>1;
        }

        // A bounded page of thumbnails avoids decoding the whole flat bank on a phone.
        void Library(int mode,int page)
        {
            bool picker=mode>=3;
            bool atlas=mode==3, flat=mode==1 || mode==4;
            int total=atlas ? 32 : flat ? 347 : mode==2 ? 0 : 246;
            var keys=mode==2 ? library.SavedKeys() : null;
            if (keys!=null) total=keys.Count;
            int size=flat || atlas ? 12 : 16;
            if (page*size>=total) page=0;
            var box=Popup(picker ? "贴图库" : "特效库",940,600);
            if (picker)
            {
                Button(box,"公共图集",216,12,186,56,()=>Library(3,0),atlas);
                Button(box,"平面图片",412,12,186,56,()=>Library(4,0),flat);
            }
            else
            {
                Button(box,"原版定义",166,12,176,56,()=>Library(0,0),mode==0);
                Button(box,"平面图片",352,12,176,56,()=>Library(1,0),flat);
                Button(box,"我的作品",538,12,176,56,()=>Library(2,0),mode==2);
            }
            Button(box,"返回",804,12,116,56,Dismiss);
            if (total==0) Label(Box(box,"Empty",50,230,840,100),"保存特效后，作品会显示在这里",24,Muted);
            using var batch=size==12 ? new EffectLibrary.ThumbnailPage() : null;
            for (int j=0;j<size && j+page*size<total;j++)
            {
                int i=j+page*size;
                int key=mode==2 ? keys[i] : flat ? 1000+i : i;
                string label=atlas ? $"图集 {key:D2}" : Name(key);
                if (!flat && !atlas && key<246)
                    label+="\n"+System.IO.Path.GetFileNameWithoutExtension(library.Index.effects[key].file);
                int height=size==12 ? 140 : 105;
                var button=Button(box,label,20+j%4*228,82+j/4*height,216,height-10,()=>
                {
                    if (!picker) { Confirm(()=>Open(key)); return; }
                    Dismiss();
                    Change(()=>
                    {
                        Active.png=null;
                        Active.image=key;
                        Active.fullImage=true;
                        Active.columns=Active.rows=1;
                    },true);
                },picker ? string.IsNullOrEmpty(Active.png) && Active.image==key : Document.key==key);
                if (size!=12) continue;
                var caption=button.GetComponentInChildren<Text>();
                Texture2D tex;
                try { tex=library.Texture(0,new EffectDesign.Layer { image=key },null,batch); }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is OverflowException)
                {
                    caption.text+="\n图片不可用";
                    button.interactable=false;
                    continue;
                }
                caption.rectTransform.offsetMax=new Vector2(-4,-88);
                thumbnails.Add(tex);
                float scale=Mathf.Min(196f/tex.width,80f/tex.height);
                float w=tex.width*scale,h=tex.height*scale;
                var view=Box(button.transform,"Thumbnail",108-w*.5f,46-h*.5f,w,h).gameObject.AddComponent<RawImage>();
                view.texture=tex;
                view.uvRect=new Rect(0,1,1,-1);
                view.raycastTarget=false;
            }
            Pages(box,page,total,size,p=>Library(mode,p),516);
        }
    }
}
