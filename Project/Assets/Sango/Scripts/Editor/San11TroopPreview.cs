using System;
using Sango.Render;
using UnityEditor;
using UnityEngine;

namespace Sango.EditorTools
{
    public sealed class San11TroopPreview : EditorWindow
    {
        TroopStage stage;
        int action,mode,idle,fx,special,pose,victim,remaining=6000;
        static readonly string[] Defenders={"默认","剑兵","枪兵","戟兵","弩兵","骑兵"};
        San11MapUnit customSoldier;
        static readonly string[] Modes={"战法","小兵待机","单项特效","特殊兵种"};
        static readonly string[] Specials=Array.ConvertAll(SpecialSoldierImporter.Styles,s=>$"{s.id}  {s.label}");
        static readonly string[] Poses={"待机","近战","远程","受击","战法演练"};
        static readonly string[] Troops={"剑兵","枪兵","戟兵","弩兵","骑兵"};
        static readonly string[] Effects=Array.ConvertAll(San11TroopTables.Effects,id=>"Fx"+id+"  ·  KSEF "+(125+id));
        bool Inspect=>mode==1 || (mode==3 && pose!=4);
        float Length
        {
            get
            {
                if (mode==2) return bank.Effect(San11TroopTables.Effects[fx]).duration;
                if (!Inspect) return 2.5f;
                var unit=stage?.attacker;
                if (!unit) return 1;
                return unit.motion<0 ? unit.sheet.cycle : unit.sheet.tracks[6*unit.motion].Duration;
            }
        }
        bool critical,blocked,playing=true;
        float time,angle,speed=1,zoom=1,unitYaw=90;
        double last;
        San11TroopLibrary bank;
        static readonly string[] Labels=Array.ConvertAll(TroopExample.All,e=>e.title);

        [MenuItem("Sango/部队表现/战法演出预览")]
        public static void ShowPreview() => GetWindow<San11TroopPreview>("部队演出");

        void OnDisable() { stage?.Dispose(); stage=null; }
        void Update()
        {
            double now=EditorApplication.timeSinceStartup;
            if (playing && bank && bank.version==2 && last>0 && now-last>=1.0/30)
            {
                time=(time+(float)(now-last)*speed)%Length;
                Repaint();
            }
            else if (playing && last>0) return;
            last=now;
        }

        void OnGUI()
        {
            if (!bank || bank.version!=2)
            {
                bank=AssetDatabase.LoadAssetAtPath<San11TroopLibrary>(San11TroopImporter.Root+"Catalog.asset");
                if (!bank || bank.version!=2)
                {
                    EditorGUILayout.HelpBox("请先导入本体部队动画和特效。",MessageType.Info);
                    return;
                }
            }
            EditorGUI.BeginChangeCheck();
            using (new EditorGUILayout.HorizontalScope())
            {
                mode=EditorGUILayout.Popup(mode,Modes,GUILayout.Width(110));
                if (mode==1) idle=EditorGUILayout.Popup(idle,Troops);
                else if (mode==2) fx=EditorGUILayout.Popup(fx,Effects);
                else if (mode==3)
                {
                    special=EditorGUILayout.Popup(special,Specials);
                    pose=EditorGUILayout.Popup(pose,Poses);
                }
                else
                {
                    action=EditorGUILayout.Popup(action,Labels);
                    critical=GUILayout.Toggle(critical,"会心",GUILayout.Width(62));
                    blocked=GUILayout.Toggle(blocked,"受阻",GUILayout.Width(62));
                }
            }
            if(mode==0 && !TroopExample.All[action].building)
            {
                victim=EditorGUILayout.Popup("守方兵种",victim,Defenders);
                remaining=EditorGUILayout.IntSlider("一万兵受击后",remaining,0,10000);
            }
            if (mode==1)
                customSoldier=(San11MapUnit)EditorGUILayout.ObjectField("自定义小兵（可选）",customSoldier,
                    typeof(San11MapUnit),false);
            if (EditorGUI.EndChangeCheck()) { OnDisable(); time=0; }
            if (mode==1 && customSoldier && (!customSoldier.sheet || !customSoldier.CanBind()))
            {
                EditorGUILayout.HelpBox("请选择具有有效六向帧表和材质的小兵预制体。",MessageType.Warning);
                return;
            }
            if (stage==null)
            {
                var template=mode==1 ? customSoldier : null;
                int example=mode==1 ? 19+idle : mode==2 ? 0 : action;
                if (mode==3)
                {
                    var style=SpecialSoldierImporter.Styles[special];
                    template=SpecialSoldierImporter.Load(style);
                    if (!template || !template.sheet || !template.CanBind())
                    {
                        EditorGUILayout.HelpBox("请先生成特殊兵种二维序列帧。",MessageType.Warning);
                        return;
                    }
                    example=Inspect ? 18+style.source : style.source switch {2=>0,3=>4,4=>6,_=>9};
                }
                stage=new TroopStage(bank,TroopExample.All[example],mode==0 && critical,mode==0 && blocked,template,
                    mode==0 && victim>0 ? bank.Unit(victim) : null,mode==0 ? 10000 : 0,remaining)
                {
                    idleOnly=Inspect, effectOnly=mode==2 ? San11TroopTables.Effects[fx] : -1
                };
                if (mode==3 && Inspect)
                    stage.attacker.motion=template.StageMotion(pose switch {1=>2,2=>4,3=>3,_=>0});
            }
            if (Inspect)
            {
                if (mode==3) stage.attacker.progress=Mathf.Clamp01(time/Length);
                unitYaw=EditorGUILayout.Slider("部队朝向",unitYaw,-180,180);
                stage.attacker.transform.parent.rotation=Quaternion.Euler(0,unitYaw,0);
            }
            var rect=GUILayoutUtility.GetAspectRect(16f/9);
            if (Event.current.type==EventType.Repaint)
                GUI.DrawTexture(rect,stage.Draw(time,angle,zoom),ScaleMode.ScaleToFit);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(playing?"暂停":"播放")) playing=!playing;
                if (GUILayout.Button("重播")) { time=0; playing=true; }
                if (GUILayout.Button("下一帧")) { playing=false; time=(time+1/60f)%Length; }
                if (mode==0 && GUILayout.Button("命中")) { playing=false; time=1.2f; }
            }
            time=EditorGUILayout.Slider("进度（秒）",time,0,Length);
            angle=EditorGUILayout.Slider("相机方向",angle,-180,180);
            zoom=EditorGUILayout.Slider("缩放",zoom,.6f,2.5f);
            speed=EditorGUILayout.Slider("速度",speed,.1f,2);
        }
    }
}
