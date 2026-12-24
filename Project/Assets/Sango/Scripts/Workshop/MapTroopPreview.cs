using System;
using Sango.Core;
using Sango.Core.San11;
using Sango.Loader;
using Sango.Render;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sango.Workshop
{
    // Use the map's model resolver, including mod paths, direct templates and shared shells.
    // Keep the clone inactive. Sampling and submission belong only to the workshop camera.
    internal sealed class MapTroopPreview : IDisposable
    {
        readonly GameObject anchor;
        readonly LegacyTroopPreview legacy;
        readonly TroopFiles looseFiles;
        readonly SkinnedMeshRenderer skin;
        readonly Mesh baked;
        readonly Material material;
        internal readonly San11MapUnit Unit;

        internal MapTroopPreview(TroopType type, bool useCatalog)
        {
            string path = San11TroopLibrary.ResolveModel(type, useCatalog, out var template);
            if (!template)
            {
                var prefab = ObjectLoader.LoadObject<GameObject>(path);
                WorkshopData.Require(prefab, $"找不到兵模 · {type?.Name} · {path}");
                legacy = new LegacyTroopPreview(prefab, type.Id);
                return;
            }

            anchor = new GameObject("兵种预览 · " + type.Name) { hideFlags = HideFlags.HideAndDontSave };
            anchor.SetActive(false);
            try
            {
                Unit = UnityEngine.Object.Instantiate(template, anchor.transform, false);
                looseFiles = TroopFiles.Bind(Unit);
                Unit.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
                Unit.Terrain = false;
                Unit.SetStrength(1);
                Unit.SeedSoldiers(type.Id);
                if (!Unit.sheet)
                {
                    skin = Unit.GetComponent<SkinnedMeshRenderer>();
                    material = skin.sharedMaterial;
                    baked = new Mesh { name = "兵种预览 · " + type.Name };
                    baked.MarkDynamic();
                }
            }
            catch { Dispose(); throw; }
        }

        internal float Duration(int action)
        {
            if (legacy != null) return legacy.Duration(action);
            int slot = Unit.StageMotion(action);
            if (!Unit.sheet) return Mathf.Max(.01f, Unit.clips[Mathf.Max(0, slot)].length);
            if (slot <= 1) return Unit.sheet.cycle;
            float duration = 0;
            for (int i = 0; i < 6; i++)
            {
                var track = Unit.sheet.tracks[6 * slot + i];
                if (track.keys?.Length > 0) duration = Mathf.Max(duration, track.Duration);
            }
            return duration > 0 ? duration : Unit.sheet.cycle;
        }

        internal void Draw(Camera camera, int layer, Vector3 center, Quaternion heading,
            int action, float time, float progress, Color team)
        {
            if (legacy != null)
            {
                legacy.Draw(camera, layer, center, heading, action, time, progress);
                return;
            }
            anchor.transform.SetPositionAndRotation(center, heading);
            Unit.gameObject.layer = layer;
            Unit.team = Color.Lerp(Color.white, team, .26f);
            Unit.motion = Unit.StageMotion(action);
            Unit.progress = progress;
            Unit.Draw(camera, time);
            if (skin)
            {
                // Native ships and engines sample the skeleton in Draw. Submit the sampled mesh
                // explicitly so the cloned renderer cannot appear in the scene or other cameras.
                skin.BakeMesh(baked);
                Graphics.DrawMesh(baked, skin.transform.localToWorldMatrix, material, layer, camera, 0, null,
                    ShadowCastingMode.Off, false, null, LightProbeUsage.Off);
            }
        }

        public void Dispose()
        {
            legacy?.Dispose();
            looseFiles?.Dispose();
            San11Renderer.Free(baked);
            San11Renderer.Free(anchor);
        }
    }
}
