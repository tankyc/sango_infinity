using System.Collections;
using System.Collections.Generic;
using Sango.Core;
using Sango.Render;
using UnityEngine;
using UnityEngine.UI;
using static Sango.Render.MapGrid;

namespace Sango.Tools
{
    public sealed partial class GridBrush
    {
        BrushType overlay = BrushType.Unknown;
        int columns;
        Texture2D mask;
        Texture atlas;
        bool ownsAtlas;
        bool spaceHeld;

        // 标记层仍然以区域图为底。回放其他类型的命令不能直接写入当前图层。
        public override void OnBrushTypeChange()
        {
            BrushType next = brushType == BrushType.TerrainType ? BrushType.TerrainType : BrushType.Area;
            if (next != overlay || !mask)
            {
                ReleaseAtlas();
                overlay = next;
                columns = next == BrushType.TerrainType ? 8 : 32;
                string asset = next == BrushType.TerrainType ? "editor_terrain_type" : "editor_area_type";
                atlas = editor.map.CreateTexture("Editor/" + asset);
                if (!atlas || atlas == Texture2D.whiteTexture)
                {
                    atlas = null;
                    BeginAtlasGeneration(asset);
                }
                RebuildMask();
            }
            ShowOverlay();
        }

        void ShowOverlay()
        {
            spaceHeld = Input.GetKey(KeyCode.Space);
            Shader.SetGlobalTexture("_TerrainTypeTex", atlas);
            Shader.SetGlobalFloat("_TerrainTypeShowFlag", active && atlas && mask &&
                brushType != BrushType.Unknown && !spaceHeld ? 1 : 0);
        }

        internal static Color32 MaskColor(int index, int count)
        {
            if ((uint)index >= count * count) index = 0;
            int col = index % count, row = count - 1 - index / count;
            return new Color32((byte)((col * 255 + count / 2) / count),
                (byte)((row * 255 + count / 2) / count), 0, 255);
        }

        internal void RefreshGeneratedGrid()
        {
            if (!active) return;
            ClearLabels();
            RebuildMask();
        }

        void RebuildMask()
        {
            var grid = Grid;
            int width = grid.bounds.x, height = grid.bounds.y;
            if (width <= 0 || height <= 0) return;
            if (!mask || mask.width != width || mask.height != height)
            {
                if (mask) UnityEngine.Object.Destroy(mask);
                mask = new Texture2D(width, height, TextureFormat.RGBA32, false, true)
                {
                    filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp
                };
            }
            // 直接写入纹理的 CPU 副本，不创建 Color[]，也不逐格调用 SetPixel。
            var pixels = mask.GetPixelData<Color32>(0);
            for (int x = 0; x < width; ++x)
                for (int y = 0; y < height; ++y)
                {
                    var cell = grid.GetGridData(x, y);
                    pixels[x + (height - 1 - y) * width] = MaskColor(cell == null ? 0 : Read(overlay, cell), columns);
                }
            mask.Apply(false);
            Shader.SetGlobalTexture("_TerrainTypeMaskTex", mask);
            Shader.SetGlobalFloat("_terrainTypeMaskCol", columns);
            Shader.SetGlobalFloat("_terrainTypeMaskRow", columns);
        }

        void DrawInfo(int id, EditorWindow window)
        {
            if (!mask) return;
            var rect = GUILayoutUtility.GetRect(230, 230);
            GUI.DrawTexture(rect, mask, ScaleMode.ScaleToFit);
        }

        void ReleaseOverlay()
        {
            ClearLabels();
            while (spare.Count > 0)
            {
                Text label = spare.Pop();
                if (label) UnityEngine.Object.Destroy(label.gameObject);
            }
            if (prototype) UnityEngine.Object.Destroy(prototype.gameObject);
            prototype = null;
            overlay = BrushType.Unknown;
            Shader.SetGlobalTexture("_TerrainTypeMaskTex", null);
            if (mask) UnityEngine.Object.Destroy(mask);
            mask = null;
            ReleaseAtlas();
        }

        // 正常地图沿用资源包图集。只有缺失的目标图集才按需生成。
        GameObject rendererRoot;
        RenderTexture tile;
        Texture2D building;
        Coroutine generation;

