using UnityEngine;
using UnityEngine.Networking;
using System.Collections.Generic;
using Sango.Loader;

namespace Sango.Manager
{
    /// <summary>
    /// 音效管理器
    /// </summary>
    public class AudioManager : Singleton<AudioManager>
    {
        /// <summary>
        /// 音效声道数量
        /// </summary>
        private const int SFX_CHANNEL_COUNT = 50;

        /// <summary>
        /// 背景音乐AudioSource
        /// </summary>
        private AudioSource _bgmSource;

        /// <summary>
        /// 音效AudioSource列表
        /// </summary>
        private List<AudioSource> _sfxSources;
        // 语音和音效共用声道。保留单次播放的原始系数，静音后也能按原比例恢复。
        private readonly (bool isVoice, float gain)[] _channels = new (bool, float)[SFX_CHANNEL_COUNT];

        /// <summary>
        /// 空闲的音效声道索引
        /// </summary>
        private Queue<int> _freeSfxChannels;

        /// <summary>
        /// 音效资源缓存
        /// </summary>
        private Dictionary<string, AudioClip> _audioClipCache;
        // 资源键始终是原路径，停止声道和剧情循环句柄不依赖导入文件名。
        readonly Dictionary<string, string> replacements = new();
        // 只回收自行解码的预取、自建和语音剪辑。共享缓存或调用方借出的对象不属于本管理器。
        readonly List<AudioClip> ownedClips = new List<AudioClip>();

        // 异步只负责解码。正式播放仍由原来的游戏事件触发，不给慢请求注册会在切局后执行的回调。
        public sealed class PendingClip : System.IDisposable
        {
            readonly string name;
            readonly string replacement;
            readonly Dictionary<string, AudioClip> cache;
            UnityWebRequest request;
            AudioClip prepared;
            public bool IsPending => request != null && !request.isDone;

            internal PendingClip(string name, string replacement, Dictionary<string, AudioClip> cache, UnityWebRequest request)
            {
                this.name = name;
                this.replacement = replacement;
                this.cache = cache;
                this.request = request;
            }

            public void Dispose() => Finish(null);

            // 只提前取出已完成的结果，不播放也不发布到共享缓存。一次调用最多处理一个请求。
            public bool PrepareIfReady(AudioManager audio)
            {
                if (request == null || !request.isDone) return false;
                Decode(audio);
                return true;
            }

            public void Finish(AudioManager audio)
            {
                if (request != null) Decode(audio);
                var clip = prepared;
                prepared = null;
                if (!clip) return;
                // 预取后可能已切换剧本、关闭音频或由正常播放填入相同的键。
                if (audio == null || !ReferenceEquals(audio._audioClipCache, cache) || audio.ReplacementFile(name) != replacement ||
                    (cache.TryGetValue(name, out var existing) && existing))
                {
                    AudioLoader.ReleaseClip(clip);
                    return;
                }
                cache[name] = clip;
                audio.ownedClips.Add(clip);
            }

            void Decode(AudioManager audio)
            {
                using var loading = request;
                request = null;
                AudioClip clip = null;
                try
                {
                    // 跳过云幕时不等在途请求。若尚未完成，稍后的正常播放会走原加载器。
                    if (!loading.isDone) { loading.Abort(); return; }
                    if (audio == null || !ReferenceEquals(audio._audioClipCache, cache) ||
                        audio.ReplacementFile(name) != replacement || (cache.TryGetValue(name, out var existing) && existing)) return;
                    clip = AudioLoader.DecodedClip(loading);
                    if (!clip) return;
                    clip.name = System.IO.Path.GetFileNameWithoutExtension(name);
                    prepared = clip;
                    clip = null;
                }
                catch (System.Exception e) { Debug.LogWarning("音频预取失败，播放时重试。" + e.Message); }
                finally { AudioLoader.ReleaseClip(clip); }
            }
        }

        public PendingClip PrefetchClip(string name)
        {
            if (!IsInitialized || string.IsNullOrEmpty(name) ||
                (_audioClipCache.TryGetValue(name, out var cached) && cached)) return null;
            UnityWebRequest request = null;
            try
            {
                var file = ReplacementFile(name);
                request = file == null ? AudioLoader.LocalClipRequest(name) : AudioLoader.FileClipRequest(file);
                if (request == null) return null;
                request.SendWebRequest();
                return new PendingClip(name, file, _audioClipCache, request);
            }
            catch (System.Exception e)
            {
                request?.Dispose();
                Debug.LogWarning("音频预取未启动，播放时重试。" + e.Message);
                return null;
            }
        }

