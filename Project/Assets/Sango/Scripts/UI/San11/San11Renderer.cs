using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UObject = UnityEngine.Object;

namespace Sango.Core.San11
{
    // Each window renders its 3D stage through a dedicated perspective camera.
    // HUD portraits and standalone actor previews use direct offscreen draws.
    internal sealed partial class San11Renderer : IDisposable
    {
        static readonly int Palette = Shader.PropertyToID("_Palette");
        static readonly int ModelToClip = Shader.PropertyToID("_ModelToClip");
        static readonly int LocalLight = Shader.PropertyToID("_LocalLight");
        static readonly int LightColor = Shader.PropertyToID("_StageLightColor");
        static readonly int Tint = Shader.PropertyToID("_Tint");
        static readonly int MainTex = Shader.PropertyToID("_MainTex");
        static readonly int Edge = Shader.PropertyToID("_OutlineWidth");
        static readonly int Sight = Shader.PropertyToID("_Sight");
        // 40D1F0 -> 404EC0 / 404EE0 scale 70 and 30 by .02 in model space.
        // 4056B2 / 405A94 select the smaller width for the face alone.
        const float BodyOutline = 1.4f, FaceOutline = .6f;
        const int OutlinePass = 6;
        internal bool OutlinesEnabled { get; set; } = true;

        // w=1 for a camera position, w=0 for the parallel rays in the preview.
        static Vector4 PerspectiveEye(Vector3 p) => new Vector4(p.x, p.y, p.z, 1);
        static readonly Vector4 OrthoEye = new Vector4(0, 0, -1, 0);

        internal static void Free(UObject obj)
        {
            if (!obj) return;
            if (Application.isPlaying) UObject.Destroy(obj);
            else UObject.DestroyImmediate(obj);
        }

        sealed class Piece : IDisposable
        {
            readonly Mesh mesh;
            readonly Texture2D texture;
            readonly List<int> bones;
            readonly List<Matrix4x4> local;

            public Piece(San11Part part)
            {
                bones = part.Bones;
                local = part.Local;
                try
                {
                    mesh = new Mesh { name = "WKMD" };
                    mesh.SetVertices(part.Positions);
                    mesh.SetNormals(part.Normals);
                    if (part.Colors != null) mesh.SetColors(part.Colors);
                    mesh.SetUVs(0, part.UV);
                    mesh.SetUVs(1, part.Indices);
                    mesh.SetUVs(2, part.Weights);
                    mesh.SetTriangles(part.Triangles, 0);
                    mesh.UploadMeshData(true);
                    texture = new Texture2D(part.Width, part.Height, TextureFormat.RGBA32, true)
                        { filterMode = FilterMode.Trilinear, anisoLevel = 4 };
                    texture.SetPixels32(part.Pixels);
                    texture.Apply(true, true);
                }
                catch { Dispose(); throw; }
            }

            public void Draw(San11Renderer r, Skeleton skeleton, Matrix4x4 clip, int pass = 0)
            {
                for (int i = 0; i < bones.Count; ++i)
                    r.palette[i] = bones[i] < 0 ? Matrix4x4.identity : skeleton.World[bones[i]] * local[i];
                r.properties.SetMatrixArray(Palette, r.palette);
                r.properties.SetMatrix(ModelToClip, clip);
                r.properties.SetTexture(MainTex, texture);
                r.commands.DrawMesh(mesh, Matrix4x4.identity, r.material, 0, pass, r.properties);
            }

            public void Dispose() { Free(mesh); Free(texture); }
        }

        // 4FF730 uses direction slots 6 and 7, both (-1,0,0). Only the
        // approach (5016A0, slots 2 and 3) starts on opposite headings.
        internal static Quaternion DuelRotation(int side, bool charging, Cue cue, float progress)
        {
            float toward = side == 0 ? 90 : -90;
            if (charging) return Quaternion.Euler(0,toward,0);
            bool leaving = cue == Cue.Retreat || (cue == Cue.Feint && progress < .5f);
            return Quaternion.Euler(0,leaving ? -toward : -90,0);
        }

        sealed partial class Player : IDisposable
        {
            readonly List<Piece> parts = new List<Piece>();
            readonly Piece horse;
            readonly Skeleton body, mount;
            readonly Motion[] clips;
            readonly Motion[] bank, horses;
            public readonly San11DuelMotion script;
            int attack;
            readonly Motion stand, run;
            readonly FaceMotion face;
            readonly int side, bodyParts, facePart;
            Cue cue;
            float duration, elapsed, clock;
            Joint[] fallStart;
            Matrix4x4 model;