        void BeginAtlasGeneration(string asset)
        {
            var prefab = Resources.Load<GameObject>(columns == 8 ? "TerrainLayer" : "TerrainArea");
            if (!prefab)
            {
                editor.autoSave.ShowSaveNotification("缺少地格信息图资源");
                return;
            }
            rendererRoot = UnityEngine.Object.Instantiate(prefab);
            generation = editor.StartCoroutine(GenerateAtlas(asset));
        }

        IEnumerator GenerateAtlas(string asset)
        {
            try
            {
                int side = columns == 8 ? 128 : 64;
                int count = columns == 8 ? 32 : 1024;
                var text = rendererRoot.GetComponentInChildren<Text>(true);
                var image = rendererRoot.GetComponentInChildren<RawImage>(true);
                var camera = rendererRoot.GetComponent<Camera>();
                var frame = new WaitForEndOfFrame();
                tile = RenderTexture.GetTemporary(side, side, 24, RenderTextureFormat.ARGB32);
                building = new Texture2D(columns * side, columns * side, TextureFormat.RGBA32, false);
                image.texture = Resources.Load<Texture>("layer_grid");
                text.color = Color.white;
                camera.targetTexture = tile;
                camera.enabled = true;
                for (int i = 0; i < count; ++i)
                {
                    if (columns == 8)
                    {
                        var type = GameData.Instance.ScenarioCommonData.TerrainTypes.Get(i);
                        text.text = $"{type?.Name}\n{i}";
                        image.color = type == null ? Color.white : (Color)type.color;
                    }
                    else
                    {
                        text.text = i.ToString();
                        image.color = Color.HSVToRGB(Mathf.Repeat(i * .618034f, 1), .68f, .88f);
                    }
                    yield return frame;
                    var previousTarget = RenderTexture.active;
                    try
                    {
                        RenderTexture.active = tile;
                        building.ReadPixels(new UnityEngine.Rect(0, 0, side, side),
                            i % columns * side, (columns - 1 - i / columns) * side, false);
                    }
                    finally { RenderTexture.active = previousTarget; }
                }
                if (!MapEditor.TouchMode)
                {
                    try
                    {
                        string file = $"{Path.ContentRootPath}/Assets/Map/{editor.map.WorkContent}/Editor/{asset}.png";
                        Sango.Directory.Create(file, false);
                        System.IO.File.WriteAllBytes(file, building.EncodeToPNG());
                    }
                    catch (System.Exception e) { Sango.Log.Warning("地格图集缓存写入失败  " + e.Message); }
                }
                building.Apply(false, true);
                atlas = building;
                building = null;
                ownsAtlas = true;
                ShowOverlay();
            }
            finally { EndGeneration(); }
        }

        void EndGeneration()
        {
            generation = null;
            if (rendererRoot)
            {
                rendererRoot.GetComponent<Camera>().targetTexture = null;
                UnityEngine.Object.Destroy(rendererRoot);
            }
            if (tile) RenderTexture.ReleaseTemporary(tile);
            if (building) UnityEngine.Object.Destroy(building);
            rendererRoot = null;
            tile = null;
            building = null;
        }

        void ReleaseAtlas()
        {
            if (generation != null)
            {
                editor.StopCoroutine(generation);
                EndGeneration();
            }
            Shader.SetGlobalTexture("_TerrainTypeTex", null);
            if (ownsAtlas && atlas) UnityEngine.Object.Destroy(atlas);
            atlas = null;
            ownsAtlas = false;
        }

        // 仅为视口内有标记的可通行格持有文字，静止时不遍历地图。
        const string Defence = "<color=#609aff>防</color>";
        const string Interior = "<color=#47ff77>内</color>";
        const string Thief = "<color=#ff5345>贼</color>";
        static readonly string[] Labels =
        {
            "", Defence, Interior, Defence + "\n" + Interior, Thief, Defence + "\n" + Thief,
            Interior + "\n" + Thief, Defence + "\n" + Interior + "\n" + Thief
        };
        readonly Dictionary<Vector2Int, Text> visible = new Dictionary<Vector2Int, Text>();
        readonly List<Vector2Int> leaving = new List<Vector2Int>();
        readonly Stack<Text> spare = new Stack<Text>();
        bool showLabels = true, missingLabelResource;
        RectInt viewport;
        Text prototype;

