using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Sango.Core.San11
{
    // Each stage owns its camera, pass and target. Map, HUD and other stages
    // never receive this pass, even if their windows overlap during a transition.
    internal sealed class San11StageCamera : ScriptableRenderPass, System.IDisposable
    {
        public readonly Camera Lens;
        public readonly Light KeyLight;
        readonly CommandBuffer commands;
        readonly UniversalAdditionalCameraData data;
        bool submitted;

        public San11StageCamera(bool duel, RenderTexture target, CommandBuffer commands)
        {
            this.commands = commands;
            renderPassEvent = RenderPassEvent.BeforeRenderingTransparents;
            var rig = new GameObject(duel ? "San11 Duel Camera" : "San11 Debate Camera")
                { hideFlags = HideFlags.DontSave };
            try
            {
                Lens = rig.AddComponent<Camera>();
                Lens.enabled = false;
                Lens.orthographic = false;
                Lens.nearClipPlane = 25;
                Lens.farClipPlane = 52000;
                Lens.cullingMask = 0;
                Lens.useOcclusionCulling = false;
                Lens.allowMSAA = true;
                Lens.allowHDR = false;
                Lens.clearFlags = CameraClearFlags.SolidColor;
                Lens.backgroundColor = new Color(.19f,.2f,.21f,1);
                Lens.targetTexture = target;
                // This pass submits its own skinned meshes. Sample the light explicitly
                // in the stage shader, without illuminating the map or HUD layers.
                var lamp = new GameObject(duel ? "San11 Duel Light" : "San11 Debate Light")
                    { hideFlags = HideFlags.DontSave };
                lamp.transform.SetParent(rig.transform, false);
                KeyLight = lamp.AddComponent<Light>();
                KeyLight.type = LightType.Directional;
                KeyLight.shadows = LightShadows.None;
                KeyLight.cullingMask = 0;
                KeyLight.color = new Color(1f,.97f,.91f);
                KeyLight.intensity = 1.12f;
                lamp.transform.localRotation = Quaternion.LookRotation(new Vector3(.4f,-.75f,.58f));
                data = Lens.GetUniversalAdditionalCameraData();
                data.renderShadows = data.renderPostProcessing = false;
                data.requiresDepthTexture = data.requiresColorTexture = false;
                data.volumeLayerMask = 0;
                RenderPipelineManager.beginCameraRendering += Enqueue;
            }
            catch { San11Renderer.Free(rig); throw; }
        }

        void Enqueue(ScriptableRenderContext context, Camera current)
        {
            if (current == Lens) data.scriptableRenderer.EnqueuePass(this);
        }

        public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
        {
            if (renderingData.cameraData.camera != Lens) return;
            context.ExecuteCommandBuffer(commands);
            submitted = true;
        }

        public void Render()
        {
            submitted = false;
            Lens.Render();
            // Let the window fall back to 2D if a different pipeline skipped the URP pass.
            if (!submitted) throw new System.NotSupportedException(Lens.name + " render pass");
        }

        public void Dispose()
        {
            RenderPipelineManager.beginCameraRendering -= Enqueue;
            if (!Lens) return;
            if (KeyLight) KeyLight.enabled = false;
            Lens.targetTexture = null;
            San11Renderer.Free(Lens.gameObject);
        }
    }

    // 406360, 406880, 409B00, 46D910. Camera slots 0..41 and 42..116
    // occupy two different ranges in LINK. Roll and field of view are radians.
    internal sealed class San11Camera
    {
        readonly Motion[] tracks = new Motion[117];
        readonly bool duel;
        readonly int[] levels = new int[2];
        // 8B5118, 8B5158: actor side is added after indexing both platform levels.
        static readonly int[] round = { 85,87,91,95,89,99,101,105,93,103,109,111,97,107,113,115 };
        static readonly int[] play = { 43,45,49,53,47,57,59,63,51,61,67,69,55,65,71,73 };
        static readonly int[] finish = { 75,77,79,81,76,78,80,82 };
        static readonly int[] duelShots = { 0,11,1,2,4,5,7,8,10,13,35,36,16,18,17,16,18,29,30,31,32,33,34,35,35,36,36,37,12,38,38,35,36,39 };
        public readonly float[] Height = new float[2];
        public Vector3 Eye, Target;
        public float Fov, Roll;
        public int Slot { get; private set; } = -1;
        public float Time { get; private set; }
        public int IntroSide { get; private set; } = -1;
        public int WinnerSide { get; private set; } = -1;
        public void Challenge(int side)
        {
            // 505B50 -> 500310, camera commands 23 and 26.
            Cut(duelShots[side == 0 ? 23 : 26]);
            IntroSide = side;
        }

        public void Formation(int count, bool entering)
        {
            // 4FEC80 / 504FE0. Only the formation changes use these track pairs.
            int command = 3 + (count - 1) * 2;
            if (entering) Cut(duelShots[command]);
            else Cut(duelShots[command + 1], 1, 0);
        }
        internal const float ContactTime = 2.1f;
        internal const float ChargeEnd = ContactTime + .15f;
        internal const float ChargeDuration = 3;
        public int ChargeWinner { get; private set; } = -1;
        public bool Charging => duel && Slot == duelShots[27] && (ChargeWinner >= 0 || Time < ChargeEnd);
        public void Charge(int winner)
        {
            // A decisive pass holds this shot until Closing resolves the winner.
            if (winner < 0) Cut(duelShots[27], ChargeEnd, 0);
            else Cut(duelShots[27]);
            ChargeWinner = winner;
        }
        public bool Foreground => !duel || (Charging && (Eye-Target).sqrMagnitude < 2500*2500);
        public int Relation(int side) => levels[side].CompareTo(levels[1-side]);
        int next = -1;
        int focus = -1;
        int replacementSide = -1;
        float hold;
        bool dropping;
        internal float DropRemaining(int side) => Mathf.Abs(Height[side] + 200 * levels[side]) * (.3f/200);

        public San11Camera(San11Archive file, bool duel)
        {
            this.duel = duel;
            for (int i = duel ? 0 : 42; i < (duel ? 42 : 117); ++i)
                tracks[i] = new Motion(file.Read(i < 42 ? 791 + i : 716 + i - 42, "FCVD0022"), 1, true);
            Reset();
        }

        public void Reset()
        {
            focus = -1;
            if (duel) Cut(0);
            else
            {
                Slot = -1;
                Time = hold = 0;
                next = -1;
            }
        }

        public void Cut(int id, float seconds = 0, int after = -1)
        {
            Data.Check((uint)id < tracks.Length && tracks[id] != null, "camera slot");
            Slot = id;
            IntroSide = -1;
            WinnerSide = -1;
            ChargeWinner = -1;
            replacementSide = -1;
            focus = -1;
            Time = 0;
            hold = seconds;
            next = after;
        }

        // 504210 / 504360 -> 500660, camera command 0x19. Resume the riding shot.
        public void Replacement(int side, float seconds)
        {
            Cut(duelShots[0x19], seconds, duelShots[0]);
            replacementSide = side;
        }

        public void Level(int side, int hp)
        {
            int level = Mathf.Clamp((1000 - hp) / 250, 0, 3);
            if (levels[side] == level) return;
            levels[side] = level;
            // End the preceding shot now. A win queued during the descent must
            // still play when the wide shot finishes.
            if (!dropping) Reset();
            dropping = true;
        }

        public void Event(int side, Cue cue, float duration)
        {
            if (duel)
            {
                switch (cue)
                {
                    case Cue.Charge: Charge(-1); break;
                    // 504F00 dispatches the special action scripts 5018B0..502ED0.
                    case Cue.Special: Cut(duelShots[17], duration, 0); break;
                    case Cue.WeakPoint: Cut(duelShots[18], duration, 0); break;
                    case Cue.Peerless: Cut(duelShots[19], duration, 0); break;
                    case Cue.Spirit: case Cue.Guard: Cut(duelShots[20],duration,0); break;
                    case Cue.Hidden: Cut(duelShots[22],duration,0); break;
                    case Cue.Feint: Cut(duelShots[15],duration,0); break;
                    case Cue.Win:
                        Cut(duelShots[10 + side]);
                        WinnerSide = side;
                        break;
                    case Cue.Retreat: Cut(16); break;
                }
                return;
            }
            int key = levels[0] * 4 + levels[1];
            switch (cue)
            {
                case Cue.Speak: case Cue.Rage:
                    Reset();
                    focus = side;
                    hold = duration;
                    break;
                case Cue.Attack: Cut(play[key] + side, duration); break;
                case Cue.Topic: case Cue.StrongTopic: case Cue.Push: case Cue.Mercy:
                case Cue.Special: case Cue.Shout: case Cue.Ignore:
                case Cue.Compose: case Cue.Agitate: case Cue.Rethink:
                    Cut(round[key] + side, duration); break;
                case Cue.Ftk: Cut(83 + side, duration); break;
                case Cue.Win: Cut(finish[4 * side + levels[side]],1,-2-side); break;
                case Cue.Hit: case Cue.HeavyHit:
                    if (!dropping && Slot < 0) Cut(round[key] + 1 - side, duration);
                    break;
            }
        }

        public Matrix4x4 Sample(float dt, float aspect, Camera lensCamera, bool showCollapse = false)
        {
            if (!dropping && !showCollapse) Time += dt;
            if (hold > 0 && Time >= hold)
            {
                if (next <= -2)
                {
                    int speaker = -2-next;
                    Reset();
                    focus=speaker;
                }
                else if (next >= 0)
                {
                    float remainder = Time - hold;
                    Cut(next);
                    Time = remainder;
                }
                else Reset();
            }
            // 51C2C0 / 83AD54, 300 ms per level.
            for (int i = 0; i < 2; i++) Height[i] = Mathf.MoveTowards(Height[i], -200 * levels[i], dt * (200/.3f));
            if (dropping || showCollapse)
            {
                // Keep the 8B45B0 wide shot through the falling debris before
                // starting the queued winner close-up.
                Eye = new Vector3(0,-80,2700);
                Target = Vector3.zero;
                Fov = 40;
                Roll = 0;
                if (Height[0] == -200 * levels[0] && Height[1] == -200 * levels[1])
                    dropping = false;
            }
            else if (focus>=0)
            {
                // 518F40, 51AF60. Fixed rows 3..10 at 8B4570 via 8B50F8.
                int sign = focus==0 ? 1 : -1;
                Eye = new Vector3(80*sign,100+Height[focus],250);
                Target = new Vector3(-300*sign,150+Height[focus],-50);
                Fov=40;
                Roll=0;
            }
            else if (Slot < 0)
            {
                // 8B4590, pull back enough to show both hands at different heights.
                float y = (Height[0] + Height[1]) * .5f;
                Eye = new Vector3(0,25 + y,1250 + Mathf.Abs(Height[0] - Height[1]) * 1.35f);
                Target = new Vector3(0,96.523f + y,0);
                Roll = 0;
                Fov = 40;
            }
            else
            {
                var c = tracks[Slot];
                float t = Mathf.Min(Time * 60, c.Frames - 1);
                // LINK 828 stops advancing at frame 117. Reach that key at contact,
                // otherwise the dolly overtakes the horses before they meet.
                if (Charging) t = Mathf.Min(c.Frames - 1, Time * (117f / ContactTime));
                Eye = new Vector3(c.Value(0,t), c.Value(1,t), c.Value(2,t));
                Target = new Vector3(c.Value(3,t), c.Value(4,t), c.Value(5,t));
                Roll = c.Value(6,t) * Mathf.Rad2Deg;
                Fov = c.Value(7,t) * Mathf.Rad2Deg;
                if (WinnerSide >= 0)
                {
                    // Keep the victory shot below the top edge of the field's sky mesh.
                    Eye.y = Mathf.Max(300, Eye.y);
                    Target.y = Mathf.Min(185, Target.y);
                }
                if (replacementSide >= 0)
                {
                    // Frame the incoming lane from its outside edge. Both riders travel along -X.
                    if (replacementSide == 0)
                    {
                        Eye.z = -250 - Eye.z;
                        Target.z = -250 - Target.z;
                        Roll = -Roll;
                    }
                    Eye.y += 120;
                }
            }
            // Keep the horizontal framing of the replacement close-up on 4:3 tablets.
            float fov = Fov;
            if (replacementSide >= 0 && aspect < 16f / 9)
                fov = 2 * Mathf.Rad2Deg * Mathf.Atan(Mathf.Tan(Fov * Mathf.Deg2Rad * .5f) * (16f / 9) / aspect);
            var rotation = Quaternion.LookRotation(Target - Eye, Vector3.up) *
                Quaternion.AngleAxis(Roll, Vector3.forward);
            lensCamera.transform.SetPositionAndRotation(Eye, rotation);
            lensCamera.fieldOfView = fov;
            lensCamera.aspect = aspect;
            // Unity already flips camera-space Z. PK's screen X runs the other way.
            return GL.GetGPUProjectionMatrix(lensCamera.projectionMatrix, true) *
                Matrix4x4.Scale(new Vector3(-1,1,1)) * lensCamera.worldToCameraMatrix;
        }
    }
}
