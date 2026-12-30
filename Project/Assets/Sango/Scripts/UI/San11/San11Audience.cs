using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

namespace Sango.Core.San11
{
    // 690940 -> 6731E0 -> 672F60 -> 673DC0. The character channel must be
    // free before the next command can start. Each audience owns its queue.
    internal sealed class AudienceCues
    {
        internal const int Ruler = 0, Adviser = 1, Envoy = 2;
        internal readonly int[] Commands;
        internal readonly float[] Ages;
        internal int Speaker { get; private set; } = -1;
        internal RawImage PendingHead;
        internal AudienceScript Script;
        readonly List<(int slot, int command, float due)> pending = new();
        float clock;
        public AudienceCues(int capacity = 3)
        {
            if (capacity < 3 || capacity > 9) throw new ArgumentOutOfRangeException(nameof(capacity));
            Commands = new int[capacity];
            Ages = new float[capacity];
            Reset();
        }
        internal void Reset()
        {
            Listen();
            pending.Clear();
            clock = 0;
            Array.Clear(Ages, 0, Ages.Length);
            for (int i = 0; i < Commands.Length; i++) Commands[i] = 51;
        }

        // 68A1B0 cases 0..7, also inline in 68A780 / 68B450 / 68BAE0.
        public void Welcome(RawImage head = null)
        {
            Say(Ruler, 55, head);
            pending.Add((Envoy, 91, clock + 1.2f));
        }
        public void Propose(RawImage head = null) => Say(Envoy, 55, head);
        public void Speak(RawImage head = null) => Say(Ruler, 55, head);
        public void Consider(RawImage head = null) => Say(Ruler, 79, head);
        public void Accept(RawImage head = null) => Say(Ruler, 129, head);
        public void Refuse(RawImage head = null) => Say(Ruler, 130, head);
        public void Farewell(RawImage head = null) => Say(Envoy, 91, head);
        public void Challenge() => Say(Envoy, 58, null);
        public void Challenge(RawImage head) => Say(Envoy, 58, head);
        public void Listen(RawImage head) => Listen();
        public void Listen()
        {
            Speaker = -1;
            PendingHead = null;
        }

        internal void Say(int slot, int command, RawImage head, float delay = 0)
        {
            Speaker = slot;
            PendingHead = head;
            if (command != 0) Queue(slot, command, delay);
        }

        internal void Queue(int slot, int command, float delay = 0)
        {
            if ((uint)slot >= Commands.Length || command < 51 || command > 130 || pending.Count >= 45) return;
            pending.Add((slot, command, clock + delay));
        }

        internal void Advance(float delta, San11Actor[] actors)
        {
            clock += delta;
            for (int i = 0; i < Commands.Length; i++)
            {
                Ages[i] += delta;
                if (Commands[i] != 51 && (actors[i] == null || Ages[i] * 60 > actors[i].Bank[Commands[i] - 51].Frames))
                {
                    Commands[i] = 51;
                    Ages[i] = 0;
                }
            }
            for (int i = 0; i < pending.Count; )
            {
                var cue = pending[i];
                if (clock < cue.due || Commands[cue.slot] != 51) { i++; continue; }
                if (actors[cue.slot] == null) { pending.RemoveAt(i); continue; }
                Commands[cue.slot] = cue.command;
                Ages[cue.slot] = 0;
                pending.RemoveAt(i);
            }
        }
    }

    // Owned by the reusable diplomacy window. Closing it must also cancel a
    // load if a save is restored or the render queue is reset without Exit.
    internal sealed class San11Audience : MonoBehaviour
    {
        const int Width = 1024, Height = 768;
        internal const int CivilOfficer = 716; // 68A479 / 6909A0: San11 id 0x2CB, library ids start at 1.

        sealed class Assets
        {
            public readonly Color32[] Hall;
            public readonly San11Actor[] Actors;
            public readonly San11AudienceFire Fire;

            internal Assets(string archivePath, Look[] looks, bool council, CancellationToken token)
            {
                Actors = new San11Actor[looks.Length];
                using var archive = new San11Archive(archivePath);
                // 689E3D -> 860430 -> 5584E0, 69090B selects mode zero.
                // 673EB0 loads group 0 index 0 from 77B55C and effect 242.
                var data = archive.Read(council ? 2 : 1, "WFTX0010");
                Hall = data.Pixels(out int width, out int height, -1);
                Data.Check(width == Width && height == Height, "audience hall");
                for (int i = 0; i < Actors.Length; i++)
                {
                    token.ThrowIfCancellationRequested();
                    if (looks[i] != null)
                        Actors[i] = new San11Actor(archivePath, looks[i], false, i, token, audience: true);
                }
                Fire = new San11AudienceFire(archivePath, token, council);
            }
        }

