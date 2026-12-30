using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

namespace Sango.Core.San11
{
    // Bind once per match. A failed scene or model restores the entire legacy window.
    internal sealed class San11Stage : IDisposable
    {
        sealed class Slot
        {
            public Person Person;
            public CancellationTokenSource Load;
            public Cue Cue;
            public float Duration;
            public bool Visible;
            public bool Replacing;
            public RawImage Head;
            public Texture Original;
            public Color OriginalColor;
            public RenderTexture Bust;

            public void Cancel()
            {
                Load?.Cancel();
                Load?.Dispose();
                Load = null;
                if (Bust)
                {
                    if (Head && Head.texture == Bust)
                    {
                        Head.texture = Original;
                        Head.color = OriginalColor;
                    }
                    Bust = null;
                }
                Replacing = false;
            }

        }

        readonly Slot[] slots = { new Slot(), new Slot() };
        readonly List<(int side, Cue cue, float duration, float delay, Person actor)> pending =
            new List<(int,Cue,float,float,Person)>();
        readonly Dictionary<Person, RenderTexture> portraits = new Dictionary<Person, RenderTexture>();
        readonly string archivePath;
        readonly bool duel;
        readonly int field;
        float contactDelay;
        int contactSound;
        RawImage image;
        RawImage backdrop;
        Texture placeholder;
        System.Action restoreWindow;
        float switchDeadline;
        public bool IsDisposed => disposed;
        public bool Ready => !disposed && slots[0].Visible && slots[1].Visible && (!backdrop || renderer.InScene);
        public bool Switching => !disposed && Time.unscaledTime < switchDeadline &&
            (slots[0].Replacing || slots[1].Replacing || renderer.Switching);
        internal int CameraSlot => renderer.CameraSlot;
        internal bool Dark => renderer.Dark;
        internal bool HasEffect(int id) => renderer.HasEffect(id);
        internal float SpecialDuration(int side, Cue cue) => renderer.SpecialDuration(side, cue);
        internal float KnockdownDuration(int side, Cue cue) => renderer.KnockdownDuration(side, cue);
        internal void Challenge(int side, float seconds) => renderer.Challenge(side, seconds);
        internal void Charge(int winner)
        {
            renderer.Charge(winner);
            San11Sound.Play(San11Sound.Charge(field));
            contactDelay = San11Camera.ContactTime;
            contactSound = winner < 0 ? 145 : 136; // 505500: 838C18[26/11]
        }
        internal void Blackout(float seconds) => renderer.Blackout(seconds);
        internal void SpecialMenu(bool open) => renderer.SpecialMenu(open);
        internal void ComposeSound(float delay)
        {
            contactSound = 167;
            contactDelay = delay;
        }
        internal bool ProjectRank(int side, int rank, out Vector2 point) =>
            renderer.ProjectRank(side, rank, out point);

        CancellationTokenSource formation;
        internal void Arrange(int size)
        {
            CancelFormation();
            formation = new CancellationTokenSource();
            renderer.Arrange(size);
        }

        internal async void AddReserve(int side, int rank, Person person)
        {
            var token = formation.Token;
            try
            {
                var look = new Look(person, true, side);
                var actor = await Task.Run(() => new San11Actor(archivePath, look, true, side, token), token);
                if (!token.IsCancellationRequested) renderer.Reserve(side, rank, actor);
            }
            catch (Exception e)
            {
                if (token.IsCancellationRequested) return;
                Dispose();
                Debug.LogWarning("单挑副将载入失败，恢复卡牌：" + e.Message);
            }
        }

        void CancelFormation()
        {
            formation?.Cancel();
            formation?.Dispose();
            formation = null;
        }

        internal void Depart()
        {
            CancelFormation();
            renderer.Depart();
            switchDeadline = Time.unscaledTime + 3;
        }
        CancellationTokenSource scenery;
        San11Renderer renderer;
        bool disposed, opening;
        readonly float[] levelDelay = new float[2];
        readonly int[] health = {1000,1000};
        readonly bool[] angry = new bool[2];

