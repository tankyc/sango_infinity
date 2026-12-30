using UnityEngine;

namespace Sango.Core.San11
{
    internal sealed partial class San11Renderer
    {
        // 673EF8 and 673F36 share the projection, but not the camera transform.
        internal static readonly Vector3 AudienceEye = new Vector3(445.466f, 191.94f, -43.146f);
        internal static readonly Vector3 AudienceTarget = new Vector3(-302.83f, -67.187f, -1553.5f);
        internal static readonly Vector3 CouncilEye = new Vector3(413.442f, 318.986f, -53.896f);
        internal static readonly Vector3 CouncilTarget = new Vector3(-260.73f, -98.859f, -1563.5f);
        const float AudienceFov = .69813174f * Mathf.Rad2Deg;
        static readonly int Paint = Shader.PropertyToID("_AudiencePaint");

        // 85ECA0. Pose indices identify locations, not animation registration order.
        static readonly Vector3[] audiencePositions =
        {
            new Vector3(0, 45, -1750), new Vector3(-100, 0, -1500), new Vector3(0, 0, -700),
            new Vector3(200, 0, -1200), new Vector3(-200, 0, -1200),
            new Vector3(200, 0, -950), new Vector3(-200, 0, -950),
            new Vector3(200, 0, -700), new Vector3(-200, 0, -700)
        };
        static readonly float[] audienceYaw = { 0, 20, 180, -90, 90, -90, 90, -90, 90 };
        Vector3 audienceEye, audienceTarget;
        Player[] audience;
        Texture2D footShadow, paint;
        internal static int Registration(int slot) => slot switch { 0 => 0, 1 => 2, 2 => 1, _ => slot - 2 };

        internal void SetAudienceCamera(Vector3 eye, Vector3 target, float fovDegrees)
        {
            audienceEye = eye;
            audienceTarget = target;
            StageCamera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(target - eye, Vector3.up));
            StageCamera.fieldOfView = fovDegrees;
            StageCamera.aspect = (float)Target.width / Target.height;
            StageCamera.nearClipPlane = 128;
            StageCamera.farClipPlane = 10000;
            // 4156CC -> 442E50 normalizes and negates the first light direction.
            StageLight.transform.rotation = Quaternion.LookRotation(new Vector3(1, -1, -1));
            StageLight.color = Color.white;
            StageLight.intensity = 1;
        }

        internal void SetAudience(int slot, San11Actor actor, int registration = -1)
        {
            if (audience == null)
            {
                audience = new Player[audiencePositions.Length];
                if (audienceEye == audienceTarget) SetAudienceCamera(AudienceEye, AudienceTarget, AudienceFov);
            }
            var previous = audience[slot];
            audience[slot] = actor == null ? null : new Player(actor, slot)
                { RegistrationOrder = registration < 0 ? Registration(slot) : registration };
            SetAudiencePose(slot, audiencePositions[slot], audienceYaw[slot]);
            previous?.Dispose();
        }

        internal void SetAudiencePose(int slot, Vector3 position, float yawDegrees) =>
            audience[slot]?.Place(position, yawDegrees);

        // 40A17A starts each idle at its own offset in a nine-actor controller.
        // The caller resets age on every change including return to idle.
        internal static float AudienceFrame(int command, float age, int frames, int order)
        {
            float time = age * 60f;
            if (command != 51) return Mathf.Min(time, frames - 1);
            return (time + order * frames / 9f) % frames;
        }

        sealed partial class Player
        {
            public int RegistrationOrder;

            public void Place(Vector3 position, float yawDegrees) =>
                model = Matrix4x4.TRS(position, Quaternion.Euler(0, yawDegrees, 0), Vector3.one);

            public void AnimateAudience(int command, float age)
            {
                // 673E07 and 409E54 switch with unit weight. The neutral TOD2
                // pose is independent of who is speaking in the 2D dialogue.
                var clip = bank[command - 51];
                body.Sample(clip, AudienceFrame(command, age, clip.Frames, RegistrationOrder), face: face);
            }

            public void DrawFootShadow(San11Renderer r)
            {
                // 40B702..40B79A. U and V follow local X and Z, respectively.
                var plane = model * Matrix4x4.TRS(Vector3.up * 3, Quaternion.Euler(90, 0, 0),
                    new Vector3(75, 75, 1));
                r.properties.Clear();
                r.properties.SetMatrix(ModelToClip, r.projection * plane);
                r.properties.SetTexture(MainTex, r.footShadow);
                r.commands.DrawMesh(r.shadow, Matrix4x4.identity, r.material, 0, 4, r.properties);
            }

            public void DrawAudienceBody(San11Renderer r)
            {
                r.properties.Clear();
                r.properties.SetVector(LocalLight, model.transpose.MultiplyVector(r.lightDirection));
                r.properties.SetTexture(Paint, r.paint ? r.paint : Texture2D.whiteTexture);
                var clip = r.projection * model;
                foreach (Piece part in parts) part.Draw(r, body, clip, 5);
            }
        }

        internal void AudiencePortrait(int slot, RenderTexture target) => audience[slot].Portrait(this, target);

        internal void DrawAudience(float delta, int speaker, int[] commands, float[] ages, float blackout = 0f)
        {
            if (!Target.IsCreated()) CreateTarget();
            StageCamera.aspect = (float)Target.width / Target.height;
            var lens = Matrix4x4.Perspective(StageCamera.fieldOfView, StageCamera.aspect, 128, 10000);
            projection = GL.GetGPUProjectionMatrix(lens, true) * Matrix4x4.Scale(new Vector3(-1, 1, -1))
                * StageCamera.transform.worldToLocalMatrix;
            UpdateLight();
            this.commands.Clear();
            this.commands.SetRenderTarget(Target);
            this.commands.ClearRenderTarget(true, true, Color.clear);
            if (audience != null)
            {
                for (int i = 0; i < audience.Length; i++)
                    audience[i]?.AnimateAudience(commands[i], ages[i]);
                foreach (var player in audience) player?.DrawAudienceBody(this);
                if (OutlinesEnabled)
                {
                    var eye = PerspectiveEye(audienceEye);
                    foreach (var player in audience) player?.DrawOutline(this, eye);
                }
                // 40BB20 draws the actors before the depth-tested foot planes at 40BCDF.
                if (footShadow) foreach (var player in audience) player?.DrawFootShadow(this);
            }
            // 6743CA -> 674408 -> 67441A. Keep the torches above the blackout.
            if (blackout > 0)
            {
                properties.Clear();
                properties.SetVector(Tint, new Vector4(0, 0, 0, Mathf.Clamp01(blackout)));
                this.commands.DrawMesh(shadow, Matrix4x4.identity, material, 0, 7, properties);
            }
            DrawAudienceFire(delta);
            Graphics.ExecuteCommandBuffer(this.commands);
        }

        void DisposeAudience()
        {
            DisposeAudienceFire();
            if (audience == null) return;
            foreach (var player in audience) player?.Dispose();
            audience = null;
        }
    }
}