            public Player(San11Actor actor, int side)
            {
                this.side = side;
                body = actor.Body;
                mount = actor.Horse;
                clips = actor.Clips;
                bank = actor.Bank;
                if (mount != null) script = new San11DuelMotion(bank, side);
                horses = actor.HorseClips;
                stand = actor.Stand;
                run = actor.Run;
                face = actor.Face;
                bodyParts = actor.BodyPartCount;
                facePart = actor.FacePart;
                try
                {
                    foreach (San11Part part in actor.Parts) parts.Add(new Piece(part));
                    if (actor.Mount != null) horse = new Piece(actor.Mount);
                }
                catch { Dispose(); throw; }
            }

            public float KnockdownDuration(Cue fall) => (clips[(int)fall].Frames - 1) / 60f;

            public void Play(Cue next, float seconds, float leadIn = 0)
            {
                // The closing shot must not put a fallen rider back into the saddle.
                if (mount != null && next == Cue.Lose && San11DuelMotion.IsKnockdown(cue)) return;
                bool falling = mount != null && San11DuelMotion.IsKnockdown(next);
                fallStart = falling && clock > 0 ? body.CapturePose() : null;
                cue = next;
                script?.Begin(next);
                if (next == Cue.Attack) attack = (attack + 1) % 3;
                duration = falling ? KnockdownDuration(next) : Mathf.Max(0.2f, seconds);
                elapsed = -leadIn;
            }

