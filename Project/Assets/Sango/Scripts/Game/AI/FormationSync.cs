using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

namespace Sango.Core
{
    // A retry owns the original prefix of the queue. New arrivals keep their own retry budget.
    internal sealed class FormationOutbox
    {
        readonly List<FormationSample> pending = new List<FormationSample>(64);
        readonly FormationBatch batch = new FormationBatch();
        public int Epoch { get; private set; }
        public int Failures { get; private set; }

        public void Add(FormationSample row)
        {
            if (row != null && pending.Count < 64) pending.Add(row);
        }

        public FormationBatch Prepare()
        {
            if (pending.Count == 0) return null;
            if (batch.rows.Count == 0)
                for (int i = 0; i < pending.Count && i < 16; i++) batch.rows.Add(pending[i]);
            return batch;
        }

        public void Revoke(bool all)
        {
            Epoch++;
            batch.rows.Clear();
            Failures = 0;
            if (all) pending.Clear();
            else foreach (var sample in pending) sample.moved = 0;
        }

        internal static bool Acknowledged(string json, int sent, int expected=1)
        {
            if (string.IsNullOrEmpty(json)) return false;
            try
            {
                var reply = JObject.Parse(json, new JsonLoadSettings {
                    DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
                // A retry can legitimately insert zero new rows because the server deduplicates IDs.
                return reply.Count == 2 && (reply["schema"] as JValue)?.Value is long schema && schema == expected &&
                    (reply["accepted"] as JValue)?.Value is long accepted && accepted >= 0 && accepted <= sent;
            }
            catch (Newtonsoft.Json.JsonException) { return false; }
        }

        public void Complete(int epoch, string response)
        {
            if (epoch != Epoch || batch.rows.Count == 0) return;
            if (!Acknowledged(response,batch.rows.Count) && ++Failures < 4) return;
            pending.RemoveRange(0,batch.rows.Count);
            batch.rows.Clear();
            Failures = 0;
        }
    }

    // Deliberately separate from debugging telemetry and mod-overridable AI parameters.
    public sealed partial class FormationSync : MonoBehaviour
    {
        static string Endpoint => Origin+"/ai-learning/v1/";
        const string Cache = "AI.Model.v1";
        const int MaxBytes = 8192;
        static FormationSync host;
        static FormationModel current;
        static int mode;
        static bool download, share, demonstrate;
        static readonly FormationOutbox outbox = new FormationOutbox();
        static bool online;
        static UnityWebRequest upload, basicRequest;
        static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        public static bool Share => share && !ScenarioTestDriver.IsRunning;
        public static bool Demonstrate => demonstrate && !ScenarioTestDriver.IsRunning;
        public static string Mode => (ScenarioTestDriver.IsRunning ? 0 : mode) switch
        {
            1 => "Legacy", 2 => "Templates", 3 => "Adaptive", _ => AIConfig.Instance.aiPlanningMode
        };
        public static bool Enabled => Mode == "Templates" || Mode == "Adaptive";
        public static bool Adaptive => Mode == "Adaptive" && AIConfig.Instance.useFrontPlanner;

        // Only missing preferences take the defaults. An explicit opt-out survives upgrades.
        internal static void ReadSettings(Func<string,int,int> read)
        {
            mode = read("AI.Mode", 0);
            download = read("AI.Download", 1) == 1;
            demonstrate = read("AI.Demonstrate", 0) == 1;
            share = read("AI.Share", 1) == 1;
            extended = read("AI.Extended", 1) == 1;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void StartLearning()
        {
            if (host != null) return;
            outbox.Revoke(true);
            current = null;
            basicRequest = null;
            online = false;
            ReadSettings(PlayerPrefs.GetInt);
            InitializeV2();
            if (Application.isBatchMode) return;
            Accept(PlayerPrefs.GetString(Cache, ""));
            var obj = new GameObject("[AI Formation Sync]");
            DontDestroyOnLoad(obj);
            host = obj.AddComponent<FormationSync>();
            if (download) host.StartCoroutine(Fetch());
            host.StartCoroutine(Flush());
            host.StartCoroutine(FlushV2());
        }

        public static void Settings(IVariablesSetting ui)
        {
            ui.AddBigTitle("AI 编队与学习");
            string status = basicRequest != null ? "正在同步" :
                current == null || !current.Valid(Now) ? "使用本地方案" :
                (online ? "已同步 " : "本机保存 ") + current.rows.Length + " 组权重";
            ui.AddTitle("编队数据 · " + status);
            ui.AddTitle(BookStatus());
            string configured = AIConfig.Instance.aiPlanningMode switch
            {
                "Adaptive" when AIConfig.Instance.useFrontPlanner => "针对与学习",
                "Adaptive" or "Templates" => "强队模板",
                "Shadow" => "原版试算",
                _ => "原版"
            };
            ui.AddDropdownItem("电脑策略", mode, new List<string> { $"跟随配置（{configured}）", "原版", "强队模板", "针对与学习" },
                v => { mode = v; PlayerPrefs.SetInt("AI.Mode", v); });
            ui.AddToggleItem("自动下载编队统计（关闭后仍使用本机数据）", download, v =>
            {
                if (download == v) return;
                download = v;
                PlayerPrefs.SetInt("AI.Download", v ? 1 : 0);
                PlayerPrefs.Save();
                if (!v)
                {
                    online = false;
                    var request = basicRequest;
                    basicRequest = null;
                    request?.Abort();
                    StopBookRefresh();
                }
                else if (host != null && DownloadEnabled)
                {
                    host.StartCoroutine(Fetch());
                    Preload(Scenario.Cur);
                }
            });
            ui.AddToggleItem("允许学习直辖调动", demonstrate, v =>
            {
                demonstrate = v;
                PlayerPrefs.SetInt("AI.Demonstrate", v ? 1 : 0);
                PlayerPrefs.Save();
                if (!v)
                {
                    outbox.Revoke(false);
                    RevokeV2(false);
                    upload?.Abort();
                    Scenario.Cur?.aiPlanning?.ForgetDemonstrations();
                }
            });
            ui.AddToggleItem("分享匿名编队战果（"+(Origin.StartsWith("https://")?"HTTPS":"HTTP")+"）", share, v =>
            {
                share = v;
                PlayerPrefs.SetInt("AI.Share", v ? 1 : 0);
                PlayerPrefs.Save();
                if (!v)
                {
                    outbox.Revoke(true);
                    RevokeV2(true);
                    upload?.Abort();
                    var s = Scenario.Cur;
                    s?.aiPlanning?.ForgetUploads();
                    if (s != null)
                        for (int i = 0; i < s.troopsSet.Count; i++)
                        {
                            var troop = s.troopsSet[i];
                            if (troop != null) troop.formationUpload = null;
                        }
                }
            });
            ui.AddToggleItem("同时分享特技、能力档位与任务战果（需开启战果分享）",extended,v=>{
                extended=v;
                PlayerPrefs.SetInt("AI.Extended",v?1:0);
                PlayerPrefs.Save();
                if(!v)RevokeV2(true);
            });
        }

        internal static bool CanReplace(FormationModel saved, FormationModel next, long now)
            => next != null && next.Valid(now) && (saved == null ||
               next.generated >= saved.generated && (next.rows.Length > 0 || saved.rows.Length == 0));

        static bool Accept(string json)
        {
            if (string.IsNullOrEmpty(json) || json.Length > MaxBytes) return false;
            try
            {
                var model = JsonUtility.FromJson<FormationModel>(json);
                if (!CanReplace(current,model,Now)) return false;
                current = model;
                return true;
            }
            catch (ArgumentException) { return false; }
        }

        // Enforce a hard limit even on chunked responses without a Content-Length header.
        sealed class LimitedData : DownloadHandlerScript
        {
            readonly byte[] bytes;
            int count;
            public LimitedData() : this(MaxBytes) { }
            public LimitedData(int limit) : base(new byte[2048]) { bytes=new byte[limit]; }
            protected override bool ReceiveData(byte[] data, int length)
            {
                if (data == null || length < 0 || length > bytes.Length - count) return false;
                Buffer.BlockCopy(data, 0, bytes, count, length);
                count += length;
                return true;
            }
            public string Json => Encoding.UTF8.GetString(bytes, 0, count);
        }

        static bool Success(UnityWebRequest req) => req.result == UnityWebRequest.Result.Success &&
            req.responseCode == 200 && (req.GetResponseHeader("Content-Type") ?? "")
                .StartsWith("application/json", StringComparison.OrdinalIgnoreCase);

        static IEnumerator Fetch()
        {
            online = false;
            var data = new LimitedData();
            using (var req = new UnityWebRequest(Endpoint + "model", "GET", data, null))
            {
                basicRequest = req;
                try
                {
                    req.timeout = 5;
                    req.redirectLimit = 0;
                    yield return req.SendWebRequest();
                    if (req != basicRequest || !DownloadEnabled || !Success(req)) yield break;
                    string json = data.Json;
                    if (Accept(json))
                    {
                        online = true;
                        if (current.rows.Length > 0)
                        {
                            PlayerPrefs.SetString(Cache, json);
                            PlayerPrefs.Save();
                        }
                    }
                }
                finally { if (basicRequest == req) basicRequest = null; }
            }
        }

        public static FormationModel Snapshot()
            => !ScenarioTestDriver.IsRunning && current != null && current.Valid(Now) ? current : null;

        public static int Bonus(FormationModel frozen, int kind, int role, bool move)
            => !ScenarioTestDriver.IsRunning && frozen != null ? frozen.Bonus(kind, role, move) : 0;

        public static void Enqueue(FormationSample row)
        {
            if (Share && host != null) outbox.Add(row);
        }

        static IEnumerator Flush()
        {
            while (true)
            {
                yield return new WaitForSecondsRealtime(30 * (1 << outbox.Failures));
                if (!Share) continue;
                var batch = outbox.Prepare();
                if (batch == null) continue;
                int epoch = outbox.Epoch;
                var data = new LimitedData();
                using (var req = new UnityWebRequest(Endpoint + "samples", "POST", data,
                    new UploadHandlerRaw(Encoding.UTF8.GetBytes(JsonUtility.ToJson(batch)))))
                {
                    req.SetRequestHeader("Content-Type", "application/json");
                    req.redirectLimit = 0;
                    req.timeout = 6;
                    upload = req;
                    try { yield return req.SendWebRequest(); }
                    finally { upload = null; }
                    outbox.Complete(epoch, Success(req) ? data.Json : null);
                }
            }
        }
    }
}