        CancellationTokenSource loading;
        UGUIWindow owner;
        GameObject matte;
        RectTransform frame;
        Texture2D hall;
        Texture placeholder, original;
        RawImage portrait;
        RenderTexture bust;
        float fadeClock;
        int blackout;
        bool council, suspended;
        System.Action endMusic;
        internal bool Paused { get; set; }
        internal int Blackout => blackout;
        San11Renderer stage;
        San11Actor[] actors;
        AudienceCues cues;
        bool appending;

        internal bool Ready => stage != null && frame;
        internal RenderTexture Target => stage?.Target;

        internal static Person Adviser(Force receiver, Person envoy)
        {
            var adviser = receiver.mCounsellor;
            if (adviser != null && adviser != receiver.mGovernor && adviser != envoy &&
                adviser.IsAlive && !adviser.IsPrisoner && adviser.BelongForce == receiver)
                return adviser;
            return GameCustomEdit.Instance.FindPersonLib(CivilOfficer);
        }

        internal static void Open(UGUIWindow window, Force receiver, Person envoy, AudienceCues cues)
        {
            if (!window || !window.isActiveAndEnabled || receiver?.mGovernor == null || envoy == null) return;
            var view = window.GetComponent<San11Audience>() ?? window.gameObject.AddComponent<San11Audience>();
            view.Show(Sango.Path.FindFileExact("Assets/san11pkres.bin"), receiver.mGovernor, Adviser(receiver, envoy), envoy, cues);
        }

        internal static void Suspend(UGUIWindow window)
        {
            var view = window ? window.GetComponent<San11Audience>() : null;
            if (!view || !view.matte || view.suspended) return;
            view.suspended = true;
            view.StopMusic();
            view.cues.Reset();
        }

        internal static void Resume(UGUIWindow window)
        {
            var view = window ? window.GetComponent<San11Audience>() : null;
            if (!view || !view.matte || !view.suspended) return;
            view.suspended = false;
            view.Reveal();
            view.Tick(0);
        }

        void Reveal()
        {
            blackout = 255;
            fadeClock = 0;
            endMusic = Sango.Manager.AudioManager.Instance?.BeginAudienceMusic(
                Sango.Core.Event.EventRunner.EventTrack(council ? 16 : 12));
        }

        void StopMusic()
        {
            endMusic?.Invoke();
            endMusic = null;
        }

        internal void Show(string archivePath, Person ruler, Person adviser, Person envoy, AudienceCues sequence)
            => ShowCast(archivePath, new[] { ruler, adviser, envoy }, sequence, false);

        internal async void ShowCast(string archivePath, Person[] cast, AudienceCues sequence, bool meeting)
        {
            Release();
            if (string.IsNullOrEmpty(archivePath) || cast.Length != sequence.Commands.Length) return;
            council = meeting;
            Paused = suspended = false;
            loading = new CancellationTokenSource();
            owner = GetComponent<UGUIWindow>();
            if (owner) owner.OnCloseAction += Release;
            var token = loading.Token;
            try
            {
                // Snapshot appearances before a surrender or exchange changes the scenario.
                var looks = new Look[cast.Length];
                for (int i = 0; i < cast.Length; ++i)
                    if (cast[i] != null) looks[i] = new Look(cast[i], false, i == 0 ? 0 : 1, audience: true);
                cues = sequence;
                // Cover the old baked-in characters during loading. Leave the window's
                // existing raycast surface and the decision/dialog canvases untouched.
                var black = Layer("Audience", transform);
                matte = black.gameObject;
                black.color = Color.black;
                Reveal();
                var assets = await Task.Run(() => new Assets(archivePath, looks, meeting, token), token);
                if (token.IsCancellationRequested) return;

                stage = new San11Renderer(false, 2);
                placeholder = Sango.Loader.ObjectLoader.LoadObject<Texture>("Assets/empty.png");
                stage.Resize(Width, Height);
                actors = assets.Actors;
                for (int i = 0; i < actors.Length; i++) stage.SetAudience(i, actors[i], cues.Script == null ? -1 : i);
                stage.SetAudienceFire(assets.Fire);
                cues.Script?.Apply(stage);
                hall = new Texture2D(Width, Height, TextureFormat.RGBA32, false)
                    { name = "Audience hall", wrapMode = TextureWrapMode.Clamp };
                hall.SetPixels32(assets.Hall);
                hall.Apply(false, true);

                var background = Layer("Hall", black.transform);
                background.texture = hall;
                background.uvRect = new Rect(0, 1, 1, -1);
                frame = background.rectTransform;
                frame.anchorMin = frame.anchorMax = new Vector2(.5f, .5f);
                var officers = Layer("Officers", background.transform);
                officers.material = stage.AudienceMaterial;
                officers.texture = stage.Target;
                if (cues.Script != null) AppendActors(cues.Script);
                Tick(0);
            }
            catch (Exception e)
            {
                if (!token.IsCancellationRequested) Fallback(e);
            }
        }

