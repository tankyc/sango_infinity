using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;
using IO = System.IO;
using Sango.Core;

namespace Sango.Render
{
    // Map/<map name>.effects.json. Position and yaw use the source world's
    // horizontal axes, like LINK 4792. No second 28-cell border translation.
    [Serializable]
    internal sealed class MapEffectConfig
    {
        // JsonUtility assigns the public fields from Map/<name>.effects.json.
#pragma warning disable CS0649
        [Serializable]
        internal sealed class Site
        {
            public int id;
            public float x,y,z,yaw,scale=1;
            public bool enabled=true;
            [NonSerialized] internal JObject extra;
            internal Site Copy() => (Site)MemberwiseClone();
            public Vector3 Position => new(z,y,x);
            public Vector3 Forward => new(Mathf.Cos(yaw),0,Mathf.Sin(yaw));
        }

        [Serializable]
        internal sealed class Facility
        {
            public int type,normal,construction;
            public bool enabled=true;
        }

        public int version,width,height,gridSize,seed;
        public bool enabled,waves,falls,springs,weather,cityStates,workshops,skipAnimatedFacilities,roofSmoke,harborBirds;
        public int desktopLimit,mobileLimit,farLimit,intervalMinMs,intervalSpanMs,finishedCap;
        public float density,speed,drawDistance,cloudMinY,cloudRange,finishedThreshold,constructionThreshold;
        public int birdId,cloudId,plagueId,locustId,harvestId;
        public Facility[] facilities;
        public Site[] sites;
#pragma warning restore CS0649
        [NonSerialized] Dictionary<int,Facility> byType;

        internal static string Locate(string mapFile)
        {
            if (string.IsNullOrEmpty(mapFile)) return null;
            string sibling=IO.Path.ChangeExtension(mapFile,".effects.json");
            // External pairs must stay together even when an installed map has the same name.
            // For an installed map keep the usual CustomEdit/mod override priority.
            string installed=Sango.Path.FindFileExact("Map/"+IO.Path.GetFileName(mapFile));
            if (!Tools.MapEditorStorage.SamePath(installed,mapFile)) return sibling;
            return Sango.Path.FindFileExact("Map/"+IO.Path.GetFileName(sibling)) ?? sibling;
        }