            public void Animate(San11Renderer r, float delta, float entryOffset, int rank = 0)
            {
                float previousClock = clock;
                clock += delta;
                float before = elapsed;
                elapsed += delta;
                // Closing may be delivered while the stone is still descending.
                // Start the reaction when the strike lands.
                if (r.platforms != null && (cue == Cue.Fall || cue == Cue.PushFall))
                    elapsed = r.platforms.ReactionTime;
                if (script != null && r.InScene && rank == 0 && cue != Cue.Idle)
                {
                    int id = script.Release(cue,before,elapsed,out float age);
                    if (id >= 0)
                    {
                        r.DuelEffect(side,id,age);
                        // 501B14 queues 34/35, then 2/3 on the defender with
                        // zero delay in both branches. Carry the same frame overrun.
                        if (cue == Cue.Special) r.DuelEffect(1-side,186,age);
                    }
                    if (cue == Cue.Peerless && script.FlurryTick(before, elapsed))
                        San11Sound.Play(146);
                }
                bool falling = mount != null && San11DuelMotion.IsKnockdown(cue);
                bool hold = cue == Cue.Lose || cue == Cue.Win || cue == Cue.Fall || cue == Cue.PushFall || falling;
                if (elapsed >= duration && !hold) cue = Cue.Idle;
                float t = duration > 0 ? Mathf.Clamp01(elapsed / duration) : 0;
                float blend = cue == Cue.Idle ? 0 :
                    script != null && cue == Cue.Special ? San11DuelMotion.DeadlyBlend(elapsed) :
                    Mathf.SmoothStep(0, 1, Mathf.Min(t, hold ? 1 : 1 - t) * 6);
                float wave = Mathf.Sin(Mathf.PI * t);
                float approach = 0;
                bool striking=cue>=Cue.StrikeA && cue<=Cue.StrikeE;
                switch (striking ? Cue.Attack : cue)
                {
                    case Cue.Attack: approach = wave * 65; break;
                    case Cue.Special: approach = wave * 88; break;
                    case Cue.Hit: approach = -wave * 22; break;
                    case Cue.Dodge: approach = -wave * 45; break;
                    case Cue.Enter: approach = -65 * (1 - t); break;
                }

                bool riding = mount != null;
                bool charge = riding && r.InScene && r.camera.Charging;
                float sign = side == 0 ? 1 : -1;
                // Leave room for both muzzles on the left in the orthographic fallback.
                float x = riding ? 34 - sign * 205 : sign * (approach * .38f - 122);
                bool introducing = riding && r.InScene && (r.camera.IntroSide >= 0 || r.camera.WinnerSide >= 0);
                var rotation = riding ? DuelRotation(side,charge || introducing,cue,t) :
                    Quaternion.Euler(0, sign * (r.InScene ? 90 : 133), 0);
                float phase = side / 3f;
                float frame = clock * 60;
                Motion action = clips[(int)cue];
                if (cue == Cue.Attack) action = bank[(riding ? 6 : 4) + attack];
                float actionTime=t;
                if (riding)
                {
                    // Play the paired commands within Infinity's allotted action time.
                    if (cue == Cue.StrikeE)
                    {
                        action=bank[t<.2f ? 45 : 10];
                        actionTime=t<.2f ? t*5 : (t-.2f)/.8f;
                    }
                    script.Sample(cue, t, ref action, ref actionTime);
                }
                // Side-specific mounted stance 50 (1713/1714) turns each rider
                // toward the opponent while both mounts run abreast.
                Motion idle = riding ? bank[50] : clips[0];
                if (!riding && r.InScene)
                {
                    int relation = r.camera.Relation(side);
                    idle = bank[DebateMotion.Select(Cue.Idle,relation,r.angry[side])];
                    if (cue != Cue.Attack) action = bank[DebateMotion.Select(cue,relation,r.angry[side])];
                }
                var pos = introducing ? Vector3.zero :
                    r.formSize > 0 ? r.RankPosition(side, rank) :
                    r.InScene ? r.Position(side) : new Vector3(x,0,0);
                if (r.InScene && riding)
                {
                    pos.x += entryOffset;
                    if (cue == Cue.Retreat) pos.x -= sign * 1200 * t;
                    if (cue == Cue.Feint) pos.x -= sign * 650 * wave;
                }
                Vector3 previousPos = model.GetColumn(3);
                model = Matrix4x4.TRS(pos,rotation,Vector3.one);
                // 505500: both riders use command 49 for the opening clash.
                bool clash = riding && cue == Cue.Charge && elapsed >= 1;
                if (clash)
                {
                    action = bank[49];
                    actionTime = Mathf.Clamp01((elapsed - 1) / (duration - 1));
                    blend = Mathf.Min(blend, (elapsed - 1) * 10);
                }
                if (charge)
                {
                    float f = r.camera.Time * 60;
                    float start = Mathf.Min(f,bank[3].Frames-1);
                    float hitTime = r.camera.Time - San11Camera.ContactTime;
                    if (hitTime >= 0 && r.camera.ChargeWinner == 1 - side)
                    {
                        // 505500: the losing rider takes command 35 at contact.
                        Motion hit = bank[35];
                        float contact = (San11Camera.ContactTime - 1) / (San11Camera.ChargeDuration - 1);
                        body.Sample(bank[49], contact * (bank[49].Frames - 1), hit,
                            Mathf.Clamp01(hitTime * 60 / (hit.Frames - 1)), Mathf.Clamp01(hitTime * 20), face);
                    }
                    else if (clash) body.Sample(bank[3],start,action,actionTime,blend,face);
                    else
                    {
                        Motion sprint=bank[2-side];
                        body.Sample(bank[3],start,sprint,
                            Mathf.Repeat(f-bank[3].Frames,sprint.Frames)/sprint.Frames,
                            Mathf.Clamp01((f-bank[3].Frames)/10),face);
                    }
                }
                else if (falling)
                {
                    // Preserve the outgoing pose through contact. Keep the short
                    // hit transition independent of the full FCVD travel time.
                    float mix = Mathf.SmoothStep(0,1,elapsed * 60 / 5);
                    body.Sample(idle,frame + phase * idle.Frames,action,t,mix,face,transitionFrom:fallStart);
                    if (mix >= 1) fallStart = null;
                }
                else body.Sample(idle, frame + phase * idle.Frames, action, actionTime, blend, face,
                    !riding && cue != Cue.Idle && cue != Cue.Hit && cue != Cue.Lose ? elapsed : 0);
                if (riding)
                {
                    if (charge)
                    {
                        float f = r.camera.Time * 60;
                        mount.Sample(horses[4],Mathf.Min(f,horses[4].Frames-1),run,
                            Mathf.Repeat(f-horses[4].Frames,run.Frames)/run.Frames,
                            Mathf.Clamp01((f-horses[4].Frames)/10),inPlace:true);
                        if (!r.stopped && !r.Dark && r.camera.Time <= San11Camera.ChargeEnd)
                            r.effects.Hooves(r.previousChargeFrame,f,horses[4].Frames,run.Frames,
                                pos,rotation,Vector3.left * (sign * ChargeSpeed / 60));
                    }
                    else
                    {
                        // Horse command 132 in 4FF730 loops independently of each strike.
                        Motion gait = introducing || r.stopped || cue == Cue.Win || cue == Cue.Lose ? stand : run;
                        float gaitFrame = frame + phase * gait.Frames;
                        mount.Sample(gait,gaitFrame);
                        if (gait == run && r.rideStep > 0 && !r.Dark)
                        {
                            // Track each rider's lane motion during replacement and formation.
                            float from = previousClock * 60 + phase * gait.Frames;
                            Vector3 rewind = Vector3.right * (RideSpeed / 60);
                            if (r.rideStep < delta) from = gaitFrame - r.rideStep * 60;
                            else if (previousClock > 0) rewind += (previousPos-pos) / (delta*60);
                            r.effects.Hooves(from,gaitFrame,0,run.Frames,pos,rotation,rewind);
                        }
                    }
                }

                r.properties.Clear();
                var shadow = r.InScene
                    ? Matrix4x4.TRS((Vector3)model.GetColumn(3) + Vector3.up,Quaternion.Euler(90,0,0),
                        riding ? new Vector3(165,56,1) : new Vector3(55,30,1))
                    : Matrix4x4.TRS(new Vector3(x, 1, 0), Quaternion.identity,
                        riding ? new Vector3(175, 17, 1) : new Vector3(55, 8, 1));
                r.properties.SetMatrix(ModelToClip, r.projection * shadow);
                r.commands.DrawMesh(r.shadow, Matrix4x4.identity, r.material, 0, 1, r.properties);
            }