        // Registrations after a Wait/Talk extend the live stage without restarting
        // its music or blackout. The script appends consecutive registrations.
        internal async void AppendActors(AudienceScript script)
        {
            if (!Ready || appending || script != cues.Script) return;
            int first = Array.IndexOf(actors, null);
            if (first < 0 || first >= script.Count) return;
            var token = loading.Token;
            appending = true;
            try
            {
                var archivePath = Sango.Path.FindFileExact("Assets/san11pkres.bin");
                if (string.IsNullOrEmpty(archivePath)) return;
                for (int slot = first; slot < script.Count; ++slot)
                {
                    var look = new Look(script.Cast[slot], false, slot == 0 ? 0 : 1, audience: true);
                    var actor = await Task.Run(() => new San11Actor(archivePath, look, false, slot, token, audience: true), token);
                    if (token.IsCancellationRequested || script != cues.Script) return;
                    actors[slot] = actor;
                    stage.SetAudience(slot, actor, slot);
                }
                script.Apply(stage);
            }
            catch (Exception e)
            {
                if (!token.IsCancellationRequested) Fallback(e);
            }
            finally { if (!token.IsCancellationRequested) appending = false; }
        }

        static RawImage Layer(string name, Transform parent)
        {
            var image = new GameObject(name, typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
            var rect = image.rectTransform;
            rect.SetParent(parent, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.sizeDelta = Vector2.zero;
            image.raycastTarget = false;
            return image;
        }

        void Update() => Tick(Time.unscaledDeltaTime);

        // As in the duel HUD, never overwrite an installed portrait. A single
        // close-up target serves the current line when the face pack is absent.
        void BindPortrait()
        {
            var head = cues.PendingHead;
            cues.PendingHead = null;
            if (!head || !head.isActiveAndEnabled || (head.texture && head.texture != placeholder) ||
                (uint)cues.Speaker >= actors.Length || actors[cues.Speaker] == null) return;
            if (!bust) bust = new RenderTexture(192, 228, 16, RenderTextureFormat.ARGB32);
            if (!bust.IsCreated() && !bust.Create()) return;
            stage.AudiencePortrait(cues.Speaker, bust);
            if (portrait && portrait.texture == bust) portrait.texture = original;
            portrait = head;
            original = head.texture;
            head.texture = bust;
        }

        internal void Tick(float delta)
        {
            if (!Ready || suspended || Paused || appending) return;
            try
            {
                // Size the plate and the projected actors together, even before the
                // first canvas layout pass or after a mobile orientation change.
                var area = ((RectTransform)frame.parent).rect;
                // 6741D7..674308: clamp each screen axis independently and center the plate.
                var size = new Vector2(Mathf.Min(Width, area.width), Mathf.Min(Height, area.height));
                if (size.x < 1 || size.y < 1) return;
                if (frame.sizeDelta != size) frame.sizeDelta = size;
                stage.Resize(Mathf.RoundToInt(size.x), Mathf.RoundToInt(size.y));
                if (cues.Script?.Dirty == true) cues.Script.Apply(stage);
                if (cues.PendingHead) BindPortrait();
                cues.Advance(delta, actors);
                fadeClock += delta;
                if (delta > 0 && fadeClock >= .5f) blackout = Math.Max(0, blackout - 5);
                stage.DrawAudience(delta, cues.Speaker, cues.Commands, cues.Ages, blackout / 255f);
            }
            catch (Exception e) { Fallback(e); }
        }

        void Fallback(Exception e)
        {
            Release();
            Debug.LogWarning("外交演出恢复原窗口，" + e.Message);
        }

        void OnDisable() => Release();

        void Release()
        {
            if (owner) owner.OnCloseAction -= Release;
            owner = null;
            loading?.Cancel();
            loading?.Dispose();
            loading = null;
            appending = false;
            StopMusic();
            frame = null;
            cues = null;
            actors = null;
            if (bust && portrait && portrait.texture == bust) portrait.texture = original;
            portrait = null;
            original = placeholder = null;
            if (bust) bust.Release();
            San11Renderer.Free(bust);
            bust = null;
            if (matte) matte.SetActive(false);
            San11Renderer.Free(matte);
            matte = null;
            San11Renderer.Free(hall);
            hall = null;
            stage?.Dispose();
            stage = null;
        }
    }
}