        GameObject host;
        public bool IsInitialized => _bgmSource != null && _audioClipCache != null
            && _sfxSources != null && _freeSfxChannels != null;

        public void Shutdown()
        {
            audienceOwner = null;
            audienceLeaving = false;
            eventMusic = null;
            System.Array.Clear(_channels, 0, _channels.Length);
            System.Array.Clear(loopOwner, 0, loopOwner.Length);
            resumeAfterEvent = false;
            if (host != null)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(host);
                else UnityEngine.Object.DestroyImmediate(host);
            }
            host = null;
            _bgmSource = null;
            _sfxSources = null;
            _freeSfxChannels = null;
            _audioClipCache = null;
            replacements.Clear();
            foreach (var clip in ownedClips) AudioLoader.ReleaseClip(clip);
            ownedClips.Clear();
            currentBgm = null;
            _targetBgmName = null;
            _fadeState = FadeState.None;
            _fadeGain = 1f;
        }

        public float MasterVolume { get; private set; } = 1f;
        public bool SfxEnabled { get; private set; } = true;
        public bool IsSfxMuted => !SfxEnabled || SfxVolume <= 0f;

        private float _bgmVolume = 1f;
        private float _sfxVolume = 1f;
        private float _voiceVolume = 1f;

        /// <summary>
        /// 背景音乐音量
        /// </summary>
        public float BgmVolume { get => _bgmVolume; set => SetBgmVolume(value); }

        /// <summary>
        /// 音效音量
        /// </summary>
        public float SfxVolume { get => _sfxVolume; set => SetSfxVolume(value); }

        /// <summary>
        /// 语音音量
        /// </summary>
        public float VoiceVolume { get => _voiceVolume; set => SetVoiceVolume(value); }


        public float MaxBgmVolume { get; set; } = 0.5f;
        public float MaxSfxVolume { get; set; } = 0.8f;
        public float MaxVoiceVolume { get; set; } = 1f;

        /// <summary>
        /// 淡入淡出状态
        /// </summary>
        private enum FadeState
        {
            None,
            FadingOut,
            FadingIn
        }

        /// <summary>
        /// 当前淡入淡出状态
        /// </summary>
        private FadeState _fadeState = FadeState.None;

        /// <summary>
        /// 淡入淡出持续时间
        /// </summary>
        private float _fadeDuration = 1.0f;

        /// <summary>
        /// 淡入淡出当前时间
        /// </summary>
        private float _fadeTime = 0f;

        /// <summary>
        /// 目标背景音乐
        /// </summary>
        private string _targetBgmName;
        private string currentBgm;

        /// <summary>
        /// 目标背景音乐是否循环
        /// </summary>
        private bool _targetBgmLoop;

        // 淡变只控制相对比例，不能用切换前的绝对音量覆盖用户的新设置。
        private float _fadeGain = 1f;
        private float MusicVolume => BgmVolume * MaxBgmVolume;

        /// <summary>
        /// 初始化音效管理器
        /// </summary>
        public void Init()
        {
            // 创建音效管理器GameObject
            if (IsInitialized) return;
            Shutdown();
            GameObject audioManagerObj = host = new GameObject("AudioManager");
            if (Application.isPlaying) GameObject.DontDestroyOnLoad(audioManagerObj);

            // 创建背景音乐AudioSource
            _bgmSource = audioManagerObj.AddComponent<AudioSource>();
            _bgmSource.loop = true;
            _bgmSource.volume = MusicVolume;
            AudioListener.volume = MasterVolume;

            // 初始化音效声道
            _sfxSources = new List<AudioSource>();
            _freeSfxChannels = new Queue<int>();

            for (int i = 0; i < SFX_CHANNEL_COUNT; i++)
            {
                AudioSource source = audioManagerObj.AddComponent<AudioSource>();
                _sfxSources.Add(source);
                _freeSfxChannels.Enqueue(i);
            }

            // 初始化音效缓存
            _audioClipCache = new Dictionary<string, AudioClip>();
        }