            // The editor displays a single actor in place, with no opponent,
            // stage camera cuts, sound, or motion toward a second actor.
            public void Preview(San11Renderer r, Cue action, float seconds, float yaw)
            {
                model = Matrix4x4.Rotate(Quaternion.Euler(0, yaw, 0));
                var clip = mount == null ? bank[DebateMotion.Select(action, 0, false)] : clips[(int)action];
                float frame = seconds * 60;
                float phase = (frame % clip.Frames) / (clip.Frames - 1);
                body.Sample(clips[0], frame, clip, Mathf.Min(1, phase), 1, face,
                    action == Cue.Topic || action == Cue.Shout ? seconds : 0);
                mount?.Sample(action == Cue.StrikeA ? run : stand, frame);
                Draw(r);
                if (r.OutlinesEnabled) DrawOutline(r, OrthoEye);
            }

            public void Portrait(San11Renderer r, RenderTexture target)
            {
                body.Sample(null, 0, face: face);
                float height = body.World[13].m13 + 8;
                var clip = GL.GetGPUProjectionMatrix(Matrix4x4.Ortho(-22, 22, height - 26, height + 26, 1, 1000), true) *
                    Matrix4x4.TRS(new Vector3(0, 0, -500), Quaternion.identity, new Vector3(1, 1, -1)) *
                    Matrix4x4.Rotate(Quaternion.Euler(0, side == 0 ? 152 : -152, 0));
                r.commands.Clear();
                r.commands.SetRenderTarget(target);
                r.commands.ClearRenderTarget(true, true, new Color(0.12f, 0.105f, 0.09f));
                r.properties.Clear();
                r.properties.SetVector(LocalLight, new Vector4(0.25f, 0.5f, 0.8f, 0));
                r.properties.SetColor(LightColor, Color.white);
                r.properties.SetFloat("_Coverage",0);
                r.properties.SetVector(Tint, new Vector4(1.15f, 1.15f, 1.15f, 0));
                // Keep the weapon out of the close-up even when it crosses the face.
                for (int i = 0; i < bodyParts; i++) parts[i].Draw(r, body, clip);
                Graphics.ExecuteCommandBuffer(r.commands);
            }

            // 501330 / 5018B0 queue 42 at X=10000 after the fall. Only the
            // rider leaves the shot, while the empty horse keeps running.
            bool RiderHidden => mount != null && San11DuelMotion.IsKnockdown(cue) && elapsed >= duration;
            // 407370 -> 44A590, rider attached to the live horse joint 1.
            Matrix4x4 BodyModel => mount != null ? model * mount.World[1] : model;

            public void Draw(San11Renderer r, bool reserve = false)
            {
                r.properties.Clear();
                Vector3 light = model.transpose.MultiplyVector(r.lightDirection);
                r.properties.SetVector(LocalLight, light);
                r.properties.SetColor(LightColor, r.lightColor);
                Vector4 tint = new Vector4(1, 1, 1, 0);
                if (cue == Cue.Lose) tint *= 0.55f;
                if (cue == Cue.Hit) tint.w = 0.34f * Mathf.Clamp01(1 - elapsed / 0.16f);
                if (cue == Cue.Special) tint = new Vector4(1.4f, 1.16f, 0.86f, 0.02f);
                r.properties.SetVector(Tint, tint);
                horse?.Draw(r, mount, r.projection * model);
                if (RiderHidden) return;
                var parent = BodyModel;
                if (!reserve && mount != null && r.InScene)
                {
                    // 4FC650, effect table entry 25 -> 409920, joints 20/21.
                    bool swing = (cue>=Cue.StrikeA && cue<=Cue.StrikeE) || cue == Cue.Attack || cue == Cue.Ftk ||
                        (cue == Cue.Special && San11DuelMotion.DeadlyTrail(elapsed)) ||
                        (cue == Cue.Charge && elapsed >= San11Camera.ContactTime) ||
                        cue == Cue.WeakPoint || cue == Cue.Peerless;
                    r.effects.Weapon(side,parent*body.World[20+side],swing && !r.camera.Charging);
                }
                var clip = r.projection * parent;
                foreach (Piece part in parts) part.Draw(r, body, clip);
            }

