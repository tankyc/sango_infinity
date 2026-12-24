using Sango.Core.San11;
using Sango.Render;
using Sango.Tools;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using static Sango.Tools.StudioUI;
using Box = UnityEngine.Rect;

namespace Sango.UI
{
    // Standalone title screen practice. No Scenario or combat event is created.
    public sealed class TroopPractice : MonoBehaviour
    {
        static TroopPractice instance;
        static readonly string[] Names={"默认","剑兵","枪兵","戟兵","弩兵","骑兵","走舸","楼船","斗舰","冲车","木兽","井阑","投石车"};
        static readonly int[] Types={0,1,2,3,4,5,8,9,10,11,12,13,14};
        static readonly float[] Speeds={1,.5f,.25f,2};
        RectTransform board;
        San11TroopLibrary bank;
        TroopStage stage;
        RawImage image;
        Text title, target, loss, clock, play, speed, crit, block, status, enabledText;
        Slider timeline;
        int example=4, defender, rate, remaining=6000;
        bool playing=true, critical, blocked;
        float time, angle=-12, zoom=1;
        int lastFrame=-1;

        internal static void Show()
        {
            if(instance) return;
            var library=Loader.ObjectLoader.LoadObject<San11TroopLibrary>(San11TroopLibrary.Path);
            if(!library || library.version!=2)
            {
                Debug.LogError("部队演练缺少地图兵模资源");
                return;
            }
            Open(library);
        }

        internal static TroopPractice Open(San11TroopLibrary library)
        {
            if(instance) return instance;
            var root=new GameObject("部队演练",typeof(RectTransform),typeof(Canvas),typeof(CanvasScaler),typeof(GraphicRaycaster)) { layer=5 };
            var canvas=root.GetComponent<Canvas>();
            canvas.renderMode=RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder=31990;
            var scaler=root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution=new Vector2(1280,768);
            scaler.screenMatchMode=CanvasScaler.ScreenMatchMode.Expand;
            instance=root.AddComponent<TroopPractice>();
            instance.bank=library;
            try { instance.Build(); instance.ResetStage(); }
            catch { instance.Close(); throw; }
            return instance;
        }

        Text Label(string value,int size,Color color,Box area,TextAnchor align=TextAnchor.MiddleLeft)
        {
            var t=Caption(board,value,size,color,align);
            t.rectTransform.Place(area);
            return t;
        }

        Text Button(string label,int x,int y,int w,UnityAction fn,bool accent=false)
        {
            var b=new ActionButton(board,label,StudioIcon.None,fn,18);
            b.Set(new Box(x,y,w,44));
            if(accent) b.Paint(Jade,Ink);
            return b.label;
        }

        Slider Range(Box bounds, float max, float value,UnityAction<float> changed)
        {
            var r=Node(board,"进度");
            r.Place(bounds);
            var bar=Surface(r,"轨道",StudioUI.Line,4,false,true);
            bar.rectTransform.Stretch(0,13);
            var thumb=Surface(r,"游标",Gold,5,true,true);
            thumb.rectTransform.sizeDelta=new Vector2(16,0);
            var slider=r.gameObject.AddComponent<Slider>();
            slider.handleRect=thumb.rectTransform;
            slider.targetGraphic=thumb;
            slider.maxValue=max;
            slider.value=value;
            NavigationOff(slider);
            slider.onValueChanged.AddListener(changed);
            return slider;
        }

