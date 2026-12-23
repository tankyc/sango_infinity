using UnityEngine;
using Sango.Core;
using static UnityEngine.Mathf;

namespace Sango.Render.Model
{
    // 攻击由战斗事件采样，只有命中后的余尘和支援动作使用本地时钟。
    internal sealed class HanBattleMotion
    {
        readonly Transform root, yaw, arm, weight, stone, left, right;
        readonly Transform[] guns;
        readonly Vector3[] stocks;
        readonly Vector3 loaded;
        readonly string id;
        readonly HanBattleEffects fx;
        Vector3 target;
        Quaternion start, aim;
        float hit=-10, pulse=-10;
        int sounded;
        internal bool Firing { get; private set; }

        internal static bool Supports(string name) =>
            name=="toushitai" || name=="4487" || name=="lianlulou" ||
            name=="taigutai" || name=="junyuetai" || name=="stone_maze";

        internal HanBattleMotion(Transform root,string id)
        {
            this.root=root;
            this.id=id;
            fx=new HanBattleEffects(root);
            if (id=="toushitai")
            {
                yaw=root.Find("Turntable");
                arm=root.Find("Turntable/Arm");
                weight=root.Find("Turntable/Arm/Weight");
                stone=root.Find("Turntable/Arm/Payload");
                if (stone) loaded=stone.localPosition;
            }
            if (id=="lianlulou")
            {
                guns=new Transform[4];
                stocks=new Vector3[4];
                for(int i=0;i<4;i++)
                {
                    guns[i]=root.Find("Ballista"+i);
                    if (guns[i]) stocks[i]=guns[i].localPosition;
                }
            }
            if (id=="taigutai" || id=="junyuetai")
            {
                left=root.Find(id=="taigutai"?"MalletL":"Bells0");
                right=root.Find(id=="taigutai"?"MalletR":"Bells1");
            }
        }

        static Quaternion Face(Vector3 dir) => Quaternion.Euler(0,-Atan2(dir.z,dir.x)*Rad2Deg,0);
        static float Ease(float t,float a,float b) => SmoothStep(0,1,InverseLerp(a,b,t));

        internal bool SampleAttack(Vector3 point,float t)
        {
            if (id!="4487" && guns==null && (!yaw || !arm || !weight || !stone)) return false;
            if (guns!=null) foreach(var gun in guns) if(!gun) return false;
            if (t<=0)
            {
                Firing=true;
                hit=-10;
                sounded=0;
                target=point;
                start=yaw?yaw.localRotation:Quaternion.identity;
                aim=Face(root.InverseTransformPoint(target));
            }
            if (!Firing) return false;
            fx.Begin(MapRender.Instance?.mapCamera?.camera);
            if (yaw) Throw(Clamp01(t)); else Volley(Clamp01(t));
            fx.Flush();
            return true;
        }

        void Throw(float t)
        {
            const float release=.42f, angle=-69f;
            yaw.localRotation=Quaternion.Slerp(start,aim,Ease(t,0,.26f));
            // 上弦蓄力，长臂加速到释放角后仍沿惯性前摆，绳索制动再缓慢回收。
            float pitch=9*Ease(t,.14f,.265f);
            if (t>.265f && t<=release) pitch=Lerp(9,angle,Pow((t-.265f)/(release-.265f),2));
            if (t>release)
            {
                float brake=Clamp01((t-release)/.125f);
                pitch=angle-63*(2*brake-brake*brake)+132*Ease(t,.62f,1);
                if (t>.545f) pitch+=6*Sin((t-.545f)*46)*(1-Ease(t,.545f,.76f));
            }
            arm.localRotation=Quaternion.AngleAxis(pitch,Vector3.forward);
            weight.localRotation=Quaternion.AngleAxis(-pitch+12*Sin(t*25)*Sin(PI*t),Vector3.forward);
            if (t<release)
            {
                stone.localPosition=loaded;
                stone.localRotation=Quaternion.identity;
                return;
            }
            // 解析释放点，跳帧时从同一位置出手，不依赖上一帧武器姿态。
            var point=yaw.TransformPoint(arm.localPosition+Quaternion.AngleAxis(angle,Vector3.forward)*loaded);
            float f=(t-release)/(1-release);
            float height=Clamp(Vector3.Distance(point,target)*.27f,9,29);
            stone.position=Arc(point,target,f,height);
            stone.localRotation=Quaternion.Euler(310*f,160*f,550*f-pitch);
            for(int i=1;i<=6;i++)
            {
                float s=f-i*.021f;
                if(s<0) break;
                fx.Streak(Arc(point,target,s,height),Arc(point,target,s+.021f,height),
                    .76f-.08f*i,new Color(.94f,.84f,.63f,.48f-.064f*i));
            }
        }