            public void DrawOutline(San11Renderer r, Vector4 eye)
            {
                r.properties.Clear();
                if (horse != null)
                {
                    r.properties.SetVector(Sight, model.inverse * eye);
                    r.properties.SetFloat(Edge, BodyOutline);
                    horse.Draw(r, mount, r.projection * model, OutlinePass);
                }
                if (RiderHidden) return;
                var parent = BodyModel;
                r.properties.SetVector(Sight, parent.inverse * eye);
                var clip = r.projection * parent;
                for (int i = 0; i < parts.Count; i++)
                {
                    r.properties.SetFloat(Edge, i == facePart ? FaceOutline : BodyOutline);
                    parts[i].Draw(r, body, clip, OutlinePass);
                }
            }

            public void Dispose()
            {
                horse?.Dispose();
                foreach (Piece part in parts) part.Dispose();
            }
        }

        public readonly RenderTexture Target;
        readonly bool duel;
        readonly List<(Piece part, Skeleton pose, int id)> scenery = new List<(Piece,Skeleton,int)>();
        readonly int[] hp = {1000,1000};
        readonly bool[] angry = new bool[2];
        float rideStep, previousChargeFrame;
        const float ChargeDistance = 3150, ChargeSpeed = ChargeDistance / San11Camera.ContactTime;
        San11Camera camera;
        readonly San11StageCamera stageCamera;
        internal Camera StageCamera => stageCamera.Lens;
        internal Light StageLight => stageCamera.KeyLight;
        Vector3 lightDirection;
        Color lightColor;
        // FCVD 1716, roughly 12 units of ground travel per 60 Hz hoof-contact frame.
        internal const float RideSpeed = 12 * 60;
        internal float GroundOffset { get; private set; }
        internal float GroundSpan { get; private set; }
        bool stopped;
        San11Platforms platforms;
        San11Bursts effects;
        public bool InScene => camera != null;
        internal int CameraSlot => camera?.Slot ?? -1;
        internal bool HasDust => effects != null && effects.HasDust;
        internal bool HasEffect(int id) => effects != null && effects.HasEffect(id);
        readonly float[] entryTime = new float[2], entryDuration = new float[2];
        public bool Switching => entryTime[0] > 0 || entryTime[1] > 0 || returning;
        public float Aspect = 16f/9;
        readonly Material material;
        readonly Mesh shadow;
        readonly CommandBuffer commands;
        Matrix4x4 projection;
        readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();
        readonly Matrix4x4[] palette = new Matrix4x4[San11Part.PaletteSize];
        readonly Player[] players = new Player[2];

        public San11Renderer(bool duel, int width)
        {
            this.duel = duel;
            Shader shader = Resources.Load<Shader>("San11Performance");
            if (!shader || !shader.isSupported || !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGB32))
                throw new NotSupportedException("San11Performance");
            try
            {
                Target = new RenderTexture(Descriptor(width, width / 2))
                    { name = "San11 stage", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                material = new Material(shader);
                CreateTarget();
                commands = new CommandBuffer { name = "San11 stage" };
                stageCamera = new San11StageCamera(duel, Target, commands);
                shadow = new Mesh { name = "San11 shadow" };
                shadow.vertices = new[] { new Vector3(-1,-1), new Vector3(-1,1), new Vector3(1,1), new Vector3(1,-1) };
                shadow.triangles = new[] { 0, 1, 2, 0, 2, 3 };
                shadow.UploadMeshData(true);

                float span = duel ? 440 : 250;
                var ortho = Matrix4x4.Ortho(-span, span, -0.1f * span, 0.9f * span, 1, 2000);
                projection = GL.GetGPUProjectionMatrix(ortho, true) *
                    Matrix4x4.TRS(new Vector3(0, 0, -1000), Quaternion.identity, new Vector3(1, 1, -1));
            }
            catch { Dispose(); throw; }
        }

        static RenderTextureDescriptor Descriptor(int width, int height)
        {
            var descriptor = new RenderTextureDescriptor(width, height, RenderTextureFormat.ARGB32, 24)
            {
                msaaSamples = Application.isMobilePlatform ? 2 : 4,
                useMipMap = false, autoGenerateMips = false, bindMS = false
            };
            descriptor.msaaSamples = Mathf.Max(1, SystemInfo.GetRenderTextureSupportedMSAASampleCount(descriptor));
            return descriptor;
        }

        void CreateTarget()
        {
            if (!Target.Create())
            {
                Target.antiAliasing = 1;
                if (!Target.Create()) throw new NotSupportedException("San11 render target");
            }
            material.SetFloat("_Coverage", Target.antiAliasing > 1 ? 1 : 0);
        }

