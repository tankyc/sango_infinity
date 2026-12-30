using System.Threading;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sango.Core.San11
{
    // 673EB0 → 674016, group 8. The hall spawns one system at the
    // origin. The two stages place their braziers in LINK 367 / 368.
    internal sealed class San11AudienceFire
    {
        internal const int Effect = 242, CouncilEffect = 243;
        internal readonly int Id;
        internal readonly San11Effects Bank;
        internal readonly Color32[] FootShadow, Paint;

        internal San11AudienceFire(string archivePath, CancellationToken stop, bool council = false)
        {
            stop.ThrowIfCancellationRequested();
            using var archive = new San11Archive(archivePath);
            Id = council ? CouncilEffect : Effect;
            Bank = new San11Effects(archive, Id, Id, stop);
            FootShadow = Read(1722);
            Paint = Read(4806);

            Color32[] Read(int entry)
            {
                var pixels = archive.Read(entry, "WFTX0010").Pixels(out int w, out int h, -1);
                Data.Check(w == 128 && h == 128, "audience WFTX");
                return pixels;
            }
        }
    }

    internal sealed partial class San11Renderer
    {
        San11Bursts audienceFire;
        internal Material AudienceMaterial { get; private set; }
        int audienceEffect;
        float audienceFireSeconds;

        internal void SetAudienceFire(San11AudienceFire fire)
        {
            var next = fire == null ? null : new San11Bursts(fire.Bank, material);
            DisposeAudienceFire();
            audienceFire = next;
            if (fire == null) return;
            var surface = Resources.Load<Shader>("San11AudienceSurface");
            Data.Check(surface && surface.isSupported, "San11AudienceSurface");
            AudienceMaterial = new Material(surface);
            audienceEffect = fire.Id;
            bool council = fire.Id == San11AudienceFire.CouncilEffect;
            SetAudienceCamera(council ? CouncilEye : AudienceEye, council ? CouncilTarget : AudienceTarget, AudienceFov);
            footShadow = Texture(fire.FootShadow);
            paint = Texture(fire.Paint);

            static Texture2D Texture(Color32[] pixels)
            {
                var texture = new Texture2D(128,128,TextureFormat.RGBA32,false) { wrapMode = TextureWrapMode.Clamp };
                texture.SetPixels32(pixels);
                texture.Apply(false, true);
                return texture;
            }
        }

        void DrawAudienceFire(float delta)
        {
            if (audienceFire == null) return;
            audienceFireSeconds += delta;
            audienceFire.DrawTorches(commands, projection, audienceEye, audienceTarget, audienceEffect, audienceFireSeconds);
        }

        void DisposeAudienceFire()
        {
            audienceFire?.Dispose();
            audienceFire = null;
            audienceFireSeconds = 0;
            Free(footShadow);
            Free(paint);
            footShadow = paint = null;
            Free(AudienceMaterial);
            AudienceMaterial = null;
        }
    }

    internal sealed partial class San11Bursts
    {
        internal void DrawTorches(CommandBuffer cmd, Matrix4x4 vp, Vector3 eye, Vector3 target, int id, float seconds)
        {
            var billboard = Quaternion.LookRotation(eye-target, Vector3.up);
            // 460550 interpolates from the origin on initial placement. Use
            // the settled emitters (ticks 120..599), keeping the same clock
            // through dialogue stops, actor changes and the closing fade.
            float time = 2 + Mathf.Repeat(seconds, 8);
            if (samples != null && samples.Append(id,time,Vector3.zero,Quaternion.identity,billboard,out _))
            {
                samples.Flush(cmd,vp,material,textures,audience: true);
                return;
            }
            // A modded KSEF entry with a different tag uses its own layers.
            var layers = definitions[id];
            for (int i=0; i<layers.Count; ++i)
            {
                var layer = layers[i];
                if (layer.Type > 3) continue;
                block.SetTexture(Map, textures[layer.Image]);
                for (int j=0; j<layer.Particles.Length; ++j)
                {
                    var particle = layer.Particles[j];
                    var face = layer.Type == 3 ? Quaternion.LookRotation(eye-particle.Origin, Vector3.up) : billboard;
                    var basis = EffectPlayback.WorldRotation(layer.Type, particle, Quaternion.identity, face);
                    float cycles = seconds/particle.Life + (i+j)*.618034f;
                    for (int sample=0; sample<2; ++sample)
                    {
                        float phase = cycles + sample*.5f;
                        int cycle = Mathf.FloorToInt(phase);
                        float t = phase-cycle, age = t*particle.Life;
                        var center = particle.Origin + particle.Velocity*age;
                        var size = new Vector3(layer.Width, layer.Height, 1)*(.62f+.55f*t);
                        Color color = layer.Color;
                        // WFTX 2, 11 and 13 use half-range alpha. The shared
                        // effect pass already doubles it before blending.
                        color.a *= 4*t*(1-t);
                        block.SetColor(Tint,color);
                        block.SetVector(Frame,layer.Frame(age,t,i+j+cycle*2+sample));
                        block.SetMatrix(Matrix,vp*Matrix4x4.TRS(center,basis,size));
                        cmd.DrawMesh(quad, Matrix4x4.identity, material, 0, layer.Blend==1 ? 8 : 2, block);
                    }
                }
            }
        }
    }
}