        /// <summary>
        /// 播放背景音乐
        /// </summary>
        /// <param name="audioName">音效名称</param>
        /// <param name="loop">是否循环</param>
        public void PlayBgm(string audioName, bool loop = true)
        {
            EndEventMusic();
            // 即使音乐静音，也要切到当前场景对应的曲目。
            AudioClip clip = LoadAudioClip(audioName);
            // 有些内容包没有标题曲。记住空声道的请求，允许玩家导入后直接补上。
            if (IsInitialized && (clip || !_bgmSource.clip))
            {
                currentBgm = audioName;
                _bgmSource.loop = loop;
            }
            if (clip != null)
            {
                _fadeState = FadeState.None;
                _fadeGain = 1f;
                _bgmSource.clip = clip;
                _bgmSource.volume = MusicVolume;
                _bgmSource.Play();
            }
        }

        /// <summary>
        /// 停止背景音乐
        /// </summary>
        public void StopBgm()
        {
            EndEventMusic();
            currentBgm = null;
            _fadeState = FadeState.None;
            _fadeGain = 1f;
            if (IsInitialized) _bgmSource.Stop();
        }

        /// <summary>
        /// 暂停背景音乐
        /// </summary>
        public void PauseBgm()
        {
            if (IsInitialized) CurrentMusic.Pause();
        }

        /// <summary>
        /// 恢复背景音乐
        /// </summary>
        public void ResumeBgm()
        {
            if (IsInitialized) CurrentMusic.UnPause();
        }

        /// <summary>
        /// 切换背景音乐
        /// </summary>
        /// <param name="audioName">音效名称</param>
        /// <param name="loop">是否循环</param>
        public void SwitchBgm(string audioName, bool loop = true)
        {
            StopBgm();
            PlayBgm(audioName, loop);
        }

        /// <summary>
        /// 带淡入淡出的切换背景音乐
        /// </summary>
        /// <param name="audioName">音效名称</param>
        /// <param name="loop">是否循环</param>
        /// <param name="fadeDuration">淡入淡出持续时间</param>
        public void SwitchBgmWithFade(string audioName, bool loop = true, float fadeDuration = 1.0f)
        {
            EndEventMusic();
            if (!IsInitialized || _fadeState != FadeState.None) return;

            _targetBgmName = audioName;
            _targetBgmLoop = loop;
            _fadeDuration = fadeDuration;
            _fadeTime = 0f;
            _fadeState = FadeState.FadingOut;
        }

        /// <summary>
        /// 播放音效
        /// </summary>
        /// <param name="audioName">音效名称</param>
        /// <param name="volume">音量</param>
        /// <returns>播放音效的声道索引</returns>
        public int PlaySfx(string audioName, float volume = 1.0f)
        {
            if (IsSfxMuted || volume <= 0f) return -1;
            return PlayChannel(LoadAudioClip(audioName), volume);
        }

        public int PlaySfxLoop(string audioName, float volume = 1.0f)
        {
            // 持续音效的生命周期由移动或剧情事件控制，静音期间也要能按句柄结束。
            if (volume <= 0f) return -1;
            return PlayChannel(LoadAudioClip(audioName), volume, loop: true);
        }

        public int PlayVoice(string audioName, float volume = 1.0f) => PlayVoice(audioName, volume, null);

        public int PlayVoice(string audioName, float volume, System.Func<AudioClip> fallback)
            => PlayVoice(audioName, volume, fallback, false);

        public int PlayVoice(string audioName, float volume, System.Func<AudioClip> fallback, bool ownFallback)
        {
            if (!IsInitialized || VoiceVolume <= 0 || volume <= 0 || string.IsNullOrEmpty(audioName)) return -1;
            AudioClip clip = LoadAudioClip(audioName);
            if (clip == null && fallback != null)
            {
                clip = fallback();
                if (clip != null)
                {
                    _audioClipCache[audioName] = clip;
                    if (ownFallback) ownedClips.Add(clip);
                }
            }
            return PlayChannel(clip, volume, isVoice: true);
        }

        public int PlayDelayedSfx(string audioName, float delay = 0f)
        {
            if (IsSfxMuted) return -1;
            return PlayChannel(LoadAudioClip(audioName), 1f, delay: delay);
        }

        public int PlaySfx3D(string audioName, Vector3 position, float volume = 1.0f)
        {
            if (IsSfxMuted || volume <= 0f) return -1;
            return PlayChannel(LoadAudioClip(audioName), volume, position: position);
        }

