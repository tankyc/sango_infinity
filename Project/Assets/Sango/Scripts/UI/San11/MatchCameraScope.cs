using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Sango.Core.San11
{
    // The pooled window owns the pause, so a missing archive or a 3D -> 2D
    // fallback cannot re-enable the map halfway through a match.
    [DisallowMultipleComponent]
    internal sealed class MatchCameraScope : MonoBehaviour
    {
        static Camera world, uiBase;
        static int users;
        bool acquired;

        internal static void Open(GameObject window)
        {
            if (!Application.isPlaying) return;
            var scope = window.GetComponent<MatchCameraScope>();
            if (scope) scope.enabled = true;
            else window.AddComponent<MatchCameraScope>();
        }

        internal static void Close(GameObject window)
        {
            if (window.TryGetComponent<MatchCameraScope>(out var scope)) scope.enabled = false;
        }

        void OnEnable()
        {
            var map = Sango.Render.MapRender.Instance.mapCamera?.camera;
            Acquire(map ? map : Camera.main, App.Instance?.UICamera);
        }

        internal void Acquire(Camera source, Camera ui)
        {
            if (acquired) return;
            if (users == 0)
            {
                if (!source || !source.enabled || source == ui) return;
                // Game.unity stacks an Overlay camera on the world Base camera.
                // Keep the overlay's projection, render type and input camera intact.
                // Some map scripts also need Camera.main for coordinate conversions.
                bool overlay = ui && ui.TryGetComponent<UniversalAdditionalCameraData>(out var uiData)
                    && uiData.renderType == CameraRenderType.Overlay;
                bool main = source.CompareTag("MainCamera");
                if (overlay || main)
                {
                    var rig = new GameObject("Match UI Base") { hideFlags = HideFlags.DontSave };
                    rig.transform.SetParent(source.transform, false);
                    uiBase = rig.AddComponent<Camera>();
                    uiBase.CopyFrom(source);
                    uiBase.cullingMask = 0;
                    uiBase.clearFlags = CameraClearFlags.SolidColor;
                    uiBase.backgroundColor = Color.black;
                    uiBase.useOcclusionCulling = false;
                    uiBase.allowHDR = uiBase.allowMSAA = false;
                    var data = uiBase.GetUniversalAdditionalCameraData();
                    data.renderShadows = data.renderPostProcessing = false;
                    data.requiresColorTexture = data.requiresDepthTexture = false;
                    if (overlay) data.cameraStack.Add(ui);
                    if (main) rig.tag = "MainCamera";
                }
                world = source;
                world.enabled = false;
            }
            acquired = true;
            users++;
        }

        void OnDisable() => Release();
        void OnDestroy() => Release();

        internal void Release()
        {
            if (!acquired) return;
            acquired = false;
            if (--users != 0) return;
            if (uiBase)
            {
                uiBase.enabled = false;
                San11Renderer.Free(uiBase.gameObject);
            }
            if (world) world.enabled = true;
            uiBase = world = null;
        }
    }
}