        static Vector3 Arc(Vector3 a,Vector3 b,float f,float h) =>
            Vector3.LerpUnclamped(a,b,f)+Vector3.up*(4*h*f*(1-f));

        // 箭楼三座木台散射，连弩四机分三排轮射。发射点固定在弓弩前端。
        void Volley(float t)
        {
            bool bolts=guns!=null;
            int count=bolts?4:3;
            for(int i=0;i<count;i++)
            {
                Vector3 local=bolts?stocks[i]:i==0?new Vector3(-3.72f,10.6f,0):new Vector3(2.68f,8.39f,i==1?-4.62f:4.62f);
                Quaternion facing=Face(root.InverseTransformPoint(target)-local);
                Vector3 origin=root.TransformPoint(local+facing*(bolts?new Vector3(3.12f,.8f,0):Vector3.right));
                float kick=0;
                for(int j=0;j<(bolts?3:5);j++)
                {
                    float launch=(bolts?.245f:.055f)+.024f*i+j*(bolts?.129f:.083f);
                    float elapsed=t-launch;
                    if(elapsed<0) continue;
                    if(j>=sounded)
                    {
                        sounded=j+1;
                        GameMedia.Instance.PlaySfx(94,.7f);
                    }
                    if(elapsed<.12f) kick=Sin(PI*elapsed/.12f);
                    float f=elapsed/(.89f+.024f*i-launch);
                    if(f>=1) continue;
                    int k=i*5+j;
                    var end=target+new Vector3(2*Sin(k*3.8f),.82f,2*Cos(k*1.7f));
                    float lift=bolts?4+j:8+j;
                    var p=Arc(origin,end,f,lift);
                    var dir=(end-origin+Vector3.up*(4*lift*(1-2*f))).normalized;
                    fx.Arrow(p,dir,bolts);
                }
                if(!bolts) continue;
                guns[i].localRotation=Quaternion.Slerp(Quaternion.identity,facing,Ease(t,0,.22f));
                guns[i].localPosition=stocks[i]-facing*Vector3.right*(kick*.54f);
            }
        }

        internal void EndAttack(bool impact)
        {
            Firing=false;
            fx.Hide();
            if(!impact){Reset();return;}
            if (stone)
            {
                stone.localPosition=loaded;
                stone.localRotation=Quaternion.identity;
                stone.localScale=Vector3.zero;
            }
            hit=Time.time;
        }

        internal bool Support()
        {
            if(id!="stone_maze" && !left) return false;
            if(Time.time-pulse<1.05f) return false;
            pulse=Time.time;
            return true;
        }

        internal bool Tick(Camera camera,float time)
        {
            float u=(time-hit)/.54f, s=(time-pulse)/1.28f;
            fx.Begin(camera);
            if (u<1)
            {
                float back=Ease(u,.1f,.98f);
                if (yaw) yaw.localRotation=Quaternion.Slerp(aim,Quaternion.identity,back);
                if (guns!=null) for(int i=0;i<4;i++)
                    guns[i].localRotation=Quaternion.Slerp(Face(root.InverseTransformPoint(target)-stocks[i]),Quaternion.identity,back);
                if(stone) stone.localScale=Vector3.one*Ease(u,.4f,.94f);
                if(FogIntel.IsWorldPosVisible(target)) fx.Impact(target,u,stone);
            }
            else if(stone) stone.localScale=Vector3.one;
            if (s<1)
            {
                bool drum=id=="taigutai";
                if(left && right)
                {
                    float swing=Sin(PI*s)*Sin(PI*6*s);
                    float a=drum?39*Max(0,swing):17*swing;
                    float b=drum?39*Max(0,-swing):-12*swing;
                    var axis=Vector3.forward;
                    left.localRotation=Quaternion.AngleAxis(a,axis);
                    right.localRotation=Quaternion.AngleAxis(b,axis);
                }
                fx.Signal(s,id);
            }
            else if(left && right) left.localRotation=right.localRotation=Quaternion.identity;
            fx.Flush();
            return u<1 || s<1;
        }

        internal void Reset()
        {
            hit=pulse=-10;
            Firing=false;
            fx.Hide();
            if (yaw) yaw.localRotation=Quaternion.identity;
            if (arm) arm.localRotation=Quaternion.identity;
            if (weight) weight.localRotation=Quaternion.identity;
            if (stone)
            {
                stone.localPosition=loaded;
                stone.localScale=Vector3.one;
                stone.localRotation=Quaternion.identity;
            }
            if(guns!=null) for(int i=0;i<4;i++) if(guns[i])
            {
                guns[i].localRotation=Quaternion.identity;
                guns[i].localPosition=stocks[i];
            }
            if(left && right) left.localRotation=right.localRotation=Quaternion.identity;
        }

        internal void Dispose() => fx.Dispose();
    }
}