        private int PlayChannel(AudioClip clip, float gain, bool isVoice = false,
            bool loop = false, float delay = 0f, Vector3? position = null)
        {
            if (clip == null) return -1;
            // 两支部队使用同一行军音效时，各自持有独立的循环声道。
            int index = GetFreeSfxChannel(loop ? null : clip, isVoice);
            if (index < 0) return -1;

            AudioSource source = _sfxSources[index];
            // 武将语音等旧配置的系数可能大于 1。先限幅再乘滑块值，避免滑块高段全部饱和。
            _channels[index] = (isVoice, Mathf.Clamp01(gain));
            loopOwner[index] = null;
            source.clip = clip;
            source.loop = loop;
            source.spatialBlend = position.HasValue ? 1f : 0f;
            if (position.HasValue) source.transform.position = position.Value;
            ApplyChannelVolume(index);
            if (delay > 0f) source.PlayDelayed(delay);
            else source.Play();
            return index;
        }

        /// <summary>
        /// 停止音效
        /// </summary>
        /// <param name="channelIndex">声道索引</param>
        public void StopSfx(int channelIndex)
        {
            if (!IsInitialized || channelIndex < 0 || channelIndex >= _sfxSources.Count ||
                _channels[channelIndex].isVoice || _sfxSources[channelIndex] == null) return;

            AudioSource source = _sfxSources[channelIndex];
            source.loop = false;
            source.Stop();
            loopOwner[channelIndex] = null;
            if (!_freeSfxChannels.Contains(channelIndex))
                _freeSfxChannels.Enqueue(channelIndex);
        }

        public void StopSfxIfPlaying(int channel, string path)
        {
            if (!IsInitialized || channel < 0 || channel >= _sfxSources.Count || _sfxSources[channel] == null || string.IsNullOrEmpty(path)) return;
            if (_audioClipCache.TryGetValue(path, out var clip) && _sfxSources[channel].clip == clip)
                StopSfx(channel);
        }

        public void StopLoopSfx(int channel)
        {
            if (IsInitialized && channel >= 0 && channel < _sfxSources.Count && _sfxSources[channel] != null && _sfxSources[channel].loop)
                StopSfx(channel);
        }

        public void StopLoopSfx()
        {
            if (!IsInitialized) return;
            for (int i = 0; i < _sfxSources.Count; i++)
                StopLoopSfx(i);
        }

        public void StopSfx(string audioName)
        {
            if (!IsInitialized || string.IsNullOrEmpty(audioName) ||
                !_audioClipCache.TryGetValue(audioName, out var clip) || clip == null) return;

            for (int i = 0; i < _sfxSources.Count; i++)
            {
                AudioSource source = _sfxSources[i];
                if (!_channels[i].isVoice && source != null && source.isPlaying && source.clip == clip)
                {
                    StopSfx(i);
                    return;
                }
            }
        }

        public void StopAllSfx()
        {
            if (!IsInitialized) return;
            _freeSfxChannels.Clear();
            for (int i = 0; i < _sfxSources.Count; i++)
            {
                if (!_channels[i].isVoice) StopSfx(i);
                else if (_sfxSources[i] != null && !_sfxSources[i].isPlaying)
                    _freeSfxChannels.Enqueue(i);
            }
        }

        public void SetMasterVolume(float volume)
        {
            MasterVolume = Mathf.Clamp01(volume);
            if (IsInitialized) AudioListener.volume = MasterVolume;
        }

        public void SetBgmVolume(float volume)
        {
            _bgmVolume = Mathf.Clamp01(volume);
            if (!IsInitialized) return;
            _bgmSource.volume = MusicVolume * _fadeGain;
            if (eventMusic != null) eventMusic.volume = MusicVolume * eventGain;
        }

        public void SetSfxEnabled(bool enabled)
        {
            SfxEnabled = enabled;
            RefreshChannels(isVoice: false);
        }

        public void SetSfxVolume(float volume)
        {
            _sfxVolume = Mathf.Clamp01(volume);
            RefreshChannels(isVoice: false);
        }

        public void SetVoiceVolume(float volume)
        {
            _voiceVolume = Mathf.Clamp01(volume);
            RefreshChannels(isVoice: true);
        }

        private void RefreshChannels(bool isVoice)
        {
            if (!IsInitialized) return;
            for (int i = 0; i < _sfxSources.Count; i++)
                if (_channels[i].isVoice == isVoice && _sfxSources[i] != null)
                    ApplyChannelVolume(i);
        }