        internal void Resize(int width, int height)
        {
            Aspect = (float)width / height;
            if (Target.width == width && Target.height == height) return;
            // Keep the texture object bound to the RawImage across changes of resolution.
            StageCamera.targetTexture = null;
            Target.Release();
            Target.descriptor = Descriptor(width, height);
            CreateTarget();
            StageCamera.targetTexture = Target;
            // D3D12 can return an empty first frame when the same RT is rebound
            // at a new size. Submit the resize before recording the new draws.
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D12) GL.Flush();
        }

        public void Set(int side, San11Actor actor)
        {
            var next = actor == null ? null : new Player(actor, side);
            players[side]?.Dispose();
            players[side] = next;
            entryTime[side] = 0;
        }

        public void Replace(int side, San11Actor actor)
        {
            Set(side, actor);
            stopped = false;
            // 500660: rider command 31 followed by idle, horse command 132.
            float duration = actor.Clips[(int)Cue.Enter].Frames / 60f;
            entryTime[side] = entryDuration[side] = duration;
            players[side].Play(Cue.Enter, duration);
            camera?.Replacement(side, duration);
        }

        public void Opening() => camera?.Cut(42,3);

        public void Level(int side, int value, bool anger = false)
        {
            int previous = Mathf.Clamp((1000-hp[side])/250,0,3);
            angry[side] = anger;
            hp[side] = value;
            camera?.Level(side,value);
            int level = Mathf.Clamp((1000-value)/250,0,3);
            if (!duel && InScene && previous != level)
            {
                San11Sound.Play(162); // 51AC1B: platform height changed, slot 10
                platforms.Move(side,level);
            }
        }

        Vector3 Position(int side)
        {
            float sign = side == 0 ? 1 : -1;
            if (!duel)
            {
                float x = Mathf.Lerp(300,400, -camera.Height[side]/600);
                return new Vector3(-sign*x,camera.Height[side]-platforms.FallDistance(side),0);
            }
            if (camera.Charging)
            {
                // Keep both riders in frame while the duel resolves a decisive pass.
                float progress = Mathf.Min(camera.Time, San11Camera.ChargeEnd)/San11Camera.ContactTime;
                return new Vector3(sign * ChargeDistance * (progress-1),0,side == 0 ? -210 : 0);
            }
            return new Vector3(0,0,side == 0 ? -250 : 0);
        }

        public float SpecialDuration(int side, Cue cue) => players[side]?.script?.Duration(cue) ?? 1.4f;
        internal float KnockdownDuration(int side, Cue cue) => players[side]?.KnockdownDuration(cue) ?? .47f;
        public void Pose(int side, Cue cue, float duration) => players[side]?.Play(cue,duration);

        public void Charge(int winner)
        {
            stopped = false;
            effects?.ClearDust();
            for (int side = 0; side < 2; side++) Pose(side, Cue.Charge, San11Camera.ChargeDuration);
            camera?.Charge(winner);
        }

        public void Play(int side, Cue cue, float duration, float leadIn = 0)
        {
            players[side]?.Play(cue,duration,leadIn);
            if (duel)
            {
                if (cue == Cue.Win || cue == Cue.Lose || cue == Cue.Draw) stopped = true;
                if (cue == Cue.Charge || cue == Cue.Enter) stopped = false;
            }
            if (!InScene) return;
            if (duel) SpecialAction(cue);
            if (duel && (cue == Cue.Charge || cue == Cue.Win)) effects.ClearDust();
            camera.Event(side,cue,duration);
            var pos = Position(side);
            if (!duel)
            {
                // 83AB70 and 518B00. Use local offsets at the affected platform.
                void Emit(int key,float y,float z=40) => effects.Spawn(key,pos+new Vector3(0,y,z));
                switch (cue)
                {
                    case Cue.Hit: Emit(218,130); break;
                    case Cue.HeavyHit: Emit(219,130); break;
                    case Cue.Shout: Emit(223,110); break;
                    case Cue.Draw: Emit(222,110); break;
                    case Cue.Counter: Emit(233,110); break;
                    case Cue.Dismissed: Emit(230,110); break;
                    case Cue.Compose: case Cue.Agitate: Emit(224,110); break;
                    case Cue.Provoked: Emit(231,110); break;
                    case Cue.Rage: Emit(227,50,0); Emit(228,50); Emit(229,0); break;
                    case Cue.Ftk:
                        platforms.BreakLedge(1-side); // 519150 -> 51C5D0
                        effects.Spawn(238,Position(1-side));
                        break;
                    case Cue.Fall: case Cue.PushFall:
                        platforms.Fall(side,cue==Cue.PushFall);
                        break;
                }
                return;
            }
            int id = cue switch
            {
                Cue.Hit or Cue.Knockdown => 185,
                Cue.HeavyHit or Cue.HiddenHit or Cue.FeintHit or Cue.HeavyKnockdown or Cue.HiddenKnockdown => 186,
                Cue.Block or Cue.HighBlock => 191,
                Cue.Special or Cue.Peerless => 195,
                Cue.Spirit or Cue.Guard or Cue.WeakPoint => 196, Cue.Feint => 201,
                Cue.Lose => 216,
                _ => -1
            };
            if (id >= 0) DuelEffect(side,id,-leadIn);
        }

