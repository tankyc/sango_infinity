using System;
using System.IO;
using Newtonsoft.Json.Linq;
using Sango.Core.San11;
using Sango.Tools.UndoRedo;
using UnityEngine;
using Site = Sango.Render.MapEffectConfig.Site;

namespace Sango.Render
{
    // Created only when the effect tool is opened. The renderer and the editor share
    // the same sites, but history owns only the two values for the affected slot.
    internal sealed class MapEffectDocument
    {
        readonly MapRender map;
        readonly JObject header;
        readonly string[] siteKeys = { "id", "x", "y", "z", "yaw", "scale", "enabled" };
        internal readonly MapEffectConfig Config;
        internal int Selected = -1;
        int version, savedVersion, nextVersion;
        internal bool Dirty => savedVersion != version;
        internal void MarkSaved() => savedVersion = version;
        internal Site Current => (uint)Selected < Config.sites.Length ? Config.sites[Selected] : null;

        internal static MapEffectDocument Open(MapRender map) =>
            map.mapModels.effectEdits ??= new MapEffectDocument(map);

        MapEffectDocument(MapRender map)
        {
            this.map = map;
            string file = MapEffectConfig.Locate(map.FileName);
            if (System.IO.File.Exists(file))
            {
                var source = new FileInfo(file);
                if (source.Length <= 0 || source.Length > 1024 * 1024)
                    throw new InvalidDataException("特效配置大小无效");
                string text = System.IO.File.ReadAllText(file);
                using var input = new StringReader(text);
                using var json = new Newtonsoft.Json.JsonTextReader(input)
                    { DateParseHandling = Newtonsoft.Json.DateParseHandling.None, MaxDepth = 64 };
                header = JObject.Load(json, new JsonLoadSettings
                    { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
                if ((int?)header["version"] != 1) throw new InvalidDataException("无法编辑此特效版本");
                if (header["width"] == null && header["height"] == null && header["sites"] == null &&
                    (bool?)header["enabled"] == false)
                {
                    Config = Defaults(map);
                    Config.enabled = false;
                    var fields = JObject.Parse(JsonUtility.ToJson(Config));
                    foreach (var pair in fields)
                        if (header[pair.Key] == null) header[pair.Key] = pair.Value;
                }
                else Config = map.mapModels.effects?.Config ?? JsonUtility.FromJson<MapEffectConfig>(text);
                Config.Validate(map.mapData, map.mapGrid.gridSize);
                if (!(header["sites"] is JArray array) || array.Count != Config.sites.Length)
                    throw new InvalidDataException("特效点位数量与当前地图不符");
                for (int i = 0; i < array.Count; i++)
                {
                    if (!(array[i] is JObject entry)) throw new InvalidDataException("特效点位格式无效");
                    foreach (string key in siteKeys) entry.Remove(key);
                    if (entry.Count > 0) Config.sites[i].extra = (JObject)entry.DeepClone();
                }
            }
            else
            {
                if (map.mapModels.effects != null)
                    throw new InvalidDataException("原始特效文件已移走，请重新打开地图");
                Config = Defaults(map);
                Config.Validate(map.mapData, map.mapGrid.gridSize);
                header = JObject.Parse(JsonUtility.ToJson(Config));
            }
            header.Remove("sites");
        }

        static MapEffectConfig Defaults(MapRender map) => new MapEffectConfig
        {
            version = 1, width = map.mapWidth, height = map.mapHeight, gridSize = map.mapGrid.gridSize,
            enabled = true, waves = true, springs = true, falls = true, seed = 311,
            speed = 1, density = 1, drawDistance = 1200, desktopLimit = 96, mobileLimit = 40, farLimit = 18,
            birdId = 4, cloudId = 21, intervalMinMs = 2500, intervalSpanMs = 4000, cloudMinY = 80, cloudRange = 55,
            plagueId = 5, locustId = 6, harvestId = 7, finishedCap = 500,
            sites = Array.Empty<Site>(), facilities = Array.Empty<MapEffectConfig.Facility>()
        };

        internal void Write(string file, int scale)
        {
            Config.Validate(map.mapData, map.mapGrid.gridSize);
            var root = (JObject)header.DeepClone();
            root["width"] = checked(Config.width * scale);
            root["height"] = checked(Config.height * scale);
            root["enabled"] = Config.enabled;
            root["density"] = Config.density;
            root["waves"] = Config.waves;
            root["falls"] = Config.falls;
            root["springs"] = Config.springs;
            // Stream sites individually to keep peak memory bounded for large maps.
            using (var writer = System.IO.File.CreateText(file))
            using (var json = new Newtonsoft.Json.JsonTextWriter(writer))
            {
                json.WriteStartObject();
                foreach (var property in root.Properties()) property.WriteTo(json);
                json.WritePropertyName("sites");
                json.WriteStartArray();
                foreach (var site in Config.sites)
                {
                    json.WriteStartObject();
                    json.WritePropertyName("id"); json.WriteValue(site.id);
                    json.WritePropertyName("x"); json.WriteValue(site.x * scale);
                    json.WritePropertyName("y"); json.WriteValue(site.y);
                    json.WritePropertyName("z"); json.WriteValue(site.z * scale);
                    json.WritePropertyName("yaw"); json.WriteValue(site.yaw);
                    json.WritePropertyName("scale"); json.WriteValue(site.scale);
                    json.WritePropertyName("enabled"); json.WriteValue(site.enabled);
                    if (site.extra != null)
                        foreach (var field in site.extra.Properties()) field.WriteTo(json);
                    json.WriteEndObject();
                }
                json.WriteEndArray();
                json.WriteEndObject();
            }
            if (new FileInfo(file).Length > 1024 * 1024)
                throw new InvalidDataException("特效配置超出 1 MiB，请减少点位");
        }

        internal bool CanDisplay(int id) => Config.enabled && Config.density > 0 && Config.SiteGroupEnabled(id);

        internal void EnableGroup(UndoRedoManager history, int id)
        {
            if (!CanDisplay(id)) history.AddCommand(new Edit(this, id, null, "启用地图特效", true), true);
        }

        internal void Change(UndoRedoManager history, int index, Site site, string description)
        {
            if (index == Config.sites.Length && (site == null || index >= 2048))
                throw new InvalidOperationException("地图最多支持 2048 处固定特效");
            if ((uint)index > Config.sites.Length) throw new ArgumentOutOfRangeException(nameof(index));
            if (site != null) Config.ValidateSite(site, map.mapData);
            history.AddCommand(new Edit(this, index, site, description, false), true);
        }

        void Refresh()
        {
            var models = map.mapModels;
            if (models.effects == null)
                models.effects = new MapEffects(Config, map.mapData, new EffectLibrary());
            else models.effects.RefreshAnchors();
        }

        sealed class Edit : IUndoableCommand, IHistoryCost
        {
            readonly MapEffectDocument doc;
            readonly int index, before, after;
            readonly Site oldSite, newSite;
            readonly bool group;
            readonly bool enabled, waves, falls, springs;
            readonly float density;
            public string Description { get; }
            public long HistoryBytes => 160;

            internal Edit(MapEffectDocument doc, int index, Site site, string label, bool group)
            {
                this.doc = doc;
                this.index = index;
                this.group = group;
                Description = label;
                before = doc.version;
                after = ++doc.nextVersion;
                var c = doc.Config;
                oldSite = !group && index < c.sites.Length ? c.sites[index] : null;
                newSite = site;
                enabled = c.enabled;
                waves = c.waves;
                falls = c.falls;
                springs = c.springs;
                density = c.density;
            }

            void Apply(bool forward)
            {
                var c = doc.Config;
                if (group)
                {
                    c.enabled = forward || enabled;
                    c.density = forward && density == 0 ? 1 : density;
                    c.waves = waves || forward && (index == 8 || index == 9);
                    c.springs = springs || forward && index == 23;
                    c.falls = falls || forward && index >= 16 && index <= 20;
                }
                else
                {
                    var incoming = forward ? newSite : oldSite;
                    var outgoing = forward ? oldSite : newSite;
                    if (outgoing == null || incoming == null)
                    {
                        int delta = incoming == null ? -1 : 1;
                        var next = new Site[c.sites.Length + delta];
                        Array.Copy(c.sites, next, index);
                        int tail = index + (outgoing == null ? 0 : 1);
                        Array.Copy(c.sites, tail, next, tail + delta, c.sites.Length - tail);
                        c.sites = next;
                    }
                    if (incoming != null) c.sites[index] = incoming;
                    doc.Selected = incoming == null ? -1 : index;
                }
                doc.version = forward ? after : before;
                doc.Refresh();
            }

            public void Execute() => Apply(true);
            public void Undo() => Apply(false);
            public void Redo() => Apply(true);
            public void Destroy() { }
        }
    }
}
