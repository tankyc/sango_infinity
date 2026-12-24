using System;
using System.Collections.Generic;
using Sango.MapGen;
using UnityEngine;
using IO = System.IO;

namespace Sango.Tools
{
    public sealed class MapEditorWindows
    {
        internal enum Dialog { None, New, Open, FromScenario, Link, Save, Export, Settings, Generate, Light, Fog, Correction }
        static readonly string[] Titles = { "", "新建地图", "打开地图", "从剧本打开地图", "载入剧本", "地图另存为",
            "放大两倍导出", "编辑器设置", "程序化生成", "四季灯光", "四季雾效", "确认地图纠错" };
        static readonly string[] Seasons = { "秋", "春", "夏", "冬" };
        readonly MapEditor editor;
        readonly List<(string path, string label, bool backup)> files = new();
        readonly List<int> matches = new();
        readonly Dictionary<string, string> numericText = new();
        string query = "";
        bool backupsOnly;
        Dialog dialog;
        StudioForm form;
        string width = "1024", height = "1024", key = "", name, warning;
        Action confirmed;
        int page;
        bool backupEnabled;
        int backupMinutes, backupLimit;
        float moveSpeed, viewDistance;
        readonly MapGenConfig mapGenConfig = new();
        readonly RiverGenConfig mapGenRiverConfig = new();
        readonly CityGenConfig mapGenCityConfig = new();
        readonly RoadGenConfig mapGenRoadConfig = new();
        bool mapGenWithRiver = true, mapGenWithCity = true, mapGenWithRoad = true;
        string mapGenResultText = "尚未生成";

        public MapEditorWindows(MapEditor editor) => this.editor = editor;
        public bool IsModalOpen => dialog != Dialog.None;
        public void CloseAll()
        {
            dialog = Dialog.None;
            files.Clear();
            matches.Clear();
            query = "";
            backupsOnly = false;
            numericText.Clear();
            confirmed = null;
            warning = null;
            form?.Reset();
            page = 0;
        }

        void Begin(Dialog next)
        {
            editor.FinishStroke();
            CloseAll();
            dialog = next;
        }

        public void ShowSettingsWindow()
        {
            Begin(Dialog.Settings);
            backupEnabled = editor.autoSave.AutoSaveEnabled;
            backupMinutes = (int)(editor.autoSave.AutoSaveInterval / 60);
            backupLimit = editor.autoSave.AutoSaveLimit;
            key = editor.IsMapReady ? editor.map.WorkContent : "";
            if (!editor.IsMapReady) return;
            moveSpeed = editor.map.mapCamera.keyBoardMoveSpeed;
            viewDistance = editor.map.mapCamera.EditorViewLimit;
        }
        public void ShowNewMapWindow()
        {
            Begin(Dialog.New);
            key = "";
        }
        public void ShowMapGenWindow()
        {
            Begin(Dialog.Generate);
            if (MapGenContext.Current == null) mapGenResultText = "尚未生成";
        }
        public void ShowLightWindow() => Begin(Dialog.Light);
        public void ShowFogWindow() => Begin(Dialog.Fog);

