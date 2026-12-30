using System;
using Sango.Core;
using UnityEngine;

namespace Sango.Render
{
    // The catalog is loaded like any Content asset. No LINK reader runs on the map.
    public sealed class San11TroopLibrary : ScriptableObject
    {
        public const string Root = "Assets/Troops/";
        public const string Path = Root + "Catalog.asset";
        const string LegacyRoot = "Assets/San11Troops/";
        public const string Preference = "Sango.San11Troops";
        public static bool Enabled => PlayerPrefs.GetInt(Preference, 1) != 0;
#if UNITY_EDITOR
        // 编辑器同步解析兵模目录时会连带读入全部贴图和动画。
        // 分批预热贴图、动画和特效，仍由原加载器解析目录及回退包。
        internal static System.Collections.Generic.IEnumerable<string> EditorWarmupPaths()
        {
            const string folder = "Assets/Mods/Content/" + Root;
            if (!System.IO.File.Exists(folder + "Catalog.asset")) yield break;
            for (int i = 1; i <= 5; ++i)
            {
                string texture = folder + "Soldiers/Unit" + i + ".asset";
                if (System.IO.File.Exists(texture)) yield return texture;
            }

            foreach (string group in new[] { folder + "Ships", folder + "Siege" })
            {
                if (!UnityEditor.AssetDatabase.IsValidFolder(group)) continue;
                foreach (string id in UnityEditor.AssetDatabase.FindAssets("t:AnimationClip", new[] { group }))
                {
                    string path = UnityEditor.AssetDatabase.GUIDToAssetPath(id);
                    if (path.EndsWith(".anim", StringComparison.OrdinalIgnoreCase)) yield return path;
                }
            }

            // 单位预制体会反向载入目录。只预读目录直接引用的战斗特效。
            foreach (string path in UnityEditor.AssetDatabase.GetDependencies(folder + "Catalog.asset", false))
            {
                if (path.StartsWith(folder + "Effects/", StringComparison.Ordinal) &&
                    path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)) yield return path;
            }
        }
#endif

        public string archiveSha256;
        public int version;
        public Mesh quad;
        public San11MapUnit[] units;
        public San11TroopEffect[] effects;
        public Vector4[] regions;
        public Material alpha, additive;
        public Formation[] formations;
        public Move[] moves;

        [Serializable]
        public sealed class Formation
        {
            public string address;
            public Vector2[] positions;
        }

        [Serializable]
        public sealed class Move
        {
            public string name;
            public int skill, action, formation, motion, strike, projectile;
            public float advance;
            public bool water, building;
        }

        public Move Resolve(int skill, bool water, bool building)
        {
            if (moves == null) return null;
            foreach (var move in moves)
                if (move != null && move.skill == skill && move.water == water && (skill > 2 || move.building == building))
                    return move;
            return null;
        }

        public San11TroopEffect Effect(int id) =>
            effects != null && (uint)id < effects.Length ? effects[id] : null;

        public San11MapUnit Unit(int id) =>
            units != null && (uint)id < units.Length ? units[id] : null;

        // TroopTypes.model can point to a complete TroopModel or directly
        // to a San11MapUnit. Only the shell is pooled by MapObject.
        internal static string ResolveModel(TroopType type, bool enabled, out San11MapUnit template)
        {
            template = null;
            string path = type?.model;
            if (string.IsNullOrEmpty(path)) return path;
            // Old scenarios and local drafts may still refer to the former virtual directory.
            if (path.StartsWith(LegacyRoot, StringComparison.Ordinal)) path = Root + path.Substring(LegacyRoot.Length);
            if (path is "Assets/Model/Prefab/Troops6.prefab" or "Assets/Model/Prefab/Troops7.prefab")
                path = Root + "Transport/" + System.IO.Path.GetFileName(path);

            var prefab = Loader.ObjectLoader.LoadObject<GameObject>(path);
            if (prefab && prefab.TryGetComponent<San11MapUnit>(out var direct))
            {
                if (string.IsNullOrEmpty(direct.replaces) || direct.replaces == path)
                {
                    Debug.LogError($"兵模 {path} 缺少有效的 TroopModel 外壳路径 replaces");
                    return null;
                }
                if (enabled && direct.library && direct.library.version == 2 && direct.CanBind())
                    template = direct;
                return direct.replaces;
            }

            if (!enabled) return path;
            var bank = Loader.ObjectLoader.LoadObject<San11TroopLibrary>(Path);
            if (!bank || bank.version != 2 || bank.units == null) return path;

            // Ram and wooden beast share 2227.prefab. Prefer the exact type
            // in that case, then allow other types to reuse a configured shell.
            var match = bank.Unit(type.Id);
            if (!match || match.replaces != path)
            {
                match = null;
                foreach (var candidate in bank.units)
                    if (candidate && candidate.replaces == path) { match = candidate; break; }
            }
            if (match && match.CanBind()) template = match;
            return path;
        }
    }
}
