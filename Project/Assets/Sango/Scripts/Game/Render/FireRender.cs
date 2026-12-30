using Sango.Core;
using System.Collections.Generic;
using UnityEngine;

namespace Sango.Render
{
    public class FireRender : ObjectRender
    {
        double ignition;
        static readonly HashSet<FireRender> staged = new();
        RenderEventBase pending;
        internal bool WaitingForTrap => pending != null;
        internal bool AwaitingDamage => pending is FireDamageEvent;

        // A queued hit can hand a new fire to its detonation without
        // restarting an older fire on the cell.
        internal void Defer(RenderEventBase owner)
        {
            if (!MapObject) return;
            pending = owner;
            staged.Add(this);
            MapObject.visible = false;
        }

        internal void Reveal(RenderEventBase owner)
        {
            if (pending == null || pending != owner) return;
            staged.Remove(this);
            pending = null;
            ignition = Time.timeAsDouble;
        }

        internal static void CancelStaging()
        {
            foreach (var fire in staged)
            {
                fire.pending = null;
                fire.ignition = Time.timeAsDouble;
            }
            staged.Clear();
        }
        readonly uint seed;
        internal bool UsesParticles { get; private set; }
        int Tick => (int)((Time.timeAsDouble - ignition) * 60);
        static float Scale => (Scenario.Cur?.Map?.GridSize ?? 20f) / 20f;

        public FireRender(Fire fire) : this(fire, null) { }

        internal FireRender(Fire fire, FireTrapEvent trap)
        {
            Owener = fire;
            ignition = Time.timeAsDouble;
            // Keep adjacent fires out of phase without consuming gameplay RNG.
            seed = unchecked((uint)fire.cell.x * 73856093u ^ (uint)fire.cell.y * 19349663u ^ 0x9e3779b9u);

            MapObject = MapObject.Create("火");
            MapObject.objType = fire.Id;
            MapObject.modelId = fire.Id;
            MapObject.modelAsset = GameRenderHelper.FireRes;
            MapObject.effectFire = this;
            MapObject.canSave = false;
            MapObject.transform.position = fire.cell.Position;
            MapObject.transform.rotation = Quaternion.Euler(new Vector3(0, 0, 0));
            MapObject.transform.localScale = Vector3.one;
            MapObject.bounds = new Sango.Tools.Rect(0, 0, 32, 32);
            // AddDynamic immediately checks visibility. A trap is still collecting
            // hits and would load a flame here just to hide it in StageFires.
            // Only StageFires owns the lasting wait. Off-screen traps may never queue.
            pending = trap;
            try { MapRender.Instance.AddDynamic(MapObject); }
            finally { pending = null; }
        }

        // Called for every in-view fire, including when the editor reuses its
        // culling result. Explicit mod prefabs always keep their own renderer.
        internal void UpdateInView(Camera camera)
        {
            var obj = MapObject;
            if (!obj || !obj.isAdded) return;
            if (WaitingForTrap || !FogIntel.IsWorldPosVisible(obj.position))
            {
                obj.visible = false;
                return;
            }

            bool particles = GameSetting.Instance.UseParticleFire &&
                obj.modelAsset == GameRenderHelper.DefaultFireRes && SchemeEffects.Shared.CanDrawFire();
            if (particles != UsesParticles)
            {
                UsesParticles = particles;
                if (particles) obj.ClearModels();
                else if (obj.visible && obj.editorShow) obj.ReLoadModels();
            }
            obj.visible = true;
            if (UsesParticles && obj.visible && obj.editorShow && camera)
                SchemeEffects.Shared.DrawFire(Tick, seed, obj.position, Scale, camera);
        }

        public override void Clear()
        {
            staged.Remove(this);
            pending = null;
            // Scenario teardown releases the shared renderer before clearing
            // fires. Never recreate it, or start an extinction on a style switch.
            if (UsesParticles && GameSetting.Instance.UseParticleFire && MapObject &&
                MapObject.isAdded && MapObject.editorShow && IsEffectVisible())
                SchemeEffects.Current?.StopFire(Tick, seed, MapObject.position, Scale);
            base.Clear();
        }

    }
}
