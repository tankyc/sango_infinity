using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Sango.UI
{
    /// <summary>在单个世界空间画布内合批，保留原 Text、Image 的排版、显隐和数据绑定。</summary>
    [DisallowMultipleComponent, RequireComponent(typeof(Canvas)), ExecuteAlways]
    public sealed class HeadbarBatch : MonoBehaviour, ICanvasElement
    {
        internal enum Source { Atlas, Font, Digits, Icon0, Icon1, Icon2, Product, Knob, Glow }
        static readonly int[] Textures =
        {
            0, Shader.PropertyToID("_BarFont"), Shader.PropertyToID("_BarDigits"),
            Shader.PropertyToID("_BarIcon0"), Shader.PropertyToID("_BarIcon1"), Shader.PropertyToID("_BarIcon2"),
            Shader.PropertyToID("_BarProduct"), Shader.PropertyToID("_BarKnob"), Shader.PropertyToID("_BarGlow")
        };

        List<(Graphic graphic, Source source)> parts;
        List<Mask> masks;
        UnityEngine.Events.UnityAction queueCallback;
        Image frame;
        AnimationText skill;
        Material batch;
        bool started;
        bool waitingForAtlas;
        bool bound;

        void Start()
        {
            // 设施会先从对象池取出，再按耐久/工人决定显隐，未显示过的设施无需创建材质。
            if (!Application.IsPlaying(gameObject)) return;
            started = true;
            Prepare();
        }

        void OnEnable()
        {
            if (started && Application.IsPlaying(gameObject)) Prepare();
        }

        public void Prepare()
        {
            if (bound || !isActiveAndEnabled) return;
            if (!batch)
            {
                var template = TextOutline.SharedMaterial;
                if (!template || !template.shader.isSupported || SystemInfo.graphicsShaderLevel < 30 ||
                    !template.HasProperty(Textures[(int)Source.Font])) return;
                var troop = GetComponent<UITroopHeadbar>();
                var city = GetComponent<UICityHeadbar>();
                var building = GetComponent<UIBuildingHeadbar>();
                frame = troop ? troop.bg : city ? city.bg : building ? building.durability : null;
                if (!frame) return;
                if (!frame.sprite || !frame.sprite.packed)
                {
                    // 异步图集绑定时 Image 会重新标记材质，在此之前保留原绘制路径。
                    if (!waitingForAtlas) frame.RegisterDirtyMaterialCallback(Prepare);
                    waitingForAtlas = true;
                    return;
                }
                StopWaiting();
                parts = new(16);
                masks = new(4);
                queueCallback = Queue;
                batch = new Material(template) { hideFlags = HideFlags.HideAndDontSave };
                batch.EnableKeyword("SANGO_HEADBAR");
                GetComponent<Canvas>().additionalShaderChannels |= AdditionalCanvasShaderChannels.TexCoord3;

                if (troop)
                {
                    Add(troop.headIcon, Source.Icon0);
                    skill = troop.skillText;
                    if (skill) skill.EntryCreated += AddSkill;
                }
                if (city && city.featrueImgs != null)
                    for (int i = 0; i < Mathf.Min(city.featrueImgs.Length, 3); ++i)
                        Add(city.featrueImgs[i], Source.Icon0 + i);
                if (building && building.workers != null)
                {
                    for (int i = 0; i < Mathf.Min(building.workers.Length, 3); ++i)
                        if (building.workers[i]) AddMasked(building.workers[i].head, Source.Icon0 + i);
                    AddMasked(building.productImg, Source.Product);
                }
                foreach (var g in GetComponentsInChildren<Graphic>(true))
                {
                    if (g is Text t) AddText(t);
                    else if (g is Image img && img.sprite && img.mainTexture == frame.mainTexture &&
                             !g.TryGetComponent<HeadbarTexture>(out _))
                        Add(img, Source.Atlas);
                }
            }

            bound = true;
            foreach (var mask in masks) mask.enabled = false;
            foreach (var part in parts) part.graphic.RegisterDirtyMaterialCallback(queueCallback);
            Queue();
        }

        void StopWaiting()
        {
            if (waitingForAtlas && frame) frame.UnregisterDirtyMaterialCallback(Prepare);
            waitingForAtlas = false;
        }

        void AddSkill(Text label, Text number)
        {
            AddText(label);
            AddText(number);
            Queue();
        }

        void AddText(Text text)
        {
            if (!text || !text.font) return;
            if (text.font.dynamic && text.GetComponent<TextOutline>()) Add(text, Source.Font);
            else if (!text.font.dynamic) Add(text, Source.Digits);
        }

        void Add(Graphic g, Source source, RawImage mask = null)
        {
            if (!g) return;
            parts.Add((g, source));
            if (bound) g.RegisterDirtyMaterialCallback(queueCallback);
            if (source == Source.Atlas) return;
            if (!g.TryGetComponent(out HeadbarTexture tag)) tag = g.gameObject.AddComponent<HeadbarTexture>();
            tag.source = (int)source;
            tag.mask = mask;
            if (source == Source.Font) tag.fontOwner = this;
        }

        // Text.FontTextureChanged 在图形重建中可能只更新网格，不触发材质回调。
        internal void UpdateFont(Texture texture)
        {
            int id = Textures[(int)Source.Font];
            if (bound && batch && batch.GetTexture(id) != texture) batch.SetTexture(id, texture);
        }

        // 只替代原板上居中的单层蒙版。保留蒙版自己的图形、颜色和原本的绘制次序。
        void AddMasked(RawImage icon, Source source)
        {
            if (!icon || !icon.transform.parent.TryGetComponent(out Mask mask) ||
                !mask.enabled || !mask.showMaskGraphic || !(mask.graphic is RawImage raw) ||
                !raw.texture || raw.uvRect != new Rect(0, 0, 1, 1)) return;
            var background = raw.transform.parent.Find("bg");
            if (!background || !background.TryGetComponent(out Image bg) || !bg.sprite ||
                (source != Source.Product && raw.texture != bg.mainTexture)) return;
            masks.Add(mask);
            Add(bg, Source.Knob);
            Add(raw, source == Source.Product ? Source.Glow : Source.Knob);
            Add(icon, source, raw);
        }

        void Queue()
        {
            if (bound && !CanvasUpdateRegistry.IsRebuildingGraphics())
                CanvasUpdateRegistry.TryRegisterCanvasElementForGraphicRebuild(this);
        }

        // uGUI 在 PreRender 写回原材质和主纹理。在同一轮 LatePreRender 统一提交，
        // 只在头像、字体、图标或可见性等变化时执行。镜头移动不需要重新绑定。
        public void Rebuild(CanvasUpdate update)
        {
            if (update != CanvasUpdate.LatePreRender || !bound || !batch || !frame) return;
            var atlas = frame.mainTexture;
            foreach (var (g, source) in parts)
            {
                if (!g || !g.isActiveAndEnabled) continue;
                var texture = g.mainTexture;
                if (source == Source.Atlas)
                {
                    if (texture != atlas) continue;
                }
                else if (source == Source.Font) UpdateFont(texture);
                else batch.SetTexture(Textures[(int)source], texture);
                g.canvasRenderer.SetMaterial(batch, atlas);
            }
        }

        void OnDisable()
        {
            StopWaiting();
            if (!bound) return;
            bound = false;
            CanvasUpdateRegistry.UnRegisterCanvasElementForRebuild(this);
            foreach (var mask in masks) if (mask) mask.enabled = true;
            foreach (var part in parts)
            {
                if (!part.graphic) continue;
                part.graphic.UnregisterDirtyMaterialCallback(queueCallback);
                part.graphic.SetMaterialDirty();
            }
            // 对象池中的材质不额外持有上一任武将或道具的动态纹理。
            for (int i = (int)Source.Icon0; i <= (int)Source.Product; i++)
                batch.SetTexture(Textures[i], null);
        }

        void OnDestroy()
        {
            if (skill) skill.EntryCreated -= AddSkill;
            if (!batch) return;
            if (Application.isPlaying) Destroy(batch);
            else DestroyImmediate(batch);
        }

        public bool IsDestroyed() => !this;
        public void LayoutComplete() { }
        public void GraphicUpdateComplete() { }
    }
}
