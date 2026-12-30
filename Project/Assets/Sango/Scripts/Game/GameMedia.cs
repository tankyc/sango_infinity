using Sango.Manager;
using Sango.Mod;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace Sango.Core
{
    [JsonObject(MemberSerialization.OptIn)]
    public class GameMedia : Singleton<GameMedia>
    {

        public string buttonSfx = San11.San11Sound.Resource(0);
        public string menuClickSfx = San11.San11Sound.Resource(14);
        public string subMenuClickSfx = San11.San11Sound.Resource(0);
        public string cancelSfx = San11.San11Sound.Resource(1);
        public string doactionSfx = San11.San11Sound.Resource(6);
        public string newTrunSfx = "Assets/Sound/new_turn.mp3";

        [JsonObject(MemberSerialization.OptOut)]
        public class MediaConfig
        {
            public int Id;
            public string res;
        }

        [JsonProperty]
        public Dictionary<int, MediaConfig> MediaData = new Dictionary<int, MediaConfig>();

        public void Load()
        {
            Load(Path.ContentRootPath + "/Data/MediaData.json");
            ModManager.Instance.EnumFiles("Data/MediaData.json", file =>
            {
                Load(file);
            });
        }

        /// <summary>
        /// 加载json数据
        /// </summary>
        /// <param name="file"></param>
        public void Load(string file)
        {
            if (File.Exists(file))
            {
                Newtonsoft.Json.JsonConvert.PopulateObject(File.ReadAllText(file), this);
            }
        }

        public void Init()
        {
            AudioManager.Instance.Init();
        }

        public void Update()
        {
            AudioManager.Instance.Update();
        }

        public int PlayVoice(int id)
        {
            if (AudioManager.Instance.VoiceVolume <= 0 || id <= 0) return -1;
            if (MediaData.TryGetValue(id, out var result))
            {
                Sango.Log.Info($"播放语音: {result.res}");
                return AudioManager.Instance.PlayVoice(result.res);
            }
            return -1;
        }

        public int PlayVoice(int id, float volume)
        {
            if (AudioManager.Instance.VoiceVolume <= 0 || id <= 0) return -1;
            if (MediaData.TryGetValue(id, out var result))
            {
                Sango.Log.Info($"播放语音: {result.res}");
                return AudioManager.Instance.PlayVoice(result.res, volume);
            }
            return -1;
        }

        public int PlaySfx(int id) => PlaySfx(id, 1f);

        // MediaData 的 10..13 和 14..17 分别是秋、春、夏、冬的音乐和音效。
        internal static int SeasonBgmId(SeasonType season) => 10 + (int)season;
        internal static int SeasonSfxId(SeasonType season) => 14 + (int)season;
        internal void PlaySeasonSfx(SeasonType season) => PlaySfx(SeasonSfxId(season));

        internal AudioManager.PendingClip PrefetchClip(int id) =>
            MediaData.TryGetValue(id, out var media) ? AudioManager.Instance.PrefetchClip(media?.res) : null;

        public int PlaySfxLoop(int id)
        {
            if (id <= 0) return -1;
            if (MediaData.TryGetValue(id, out var result))
            {
                Sango.Log.Info($"播放音效: {result.res}");
                return AudioManager.Instance.PlaySfxLoop(result.res);
            }
            return -1;
        }

        public int PlaySfx(int id, float volume)
        {
            if (AudioManager.Instance.IsSfxMuted || id <= 0) return -1;
            if (MediaData.TryGetValue(id, out var result))
            {
                Sango.Log.Info($"播放音效: {result.res}");
                return San11.San11Sound.PlayResource(result.res, volume);
            }
            return -1;
        }

        public int PlayDelayedSfx(int id, float delay)
        {
            if (AudioManager.Instance.IsSfxMuted || id <= 0) return -1;
            if (MediaData.TryGetValue(id, out var result))
            {
                Sango.Log.Info($"延迟播放音效: {result.res}, delay:{delay}");
                return AudioManager.Instance.PlayDelayedSfx(result.res, delay);
            }
            return -1;
        }
        public void PlayBgm(int id, bool loop = true)
        {
            if (id <= 0) return;
            if (MediaData.TryGetValue(id, out var result))
            {
                Sango.Log.Info($"播放背景音乐: {result.res}");
                AudioManager.Instance.PlayBgm(result.res, loop);
            }
        }

        public void StopLoopSfx()
        {
            AudioManager.Instance.StopLoopSfx();
        }


        public void StopSfx(int id)
        {
            if (MediaData.TryGetValue(id, out var result))
            {
                Sango.Log.Info($"停止音效: {result.res}");
                AudioManager.Instance.StopSfx(result.res);
            }
        }

        public void StopBgm()
        {
            AudioManager.Instance.StopBgm();
        }

        /// <summary>
        /// 暂停背景音乐
        /// </summary>
        public void PauseBgm()
        {
            AudioManager.Instance.PauseBgm();
        }

        public void ResumeBgm()
        {
            AudioManager.Instance.ResumeBgm();
        }

        // 开始菜单、剧本选择和多级菜单会在业务回调中主动播放界面音。
        // 保留它们的语义，避免同一帧逐层关闭菜单和控件的点击反馈再次叠音。
        int manualUiFrame = -1;

        int PlayMenuSfx(int id)
        {
            if (manualUiFrame == UnityEngine.Time.frameCount) return -1;
            manualUiFrame = UnityEngine.Time.frameCount;
            return PlaySfx(id);
        }

        internal void PlayControlSfx(int id)
        {
            if (id > 0 && manualUiFrame != UnityEngine.Time.frameCount)
                PlaySfx(id);
        }

        public int PlayButtonSfx()
        {
            return PlayMenuSfx(3);
        }

        public int PlayCancelSfx()
        {
            return PlayMenuSfx(4);
        }

        public int PlayDoAcitonSfx()
        {
            return PlaySfx(5);
        }

        public int PlayMenuClickSfx()
        {
            return PlayMenuSfx(1);
        }
        public int PlaySubMenuClickSfx()
        {
            return PlayMenuSfx(2);
        }

        public int PlayNewTurnSfx()
        {
            return PlaySfx(8);
        }

        float voiceVolume = 2.4f;
        // Original officer lines may only exist inside the local LINK. A mod's
        // explicit replacement (including an empty path) always has priority.
        internal int PlayOfficerVoice(int entry)
        {
            string path = $"Assets/Sound/{entry}.ogg";
            if (MediaData.TryGetValue(entry, out var config) && config?.res != path)
                return AudioManager.Instance.PlayVoice(config?.res, voiceVolume);
            return AudioManager.Instance.PlayVoice(path, voiceVolume, () => San11.San11Sound.LoadVoice(entry), ownFallback: true);
        }
        int[] mapVoice = new int[] { 3, 2, 1, 0, 5, 4, 0, 2 };
        public int PlayPersonSay(Person person, int sayId)
        {
            /*
             * 1.选择吕布和诸葛亮语音会自动指向男鲁莽和男冷静，修改该位置语音无用
                2.男武将高武和低武音声一样
                3.女武将，判断武将的武、统、智、政中是否"武力"最高，判断是高武还是低武，这4个中武力最高就算高武
            男鲁莽0		男刚胆1		男冷静2		男小心3		女刚胆4		女冷静5		吕布6	诸葛亮7
高武	低武	低武	高武	低武	高武	低武	高武	高武	低武	低武	高武	基本上没用																											
3132	3133	3134	3135	3136	3137	3138	3139	3140	3141	3142	3143	3144	3145

             * */
            int voic = mapVoice[person.voice];
            if (person.sex == 1) //女
            {
                if (person.IsHighStength())
                {
                    if (voic == 4)
                    {
                        return PlayVoice(sayId + voic * 2, voiceVolume);
                    }
                    else
                    {
                        return PlayVoice(sayId + voic * 2 + 1, voiceVolume);
                    }
                }
                else
                {
                    if (voic == 4)
                    {
                        return PlayVoice(sayId + voic * 2 + 1, voiceVolume);
                    }
                    else
                    {
                        return PlayVoice(sayId + voic * 2, voiceVolume);
                    }
                }
            }
            else
            {
                return PlayVoice(sayId + voic * 2, voiceVolume);
            }
        }
    }
}