        Text RentLabel()
        {
            while (spare.Count > 0)
            {
                var label = spare.Pop();
                if (label) return label;
            }
            if (!prototype)
            {
                if (missingLabelResource) return null;
                var root = GameObject.Find("GridTextRoot");
                var prefab = Resources.Load<GameObject>("GridText");
                if (!root || !prefab)
                {
                    missingLabelResource = true;
                    return null;
                }
                prototype = UnityEngine.Object.Instantiate(prefab, root.transform, false).GetComponent<Text>();
                prototype.gameObject.SetActive(false);
                prototype.fontSize = 95;
                prototype.fontStyle = FontStyle.Bold;
                prototype.raycastTarget = false;
                var outline = prototype.gameObject.AddComponent<Outline>();
                outline.effectDistance = new Vector2(3, -3);
                outline.effectColor = Color.black;
            }
            return UnityEngine.Object.Instantiate(prototype, prototype.transform.parent, false);
        }

        void ReturnLabel(Vector2Int coord)
        {
            if (!visible.TryGetValue(coord, out Text label)) return;
            visible.Remove(coord);
            if (!label) return;
            label.gameObject.SetActive(false);
            if (spare.Count < 64) spare.Push(label);
            else UnityEngine.Object.Destroy(label.gameObject);
        }

        void ClearLabels()
        {
            leaving.Clear();
            foreach (var entry in visible) leaving.Add(entry.Key);
            foreach (var key in leaving) ReturnLabel(key);
            leaving.Clear();
            viewport = default;
            missingLabelResource = false;
        }

        void RefreshLabel(int x, int y, GridData cell)
        {
            var key = new Vector2Int(x, y);
            int code = (cell.HasGridState(GridState.Defence) ? 1 : 0) |
                       (cell.HasGridState(GridState.Interior) ? 2 : 0) |
                       (cell.HasGridState(GridState.Thief) ? 4 : 0);
            if (code == 0 || GameData.Instance.ScenarioCommonData.TerrainTypes.Get(cell.terrainType)?.moveable != true)
            {
                ReturnLabel(key);
                return;
            }
            if (!visible.TryGetValue(key, out var label) || !label)
            {
                label = RentLabel();
                if (!label) return;
                visible[key] = label;
                label.transform.localPosition = editor.map.CoordsToPosition(x, y) + Vector3.up * 2;
                label.gameObject.SetActive(true);
            }
            label.text = Labels[code];
        }

        public void UpdateText(Rect rect)
        {
            if (!active) return;
            // 指针悬停在工具面板时不会调用 BrushBase.Update，仍需处理空格松开。
            if (spaceHeld != Input.GetKey(KeyCode.Space)) ShowOverlay();
            if (!showLabels) return;
            var grid = Grid;
            // 相机视口的横向是世界 Z，纵向是世界 X。奇列错开半格，各留一行。
            var lo = grid.PositionToCoords(rect.yMin, rect.xMin);
            var hi = grid.PositionToCoords(rect.yMax, rect.xMax);
            int left = Mathf.Clamp(lo.x, 0, grid.bounds.x);
            int top = Mathf.Clamp(lo.y - 1, 0, grid.bounds.y);
            int right = Mathf.Clamp(hi.x + 1, left, grid.bounds.x);
            int bottom = Mathf.Clamp(hi.y + 2, top, grid.bounds.y);
            // At overview zoom thousands of individual Text objects overlap. Keep the
            // atlas visible and bring labels back when the grid is readable again.
            int limit = MapEditor.TouchMode ? 1024 : 4096;
            if ((long)(right - left) * (bottom - top) > limit)
            {
                if (viewport.width > 0) ClearLabels();
                return;
            }
            var next = new RectInt(left, top, right - left, bottom - top);
            if (next.Equals(viewport)) return;

            leaving.Clear();
            foreach (var entry in visible)
                if (!next.Contains(entry.Key)) leaving.Add(entry.Key);
            foreach (var key in leaving) ReturnLabel(key);

            for (int x = left; x < right; ++x)
            {
                bool overlap = x >= viewport.xMin && x < viewport.xMax;
                for (int y = top; y < bottom; ++y)
                {
                    if (overlap && y >= viewport.yMin && y < viewport.yMax)
                    {
                        y = viewport.yMax - 1;
                        continue;
                    }
                    var cell = grid.GetGridData(x, y);
                    if (cell != null && cell.terrainState != 0) RefreshLabel(x, y, cell);
                }
            }
            viewport = next;
        }
    }
}