        void DuelEffect(int side, int id, float age)
        {
            // 8386E8, 8387E0, 838B40 and 4FC650. Actor-local offsets and yaw.
            float sign = side==0 ? 1 : -1;
            var offset = id switch {
                185 or 186 => new Vector3(30*sign,240,60),
                191 => new Vector3(200*sign,240,60),
                193 => new Vector3(0,210,80), 194 => new Vector3(-80*sign,240,60),
                195 => new Vector3(0,240,60),
                196 => new Vector3(0,200,80), 213 => new Vector3(0,150,0),
                215 => new Vector3(0,170,60),
                202 or 203 => new Vector3(200*sign,250,60),
                _ => Vector3.zero
            };
            float yaw = id switch { 193 or 194 => 90*sign, 202 or 203 => -90*sign, _ => 0 };
            var heading = DuelRotation(side,camera.Charging,Cue.Idle,0);
            var origin = id == 216 ? Vector3.zero : Position(side) + heading * offset;
            if (id == 215) effects.SpecialAura(side,origin,heading,age);
            else effects.Spawn(id,origin,heading * Quaternion.Euler(0,yaw,0),age,side);
        }

        public void Portrait(int side, RenderTexture target) => players[side].Portrait(this, target);

        internal void DrawPreview(Cue action, float seconds, float yaw, float zoom)
        {
            if (!Target.IsCreated()) CreateTarget();
            // The rider is attached to the saddle above the horse's origin.
            // Zoom moves the center toward the face to keep headwear visible.
            float half = (duel ? 236 : 128) / zoom;
            float width = half * Target.width / Target.height;
            float center = (duel ? 158 : 103) + (duel ? 105 : 77) * Mathf.Clamp01(zoom - 1);
            projection = GL.GetGPUProjectionMatrix(
                Matrix4x4.Ortho(-width, width, center - half, center + half, 1, 2000), true) *
                Matrix4x4.TRS(new Vector3(0, 0, -1000), Quaternion.identity, new Vector3(1, 1, -1));
            UpdateLight();
            commands.Clear();
            commands.SetRenderTarget(Target);
            commands.ClearRenderTarget(true, true, Color.clear);
            players[0]?.Preview(this, action, seconds, yaw);
            Graphics.ExecuteCommandBuffer(commands);
        }

        public void Install(San11Scenery scene)
        {
            try
            {
                foreach (var layer in scene.Layers) scenery.Add((new Piece(layer.part),layer.pose,layer.id));
                GroundSpan = scene.GroundSpan;
                effects = new San11Bursts(scene.Effects,material,scene.HoofEffect);
                camera = scene.Camera;
                if (!duel)
                {
                    platforms = new San11Platforms(scene.Platforms);
                    for (int i=0; i<2; i++)
                    {
                        camera.Level(i,hp[i]);
                        if (camera.DropRemaining(i)>0) platforms.Move(i,Mathf.Clamp((1000-hp[i])/250,0,3));
                    }
                }
            }
            catch
            {
                foreach (var layer in scenery) layer.part.Dispose();
                scenery.Clear();
                effects?.Dispose();
                camera = null;
                throw;
            }
        }

        void UpdateLight()
        {
            Light key = StageLight;
            lightDirection = key ? -key.transform.forward : Vector3.up;
            lightColor = key && key.isActiveAndEnabled ? key.color * key.intensity : Color.black;
        }