        internal void ShowFiles(Dialog next)
        {
            Begin(next);
            if (next == Dialog.Save || next == Dialog.Export)
            {
                name = string.IsNullOrEmpty(editor.lastSavedPath) ? editor.map.WorkContent :
                    IO.Path.GetFileNameWithoutExtension(editor.lastSavedPath);
                if (next == Dialog.Export) name += "_2x";
                else if (!string.IsNullOrEmpty(editor.lastSavedPath) && !MapEditorStorage.IsLocalMap(editor.lastSavedPath))
                    name += "_副本";
                return;
            }
            try
            {
                bool maps = next == Dialog.Open;
                string folder = maps ? "Map" : "Scenario";
                string mask = maps ? "*.bin" : "*.json";
                var seen = new HashSet<string>(MapEditorStorage.FileComparer);
                var names = new Dictionary<string, string>(MapEditorStorage.FileComparer);
                if (!maps)
                    foreach (var entry in Core.ShortScenario.all_scenario_info_list)
                        if (!string.IsNullOrEmpty(entry?.FilePath) && !string.IsNullOrEmpty(entry.Info?.name))
                            names[entry.FilePath.Replace('\\', '/')] = entry.Info.name;
                void Add(string path, string source, bool backup = false)
                {
                    string full = IO.Path.GetFullPath(path);
                    if (!seen.Add(full)) return;
                    string label = IO.Path.GetFileNameWithoutExtension(path);
                    if (backup) label = BackupLabel(label);
                    if (!maps && names.TryGetValue(full.Replace('\\', '/'), out string title))
                        label = title + " · " + label;
                    files.Add((full, source + "    " + label, backup));
                }
                void Scan(string dir, string source, bool backup = false)
                {
                    if (!IO.Directory.Exists(dir)) return;
                    string[] entries = IO.Directory.GetFiles(dir, mask);
                    Array.Sort(entries, StringComparer.Ordinal);
                    if (backup) Array.Reverse(entries);
                    foreach (var file in entries) Add(file, source, backup);
                }
                Scan(MapEditorStorage.Folder(folder), "自建");
                Scan(IO.Path.Combine(Path.ContentRootPath, folder), "内置");
                foreach (var path in Path.GetFiles(folder, mask, IO.SearchOption.TopDirectoryOnly))
                    Add(path, "模组");
                if (maps)
                {
                    Scan(MapEditorStorage.Folder("AutoSaveMap"), "备份", true);
                    Scan(IO.Path.Combine(Path.ContentRootPath, "AutoSaveMap"), "旧备份", true);
                }
            }
            catch (Exception e) { Report(e); }
            FilterFiles();
        }

        static string BackupLabel(string stem)
        {
            int split = stem.LastIndexOf(MapEditorStorage.Marker, StringComparison.Ordinal);
            if (split <= 0) return stem;
            string time = stem.Substring(split + MapEditorStorage.Marker.Length);
            // The old desktop editor used local time. New snapshots use millisecond UTC timestamps.
            bool current = time.Length == 19;
            if (!DateTime.TryParseExact(time, current ? "yyyyMMdd_HHmmss_fff" : "yyyyMMdd_HHmmss",
                System.Globalization.CultureInfo.InvariantCulture, current ? System.Globalization.DateTimeStyles.AssumeUniversal
                    : System.Globalization.DateTimeStyles.None, out var date)) return stem;
            return $"{date:yyyy-MM-dd HH:mm:ss}    {stem.Substring(0, split)}";
        }