        public static San11Stage Open(RectTransform left, RectTransform right, bool duel, int field = 1)
        {
            if (!left || !right || !left.parent || left.parent != right.parent)
                return null;
            // Resolve mounted resources on the main thread before starting the scene and actor workers.
            string archive = Sango.Path.FindFileExact("Assets/san11pkres.bin");
            if (string.IsNullOrEmpty(archive)) return null;
            var stage = new San11Stage(archive, duel, field);
            try
            {
                // The first tick sizes this target after the window has joined its canvas.
                stage.renderer = new San11Renderer(duel, 2);
                stage.placeholder = Sango.Loader.ObjectLoader.LoadObject<Texture>("Assets/empty.png");
                var image = stage.image = new GameObject("San11 stage", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
                image.rectTransform.SetParent(left.parent, false);
                image.rectTransform.SetAsFirstSibling();
                image.rectTransform.sizeDelta = new Vector2(960, 480);
                image.rectTransform.anchoredPosition = new Vector2(0, 68);
                image.raycastTarget = false;
                image.texture = stage.renderer.Target;
                image.enabled = false;
                var area = left.parent;
                foreach (var card in new[] { left, right })
                {
                    if (!duel) stage.Lift(card.Find("Dialogue") as RectTransform, area);
                    stage.Hide(card);
                }
                if (duel) stage.Hide(area.Find("CardCenter"));
                var scene = area.parent ? area.parent.Find("scene") : null;
                var bg = area.parent ? area.parent.Find("bg") : null;
                var anchor = scene ? scene : bg;
                if (anchor)
                {
                    stage.Hide(bg);
                    stage.Hide(scene);
                    var background = stage.backdrop = new GameObject("San11 scenery", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
                    background.rectTransform.SetParent(area.parent, false);
                    background.rectTransform.SetSiblingIndex(anchor.GetSiblingIndex() + 1);
                    background.rectTransform.anchorMin = Vector2.zero;
                    background.rectTransform.anchorMax = Vector2.one;
                    background.rectTransform.sizeDelta = Vector2.zero;
                    // Replace the modal background's input surface, below every HUD control.
                    background.raycastTarget = true;
                    background.color = new Color(.10f, .09f, .08f);
                    stage.LoadScenery(field);
                }
                return stage;
            }
            catch (Exception e)
            {
                stage.Dispose();
                Debug.LogWarning("San11 使用卡牌显示：" + e.Message);
                return null;
            }
        }

        San11Stage(string archivePath, bool duel, int field)
        {
            this.archivePath = archivePath;
            this.duel = duel;
            this.field = field;
        }

        void Hide(Transform node)
        {
            if (!node || !node.gameObject.activeSelf) return;
            restoreWindow += () => { if (node) node.gameObject.SetActive(true); };
            node.gameObject.SetActive(false);
        }

        // Only the debate's speech bubbles remain visible outside the legacy cards.
        void Lift(RectTransform node, Transform area)
        {
            if (!node) return;
            var parent = node.parent;
            int index = node.GetSiblingIndex();
            var position = node.anchoredPosition3D;
            var size = node.sizeDelta;
            var scale = node.localScale;
            restoreWindow += () =>
            {
                if (!node || !parent) return;
                node.SetParent(parent, false);
                node.SetSiblingIndex(index);
                node.sizeDelta = size;
                node.anchoredPosition3D = position;
                node.localScale = scale;
            };
            node.SetParent(area, true);
        }

        async void LoadScenery(int field)
        {
            scenery?.Dispose();
            scenery = new CancellationTokenSource();
            var token = scenery.Token;
            try
            {
                var scene = await Task.Run(() => new San11Scenery(archivePath, duel, token, field), token);
                if (token.IsCancellationRequested) return;
                renderer.Install(scene);
                if (opening) renderer.Opening();
                for (int i = 0; i < slots.Length; i++)
                    if (slots[i].Person != null && slots[i].Cue != Cue.Enter)
                        renderer.Play(i,slots[i].Cue,slots[i].Duration);
            }
            catch (Exception e)
            {
                if (token.IsCancellationRequested) return;
                Dispose();
                Debug.LogWarning("San11 场景加载失败，恢复卡牌：" + e.Message);
            }
        }

        // Retain mod portraits. When the Face package is absent, use an
        // offscreen close-up of the actual participant instead of the '?' icon.
        public void SetHead(int side, RawImage head)
        {
            if (disposed || !head) return;
            var slot = slots[side];
            if (slot.Bust && head.texture == slot.Bust) return;
            slot.Head = head;
            slot.Original = head.texture;
            slot.OriginalColor = head.color;
            // The HUD may rebind the placeholder every frame, including between stage draws.
            if (slot.Bust && slot.Bust.IsCreated()) RefreshHead(side);
        }

        void RefreshHead(int side)
        {
            var slot = slots[side];
            if (!slot.Visible || slot.Replacing || !slot.Head || (slot.Original && slot.Original != placeholder)) return;
            if (!slot.Bust && !portraits.TryGetValue(slot.Person, out slot.Bust))
                portraits[slot.Person] = slot.Bust = new RenderTexture(128, 152, 16, RenderTextureFormat.ARGB32);
            if (!slot.Bust.IsCreated())
            {
                if (!slot.Bust.Create()) return;
                renderer.Portrait(side, slot.Bust);
            }
            slot.Head.texture = slot.Bust;
            slot.Head.color = Color.white;
        }

        public void SetPerson(int side, Person person)
        {
            if (disposed) return;
            var slot = slots[side];
            if (ReferenceEquals(slot.Person, person)) return;
            slot.Cancel();
            slot.Person = person;
            if (person == null)
            {
                renderer.Set(side, null);
                slot.Visible = false;
                return;
            }
            // Keep drawing the outgoing rider until the replacement has uploaded.
            slot.Replacing = duel && slot.Visible;
            if (slot.Replacing) switchDeadline = Time.unscaledTime + 4;
            slot.Cue = Cue.Enter;
            slot.Duration = 1.15f;
            slot.Load = new CancellationTokenSource();
            LoadPlayer(side, slot, slot.Load.Token);
        }

        async void LoadPlayer(int side, Slot slot, CancellationToken stop)
        {
            try
            {
                var look = new Look(slot.Person, duel, side);
                var actor = await Task.Run(() => new San11Actor(archivePath, look, duel, side, stop), stop);
                // Only upload on the main thread, and only for the current occupant.
                if (stop.IsCancellationRequested) return;
                if (slot.Replacing && Switching && slot.Cue == Cue.Enter)
                    renderer.Replace(side, actor);
                else
                {
                    renderer.Set(side, actor);
                    renderer.Pose(side, slot.Cue, slot.Duration);
                }
                slot.Replacing = false;
                slot.Visible = true;
            }
            catch (Exception e)
            {
                if (stop.IsCancellationRequested) return;
                Dispose();
                Debug.LogWarning($"San11 武将 {slot.Person.Id} 使用卡牌显示：{e.Message}");
            }
        }

        public void Opening()
        {
            if (disposed || duel) return;
            opening = true;
            renderer.Opening();
        }

        public void Level(int side, int hp, bool anger)
        {
            if (disposed) return;
            health[side] = hp;
            angry[side] = anger;
            if (levelDelay[side] <= 0) renderer.Level(side, hp, anger);
        }

        public void Schedule(int side, Cue cue, float duration, float delay)
        {
            if (disposed || (uint)side >= 2) return;
            if (delay <= 0) Play(side,cue,duration);
            else
            {
                if (!duel && (cue == Cue.Hit || cue == Cue.HeavyHit))
                    levelDelay[side] = delay+.12f;
                pending.Add((side,cue,duration,delay,slots[side].Person));
            }
        }

        public void Play(int side, Cue cue, float seconds, float leadIn = 0)
        {
            if (disposed || (uint)side >= 2) return;
            if (cue == Cue.Win || cue == Cue.Lose || cue == Cue.Fall || cue == Cue.PushFall)
            {
                pending.Clear();
                contactDelay = 0;
                // A lethal hit may still have a delayed height update. Apply it
                // before queuing the result camera so it cannot cancel the shot.
                if (!duel)
                    for (int i=0;i<2;i++)
                        if (levelDelay[i]>0)
                        {
                            levelDelay[i] = 0;
                            renderer.Level(i,health[i],angry[i]);
                        }
            }
            // Fire on delivery, never on renderer reload, portrait drawing or scheduling.
            if (duel)
            {
                bool falling = San11DuelMotion.IsKnockdown(cue);
                San11Sound.Duel(falling ? Cue.Knockdown : cue, slots[1-side].Cue);
                if (falling)
                {
                    contactSound = 135;
                    contactDelay = .5f; // 501603, 4FE730(500, 0, 10)
                }
            }
            else San11Sound.Play(San11Sound.Debate(cue, angry[side]));
            var slot = slots[side];
            slot.Cue = cue;
            slot.Duration = seconds;
            if (slot.Replacing) return;
            // 5018B0 already emitted the defender's 186 alongside the slash.
            // The HP queue selects the reaction but must not replay it (or 185).
            if (duel && slots[1-side].Cue == Cue.Special && (cue == Cue.HeavyHit || cue == Cue.HeavyKnockdown))
                renderer.Pose(side, cue, seconds);
            else
                renderer.Play(side, cue, seconds, leadIn);
        }

        // CanvasScaler units need not be pixels. Snap each edge independently,
        // including when the UI camera renders into another RenderTexture.
        void FitTarget()
        {
            var surface = backdrop ? backdrop : image;
            var canvas = surface.canvas?.rootCanvas;
            Camera ui = canvas && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            var rect = surface.rectTransform;
            var area = backdrop ? (RectTransform)rect.parent : rect;
            var bounds = area.rect;
            Vector2 min = RectTransformUtility.WorldToScreenPoint(ui, area.TransformPoint(bounds.min));
            Vector2 max = RectTransformUtility.WorldToScreenPoint(ui, area.TransformPoint(bounds.max));
            var first = Vector2Int.RoundToInt(min);
            var last = Vector2Int.RoundToInt(max);
            var pixels = last - first;
            if (pixels.x <= 0 || pixels.y <= 0) return;
            if (backdrop)
            {
                var scale = new Vector2(bounds.width / (max.x - min.x), bounds.height / (max.y - min.y));
                var start = Vector2.Scale((Vector2)first - min, scale);
                var end = Vector2.Scale((Vector2)last - max, scale);
                if (rect.offsetMin != start) rect.offsetMin = start;
                if (rect.offsetMax != end) rect.offsetMax = end;
            }
            renderer.Resize(pixels.x, pixels.y);
        }

        public void Tick(float delta)
        {
            if (disposed) return;
            if (contactDelay > 0 && (contactDelay -= delta) <= 0)
                San11Sound.Play(contactSound);
            for (int i=0; i<pending.Count;)
            {
                var item = pending[i];
                item.delay -= delta;
                if (item.delay > 0) { pending[i++] = item; continue; }
                pending.RemoveAt(i);
                if (ReferenceEquals(slots[item.side].Person,item.actor))
                {
                    // Draw advances by the whole delta. A delayed knockdown only
                    // owns the part of this frame after the strike connected.
                    float leadIn = duel && San11DuelMotion.IsKnockdown(item.cue) ? delta + item.delay : 0;
                    Play(item.side,item.cue,item.duration,leadIn);
                }
            }
            for (int i=0; i<2; i++)
                if (levelDelay[i]>0 && (levelDelay[i]-=delta)<=0)
                    renderer.Level(i,health[i],angry[i]);
            bool active = slots[0].Visible || slots[1].Visible;
            image.enabled = active && !backdrop;
            if (!active && !renderer.InScene) return;
            try
            {
                FitTarget();
                RefreshHead(0);
                RefreshHead(1);
                renderer.Draw(delta);
                if (backdrop && renderer.InScene && !backdrop.texture)
                {
                    backdrop.texture = renderer.Target;
                    backdrop.color = Color.white;
                }
            }
            catch (Exception e)
            {
                Dispose();
                Debug.LogWarning("San11 渲染失败，恢复卡牌：" + e.Message);
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            CancelFormation();
            scenery?.Cancel();
            scenery?.Dispose();
            if (backdrop)
            {
                backdrop.enabled = false;
                San11Renderer.Free(backdrop.gameObject);
            }
            restoreWindow?.Invoke();
            restoreWindow = null;
            foreach (Slot slot in slots) slot.Cancel();
            foreach (var portrait in portraits.Values)
            {
                portrait.Release();
                San11Renderer.Free(portrait);
            }
            if (image)
            {
                image.enabled = false;
                image.texture = null;
                San11Renderer.Free(image.gameObject);
            }
            renderer?.Dispose();
        }
    }
}