        void DrawScene(float delta)
        {
            if (formSize > 0)
            {
                formTime += delta;
                if (returning && formTime >= 2) ClearRanks();
            }
            bool approaching = camera.Charging;
            previousChargeFrame = camera.Time * 60;
            bool beforeContact = approaching && camera.Time < San11Camera.ContactTime;
            float settledTime = duel ? 0 : delta - Mathf.Max(camera.DropRemaining(0),camera.DropRemaining(1));
            projection = camera.Sample(delta,Aspect,StageCamera,platforms?.Framing == true);
            // Charge uses world-space motion. The tracking shot moves the ground
            // instead. Use unwrapped travel so particles never jump at a tile seam.
            rideStep = duel && !stopped && !camera.Charging && camera.IntroSide < 0
                ? (approaching ? camera.Time : delta) : 0;
            float travel = RideSpeed * rideStep;
            if (approaching && !camera.Charging) effects.ClearDust();
            effects.Advance(delta,travel);
            if (duel) AdvanceSpecial(delta);
            platforms?.Advance(delta,settledTime,camera,effects,angry[0] || angry[1]);
            // 505500: slot 38 (8386E8 -> 204), then 150 ms before the next shot.
            if (beforeContact)
            {
                float time = camera.Charging ? camera.Time : San11Camera.ChargeEnd + camera.Time;
                if (time >= San11Camera.ContactTime)
                    effects.Spawn(204, new Vector3(0,200,0), Quaternion.identity, time-San11Camera.ContactTime);
            }
            UpdateLight();
            if (travel > 0)
            {
                GroundOffset += travel;
                if (GroundOffset >= GroundSpan * .5f)
                    GroundOffset -= GroundSpan * Mathf.Floor(GroundOffset / GroundSpan + .5f);
            }
            properties.Clear();
            properties.SetVector(LocalLight, lightDirection);
            properties.SetColor(LightColor, lightColor * .33f);
            properties.SetVector(Tint, new Vector4(1,1,1,0));
            if (duel)
            {
                if (darkTime > 0)
                {
                    darkTime = Mathf.Max(0, darkTime - delta);
                    if (darkTime == 0 && !selectingSpecial) effects.EndSpecialMenu(true);
                }
                StageCamera.backgroundColor = Dark ? Color.black : new Color(.19f,.2f,.21f,1);
                if (Dark) return;
            }
            int last = -1;
            foreach (var layer in scenery)
            {
                int id = layer.id;
                if ((id == 1746 || id == 1762) && !camera.Foreground) continue;
                if (id == 1734 || id == 1736)
                {
                    int side = id == 1734 ? 0 : 1;
                    if (last != id) platforms.Sample(side,layer.pose);
                    last = id;
                    layer.part.Draw(this,layer.pose,projection * Matrix4x4.Translate(San11Platforms.Origin(side,camera.Height[side])));
                    continue;
                }
                if (San11Scenery.Repeats(id))
                {
                    for (int tile = -1; tile <= 1; ++tile)
                    {
                        var shift = Vector3.right * (GroundOffset + tile * GroundSpan);
                        layer.part.Draw(this, layer.pose, projection * Matrix4x4.Translate(shift));
                    }
                }
                else layer.part.Draw(this,layer.pose,projection);
            }
        }

        public void Draw(float delta)
        {
            if (!Target.IsCreated()) CreateTarget();
            commands.Clear();
            // Transform the camera-local key into PK world space after sampling the lens.
            if (InScene) DrawScene(delta);
            else
            {
                UpdateLight();
                commands.SetRenderTarget(Target);
                commands.ClearRenderTarget(true, true, Color.clear);
            }
            int solo = camera?.IntroSide ?? -1;
            if (solo < 0) solo = camera?.WinnerSide ?? -1;
            for (int side = 0; side < players.Length; side++)
            {
                if (solo >= 0 && solo != side) continue;
                float offset = 0;
                if (entryTime[side] > 0)
                {
                    entryTime[side] = Mathf.Max(0, entryTime[side] - delta);
                    // Both mounts head towards -X. Ease the new rider into its lane.
                    float remaining = entryTime[side] / entryDuration[side];
                    offset = 400 * remaining * remaining;
                }
                players[side]?.Animate(this, delta, offset);
                for (int rank = 1; rank < formSize; rank++)
                    reserves[side,rank]?.Animate(this, delta, 0, rank);
            }
            // Finish all opaque depth first, including the replacement lineup.
            // Outlines then respect other actors and stay underneath particles.
            DrawActors(solo, false);
            if (OutlinesEnabled) DrawActors(solo, true);
            effects?.Draw(commands,projection,camera,delta);
            if (InScene) stageCamera.Render();
            else Graphics.ExecuteCommandBuffer(commands);
        }

        void DrawActors(int solo, bool outline)
        {
            var eye = InScene ? PerspectiveEye(camera.Eye) : OrthoEye;
            int ranks = Mathf.Max(1, formSize);
            for (int side = 0; side < players.Length; side++)
            {
                if (solo >= 0 && solo != side) continue;
                for (int rank = 0; rank < ranks; rank++)
                {
                    var actor = rank == 0 ? players[side] : reserves[side, rank];
                    if (outline) actor?.DrawOutline(this, eye);
                    else actor?.Draw(this, rank != 0);
                }
            }
        }

        public void Dispose()
        {
            DisposeAudience();
            ClearRanks();
            stageCamera?.Dispose();
            commands?.Release();
            foreach (Player player in players) player?.Dispose();
            Free(shadow);
            Free(material);
            if (Target) Target.Release();
            Free(Target);
            effects?.Dispose();
            foreach (var layer in scenery) layer.part.Dispose();
        }
    }
}
