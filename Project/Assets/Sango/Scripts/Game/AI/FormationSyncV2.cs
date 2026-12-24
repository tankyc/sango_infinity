using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace Sango.Core
{
    public sealed partial class FormationSync
    {
        const string DefaultOrigin="http://139.155.98.66";
        const string BookCache="AI.Patterns.v2";
        const int BookLimit=65536;
        static string Origin=DefaultOrigin;
        static string V2 => Origin+"/ai-learning/v2/";
        static bool extended,onlineV2;
        static int bookEpoch,sendEpoch;
        static string loadedRules,requested;
        static FormationBook latest;
        static UnityWebRequest sending,bookRequest;
        static readonly List<(string rules,BattleSample row)> pendingV2=new List<(string,BattleSample)>(64);
        internal static int Consent {get; private set;}=1;
        internal static bool Extended => Share && extended;
        internal static bool DownloadEnabled => download && !ScenarioTestDriver.IsRunning;
        internal static bool Vanilla => !(Sango.Mod.ModManager.Instance.mEnabledModList?.Count>0);
        internal static void Preload(Scenario s)
        {
            if(ScenarioTestDriver.IsRunning || host==null || s?.CommonData==null)return;
            s.aiPlanning??=new AIPlanningState();
            SnapshotV2(s.aiPlanning,s);
        }

        static void InitializeV2()
        {
            Origin=DefaultOrigin;
            string configured=Environment.GetEnvironmentVariable("SANGO_AI_HTTPS_ORIGIN");
            if(!string.IsNullOrWhiteSpace(configured))
            {
                if(Uri.TryCreate(configured,UriKind.Absolute,out var uri) && uri.Scheme=="https" &&
                   uri.UserInfo=="" && uri.AbsolutePath=="/" && uri.Query=="" && uri.Fragment=="")
                    Origin=uri.GetLeftPart(UriPartial.Authority);
                else {download=share=false; Origin="https://invalid.invalid";}
            }
            latest=null;loadedRules=requested=null;bookRequest=null;onlineV2=false;bookEpoch++;sendEpoch++;Consent++;
            pendingV2.Clear();
        }
        internal static string BookKey(string rules) => BookCache+"."+rules;

        static void StopBookRefresh()
        {
            bookEpoch++; requested=null; onlineV2=false;
            var previous=bookRequest;
            bookRequest=null;
            previous?.Abort();
        }
        static string BookStatus() => bookRequest!=null ? "战术原型 · 正在同步" :
            latest==null || !latest.ValidTimestamp(Now) ? "战术原型 · 本地方案" :
            $"战术原型 · {(onlineV2?"已同步":"本机保存")} v{latest.version} · {latest.rows.Length} 组";
        internal static FormationBook SnapshotV2(AIPlanningState state,Scenario s)
        {
            if(ScenarioTestDriver.IsRunning || host==null || s.CommonData==null) return null;
            string rules=state.Rules(s);
            if(loadedRules!=rules)
            {
                StopBookRefresh();
                loadedRules=rules;
                latest=null;
                // Leave the old single-slot key intact for existing saves and older clients.
                if(!AcceptV2(PlayerPrefs.GetString(BookKey(rules),""),rules))
                    AcceptV2(PlayerPrefs.GetString(BookCache,""),rules);
            }
            if(DownloadEnabled && requested!=rules)
            {
                requested=rules;
                host.StartCoroutine(FetchV2(rules,++bookEpoch));
            }
            return latest?.rules==rules && latest.ValidTimestamp(Now)?latest:null;
        }
        internal static bool CanReplace(FormationBook saved,FormationBook next,string rules,long now)
            => next!=null && next.Validate(rules,now) && (saved==null ||
                next.generated>=saved.generated && next.revision>=saved.revision &&
                (next.rows.Length>0 || saved.rows.Length==0));

        static bool AcceptV2(string json,string rules)
        {
            if(string.IsNullOrEmpty(json) || json.Length>BookLimit) return false;
            try
            {
                var next=JsonUtility.FromJson<FormationBook>(json);
                if(!CanReplace(latest,next,rules,Now))return false;
                latest=next;
                return true;
            }
            catch(ArgumentException){return false;}
        }
        static IEnumerator FetchV2(string rules,int epoch)
        {
            var data=new LimitedData(BookLimit);
            using(var req=new UnityWebRequest(V2+"model?rules="+rules,"GET",data,null))
            {
                req.timeout=5;req.redirectLimit=0;
                bookRequest=req;
                try {yield return req.SendWebRequest();}
                finally {if(bookRequest==req)bookRequest=null;}
                if(epoch!=bookEpoch || !DownloadEnabled || !Success(req))yield break;
                string json=data.Json;
                if(AcceptV2(json,rules))
                {
                    onlineV2=true;
                    if(latest.rows.Length>0)
                    {
                        PlayerPrefs.SetString(BookKey(rules),json);
                        PlayerPrefs.Save();
                    }
                }
            }
        }
        internal static void EnqueueV2(string rules,BattleSample row)
        {
            if(Extended && host!=null && pendingV2.Count<64)pendingV2.Add((rules,row));
        }
        static void RevokeV2(bool all)
        {
            sendEpoch++;
            if(all){Consent++;pendingV2.Clear();}
            else foreach(var item in pendingV2)item.row.ForgetMove();
            Scenario.Cur?.aiPlanning?.battles?.Revoke(all);
            sending?.Abort();
        }
        static IEnumerator FlushV2()
        {
            var batch=new BattleBatch();
            int failures=0, epoch=sendEpoch;
            while(true)
            {
                yield return new WaitForSecondsRealtime(30*(1<<failures));
                if(epoch!=sendEpoch){epoch=sendEpoch;batch.rows.Clear();failures=0;}
                if(!Extended || pendingV2.Count==0) continue;
                if(batch.rows.Count==0)
                {
                    batch.rules=pendingV2[0].rules;
                    foreach(var item in pendingV2)
                    {
                        if(item.rules!=batch.rules || batch.rows.Count>=16)break;
                        batch.rows.Add(item.row);
                    }
                }
                var data=new LimitedData();
                using(var req=new UnityWebRequest(V2+"samples","POST",data,
                    new UploadHandlerRaw(Encoding.UTF8.GetBytes(JsonUtility.ToJson(batch)))))
                {
                    req.SetRequestHeader("Content-Type","application/json");
                    req.timeout=6;req.redirectLimit=0;
                    sending=req;
                    try {yield return req.SendWebRequest();}
                    finally {sending=null;}
                    if(epoch!=sendEpoch)continue;
                    if((!Success(req) || !FormationOutbox.Acknowledged(data.Json,batch.rows.Count,2)) && ++failures<4)continue;
                    pendingV2.RemoveRange(0,batch.rows.Count);
                    batch.rows.Clear();
                    failures=0;
                }
            }
        }
    }
}