        private void ApplyChannelVolume(int index)
        {
            var channel = _channels[index];
            float volume = channel.isVoice ? VoiceVolume * MaxVoiceVolume
                : SfxEnabled ? SfxVolume * MaxSfxVolume : 0f;
            _sfxSources[index].volume = volume * channel.gain;
        }

        // Keep map playback (including its cursor and any pending fade) intact.
        // A missing mod track must never silence the previous music.
        AudioSource eventMusic;
        bool resumeAfterEvent;
        float eventGain;
        object audienceOwner;
        bool audienceLeaving;
        AudioSource CurrentMusic => eventMusic != null ? eventMusic : _bgmSource;
        public bool IsBgmPlaying => IsInitialized && CurrentMusic.isPlaying;

        public bool PlayEventMusic(string path, bool loop, float gain)
        {
            if (!IsInitialized) return false;
            var clip = LoadAudioClip(path);
            if (clip == null) return false;
            audienceOwner = null;
            audienceLeaving = false;
            if (eventMusic == null)
            {
                eventMusic = host.AddComponent<AudioSource>();
                resumeAfterEvent = _bgmSource.isPlaying;
                if (resumeAfterEvent) _bgmSource.Pause();
            }
            eventGain = Mathf.Clamp01(gain);
            eventMusic.clip = clip;
            eventMusic.loop = loop;
            eventMusic.volume = MusicVolume * eventGain;
            eventMusic.Play();
            return true;
        }

        public void EndEventMusic()
        {
            audienceOwner = null;
            audienceLeaving = false;
            if (eventMusic == null) return;
            eventMusic.Stop();
            if (Application.isPlaying) UnityEngine.Object.Destroy(eventMusic);
            else UnityEngine.Object.DestroyImmediate(eventMusic);
            eventMusic = null;
            if (resumeAfterEvent && IsInitialized) _bgmSource.UnPause();
            resumeAfterEvent = false;
        }

        // Scene 25 saves the map track, fades in for 500 ms and restores playback on exit.
        // An event already using the music channel keeps it. A delayed window close must
        // never end a later visit's playback, even when both visits use the same clip.
        public System.Action BeginAudienceMusic(string path)
        {
            if (eventMusic && audienceOwner == null) return null;
            if (!PlayEventMusic(path, true, 0f)) return null;
            var owner = audienceOwner = new object();
            return () =>
            {
                if (owner != audienceOwner) return;
                audienceLeaving = true;
                if (eventGain <= 0 || !Application.isPlaying) EndEventMusic();
            };
        }

        // A recycled channel can be playing the same WAV for another unit.
        // Ownership lasts for one playback only, independent of file name.
        readonly object[] loopOwner = new object[SFX_CHANNEL_COUNT];

        public System.Action PlayEventLoop(string path, float volume)
        {
            int channel = PlaySfxLoop(path, volume);
            if (channel < 0) return null;
            object owner = loopOwner[channel] = new object();
            return () =>
            {
                if (loopOwner[channel] != owner) return;
                loopOwner[channel] = null;
                StopLoopSfx(channel);
            };
        }

        public string ReplacementFile(string name) => replacements.TryGetValue(name, out var file) ? file : null;

        // 每次保存都生成新的文件名，未完成的预取可据此识别旧版本。
        public void SetReplacement(string name, string file)
        {
            if (!IsInitialized || string.IsNullOrEmpty(name) || ReplacementFile(name) == file) return;
            if (file == null) replacements.Remove(name);
            else replacements[name] = file;
            if (!_audioClipCache.Remove(name, out var old) || !old)
            {
                if (file != null && currentBgm == name && !_bgmSource.clip && !eventMusic)
                    PlayBgm(name, _bgmSource.loop);
                return;
            }

            // 标题曲正在循环时立即切换。保留暂停、循环、淡变和剧情音乐的状态。
            void RefreshMusic(AudioSource source)
            {
                if (!source || source.clip != old) return;
                bool playing = source.isPlaying;
                bool paused = source.timeSamples > 0 || (source == _bgmSource && resumeAfterEvent);
                source.Stop();
                source.clip = LoadAudioClip(name);
                if (!source.clip || (!playing && !paused)) return;
                source.Play();
                if (!playing) source.Pause();
            }
            if (currentBgm == name) RefreshMusic(_bgmSource);
            RefreshMusic(eventMusic);
            for (int i = 0; i < _sfxSources.Count; ++i)
            {
                var source = _sfxSources[i];
                if (!source || source.clip != old || _channels[i].isVoice) continue;
                if (source.loop && source.isPlaying)
                {
                    source.clip = LoadAudioClip(name);
                    if (source.clip) { source.Play(); continue; }
                }
                StopSfx(i);
                source.clip = null;
            }
            if (ownedClips.Remove(old)) AudioLoader.ReleaseClip(old);
        }

