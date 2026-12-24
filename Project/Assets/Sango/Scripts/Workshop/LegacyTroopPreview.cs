using System;
using System.Collections.Generic;
using Sango.Core.San11;
using Sango.Render.Model;
using UnityEngine;
using UnityEngine.Rendering;
using static Sango.Workshop.WorkshopData;

namespace Sango.Workshop
{
    // Keep the map shell inactive. Its normal lifecycle requires a map, a force, terrain
    // heights and Camera.main. Sampling the clone by hand also makes seeking reversible.
    internal sealed class LegacyTroopPreview : IDisposable
    {
        readonly GameObject anchor, shell;
        readonly Sango.Render.TroopFiles looseFiles;
        readonly AnimationClip idle, attack;
        AnimationClip lastClip;
        readonly Pose[] rest;
        readonly MaterialPropertyBlock block = new();
        readonly List<Part> parts = new();

        readonly TroopsRender soldiers;
        readonly Mesh quad;
        readonly Material[] sheets = new Material[2];
        readonly float[] rates = new float[2];
        readonly Matrix4x4[] matrices;
        readonly float[] phases, frames;
        static readonly int StartTime = Shader.PropertyToID("_StartTime");
        static readonly int Facing = Shader.PropertyToID("_VerticalIndex");

        readonly struct Pose
        {
            readonly Transform node;
            readonly Vector3 position, scale;
            readonly Quaternion rotation;

            internal Pose(Transform t)
            {
                node = t;
                position = t.localPosition;
                rotation = t.localRotation;
                scale = t.localScale;
            }

            internal void Restore()
            {
                node.localPosition = position;
                node.localRotation = rotation;
                node.localScale = scale;
            }
        }

        sealed class Part
        {
            internal Transform node;
            internal Mesh mesh;
            internal SkinnedMeshRenderer skin;
            internal Material[] materials;
        }

        internal LegacyTroopPreview(GameObject prefab, int type)
        {
            Require(prefab, "未找到地图兵模");
            anchor = new GameObject("地图兵模预览") { hideFlags = HideFlags.HideAndDontSave };
            anchor.SetActive(false);
            try
            {
                shell = UnityEngine.Object.Instantiate(prefab, anchor.transform, false);
                looseFiles = Sango.Render.TroopFiles.Transport(shell, type);
                shell.transform.localPosition = Vector3.zero;
                shell.transform.localRotation = Quaternion.identity;
                var model = shell.GetComponent<TroopModel>();
                Require(model, "该预制件缺少 TroopModel");
                var animation = model.animation ? model.animation : shell.GetComponent<Animation>();
                if (animation)
                {
                    attack = animation.GetClip("troop_atk_1");
                    if (animation.playAutomatically && animation.clip != attack) idle = animation.clip;
                }
                if (attack || idle)
                    rest = Array.ConvertAll(shell.GetComponentsInChildren<Transform>(true), t => new Pose(t));

                block.SetFloat("_FogClipDisabled", 1);
                block.SetFloat("_FlashFactor", 1);
                soldiers = model.troopsRender;
                if (!soldiers)
                {
                    // The map normally supplies terrain tint and sunlight to building_urp.
                    // Keep its base texture legible on the isolated, unlit stage.
                    block.SetFloat("_BaseColorIntensity", 0);
                    block.SetVector("_ShadowColor", new Vector4(.66f, .66f, .66f, 1));
                    GatherMeshes(model);
                    Require(parts.Count > 0, "地图兵模缺少可绘制的网格");
                    return;
                }

                // Full strength uses elementCount. The cavalry shell has 36 nodes in use
                // even though its serialized showCount is 60.
                int count = soldiers.elementCount;
                Require(count > 0 && count <= 1023 && soldiers.aniNode?.Length >= count, "兵模队列节点数量无效");
                Require(soldiers.aniMaterials?.Length >= sheets.Length, "兵模缺少行军或攻击材质");
                matrices = new Matrix4x4[count];
                phases = new float[count];
                frames = new float[count];
                var random = new System.Random(0);
                for (int i = 0; i < count; i++)
                {
                    Require(soldiers.aniNode[i], "兵模队列节点缺失");
                    phases[i] = (float)random.NextDouble() * .5f;
                }
                quad = TroopsRender.CreateSoldierQuad();
                quad.hideFlags = HideFlags.HideAndDontSave;
                for (int i = 0; i < sheets.Length; ++i)
                {
                    var source = soldiers.aniMaterials[i];
                    Require(source, "兵模动作材质缺失");
                    rates[i] = source.GetFloat("_Speed");
                    sheets[i] = new Material(source)
                    {
                        hideFlags = HideFlags.HideAndDontSave,
                        enableInstancing = SystemInfo.supportsInstancing
                    };
                    // troops.shader normally uses _Speed * _Time.y + _StartTime.
                    // Drive it entirely from the timeline, including when paused.
                    sheets[i].SetFloat("_Speed", 0);
                }
            }
            catch { Dispose(); throw; }
        }

