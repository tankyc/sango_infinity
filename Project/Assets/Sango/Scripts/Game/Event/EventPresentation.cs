using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using Sango.Core.San11;
using Sango.Manager;
using Sango.UI;
using UnityEngine;

namespace Sango.Core.Event
{
    public partial class EventRunner
    {
        // A CallEvent is an inline part of the same performance. Close all
        // outstanding handles when the root returns, is skipped or is unloaded.
        EventBackdrop backdrop;
        UIEventPicture activePicture;
        bool eventMusic;
        AudienceScript audienceScript;
        void OpAudience(EventStage stage)
        {
            if (skipPresentation) return;
            int op = stage.GetInt("Sub", -1);
            if (op == 0 || op == 1)
            {
                audienceScript?.Dispose();
                audienceScript = op == 0 ? new AudienceScript(stage.GetInt("Mode") != 0) : null;
                return;
            }
            Person actor = op == 6 || op == 7 || op == 9
                ? Context.GetSlot<Person>(stage.GetString("Slot")) : null;
            audienceScript?.Execute(op, stage, actor);
        }
        Dictionary<string, System.Action> loops;

        void ReleasePresentation()
        {
            audienceScript?.Dispose();
            audienceScript = null;
            if (activePicture != null && waitingWindow?.IsOpen == true) activePicture.Close();
            activePicture = null;
            ClearWeather();
            EndBattle(cancelled: true);
            backdrop?.Dispose();
            backdrop = null;
            if (loops != null)
            {
                foreach (var stop in loops.Values) stop();
                loops.Clear();
            }
            if (eventMusic) AudioManager.Instance.EndEventMusic();
            eventMusic = false;
        }

        void OpSceneChange(EventStage stage)
        {
            if (skipPresentation) return;
            int id = stage.GetInt("EveScene", -1);
            string name = stage.GetString("Image");
            if (stage.GetBool("Close") || (id == -1 && string.IsNullOrEmpty(name)))
            {
                backdrop?.Dispose();
                backdrop = null;
                return;
            }

            var tex = EventArtwork.Load(name, id, out var owned, scene: true);
            if (tex == null)
            {
                Log.Warning($"事件 {Context.definition} 找不到场景 {id} {name}");
                return;
            }
            backdrop ??= new EventBackdrop();
            backdrop.Show(Game.Instance.UIRoot, tex, owned, stage.Params.Value<float?>("Fade") ?? 0);
        }

        // 6618A0 case 8 -> 67C970 -> 4D1900 -> 4CF9D2. This is a BGM
        // number, independent of both GameMedia ids and event SE numbers.
        internal static string EventTrack(int id) =>
            (uint)id < 30 ? $"Assets/Sound/{2237 + id}.ogg" : null;

        internal static float CueVolume(JObject args)
        {
            if (args?["Volume"] != null) return Mathf.Clamp01(args.Value<float>("Volume"));
            int percent = args?.Value<int?>("Percent") ?? -1;
            return percent < 0 ? 1 : Mathf.Clamp01(percent * .01f);
        }

        void PlayEventTrack(EventStage stage)
        {
            int id = stage.GetInt("EveBgmId", -1);
            string path = EventTrack(id);
            if (path != null && AudioManager.Instance.PlayEventMusic(path, stage.GetBool("Loop", true), CueVolume(stage.Params)))
                eventMusic = true;
            else if (AudioManager.Instance.BgmVolume > 0)
                Log.Warning($"事件 {Context.definition} 配乐 {id} 不可用，保留当前音乐");
        }

        // Named loops correspond to script-local sound handles (138.1 / 138.6).
        // A stop must not silence a different unit using the same WAV.
        void ChangeLoop(EventStage stage)
        {
            string key = stage.GetString("Handle", "ambient");
            var audio = AudioManager.Instance;
            if (loops != null && loops.TryGetValue(key, out var old))
            {
                old();
                loops.Remove(key);
            }
            if (stage.GetString("Action") == "Stop") return;
            string path = stage.GetString("Audio");
            if (string.IsNullOrEmpty(path))
            {
                int id = stage.GetInt("SeId", San11Sound.FromEventCode(stage.GetInt("EveSeId", -1)));
                path = San11Sound.Resource(id);
            }
            float volume = CueVolume(stage.Params);
            if (string.IsNullOrEmpty(path) || volume <= 0) return;
            var stop = audio.PlayEventLoop(path, volume);
            if (stop == null) return;
            loops ??= new Dictionary<string, System.Action>();
            loops[key] = stop;
        }

        GameDialog.TalkData TalkLine(JObject line, Person fallback, string text)
        {
            string key = line?.Value<string>("Slot");
            return new GameDialog.TalkData
            {
                text = EvalTextOf(text),
                person = string.IsNullOrEmpty(key) ? fallback : Context.GetSlot<Person>(key) ?? fallback,
                sound = line?.Value<int?>("MediaId") ?? 0,
                eveSeId = line?.Value<int?>("EveSeId"),
                voice = line?.Value<string>("Voice"),
            };
        }
    }
}