        /// <summary>
        /// 加载音频剪辑
        /// </summary>
        /// <param name="audioName">音频名称</param>
        /// <returns>音频剪辑</returns>
        private AudioClip LoadAudioClip(string audioName)
        {
            // 检查缓存
            if (!IsInitialized || string.IsNullOrEmpty(audioName)) return null;
            if (_audioClipCache.TryGetValue(audioName, out AudioClip cachedClip) && cachedClip != null)
            {
                return cachedClip;
            }

            var file = ReplacementFile(audioName);
            AudioClip clip = file == null ? null : AudioLoader.LoadReplacement(file);
            if (clip)
            {
                clip.name = System.IO.Path.GetFileNameWithoutExtension(audioName);
                ownedClips.Add(clip);
            }
            else clip = ObjectLoader.LoadObject<AudioClip>(audioName);
            if (clip != null)
            {
                // 缓存音频
                _audioClipCache[audioName] = clip;
            }

            return clip;
        }


        /// <summary>
        /// 获取空闲的音效声道
        /// </summary>
        /// <returns>声道索引，-1表示没有空闲声道</returns>
        private int GetFreeSfxChannel(AudioClip clip, bool isVoice)
        {
            if (clip != null)
            {
                for (int i = 0; i < _sfxSources.Count; i++)
                {
                    AudioSource source = _sfxSources[i];
                    if (_channels[i].isVoice == isVoice && source != null && source.isPlaying && !source.loop && source.clip == clip)
                        return i;
                }
            }

            while (_freeSfxChannels.Count > 0)
            {
                int index = _freeSfxChannels.Dequeue();
                if (_sfxSources[index] != null) return index;
            }

            // 查找正在播放完成的声道
            for (int i = 0; i < _sfxSources.Count; i++)
            {
                if (_sfxSources[i] != null && !_sfxSources[i].isPlaying)
                {
                    return i;
                }
            }


            // 没有空闲声道，返回-1
            return -1;
        }


        /// <summary>
        /// 更新逻辑
        /// </summary>
        public void Update()
        {
            if (!IsInitialized) return;
            if (audienceOwner != null && eventMusic)
            {
                eventGain = Mathf.MoveTowards(eventGain, audienceLeaving ? 0 : 1, Time.unscaledDeltaTime * 2);
                eventMusic.volume = MusicVolume * eventGain;
                if (audienceLeaving && eventGain <= 0) EndEventMusic();
            }
            // 处理淡入淡出逻辑
            HandleFade();

            // 回收完成播放的音效声道
            for (int i = 0; i < _sfxSources.Count; i++)
            {
                if (_sfxSources[i] != null && !_sfxSources[i].isPlaying && !_freeSfxChannels.Contains(i))
                {
                    _freeSfxChannels.Enqueue(i);
                }
            }
        }

        /// <summary>
        /// 处理淡入淡出逻辑
        /// </summary>
        private void HandleFade()
        {
            if (eventMusic != null || _fadeState == FadeState.None) return;

            _fadeTime += Time.deltaTime;
            float normalizedTime = _fadeDuration > 0f ? Mathf.Clamp01(_fadeTime / _fadeDuration) : 1f;
            _fadeGain = _fadeState == FadeState.FadingOut ? 1f - normalizedTime : normalizedTime;
            _bgmSource.volume = MusicVolume * _fadeGain;
            if (normalizedTime < 1f) return;

            if (_fadeState == FadeState.FadingOut)
            {
                _bgmSource.Stop();
                AudioClip clip = LoadAudioClip(_targetBgmName);
                if (clip != null)
                {
                    currentBgm = _targetBgmName;
                    _bgmSource.clip = clip;
                    _bgmSource.loop = _targetBgmLoop;
                    _bgmSource.Play();
                }
                _fadeState = FadeState.FadingIn;
                _fadeTime = 0f;
            }
            else _fadeState = FadeState.None;
        }

    }
}