        void FilterFiles()
        {
            matches.Clear();
            page = 0;
            for (int i = 0; i < files.Count; ++i)
                if ((!backupsOnly || files[i].backup) && files[i].label.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                    matches.Add(i);
        }

        void Report(Exception e)
        {
            editor.autoSave.ShowSaveNotification(e.Message);
            Log.Error(e.ToString());
        }

        internal void ConfirmCorrection(string text, Action action)
        {
            Begin(Dialog.Correction);
            Confirm(text, action);
        }

        void Confirm(string text, Action action)
        {
            warning = text;
            confirmed = action;
        }

        void ReplaceDocument(Action action)
        {
            if (editor.autoSave.IsDirty)
                Confirm("当前地图有尚未保存的修改。放弃这些修改并继续？", action);
            else action();
        }

        void Open(string path, bool backup)
        {
            Dialog choice = dialog;
            void Load()
            {
                if (choice == Dialog.Open) editor.OpenDocument(path, backup);
                else if (choice == Dialog.FromScenario) editor.LoadMapFromScenario(path);
                else editor.LoadScenario(path);
                CloseAll();
            }
            if (choice == Dialog.Link && editor.scenario == null) Load();
            else ReplaceDocument(Load);
        }

        void SaveTo(string path)
        {
            bool export = dialog == Dialog.Export;
            bool replaceScenario = editor.WouldReplaceScenario(path);
            void Write()
            {
                if (editor.SaveDocument(path, export, replaceScenario)) CloseAll();
            }
            bool attachments = (export || editor.map.mapSkyBox.SkyDirty) &&
                    IO.File.Exists(IO.Path.ChangeExtension(path, ".sky")) ||
                (export || editor.map.mapModels.effectEdits?.Dirty == true) &&
                    IO.File.Exists(IO.Path.ChangeExtension(path, ".effects.json"));
            if (attachments) Confirm("将覆盖同名地图与天空、特效附件" +
                (replaceScenario ? "和关联剧本" : "") + "，确定继续？", Write);
            else if (replaceScenario) Confirm("将保存地图并覆盖已有剧本 " +
                IO.Path.GetFileName(IO.Path.ChangeExtension(path, ".scenario.json")) + "，确定继续？", Write);
            else if (IO.File.Exists(path)) Confirm("已存在同名地图，确认覆盖 " + IO.Path.GetFileName(path) + "？", Write);
            else Write();
        }

        internal string Title => Titles[(int)dialog];
        internal int ScreenKey => (int)dialog + (confirmed != null ? 100 : 0);
        internal float Height => confirmed != null ? 242 : dialog switch
        {
            Dialog.New => 372,
            Dialog.Save or Dialog.Export => 336,
            Dialog.Open or Dialog.FromScenario or Dialog.Link =>
                Mathf.Min(605, 216 + Mathf.Max(1, files.Count) * (MapEditor.TouchMode ? 52 : 45)),
            _ => 605
        };

        internal void Bind(StudioForm fields, float panelHeight)
        {
            form = fields;
            bool pick = dialog == Dialog.Open || dialog == Dialog.FromScenario || dialog == Dialog.Link;
            bool save = dialog == Dialog.Save || dialog == Dialog.Export;
            try
            {
                if (confirmed != null)
                {
                    form.Label(warning);
                    form.Footer();
                    form.BeginRow();
                    bool cancel = form.Button("取消"), proceed = form.Button("确认继续", primary:true);
                    form.EndRow();
                    var action = confirmed;
                    if (cancel || proceed)
                    {
                        confirmed = null;
                        if (dialog == Dialog.Correction) CloseAll();
                    }
                    if (proceed) action();
                }
                else if (pick) DrawFiles(panelHeight);
                else if (save) DrawSave();
                else if (dialog == Dialog.New) DrawNew();
                else DrawOptions();
            }
            catch (Exception e) { Report(e); }
        }

        internal static int FilesPerPage(float height, bool touch) =>
            Mathf.Max(1, Mathf.FloorToInt((height - (touch ? 210 : 192)) / (touch ? 50 : 42)));

        void DrawFiles(float panelHeight)
        {
            form.BeginRow();
            form.Label("搜索", 40);
            string filter = form.Field(query, 120);
            bool backup = dialog == Dialog.Open && form.Toggle(backupsOnly, "仅备份", 72);
            form.EndRow();
            if (query != filter || backup != backupsOnly)
            {
                query = filter;
                backupsOnly = backup;
                FilterFiles();
            }
            int perPage = FilesPerPage(panelHeight, MapEditor.TouchMode);
            int pages = Mathf.Max(1, (matches.Count + perPage - 1) / perPage);
            page = Mathf.Clamp(page, 0, pages - 1);
            if (matches.Count == 0) form.Label(files.Count == 0 ? "没有可打开的文件。" : "没有匹配的文件。");
            int end = Mathf.Min(matches.Count, (page + 1) * perPage);
            for (int i = page * perPage; i < end; i++)
            {
                var file = files[matches[i]];
                if (form.Button(file.label)) { Open(file.path, file.backup); return; }
            }
            form.Footer(pages > 1 ? 2 : 1);
            if (pages > 1)
            {
                form.BeginRow();
                form.Enabled = page > 0;
                if (form.Button("上一页")) page--;
                form.Label($"{page + 1} / {pages}");
                form.Enabled = page < pages - 1;
                if (form.Button("下一页")) page++;
                form.Enabled = true;
                form.EndRow();
            }
            form.BeginRow();
            bool browse = HasNativeDialog && form.Button("浏览文件…");
            bool close = form.Button("取消");
            form.EndRow();
            if (close) CloseAll();
            if (browse)
            {
                bool map = dialog == Dialog.Open;
                var selected = WindowDialog.OpenFileDialog(Titles[(int)dialog],
                    IO.Path.Combine(Path.ContentRootPath, map ? "Map" : "Scenario"),
                    map ? "地图 (*.bin)|*.bin" : "剧本 (*.json)|*.json");
                if (selected?.Length > 0) Open(selected[0], false);
            }
        }

        static bool HasNativeDialog => UnityEngine.Application.platform == RuntimePlatform.WindowsPlayer ||
            UnityEngine.Application.platform == RuntimePlatform.WindowsEditor;

        void DrawSave()
        {
            name = form.Field(name, 120);
            form.Label("保存在自建目录 CustomEdit/Map，自动添加 .bin。");
            form.Label(editor.scenario == null ? "底图与地表资源按地图标识共享。" :
                HasNativeDialog ? "关联剧本同步保存。另选外部目录时写入同名 .scenario.json。" : "关联剧本将同步保存到自建目录。");
            form.Footer();
            form.BeginRow();
            bool browse = HasNativeDialog && form.Button("选择目录…");
            bool close = form.Button("取消");
            bool save = form.Button("保存", primary:true);
            form.EndRow();
            if (close) CloseAll();
            if (save) SaveTo(MapEditorStorage.Target(name));
            if (browse)
            {
                var path = WindowDialog.SaveFileDialog(Titles[(int)dialog], IO.Path.Combine(Path.ContentRootPath, "Map"),
                    IO.Path.GetFileName(MapEditorStorage.Target(name)), "地图 (*.bin)|*.bin");
                if (!string.IsNullOrEmpty(path)) SaveTo(path.EndsWith(".bin", StringComparison.OrdinalIgnoreCase) ? path : path + ".bin");
            }
        }

        void DrawNew()
        {
            form.BeginRow();
            form.Label("地图标识", 78);
            key = form.Field(key, 100);
            form.EndRow();
            form.Label("标识用于查找地图资源。宽高请填 64 的正整数倍。");
            form.BeginRow();
            form.Label("宽", 24);
            width = form.Field(width, 6);
            form.Label("高", 24);
            height = form.Field(height, 6);
            form.EndRow();
            form.BeginRow();
            if (form.Button("256 × 256")) width = height = "256";
            if (form.Button("512 × 512")) width = height = "512";
            if (form.Button("1024 × 1024")) width = height = "1024";
            form.EndRow();
            form.Footer();
            form.BeginRow();
            bool close = form.Button("取消");
            bool create = form.Button("创建地图", primary:true);
            form.EndRow();
            if (close) CloseAll();
            if (!create) return;
            int.TryParse(width, out var w);
            int.TryParse(height, out var h);
            MapEditorStorage.ValidateNewSize(w, h);
            string id = MapEditorStorage.Name(key);
            ReplaceDocument(() =>
            {
                editor.CreateNewMap(w, h, id);
                CloseAll();
            });
        }

        void DrawOptions()
        {
            if (dialog == Dialog.Settings) DrawSettings();
            else if (dialog == Dialog.Generate) DrawGeneration();
            else DrawLighting();
            form.Footer();
            form.BeginRow();
            bool generate = dialog == Dialog.Generate && form.Button("生成地形", primary:true);
            bool apply = dialog == Dialog.Settings && form.Button("应用", primary:true);
            bool close = form.Button("关闭");
            form.EndRow();
            if (generate)
                Confirm(mapGenConfig.generateBaseMap
                    ? "将覆盖当前地形和同标识的四季底图文件，并清空编辑历史。确定继续？"
                    : "生成将覆盖当前地形并清空编辑历史，确定继续？", Generate);
            if (apply)
            {
                if (editor.IsMapReady && MapEditorStorage.Name(key) != editor.map.WorkContent)
                    Confirm("改变地图标识后，将从新标识对应的目录加载资源。原目录中的贴图不会迁移。确定继续？", ApplySettings);
                else ApplySettings();
            }
            if (close) CloseAll();
        }

        void ApplySettings()
        {
            if (editor.IsMapReady)
            {
                string id = MapEditorStorage.Name(key);
                if (editor.map.WorkContent != id)
                {
                    editor.map.WorkContent = id;
                    editor.autoSave.MarkDirty();
                }
                var camera = editor.map.mapCamera;
                camera.keyBoardMoveSpeed = moveSpeed;
                camera.EditorViewLimit = viewDistance;
                camera.NeedUpdateViewDistance();
            }
            editor.autoSave.Configure(backupEnabled, backupMinutes, backupLimit);
            CloseAll();
        }

        float Slider(string label, float value, float min, float max, bool whole = false)
        {
            form.BeginRow();
            form.Label(label, 115);
            float result = form.Range(value, min, max);
            form.Label(whole ? Mathf.RoundToInt(result).ToString() : result.ToString("0.##"), 54);
            form.EndRow();
            return result;
        }

        int Number(string label, int value, int min, int max) =>
            Mathf.RoundToInt(Slider(label, value, min, max, true));

        // Keep partially typed signs and decimals without applying invalid values to the scene.
        float NumericField(string label, float value, float minimum = float.MinValue)
        {
            if (!numericText.TryGetValue(label, out string text))
                numericText[label] = text = value.ToString("R");
            form.BeginRow();
            form.Label(label, 115);
            string next = form.Field(text, 32);
            form.EndRow();
            if (next == text) return value;
            numericText[label] = next;
            return float.TryParse(next, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.CurrentCulture, out float number) &&
                !float.IsInfinity(number) && !float.IsNaN(number) && number >= minimum ? number : value;
        }

        void DrawSettings()
        {
            form.Section("自动备份");
            backupEnabled = form.Toggle(backupEnabled, "启用自动备份");
            backupMinutes = Number("间隔（分钟）", backupMinutes, 1, 60);
            backupLimit = Number("每张地图保留", backupLimit, 1, 20);
            if (editor.IsMapReady)
            {
                form.Section("地图资源标识");
                key = form.Field(key, 120);
                form.Section("相机");
                moveSpeed = NumericField("移动速度", moveSpeed, 0);
                viewDistance = NumericField("可视距离上限", viewDistance, 0);
                form.Label("填 0 使用自动视距。相机设置仅对当前地图会话生效。");
            }
            if (!MapEditor.TouchMode)
            {
                form.Section("键盘快捷键");
                form.Label("Ctrl + S 保存    Ctrl + Z 撤销    Ctrl + Y 重做");
                form.Label("Ctrl + O / L 打开    V 切换视角");
                if (form.Button("恢复默认快捷键")) editor.shortcuts.ResetToDefault();
            }
        }

        void DrawLighting()
        {
            var map = editor.map;
            int i = form.Choices(map.curSeason, Seasons, 4);
            if (i != map.curSeason)
            {
                numericText.Clear();
                map.curSeason = i;
                foreach (var brush in editor.brushes) brush.OnSeasonChanged(i);
            }
            bool fog = dialog == Dialog.Fog;
            if (fog)
            {
                bool preview = form.Toggle(RenderSettings.fog, "预览雾效");
                if (preview != RenderSettings.fog || preview != map.mapFog.fogEnabled)
                    map.mapFog.fogEnabled = RenderSettings.fog = preview;
            }
            Color[] colors = fog ? map.mapFog.fog_color : map.mapLight.light_color;
            Color color = colors[i];
            form.Section(fog ? "雾色" : "光色");
            color.r = Slider("红", color.r, 0, Mathf.Max(1, color.r));
            color.g = Slider("绿", color.g, 0, Mathf.Max(1, color.g));
            color.b = Slider("蓝", color.b, 0, Mathf.Max(1, color.b));
            bool changed = color != colors[i];
            colors[i] = color;
            if (fog)
            {
                var f = map.mapFog;
                float start = NumericField("起点距离", f.fog_start[i], 0);
                float end = NumericField("结束距离", f.fog_end[i], start);
                if (start != f.fog_start[i] && end < start)
                {
                    end = start;
                    numericText.Remove("结束距离");
                }
                changed |= start != f.fog_start[i] || end != f.fog_end[i];
                f.fog_start[i] = start;
                f.fog_end[i] = end;
                if (changed) f.UpdateRender();
            }
            else
            {
                var l = map.mapLight;
                float intensity = NumericField("灯光强度", l.light_intensity[i], 0);
                Vector3 direction = l.light_direction[i];
                direction.x = NumericField("方向 X", direction.x);
                direction.y = NumericField("方向 Y", direction.y);
                direction.z = NumericField("方向 Z", direction.z);
                changed |= intensity != l.light_intensity[i] || direction != l.light_direction[i];
                l.light_intensity[i] = intensity;
                l.light_direction[i] = direction;
                if (changed) l.UpdateRender();
            }
            if (changed) editor.autoSave.MarkDirty();
        }

        void Generate()
        {
            // Release the previous height field and cell arrays before allocating another set.
            MapGenContext.Current = null;
            editor.undoRedoManager.ClearHistory();
            editor.autoSave.MarkDirty();
            var result = MapGenerator.GenerateAll(editor.map, mapGenConfig, mapGenWithRiver ? mapGenRiverConfig : null,
                mapGenWithCity ? mapGenCityConfig : null, null, mapGenWithCity && mapGenWithRoad ? mapGenRoadConfig : null);
            editor.grid_brush.RefreshGeneratedGrid();
            mapGenResultText = result?.message ?? "生成失败";
            if (result?.success == true && result.terrainCounts != null)
            {
                int[] t = result.terrainCounts;
                mapGenResultText += $"\n水域 {t[9]} · 浅滩 {t[14]} · 山地 {t[16]}" +
                    $"\n草地 {t[1]} · 土 {t[2]} · 砂地 {t[3]}" +
                    $"\n森林 {t[6]} · 荒地 {t[10]} · 湿地 {t[4]}" +
                    $"\n都市 {t[17]} · 主径 {t[11]} · 栈道 {t[12]} · 渡所 {t[13]}";
            }
            form.Reset();
        }

        void ApplyGeneratedCities()
        {
            var context = MapGenContext.Current;
            var cfg = new ScenarioCityGenConfig { buildingTypeId = 1, autoExport = false };
            var result = ScenarioCityBuilder.Build(editor.scenario, context, cfg);
            mapGenResultText = result.message;
            if (!result.success) return;
            editor.autoSave.MarkDirty();
            // Saving reads the rendered positions back into the scenario. Move existing
            // objects immediately, then create renderers only for newly generated sites.
            foreach (var site in context.cities)
            {
                var city = editor.scenario.citySet.Get(site.id);
                if (city?.Render?.MapObject != null)
                    city.Render.MapObject.position = editor.map.CoordsToPosition(city.x, city.y);
            }
            editor.undoRedoManager.ClearHistory();
            foreach (var site in context.cities)
            {
                var city = editor.scenario.citySet.Get(site.id);
                if (city != null && city.Render?.MapObject == null && city.BuildingType != null)
                    city.Render = new EditorBuildingRender(city);
            }
            if (editor.CheckBrush() == editor.city_brush) editor.city_brush.OnEnter();
            mapGenResultText += "\n保存地图时同步写入剧本文件。";
        }

        void DrawGeneration()
        {
            var c = mapGenConfig;
            form.Label(mapGenResultText);
            if (form.Button("将生成的城市写入当前剧本"))
            {
                if (editor.scenario == null || MapGenContext.Current?.cities == null || MapGenContext.Current.cities.Count == 0)
                    mapGenResultText = "请先载入剧本并生成城市";
                else
                    Confirm("将更新剧本中的城市位置和邻接关系，并清空编辑历史。确定继续？", ApplyGeneratedCities);
            }
            form.Section("地形与气候");
            form.BeginRow();
            c.seed = form.Integer(c.seed);
            if (form.Button("随机种子")) c.seed = UnityEngine.Random.Range(0, 100000000);
            form.EndRow();
            c.useSkeleton = form.Toggle(c.useSkeleton, "使用中国地形骨架");
            if (c.useSkeleton) form.Label("骨架文件  " + c.skeletonPath);
            c.skeletonWeight = Slider("骨架权重", c.skeletonWeight, 0, 1);
            c.landRatio = Slider("陆地占比", c.landRatio, .05f, .95f);
            c.mountainRatio = Slider("山地占比", c.mountainRatio, 0, .6f);
            c.shallowRatio = Slider("浅滩占比", c.shallowRatio, 0, .6f);
            c.wetThreshold = Slider("森林阈值", c.wetThreshold, .3f, .9f);
            c.dryThreshold = Slider("荒地阈值", c.dryThreshold, .1f, .7f);
            c.sandThreshold = Slider("砂地阈值", c.sandThreshold, 0, .4f);
            c.swampThreshold = Slider("湿地阈值", c.swampThreshold, .5f, .95f);
            c.soilThreshold = Slider("草地分界", c.soilThreshold, 0, 1);
            form.Section("噪声与细节");
            c.terrainFeatureSize = Slider("地形特征尺寸", c.terrainFeatureSize, 4, 128);
            c.climateFeatureSize = Slider("气候特征尺寸", c.climateFeatureSize, 8, 256);
            c.continentScale = Slider("大陆频率", c.continentScale, .05f, 2);
            c.continentWeight = Slider("大陆权重", c.continentWeight, 0, 1);
            c.edgeFalloffCells = Slider("边缘衰减", c.edgeFalloffCells, 0, 80);
            c.seaLevelByte = Number("海平面", c.seaLevelByte, 1, 60);
            c.waterByte = Number("水面", c.waterByte, 1, 60);
            c.maxLandByte = Number("最高高度", c.maxLandByte, 30, 255);
            c.landHeightCurve = Slider("陆地高度曲线", c.landHeightCurve, 1, 8);
            c.generateBaseMap = form.Toggle(c.generateBaseMap, "生成底图");
            c.baseMapTint = Slider("底图地形色", c.baseMapTint, 0, 1);
            c.baseMapShade = Slider("底图明暗", c.baseMapShade, 0, 1);
            c.baseMapSeasonal = form.Toggle(c.baseMapSeasonal, "底图四季差异");
            c.cliffLayerSpread = form.Toggle(c.cliffLayerSpread, "按坡度混合岩石贴图");
            c.cliffSteepSlope = Slider("陡坡阈值", c.cliffSteepSlope, 2, 60);
            c.cliffGentleSlope = Slider("缓坡阈值", c.cliffGentleSlope, 0, 30);
            if (form.Button("初始化四季贴图层"))
                Confirm("将重设四季贴图层并清空编辑历史。确定继续？", () =>
                {
                    int count = SeasonLayerSetup.Setup(editor.map, SeasonLayerSetup.DefaultTerrainLayerCount, true);
                    if (count == 0) throw new InvalidOperationException("四季贴图层初始化失败");
                    editor.undoRedoManager.ClearHistory();
                    editor.autoSave.MarkDirty();
                    editor.autoSave.ShowSaveNotification($"已初始化 {count} 层");
                });
            form.Section("河流与道路");
            mapGenWithRiver = form.Toggle(mapGenWithRiver, "生成河流");
            var r = mapGenRiverConfig;
            r.flowThreshold = Number("成河汇流量", r.flowThreshold, 4, 60);
            r.widenFlowFactor = Number("大江加宽倍数", r.widenFlowFactor, 0, 10);
            r.majorRiverFactor = Number("大江判定倍数", r.majorRiverFactor, 0, 20);
            c.riverDrop = Number("水面落差", c.riverDrop, 1, 60);
            c.riverBankDrop = Number("岸线下沉", c.riverBankDrop, 0, 30);
            mapGenWithCity = form.Toggle(mapGenWithCity, "生成城市");
            var city = mapGenCityConfig;
            city.cityCount = Number("城市数量", city.cityCount, 2, 120);
            city.minSpacing = Number("最小间距", city.minSpacing, 2, 20);
            city.interiorRadius = Number("内政半径", city.interiorRadius, 0, 8);
            mapGenWithRoad = form.Toggle(mapGenWithRoad, "生成道路");
            var road = mapGenRoadConfig;
            road.cliffCost = Number("山地代价", road.cliffCost, 5, 120);
            road.riverCost = Number("渡河代价", road.riverCost, 5, 120);
        }
    }
}