        void GatherMeshes(TroopModel model)
        {
            if (model.flag) model.flag.gameObject.SetActive(false);
            foreach (var r in shell.GetComponentsInChildren<Renderer>(true))
            {
                if (!r.enabled || !(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;
                var node = r.transform;
                while (node != shell.transform && node.gameObject.activeSelf) node = node.parent;
                if (node != shell.transform) continue;
                var skin = r as SkinnedMeshRenderer;
                var mesh = skin ? skin.sharedMesh : r.GetComponent<MeshFilter>()?.sharedMesh;
                if (!mesh || mesh.subMeshCount == 0) continue;
                var materials = r.sharedMaterials;
                if (materials.Length == 0) continue;
                if (skin)
                {
                    mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave };
                    mesh.MarkDynamic();
                }
                parts.Add(new Part { node = r.transform, skin = skin, materials = materials, mesh = mesh });
            }
        }

        AnimationClip Clip(int action) => (action is 2 or 4) && attack ? attack : idle;

        internal float Duration(int action)
        {
            var clip = Clip(action);
            if (clip && clip.length > 0) return clip.length;
            int slot = action is 2 or 4 ? 1 : 0;
            if (soldiers && rates[slot] > 0)
            {
                float columns = sheets[slot].GetFloat("_HorizontalMax");
                if (columns > 0) return columns / rates[slot];
            }
            return 2;
        }

        internal void Draw(Camera camera, int layer, Vector3 center, Quaternion heading, int action, float time, float progress)
        {
            if (!camera || !anchor) return;
            anchor.transform.SetPositionAndRotation(center, heading);
            var clip = Clip(action);
            if (lastClip != clip)
            {
                if (lastClip) foreach (var pose in rest) pose.Restore();
                lastClip = clip;
            }
            if (clip && clip.length > 0)
            {
                float t = clip == attack ? Mathf.Clamp01(progress) * clip.length : time % clip.length;
                clip.SampleAnimation(shell, t);
            }

            if (soldiers)
            {
                DrawSoldiers(camera, layer, action is 2 or 4 ? 1 : 0, time);
                return;
            }
            foreach (var part in parts)
            {
                if (part.skin) part.skin.BakeMesh(part.mesh);
                int submeshes = part.mesh.subMeshCount;
                if (submeshes == 0) continue;
                var matrix = part.node.localToWorldMatrix;
                for (int i = 0; i < part.materials.Length; ++i)
                {
                    var material = part.materials[i];
                    if (material) Graphics.DrawMesh(part.mesh, matrix, material, layer, camera,
                        Mathf.Min(i, submeshes - 1), block, ShadowCastingMode.Off, false, null, LightProbeUsage.Off);
                }
            }
        }

        void DrawSoldiers(Camera camera, int layer, int slot, float time)
        {
            var t = soldiers.transform;
            var scale = t.lossyScale * (soldiers.totalScale * soldiers.meshScale);
            var material = sheets[slot];
            block.SetFloat(Facing, TroopsRender.FacingRow(t.forward, camera.transform.position - t.position));
            for (int i = 0; i < matrices.Length; ++i)
            {
                matrices[i].SetTRS(soldiers.aniNode[i].position, Quaternion.identity, scale);
                frames[i] = rates[slot] * time + phases[i];
            }
            if (material.enableInstancing)
            {
                block.SetFloatArray(StartTime, frames);
                Graphics.DrawMeshInstanced(quad, 0, material, matrices, matrices.Length, block,
                    ShadowCastingMode.Off, false, layer, camera, LightProbeUsage.Off);
            }
            else
            {
                for (int i = 0; i < matrices.Length; ++i)
                {
                    block.SetFloat(StartTime, frames[i]);
                    Graphics.DrawMesh(quad, matrices[i], material, layer, camera, 0, block,
                        ShadowCastingMode.Off, false, null, LightProbeUsage.Off);
                }
            }
        }

        public void Dispose()
        {
            foreach (var part in parts) if (part.skin) San11Renderer.Free(part.mesh);
            foreach (var material in sheets) San11Renderer.Free(material);
            looseFiles?.Dispose();
            San11Renderer.Free(quad);
            San11Renderer.Free(anchor);
        }
    }
}
