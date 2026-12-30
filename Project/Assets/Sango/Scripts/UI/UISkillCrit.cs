using Sango.Core;
using Sango.Core.San11;
using Sango.Render;
using UnityEngine;
using UnityEngine.UI;

namespace Sango.UI
{
    // One shared window. Its time belongs to the render event so that pausing
    // or changing replay speed affects the portrait and the battle together.
    public class UISkillCrit : UGUIWindow
    {
        public RawImage critImage;
        public Text critText;

        static UISkillCrit active;
        CameraParticles particles;
        AnimationClip slide;
        GameObject mask, thunder;
        ParticleSystem[] flashes;
        Texture2D fallbackSheet;
        Material portraitMaterial;
        float flashAge, captionSeconds;

        internal static float ParticleSeconds => active && active.IsOpen && active.particles != null
            ? active.particles.Duration / (float)CameraParticles.Rate : 0;

        protected override void Awake()
        {
            base.Awake();
            var animation = GetComponent<Animation>();
            if (animation)
            {
                slide = animation.clip;
                animation.playAutomatically = false;
                animation.enabled = false;
            }
            mask = transform.Find("mask")?.gameObject;
            thunder = transform.Find("effect")?.gameObject;
            flashes = thunder ? thunder.GetComponentsInChildren<ParticleSystem>(true) : null;
            if (critImage) portraitMaterial = critImage.material;
        }

        internal static Texture CustomImage(Person leader)
        {
            if (leader == null) return null;
            var image = GameRenderHelper.TryLoadCriticalImage(leader.image);
            if (image || ModAssetPath.IsModUri(leader.image) || leader.headIconID <= 0) return image;
            return GameRenderHelper.TryLoadCriticalImage(leader.headIconID.ToString());
        }

        public override void OnOpen() => Close();

        public override void OnOpen(params object[] objects)
        {
            Clear();
            object value = objects != null && objects.Length > 0 ? objects[0] : null;
            var troop = value as Troop ?? (value as TroopSpellSkillCriticalEvent)?.troop;
            var leader = troop?.Leader;
            int file;
            Texture custom = null;
            if (leader != null)
            {
                file = CriticalPortrait.File(leader.headIconID,leader.sex);
                custom = CustomImage(leader);
                // A missing private resource may not silently borrow another mod's image.
                if (!custom && ModAssetPath.IsModUri(leader.image)) { Close(); return; }
            }
            else if (value is int n && CameraParticles.IsCaption(n)) file = n;
            else { Close(); return; }

            if (!custom)
            {
                try
                {
                    particles = CameraParticles.CutIn(new EffectLibrary(),file,GetComponent<Canvas>());
                }
                catch (System.Exception error)
                {
                    // Loose replacement KSEF files need not match the packaged samples.
                    // A valid WFTX image can still be shown on its own.
                    Debug.LogWarning($"切入演出 {file} 使用静态图。{error.Message}");
                    try
                    {
                        int key = 1000+file;
                        fallbackSheet = new EffectLibrary().Texture(key,new EffectDesign.Layer { image=key },null);
                    }
                    catch (System.Exception missing)
                    {
                        Debug.LogWarning($"切入图 {file} 不可用。{missing.Message}");
                        if (leader != null) custom = GameRenderHelper.LoadCriticalImage("default");
                    }
                }
            }
            if (particles == null)
            {
                if (!critImage || (!custom && !fallbackSheet)) { Close(); return; }
                critImage.enabled = true;
                critImage.texture = custom ? custom : fallbackSheet;
                critImage.uvRect = custom ? new Rect(0,0,1,1) : new Rect(0,1,1,-1);
                critImage.material = custom ? portraitMaterial : null;
                critImage.color = Color.white;
                critImage.SetNativeSize();
                critImage.rectTransform.anchoredPosition = Vector2.zero;
                // Keep a replacement sheet on screen for the command's wait,
                // even if the mod ships a different size than the stock 256².
                if (leader == null) captionSeconds = file is 121 or 122 or 123 ? 1.5f : 1f;
                if (mask) mask.SetActive(slide && file >= 131);
            }
            active = this;
            Sample(0);
        }

        public static void Sample(float elapsedSeconds)
        {
            if (active && active.IsOpen) active.Draw(Mathf.Max(0,elapsedSeconds));
        }

        void Draw(float seconds)
        {
            if (particles != null)
            {
                particles.Draw((int)(seconds * CameraParticles.Rate + .00001f));
                return;
            }
            if (slide && captionSeconds == 0)
            {
                // The custom portrait prefab's crit_show clip turns on its
                // lightning at frame 25. Drive those particles from the same clock.
                slide.SampleAnimation(gameObject,Mathf.Min(seconds,slide.length));
                if (thunder && thunder.activeSelf)
                {
                    float age = Mathf.Max(0,seconds - 25f/60);
                    bool restart = flashAge < 0 || age < flashAge;
                    if (restart || age > flashAge)
                        foreach (var flash in flashes) flash.Simulate(restart ? age : age-flashAge,false,restart,false);
                    flashAge = age;
                }
                else flashAge = -1;
            }
            else
            {
                float alpha = Mathf.Clamp01(Mathf.Min(seconds,Mathf.Max(1,captionSeconds)-seconds)*6);
                critImage.color = new Color(1,1,1,alpha);
            }
        }

        void Clear()
        {
            if (active == this) active = null;
            particles?.Dispose();
            particles = null;
            if (critImage)
            {
                critImage.enabled = false;
                critImage.texture = null;
            }
            if (critText) critText.text = string.Empty;
            if (thunder) thunder.SetActive(false);
            if (mask) mask.SetActive(false);
            flashAge = -1;
            captionSeconds = 0;
            San11Renderer.Free(fallbackSheet);
            fallbackSheet = null;
        }

        public override void OnClose()
        {
            Clear();
            base.OnClose();
        }

        protected override void OnDestroy()
        {
            Clear();
            base.OnDestroy();
        }
    }
}