        internal static bool WriteScaled(MapRender map, int scale, string output)
        {
            if (map.mapModels?.effectEdits is { Dirty: true } edits)
            {
                edits.Write(output, scale);
                return true;
            }
            string source = Locate(map.FileName);
            if (!IO.File.Exists(source)) return false;
            var config = Read(source, map.mapData, map.mapGrid.gridSize);
            // Preserve extension fields, provenance, facility and weather settings. JsonUtility
            // alone would discard fields not consumed by this version of the renderer.
            using var input = IO.File.OpenText(source);
            using var json = new Newtonsoft.Json.JsonTextReader(input)
                { DateParseHandling = Newtonsoft.Json.DateParseHandling.None, MaxDepth = 64 };
            var root = JObject.Load(json, new JsonLoadSettings
                { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
            if (config == null && root["width"] == null && root["height"] == null && root["sites"] == null)
            {
                // A disabled override can consist of just version and enabled.
                IO.File.Copy(source, output);
                return true;
            }
            Require((int?)root["width"] == map.mapWidth && (int?)root["height"] == map.mapHeight, "放大前地图尺寸");
            root["width"] = checked(map.mapWidth * scale);
            root["height"] = checked(map.mapHeight * scale);
            if (root["sites"] is JArray sites)
            {
                Require(sites.Count <= 2048, "场景点位数量");
                foreach (var site in sites)
                {
                    Require(site is JObject, "场景点位格式");
                    // x/z are horizontal world coordinates. The elevation, yaw, size and
                    // distance budgets are independent of the number of cells.
                    site["x"] = ((double?)site["x"] ?? 0) * scale;
                    site["z"] = ((double?)site["z"] ?? 0) * scale;
                }
            }
            else Require(config == null && root["sites"] == null, "场景点位格式");
            using (var writer = IO.File.CreateText(output))
            using (var data = new Newtonsoft.Json.JsonTextWriter(writer))
                root.WriteTo(data);
            Require(new FileInfo(output).Length <= 1024 * 1024, "放大后的文件大小");
            return true;
        }

        internal static MapEffectConfig Read(string path,MapData terrain,int grid)
        {
            var file=new FileInfo(path);
            if (!file.Exists) return null;
            Require(file.Length>0 && file.Length<=1024*1024,"文件大小");
            var c=JsonUtility.FromJson<MapEffectConfig>(IO.File.ReadAllText(path));
            Require(c!=null && c.version==1,"版本");
            if (!c.enabled) return null;
            c.Validate(terrain,grid);
            return c;
        }

        static void Require(bool ok,string item)
        {
            if (!ok) throw new InvalidDataException("地图特效配置无效 · "+item);
        }

        internal bool SiteGroupEnabled(int id) => UserSite(id) || (id switch
        {
            8 or 9 => waves, 23 => springs, _ => falls
        });

        internal static bool UserSite(int id) => id >= 2000 && id < 2100;
        internal static bool IsSite(int id) => id is 8 or 9 or 16 or 17 or 18 or 19 or 20 or 23 || UserSite(id);
        internal static bool IsFacility(int id) => id is >=102 and <=104 or >=138 and <=171;
        internal static bool Supports(int id) => (IsSite(id) && !UserSite(id)) || IsFacility(id) || id is >=4 and <=7 or 21;

        internal void Validate(MapData terrain,int grid)
        {
            Require(terrain!=null && width==terrain.vertex_width && height==terrain.vertex_height &&
                gridSize==grid && grid>0 && terrain.quadSize>0,"地图尺寸");
            Require(density>=0 && density<=1 && speed>0 && speed<=4 && drawDistance>=100 && drawDistance<=3000,"密度或速度");
            Require(desktopLimit is >=1 and <=256 && mobileLimit is >=1 and <=128 && farLimit is >=0 and <=128,"数量上限");
            Require(birdId==4 && cloudId==21 && intervalMinMs is >=500 and <=60000 &&
                intervalSpanMs is >=0 and <=60000 && cloudMinY>=0 && cloudMinY<=500 && cloudRange>=0 && cloudRange<=500,"随机环境");
            Require(plagueId==5 && locustId==6 && harvestId==7 && finishedThreshold>=0 && finishedThreshold<=1 &&
                constructionThreshold>=0 && constructionThreshold<=1 && finishedCap>0 && finishedCap<=100000,"设施状态");
            Require(sites!=null && sites.Length<=2048 && facilities!=null && facilities.Length<=512,"条目数");
            foreach (var site in sites) ValidateSite(site, terrain);
            byType=new Dictionary<int,Facility>();
            foreach (var facility in facilities)
            {
                Require(facility!=null && facility.type>0 && !byType.ContainsKey(facility.type) &&
                    IsFacility(facility.normal) && facility.construction is >=138 and <=140,"设施映射");
                byType.Add(facility.type,facility);
            }
        }

        internal void ValidateSite(Site site, MapData terrain)
        {
                Require(site!=null && IsSite(site.id) && site.x>=0 && site.x<terrain.world_width &&
                    site.z>=0 && site.z<terrain.world_height && site.y>=-100 && site.y<=500 &&
                    Mathf.Abs(site.yaw)<=360 && site.scale>0 && site.scale<=4,"场景点位");
        }

        internal int CityEffect(int bits) => !cityStates ? -1 :
            (bits&1)!=0 ? plagueId : (bits&2)!=0 ? locustId : (bits&4)!=0 ? harvestId : -1;

        // 5A03E0: the complete threshold is capped at 500. 41C250 dispatches
        // states 0 and 2. Traps and dikes have no matching entries in the two tables.
        internal int FacilityEffect(int type,bool finished,int health,int maximum)
        {
            if (!workshops || maximum<=0 || health<0 || !byType.TryGetValue(type,out var f) || !f.enabled) return -1;
            if (finished) return health>=Mathf.Min(finishedCap,(int)(maximum*(double)finishedThreshold)) ? f.normal : -1;
            return health>=(int)(maximum*(double)constructionThreshold) ? f.construction : -1;
        }
    }
}