        void Build()
        {
            Surface(transform,"背景",Ink,0,false,true).rectTransform.Stretch();
            var safe=Node(transform,"Safe");
            safe.Stretch();
            EditorMobileLayout.Install(safe,new Vector2(1280,768));
            board=Node(safe,"Board");
            board.anchorMin=board.anchorMax=board.pivot=Vector2.one*.5f;
            board.sizeDelta=new Vector2(1280,768);
            Label("部队演练",29,Gold,new Box(26,12,175,52));
            title=Label("",25,Paper,new Box(210,12,510,52));
            Button("上一例",736,16,105,()=>Step(-1));
            Button("下一例",851,16,105,()=>Step(1));
            Button("返回项目",1118,16,136,Close);
            image=Node(board,"战场").gameObject.AddComponent<RawImage>();
            image.rectTransform.Place(new Box(24,78,960,540));
            image.raycastTarget=false;
            Surface(board,"参数",Panel,8).rectTransform.Place(new Box(1000,78,256,540));
            Label("守方兵种",17,Muted,new Box(1016,88,220,32));
            Button("‹",1016,126,44,()=>Select(-1));
            target=Label("",20,Paper,new Box(1060,126,136,44),TextAnchor.MiddleCenter);
            Button("›",1196,126,44,()=>Select(1));
            Label("兵力变化",17,Muted,new Box(1016,187,220,30));
            loss=Label("",20,Gold,new Box(1016,221,220,32));
            Button("无减员",1016,265,70,()=>Loss(10000));
            Button("减四成",1093,265,70,()=>Loss(6000));
            Button("全灭",1170,265,70,()=>Loss(0));
            crit=Button("会心",1016,326,106,()=>{critical=!critical;ResetStage();});
            block=Button("受阻",1134,326,106,()=>{blocked=!blocked;ResetStage();});
            Label("视角",17,Muted,new Box(1016,389,80,32));
            Range(new Box(1080,389,148,32),360,angle+180,v=>angle=v-180);
            Label("缩放",17,Muted,new Box(1016,436,80,32));
            Range(new Box(1080,436,148,32),1.9f,zoom-.6f,v=>zoom=.6f+v);
            enabledText=Button("",1016,496,224,ToggleMap);
            Label("重新载入部队后生效",15,Muted,new Box(1016,548,224,35),TextAnchor.MiddleCenter);
            RefreshMapLabel();
            timeline=Range(new Box(32,633,950,36),2.5f,0,v=>Seek(v));
            clock=Label("",19,Gold,new Box(1016,632,230,38),TextAnchor.MiddleCenter);
            play=Button("暂停",24,688,100,()=>Play(!playing),true);
            Button("重播",134,688,96,()=>{time=0;Play(true);});
            Button("命中",240,688,96,()=>Seek(1.2f));
            Button("上一帧",346,688,96,()=>Seek(time-1/60f));
            Button("下一帧",452,688,96,()=>Seek(time+1/60f));
            speed=Button("1×",558,688,85,()=>{rate=(rate+1)%Speeds.Length;speed.text=Speeds[rate]+"×";});
            status=Label("",17,Jade,new Box(666,680,588,60),TextAnchor.MiddleRight);
        }

        void RefreshMapLabel() => enabledText.text=San11TroopLibrary.Enabled?"地图演出 · 已启用":"地图演出 · 已关闭";
        void ToggleMap()
        {
            PlayerPrefs.SetInt(San11TroopLibrary.Preference,San11TroopLibrary.Enabled?0:1);
            RefreshMapLabel();
        }

        void Select(int step) { defender=(defender+step+Types.Length)%Types.Length; ResetStage(); }
        void Step(int step) { example=(example+step+TroopExample.All.Length)%TroopExample.All.Length; ResetStage(); }
        void Loss(int value) { remaining=value; ResetStage(); }
        void Play(bool run) { playing=run; play.text=run?"暂停":"播放"; }
        void Seek(float value) { time=Mathf.Clamp(value,0,2.5f); Play(false); }

        void ResetStage()
        {
            image.texture=null;
            stage?.Dispose();
            stage=null;
            var sample=TroopExample.All[example];
            title.text=sample.title;
            crit.text=critical?"会心 · 开":"会心 · 关";
            block.text=blocked?"受阻 · 开":"受阻 · 关";
            time=0;
            Play(true);
            stage=new TroopStage(bank,sample,critical,blocked,null,bank.Unit(Types[defender]),10000,remaining);
            var unit=stage.defender;
            target.text=unit ? Names[System.Array.IndexOf(Types,unit.troopType)] : "建筑";
            loss.text=unit && unit.sheet ? $"10,000 → {remaining:N0}" : "单体目标";
            status.text=unit && unit.sheet ? $"守方阵位   {unit.Count} → {unit.CountAt(remaining)}     ·     蓝色为守方" :
                unit ? "兵器与船只使用独立模型动作" : "建筑目标只演示着弹与命中特效";
        }

        void Update()
        {
            if(Input.GetKeyDown(KeyCode.Escape)) { Close(); return; }
            if(Input.GetKeyDown(KeyCode.Space)) Play(!playing);
            if(Input.GetKeyDown(KeyCode.LeftArrow)) Step(-1);
            if(Input.GetKeyDown(KeyCode.RightArrow)) Step(1);
            if(playing) time=(time+Time.unscaledDeltaTime*Speeds[rate])%2.5f;
            Draw();
        }

        internal void Draw()
        {
            if(stage==null) return;
            image.texture=stage.Draw(time,angle,zoom);
            timeline.SetValueWithoutNotify(time);
            int frame=Mathf.RoundToInt(time*60);
            if(frame!=lastFrame) clock.text=$"{frame/60f:0.00} / 2.50 秒";
            lastFrame=frame;
        }

        internal void Close()
        {
            gameObject.SetActive(false);
            San11Renderer.Free(gameObject);
        }

        void OnDisable()
        {
            stage?.Dispose();
            stage=null;
            if(instance==this) instance=null;
        }
    }
}
