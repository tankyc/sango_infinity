using Newtonsoft.Json;
using Sango.Hexagon;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Task = System.Threading.Tasks.Task;

namespace Sango.Core
{
    [JsonObject(MemberSerialization.OptIn)]

    public class ShortForce : SangoObject
    {
        [JsonProperty] public int Governor;
        [JsonProperty] public int Counsellor;
        [JsonProperty] public int Flag;
        /// <summary>国号 Id（对齐 Open311 `nation_id`；0 表示未定国号）</summary>
        [JsonProperty] public int Nation;
        /// <summary>爵位 Id（对齐 Open311 `title_id`；0 表示未设置，运行时解析为「无」）。JSON 键沿用运行时 Force 的 "Title"。</summary>
        [JsonProperty("Title")] public int TitleId;
        [JsonProperty] public string desc;
        public bool IsPlayer;
        public bool IsAppend;
        public int CapitalCity;
        public int CapitalCorps;
        public int cityCount;
        public int personCount;
        public int totalGold;
        public int totalFood;
        public int totalTroops;

        public ShortForce Copy()
        {
            return new ShortForce()
            {
                Id = Id,
                Name = Name,
                Governor = Governor,
                Counsellor = Counsellor,
                Flag = Flag,
                Nation = Nation,
                TitleId = TitleId,
                desc = desc,
                IsPlayer = IsPlayer,
                IsAppend = IsAppend,
                CapitalCity = CapitalCity,
            };
        }
    }

    [JsonObject(MemberSerialization.OptIn)]
    public class ShortPerson : SangoObject
    {
        [JsonProperty("BelongForce")] public int BelongForceId;
        [JsonProperty("BelongCity")] public int BelongCityId;
        [JsonProperty] public int headIconID;
        [JsonProperty] public string imageID;
        public PersonLib PersonLib;
        public int state;
        public static ShortPerson FormLib(PersonLib personLib, ShortScenario scenario)
        {
            ShortPerson shortPerson = new ShortPerson();
            shortPerson.Name = personLib.Name;
            shortPerson.PersonLib = personLib;
            shortPerson.BelongForceId = personLib.GetBelongForceId(scenario);
            shortPerson.BelongCityId = personLib.GetBelongCityId(scenario);
            shortPerson.headIconID = personLib.headIconID;
            shortPerson.imageID = personLib.imageID;
            return shortPerson;
        }

        public ShortPerson Copy()
        {
            return new ShortPerson()
            {
                Id = Id,
                Name = Name,
                BelongForceId = BelongForceId,
                BelongCityId = BelongCityId,
                headIconID = headIconID,
                imageID = imageID,
                PersonLib = PersonLib,
                state = state,
            };
        }
    }

    [JsonObject(MemberSerialization.OptOut)]
    public class ShortCity : SangoObject
    {
        // OptOut：字段默认都会参与序列化，所以改名后必须显式钉住原键名，否则旧剧本文件读不出归属
        [JsonProperty("BelongForce")] public int BelongForceId;
        [JsonProperty("BelongCorps")] public int BelongCorpsId;
        public int BuildingType;
        public int x;
        public int y;
        public int troops;
        public int gold;
        public int food;

        /// <summary>
        /// 城池建筑特色 Id 列表（见 CommonData.BuildingFeatures）。
        /// 城/关/港均可配置；每条特色的收益归属由 BuildingFeature.cityTargetType 决定
        /// （自己 / 所属城市，见 City.ResolveFeatureBenefitCity）。
        /// </summary>
        public int[] featureIds;

        public bool IsCity()
        {
            return BuildingType == 1 || BuildingType == 65;
        }

        public Vector3 CityScale
        {
            get
            {
                if (BuildingType == 1)
                    return Vector3.one;
                else
                    return Vector3.one * 0.75f;
            }
        }


        public ShortCity Copy()
        {
            return new ShortCity()
            {
                Id = Id,
                Name = Name,
                BelongForceId = BelongForceId,
                BelongCorpsId = BelongCorpsId,
                BuildingType = BuildingType,
                x = x,
                y = y,
                troops = troops,
                gold = gold,
                food = food,
                featureIds = featureIds != null ? (int[])featureIds.Clone() : null,
            };
        }
    }

    [JsonObject(MemberSerialization.OptOut)]
    public class ShortMap
    {
        public int Width;
        public int Height;
        public string Name;
        public float GridSize;
        HexWorld HexWorld;
        public string WorkContent;

        public static List<ShortMap> all_map_info_list = new List<ShortMap>();

        public static ShortMap GetMap(string mpName)
        {
            return all_map_info_list.Find(x => x.Name == mpName);
        }

        public void Init(ShortScenario scenario)
        {
            string mapName = scenario.Info.mapType;
            string FileName = Path.FindFile($"Map/{mapName}.bin");
            if (File.Exists(FileName))
            {
                Name = mapName;
                FileStream fs = new FileStream(FileName, FileMode.Open, FileAccess.Read);
                BinaryReader reader = new BinaryReader(fs);
                int versionCode = reader.ReadInt32();
                if (versionCode < 6)
                {
                    return;
                }
                WorkContent = reader.ReadString();
                int mapWidth = reader.ReadInt32();
                int mapHeight = reader.ReadInt32();
                int grid_size = reader.ReadInt32();
                Width = mapWidth / 4;
                Height = mapHeight / 4;
                GridSize = grid_size;

                reader.Close();
                fs.Close();
                reader.Dispose();
                fs.Dispose();
            }

            HexWorld = new Hexagon.HexWorld(new Hexagon.Point(GridSize, GridSize), new Hexagon.Point(0, 0));

        }
        public Vector3 Coords2Position(int x, int y)
        {
            return HexWorld.CoordsToPosition(x, y);
        }

    }

    [JsonObject(MemberSerialization.OptIn)]
    public class ShortScenario
    {
        [JsonProperty(Order = -99)]
        private int _Id = -1;
        public int Id { get { return _Id; } set { _Id = value; } }

        [JsonProperty(Order = -98)]
        public virtual string Name { get; set; }

        #region Data
        [JsonProperty] public ScenarioInfo Info { get; internal set; }
        [JsonProperty] public ScenarioCommonData CommonData { internal set; get; }
        [JsonProperty] public ScenarioVariables Variables { internal set; get; }
        [JsonProperty] public ShortMap Map { internal set; get; }
        [JsonProperty] public SangoObjectSet<ShortForce> forceSet = new SangoObjectSet<ShortForce>();
        [JsonProperty] public SangoObjectSet<ShortPerson> personSet = new SangoObjectSet<ShortPerson>();
        [JsonProperty] public SangoObjectSet<ShortCity> citySet = new SangoObjectSet<ShortCity>();

        /// <summary>
        /// 反序列化后的兜底：这三个集合字段没有挂 [JsonConverter]，走的是 Newtonsoft
        /// 默认反序列化 —— 剧本文件里一旦把字段写成 null、或把内部的 objects 数组写成 null，
        /// 反序列化会**覆盖掉字段初始化器**，之后任何 <c>personSet[id]</c> / <c>citySet[id]</c>
        /// 都会因为 objects 为 null 而抛 NullReferenceException。
        ///
        /// 实测事故：UIScenarioForceSelect.StartGame 取君主时崩溃（第 421 行）。
        /// 这里统一补成空集合，把"数据缺失"降级为"查不到对象"，由调用方判空处理。
        /// </summary>
        /// <param name="context">序列化上下文</param>
        [System.Runtime.Serialization.OnDeserialized]
        void OnDeserializedFixSets(System.Runtime.Serialization.StreamingContext context)
        {
            forceSet = EnsureObjectSet(forceSet, "势力(forceSet)");
            personSet = EnsureObjectSet(personSet, "武将(personSet)");
            citySet = EnsureObjectSet(citySet, "城池(citySet)");
        }

        /// <summary>
        /// 集合字段的兜底：字段本身或其内部数组为 null 时重建为空集合。
        /// </summary>
        /// <typeparam name="T">集合元素类型</typeparam>
        /// <param name="set">待检查的集合</param>
        /// <param name="fieldName">字段中文名（用于日志）</param>
        /// <returns>可安全使用的集合</returns>
        static SangoObjectSet<T> EnsureObjectSet<T>(SangoObjectSet<T> set, string fieldName) where T : SangoObject, new()
        {
            if (set != null && set.objects != null)
                return set;

            Sango.Log.Warning($"剧本[{ShortScenario.Cur?.Id}] 数据不完整：{fieldName} 缺失或为 null，已按空集合处理");
            return new SangoObjectSet<T>();
        }
        #endregion Data
        public static ShortScenario Cur { get; private set; }
        internal static void ForgetPreview(string path)
        {
            if (CustomScenarioFiles.SameFile(Cur?.FilePath, path)) Cur = null;
        }
        public static List<ShortScenario> all_scenario_info_list = new List<ShortScenario>();
        public static ShortScenario CurSelected { get; set; }
        public string ModName { internal set; get; }

        /// <summary>模组一致性是否已经算过(延迟计算,见 EnsureModsState)</summary>
        bool modsStateReady;
        /// <summary>内部缓存:模组是否不一致</summary>
        bool modsDiffer;
        /// <summary>内部缓存:差异说明</summary>
        string modsDiffMessage;

        /// <summary>
        /// 存档记录的模组列表与"当前启用的模组"是否不一致。
        /// 仅在存档(<see cref="ScenarioInfo.isSave"/>)上有意义;
        /// 不一致时读档界面只展示基础信息(不解析地图/势力),并且必须玩家确认后才尝试加载。
        ///
        /// 注意:这里必须是"用时才算"的延迟计算 —— 存档列表在启动时(<see cref="Sango.Core.Player.Player.Init"/>)
        /// 就被扫描了,而那时 <see cref="Sango.Mod.ModManager.InitMods"/> 还没执行、启用列表还是空的,
        /// 提前比对会把所有存档都误判成"模组不一致"。
        /// </summary>
        public bool ModsDiffer
        {
            get
            {
                EnsureModsState();
                return modsDiffer;
            }
        }

        /// <summary>
        /// 模组差异说明(中文,面向玩家),一致时为 null
        /// </summary>
        public string ModsDiffMessage
        {
            get
            {
                EnsureModsState();
                return modsDiffMessage;
            }
        }

        /// <summary>
        /// 让模组一致性状态失效,下次访问 <see cref="ModsDiffer"/> 时重新计算。
        /// 存档刚保存完、或模组列表变化后调用。
        /// </summary>
        public void RefreshModsState()
        {
            modsStateReady = false;
            modsDiffer = false;
            modsDiffMessage = null;
        }

        /// <summary>
        /// 延迟计算"存档记录的模组"与"当前启用模组"的差异。
        /// 只使用文件头部的 Info,不触发地图/势力解析。
        /// </summary>
        void EnsureModsState()
        {
            if (modsStateReady)
                return;
            modsStateReady = true;
            modsDiffer = false;
            modsDiffMessage = null;

            // 只有存档才有"当时的模组环境"这一概念;剧本定义文件不参与对比
            if (Info == null || !Info.isSave)
                return;

            string message;
            if (!Sango.Mod.ModManager.Instance.MatchSavedMods(Info.mods, out message))
            {
                modsDiffer = true;
                modsDiffMessage = message;
            }
        }

        public string FilePath { internal set; get; }
        Task task;
        public bool loadOK = false;
        /// <summary>上一次 LoadContent 是否因文件损坏 / JSON 截断而失败（UI 据此提示，不再继续渲染）</summary>
        public bool loadFailed = false;
        public bool loadFullPersons = false;

        ShortScenario()
        {

        }

        /// <summary>
        /// 直接从内存中的 <see cref="ScenarioInfo"/> 构造一个"存档列表用"的短剧本。
        ///
        /// 避免"存完盘再打开文件把 Info 读一遍"的冗余 IO：刚写出的存档，其 Info 就是内存里这一份。
        /// 只填 Info（以及 Name / FilePath）：正文（forceSet / personSet / citySet）仍由
        /// <see cref="LoadContent"/> 在真正需要时惰性读取，行为与走文件构造完全一致。
        /// </summary>
        /// <param name="info">存档当时的信息快照（调用方应传入副本，避免与进行中的剧本共享引用）</param>
        /// <param name="filePath">存档文件路径</param>
        public static ShortScenario FromInfo(ScenarioInfo info, string filePath)
        {
            ShortScenario scenario = new ShortScenario();
            scenario.FilePath = filePath;
            scenario.Info = info;
            scenario.Name = info != null ? info.name : null;
            scenario.loadOK = false;
            // 刚保存出来的存档,其 Info 已记录当前模组;这里同样刷新一次,保证列表颜色立即正确
            scenario.RefreshModsState();
            return scenario;
        }

        public ShortScenario Copy()
        {
            ShortScenario scenario = new ShortScenario()
            {
                Info = Info,
                FilePath = FilePath,
                CommonData = CommonData,
                Map = Map,
            };
            citySet.ForEach(x => scenario.citySet.Add(x.Copy()));
            forceSet.ForEach(x => scenario.forceSet.Add(x.Copy()));
            personSet.ForEach(x => scenario.personSet.Add(x.Copy()));
            return scenario;
        }

        public ShortScenario(string filePath)
        {
            this.FilePath = filePath;
            LoadInfo();
            // LoadContent();
            loadOK = false;
        }

        /// <summary>
        /// 不读任何文件的构造：**仅用于原版（.s11）剧本**。
        ///
        /// 原版剧本没有 Sango 的 JSON，若走 ShortScenario(string) 会触发 LoadInfo 的
        /// JSON 解析并刷一条"存档信息读取失败"错误日志。Info 由 AddFromOpen311 填充。
        /// </summary>
        ShortScenario(bool skipLoad)
        {
            loadOK = false;
        }

        public ShortScenario(string filePath, bool notask)
        {
            this.FilePath = filePath;
            LoadInfo();
            //if (!notask)
            //{
            //    LoadContent();
            //    loadOK = true;
            //}
            //else
            //{
            //    task = Task.Run(() =>
            //    {
            //        LoadContent();
            //        loadOK = true;
            //    });
            //}
        }

        public static ShortScenario Add(string path)
        {
            if (!File.Exists(path))
                return null;

            ShortScenario scenario = new ShortScenario(path);

            // 与 Scenario.Add 共用同一套覆盖逻辑：声明了 overrides 时替换同 tag/id 的已有摘要，
            // 保证剧本选择界面看到的 FilePath 就是最终生效（最后加载模组）的那份 JSON
            Scenario.AddWithOverride(all_scenario_info_list, s => s == null ? null : s.Info, scenario, scenario.Info);
            return scenario;
        }

        // ==================== 原版（三国志11 PK）剧本 ====================
        //
        // 原版剧本没有 Sango 的 JSON，只有 .s11 二进制。这里为其生成一个"摘要"
        // 挂进 all_scenario_info_list，剧本选择界面即可与普通剧本并列显示。
        // 真正开局时由 Scenario.StartOpen311Scenario 加载骨架 JSON 再覆盖数值。

        /// <summary>原版剧本文本（ScenXXX.S11）；null = 不是原版剧本</summary>
        public string Open311ScenPath { get; private set; }

        /// <summary>原版静态表（Scenario.s11），提供城市名/设施/地形等</summary>
        public string Open311ScenarioPath { get; private set; }

        /// <summary>是否是原版剧本</summary>
        public bool IsOpen311 { get { return !string.IsNullOrEmpty(Open311ScenPath); } }

        /// <summary>
        /// 用原版数据填 <see cref="forceSet"/> / <see cref="citySet"/> 摘要。
        ///
        /// 【为什么需要】选剧本界面（UIScenarioSelect.ShowScenario → UpdateMap）会遍历
        /// citySet 画城市点位，并按 city.BelongForceId 查 forceSet 取势力配色。
        /// 原版剧本若不填，这两个集合为空 → 地图上不显示任何城市。
        ///
        /// 【对应原版】ScenSummary 提供 剧本名/说明/城市颜色与坐标/势力难度与说明；
        /// 这里的归属（district → force）与坐标来自 Scenario 段与 Building 段。
        /// </summary>
        void BuildOpen311Summary()
        {
            Open311ScenarioData data = new Open311ScenarioData();
            string error;
            if (!Open311ScenarioParser.ParseScen(Open311ScenPath, data, out error))
            {
                Log.Warning($"原版剧本摘要解析失败：{error}");
                return;
            }
            if (!string.IsNullOrEmpty(Open311ScenarioPath))
                Open311ScenarioParser.ParseScenario(Open311ScenarioPath, data, out error);

            // ---------------- 势力 ----------------
            for (int i = 0; i < data.Forces.Count; i++)
            {
                Open311ForceData f = data.Forces[i];
                if (f.Kunshu < 0) continue;                  // 空势力

                ShortForce sf = new ShortForce();
                sf.Id = i + 1;
                sf.Governor = f.Kunshu + 1;
                sf.Counsellor = f.Gunshi >= 0 ? f.Gunshi + 1 : 0;
                sf.Flag = f.Color + 1;                       // CommonData.Flags 从 1 开始
                sf.Nation = f.Kokugou >= 0 ? f.Kokugou + 1 : 0;
                sf.TitleId = f.Title >= 0 ? f.Title + 1 : 0;

                // 君主名（供 ShortForce.Name 显示；personSet 在第 3 趟统一填，
                // 因为君主的 BelongCityId 需要先有 citySet 才能定出"首都"）
                if (f.Kunshu < data.Persons.Count)
                {
                    Open311PersonData k = data.Persons[f.Kunshu];
                    sf.Name = k.FamilyName + k.GivenName;
                }

                forceSet.Add(sf);
            }

            // ---------------- 城市（只填 42 座城，关/港不在预览里画）----------------
            for (int i = 0; i < data.Cities.Count && i < data.Buildings.Count; i++)
            {
                Open311CityData c = data.Cities[i];
                Open311BuildingData b = data.Buildings[i];

                ShortCity sc = new ShortCity();
                sc.Id = i + 1;
                sc.BuildingType = 1;                         // 1 = 城
                sc.x = b.PosX + Open311ScenarioImporter.MapOffset;
                sc.y = b.PosY + Open311ScenarioImporter.MapOffset;
                sc.troops = (int)c.Troops;
                sc.gold = (int)c.Gold;
                sc.food = (int)c.Food;
                if (i < data.CityInfos.Count)
                    sc.Name = data.CityInfos[i].Name;

                // 归属：city.district → district.force → Sango 势力 Id（+1）
                if (c.District >= 0 && c.District < data.Districts.Count)
                {
                    int forceId = data.Districts[c.District].Force;
                    sc.BelongForceId = forceId >= 0 ? forceId + 1 : 0;
                }

                citySet.Add(sc);
            }

            // ---------------- 君主 / 军师（第 3 趟）----------------
            // 势力详情界面会读 personSet[Governor].BelongCityId 再查 citySet 取"都城名"，
            // 所以这里必须把君主挂到该势力真正拥有的某座城上（取 Id 最小的城当都城）。
            for (int i = 0; i < data.Forces.Count; i++)
            {
                Open311ForceData f = data.Forces[i];
                if (f.Kunshu < 0) continue;

                int capitalId = 0;
                foreach (ShortCity c in citySet)
                {
                    if (c == null || c.BelongForceId != i + 1 || c.BuildingType != 1) continue;
                    capitalId = c.Id;
                    break;
                }

                if (f.Kunshu < data.Persons.Count)
                {
                    Open311PersonData k = data.Persons[f.Kunshu];
                    AddSummaryPerson(f.Kunshu + 1, k.FamilyName + k.GivenName, capitalId);
                }
                if (f.Gunshi >= 0 && f.Gunshi < data.Persons.Count)
                {
                    Open311PersonData g = data.Persons[f.Gunshi];
                    AddSummaryPerson(f.Gunshi + 1, g.FamilyName + g.GivenName, capitalId);
                }
            }
        }

        /// <summary>
        /// 往 personSet 里放一条"只带名字"的摘要（君主 / 军师）。
        ///
        /// 【为什么要填】UIScenarioForceSelect.SetSelectedForceName 会读
        /// `scenario.personSet[force.Governor]` 取君主名显示；personSet 为空时下标越界。
        /// 这里只放势力选择界面真正会读到的少数几个人，不是完整武将表。
        /// </summary>
        void AddSummaryPerson(int id, string name, int belongCityId)
        {
            if (id <= 0 || string.IsNullOrEmpty(name)) return;

            ShortPerson p = new ShortPerson();
            p.Id = id;
            p.Name = name;
            p.BelongCityId = belongCityId;
            personSet.Add(p);
        }

        /// <summary>
        /// 从原版 .s11 生成剧本摘要（不读 JSON、不解析全部对象，只取 ScenSummary 段）。
        /// </summary>
        /// <param name="scenS11Path">ScenXXX.S11 完整路径</param>
        /// <param name="scenarioS11Path">同一版本目录下的 Scenario.s11 完整路径（可为 null）</param>
        public static ShortScenario AddFromOpen311(string scenS11Path, string scenarioS11Path)
        {
            if (!File.Exists(scenS11Path)) return null;

            Open311ScenarioData data = new Open311ScenarioData();
            string error;
            if (!Open311ScenarioParser.ParseScen(scenS11Path, data, out error))
            {
                Log.Warning($"原版剧本解析失败：{scenS11Path} -> {error}");
                return null;
            }

            // 不读 JSON（原版文件不是 JSON），Info 直接用 ScenSummary 重建
            ShortScenario sc = new ShortScenario(true);
            sc.FilePath = scenS11Path;
            sc.Open311ScenPath = scenS11Path;
            sc.Open311ScenarioPath = scenarioS11Path;
            sc.Info = new ScenarioInfo();

            // id 与普通剧本的 id 段错开，且保证唯一。
            // 不能用 data.Number：PK 版部分剧本重编号，会出现两个剧本 Number 相同（如 Scen014/015）。
            sc.Info.id = 1000 + all_scenario_info_list.Count;
            sc.Info.name = data.ScenName;
            sc.Info.description = data.ScenDesc;
            sc.Info.year = data.StartYear;
            sc.Info.startYear = data.StartYear;
            sc.Info.month = data.StartMonth;
            sc.Info.day = data.StartDay;
            sc.Info.mapType = "DefaultMap";
            sc.Info.type = 1;
            sc.Info.priority = 0;
            sc.Name = data.ScenName;
            sc.ModName = "<color=#66ccff>原版</color>";

            all_scenario_info_list.Add(sc);
            return sc;
        }

        public void LoadInfo()
        {
            LoadInfo(FilePath);
        }
        public void LoadInfo(string path)
        {
            FilePath = path;

            // 只读文件头部的 Info 段,不解析地图/势力/武将。
            // 这里必须做异常保护:存档损坏(JSON 截断/被改坏)时不能让整个存档列表初始化直接抛出去,
            // 否则玩家一进读档界面就整个界面打不开。
            try
            {
                using (StreamReader file = System.IO.File.OpenText(FilePath))
                using (JsonTextReader reader = new JsonTextReader(file))
                {
                    while (reader.Read()) // Advances to the next token in the JSON stream.
                    {
                        if (reader.TokenType == JsonToken.StartObject) // Check for start of an object in the JSON stream.
                        {
                            if (!string.IsNullOrEmpty(reader.Path) && reader.Path == "Info")
                            {
                                Info = JsonSerializer.CreateDefault().Deserialize<ScenarioInfo>(reader); // Deserialize the object.
                                // 回填 JSON 原始 id，供 overrides 覆盖匹配使用（Info.id 之后可能被模组偏移）
                                if (Info != null)
                                    Info.sourceId = Info.id;
                                Name = Info != null ? Info.name : null;
                                RefreshModsState();
                                return;
                            }
                        }
                    }
                }
            }
            catch (System.Exception e)
            {
                Info = null;
                Name = null;
                RefreshModsState();
                Sango.Log.Error($"存档信息读取失败(文件可能已损坏): {path} {e.Message}");
            }
        }

        public void LoadContent()
        {
            LoadContent(FilePath);
        }

        public void LoadContent(string path)
        {
            if (loadOK) return;

            // ---------------- 原版（.s11）剧本 ----------------
            // 原版剧本不是 Sango 的 JSON，不能走下面的流式反序列化。
            // 这里只准备"剧本列表预览"需要的最小内容（通用数据 + 地图信息），
            // 真正的势力/城池/武将数值在开局时由 Scenario.CreateFromOpen311 解析 .s11 得到。
            if (IsOpen311)
            {
                Cur = this;
                if (CommonData == null)
                    CommonData = GameData.Instance.LoadCommonData();

                // 地图固定 DefaultMap。必须走 Init（而不是手工填字段）：
                // Init 会从 Map/DefaultMap.bin 头读出 Width/Height/GridSize/WorkContent，
                // 并创建 HexWorld —— 后者是 Coords2Position 的前提，缺了会空引用。
                Map = new ShortMap();
                Map.Init(this);

                // 摘要：对应原版 ScenSummary（剧本名/说明/城市颜色与坐标/势力难度与说明）。
                // 这里直接从 .s11 解析出来，供"选剧本"界面预览地图上的城市点位与势力配色。
                BuildOpen311Summary();

                loadOK = true;
                return;
            }

            Cur = this;
            loadFailed = false;
            if (CommonData == null)
                CommonData = GameData.Instance.LoadCommonData();

            //if (Variables == null)
            //    Variables = new ScenarioVariables();

            // ---------------- 预览缓存（参考地图路线多路缓存）----------------
            // 第一次解析源文件后把"预览真正需要的字段"落盘（ShortScenarioCache），
            // 之后同一文件（长度 + 修改时间不变）优先读缓存，跳过整份 JSON 的 token 扫描。
            // 缓存不可用 / 失效 / 内容残缺时静默退回下面的源文件解析，并在那里重新生成。
            System.Diagnostics.Stopwatch stopwatch = System.Diagnostics.Stopwatch.StartNew();
            bool fromCache = ShortScenarioCache.TryLoad(path,
                out SangoObjectSet<ShortForce> cachedForceSet,
                out SangoObjectSet<ShortPerson> cachedPersonSet,
                out SangoObjectSet<ShortCity> cachedCitySet);
            if (fromCache)
            {
                forceSet = cachedForceSet;
                personSet = cachedPersonSet;
                citySet = cachedCitySet;
            }

            if (!fromCache)
            {
                // 缓存不可用：退回源文件解析（第一次走的就是这里，解析成功后落缓存）
                if (!LoadContentFromSource(path))
                    return;
            }

            //JsonConvert.PopulateObject(File.ReadAllText(FilePath), this);

            // 玩家确定
            if (Info.playerForceList != null && Info.playerForceList.Length > 0)
            {
                for (int m = 0; m < forceSet.Count; m++)
                {
                    ShortForce force = forceSet[m];
                    if (force != null)
                    {
                        for (int k = 0; k < Info.playerForceList.Length; k++)
                        {
                            if (Info.playerForceList[k] == force.Id)
                            {
                                force.IsPlayer = true;
                                break;
                            }
                        }
                    }
                }
            }

            ShortMap targetMap = ShortMap.GetMap(Info.mapType);
            if (targetMap == null)
            {
                Map = new ShortMap();
                Map.Init(this);
                ShortMap.all_map_info_list.Add(Map);
            }
            else
                Map = targetMap;

            loadOK = true;

            // 第一次从源文件解析成功：把这份预览摘要落成缓存，下次同一文件直接读缓存。
            // 从缓存加载的场景不再回写（无意义 IO）；数据不全 / 已扩容成全量武将时
            // CreateSnapshot 会返回 null（见 ShortScenarioCache），保存随即被忽略。
            if (!fromCache)
                ShortScenarioCache.SaveAsync(ShortScenarioCache.CreateSnapshot(this, path));

            stopwatch.Stop();
            Sango.Log.Info($"[剧本预览] {Name} 来源={(fromCache ? "缓存" : "源文件")} 用时="
                + stopwatch.Elapsed.TotalMilliseconds.ToString("F1") + "ms | 势力=" + forceSet.DataCount
                + " 武将=" + personSet.DataCount + " 城池=" + citySet.DataCount,
                Sango.Log.LogType.World);
        }

        /// <summary>
        /// 从源文件（剧本 / 存档 JSON）解析预览摘要：势力、主公军师、城池。
        ///
        /// 【为什么要单独成方法】LoadContent 现在有"缓存 / 源文件"两条来源，
        /// 解析口径必须与缓存内容（ShortScenarioCache 的快照）严格一致 ——
        /// 抽出来才能保证两条路径写读的是同一份字段集合，也便于对照排查。
        ///
        /// 【口径】
        ///   · 使用自定义 JsonConverter&lt;T&gt; 实现的零反射、最高速反序列化路径
        ///     （ShortScenarioConverters.cs），不依赖反射 / JObject / Populate；
        ///   · 只需手动流式扫描顶级属性名（forceSet / personSet / citySet），
        ///     其余字段由 reader.Skip() 一次性跳过；
        ///   · forceSet 加载完毕后收集所有势力的 Governor/Counsellor ID，
        ///     personSet 仅解析这些主公/军师，其余 entry 通过 reader.Skip() 零开销跳过。
        /// </summary>
        /// <param name="path">源文件路径（仅用于日志）</param>
        /// <returns>true = 解析完成；false = 文件损坏（已置 loadFailed，调用方须中止）</returns>
        bool LoadContentFromSource(string path)
        {
            // =====================================================================
            //  使用自定义 JsonConverter<T> 实现的零反射、最高速反序列化路径。
            //  - ShortForce / ShortPerson / ShortCity 均通过手写 token 解析完成
            //    （ShortScenarioConverters.cs），不依赖反射 / JObject / Populate。
            //  - 字典本身的反序列化由 JsonSerializer 自动使用已注册的值转换器，
            //    整个分支没有反射调用。
            //  - 只需手动流式扫描顶级属性名（forceSet / personSet / citySet），
            //    其余字段由 reader.Skip() 一次性跳过。
            //  - forceSet 加载完毕后，收集所有势力的 Governor/Counsellor ID，
            //    personSet 使用 ShortPersonSetConverter 仅解析这些主公/军师，
            //    其余 entry 通过 reader.Skip() 零开销跳过。
            // =====================================================================
            JsonSerializer serializer = JsonSerializer.CreateDefault();
            serializer.Converters.Add(new ShortForceConverter());
            serializer.Converters.Add(new ShortPersonConverter());
            serializer.Converters.Add(new ShortCityConverter());

            // 主公/军师武将 ID 集合，forceSet 加载完后填充
            HashSet<int> mainPersonIds = null;

            try
            {
                using (StreamReader file = System.IO.File.OpenText(FilePath))
                using (JsonTextReader reader = new JsonTextReader(file))
                {
                    bool personSetLoaded = false;
                    while (!personSetLoaded && reader.Read()) // 流式推进，零反射定位目标属性
                    {
                        // 只对顶级属性名感兴趣，其余 token（StartObject / EndObject / 标量等）一律跳过
                        if (reader.TokenType != JsonToken.PropertyName)
                            continue;

                        string propName = (string)reader.Value;
                        switch (propName)
                        {
                            case "forceSet":
                                // 推进到值（StartObject），反序列化字典
                                if (reader.Read() && reader.TokenType == JsonToken.StartObject)
                                {
                                    ShortForceSetConverter filter = new ShortForceSetConverter();
                                    forceSet = (SangoObjectSet<ShortForce>)filter.ReadJson(
                                            reader, typeof(SangoObjectSet<ShortForce>), null, serializer);
                                }

                                // 收集所有势力的主公（Governor）与军师（Counsellor）ID
                                if (forceSet != null)
                                {
                                    mainPersonIds = new HashSet<int>();
                                    forceSet.ForEach(force =>
                                    {
                                        if (force.Governor != 0) mainPersonIds.Add(force.Governor);
                                        if (force.Counsellor != 0) mainPersonIds.Add(force.Counsellor);
                                    });
                                }
                                break;
                            case "personSet":
                                if (reader.Read() && reader.TokenType == JsonToken.StartObject)
                                {
                                    ShortPersonSetConverter filter = new ShortPersonSetConverter(mainPersonIds);
                                    personSet = (SangoObjectSet<ShortPerson>)filter.ReadJson(
                                        reader, typeof(SangoObjectSet<ShortPerson>), null, serializer);
                                }
                                // personSet 是最后一个真正需要的目标，加载完成即可跳出
                                personSetLoaded = true;
                                break;
                            case "citySet":
                                if (reader.Read() && reader.TokenType == JsonToken.StartObject)
                                {
                                    ShortCitySetConverter filter = new ShortCitySetConverter();
                                    citySet = (SangoObjectSet<ShortCity>)filter.ReadJson(
                                            reader, typeof(SangoObjectSet<ShortCity>), null, serializer);
                                }
                                break;
                            default:
                                // 跳过其他字段（Info / Map / Variables / CommonData 等）
                                reader.Skip();
                                break;
                        }
                    }
                }
            }
            catch (System.Exception e)
            {
                // 存档 / 剧本被截断（典型：JsonReaderException: Unterminated string，
                // Path 'personSet.16593.Brother'）时，原实现会直接把异常抛到 UI 层；
                // 这里标记失败并保留 Info（文件头通常仍可读），让存档列表显示"损坏"而不是崩界面。
                loadFailed = true;
                loadOK = false;
                Sango.Log.Error($"存档预览解析失败(文件可能已损坏): {path}\n{e.GetType().Name}: {e.Message}",
                    Sango.Log.LogType.World);
                return false;
            }

            return true;
        }

        public void LoadFullPersonContent()
        {
            if (loadFullPersons) return;
            Cur = this;

            // =====================================================================
            //  使用自定义 JsonConverter<T> 实现的零反射、最高速反序列化路径。
            //  - ShortForce / ShortPerson / ShortCity 均通过手写 token 解析完成
            //    （ShortScenarioConverters.cs），不依赖反射 / JObject / Populate。
            //  - 字典本身的反序列化由 JsonSerializer 自动使用已注册的值转换器，
            //    整个分支没有反射调用。
            //  - 只需手动流式扫描顶级属性名（forceSet / personSet / citySet），
            //    其余字段由 reader.Skip() 一次性跳过。
            //  - forceSet 加载完毕后，收集所有势力的 Governor/Counsellor ID，
            //    personSet 使用 ShortPersonSetConverter 仅解析这些主公/军师，
            //    其余 entry 通过 reader.Skip() 零开销跳过。
            // =====================================================================
            // 【防御】自建/Mod 剧本的 personSet 可能被手工改坏（典型：命令数组里写了全角逗号，
            // JsonReaderException: Path 'personSet.170.command[3]'）。原实现会把异常直接抛到 UI，
            // 整个"选择剧本"流程崩溃；这里标记 loadFailed 并保留 Info，让上层按"剧本损坏"处理。
            try
            {
                JsonSerializer serializer = JsonSerializer.CreateDefault();
                serializer.Converters.Add(new ShortPersonConverter());

                // 主公/军师武将 ID 集合，forceSet 加载完后填充
                HashSet<int> mainPersonIds = null;

                using (StreamReader file = System.IO.File.OpenText(FilePath))
                using (JsonTextReader reader = new JsonTextReader(file))
                {
                    bool personSetLoaded = false;
                    while (!personSetLoaded && reader.Read()) // 流式推进，零反射定位目标属性
                    {
                        // 只对顶级属性名感兴趣，其余 token（StartObject / EndObject / 标量等）一律跳过
                        if (reader.TokenType != JsonToken.PropertyName)
                            continue;

                        string propName = (string)reader.Value;
                        switch (propName)
                        {
                            case "personSet":
                                if (reader.Read() && reader.TokenType == JsonToken.StartObject)
                                {
                                    // 没有 forceSet 时退回全量加载
                                    ShortPersonSetConverter filter = new ShortPersonSetConverter(null);
                                    personSet = (SangoObjectSet<ShortPerson>)filter.ReadJson(
                                        reader, typeof(SangoObjectSet<ShortPerson>), null, serializer);
                                }
                                // personSet 是最后一个真正需要的目标，加载完成即可跳出
                                personSetLoaded = true;
                                break;
                            default:
                                // 跳过其他字段（Info / Map / Variables / CommonData 等）
                                reader.Skip();
                                break;
                        }
                    }
                }
                loadFullPersons = true;
            }
            catch (System.Exception e)
            {
                loadFailed = true;
                loadOK = false;
                Sango.Log.Error($"剧本武将数据解析失败(文件可能已损坏): {FilePath}\n{e.GetType().Name}: {e.Message}",
                    Sango.Log.LogType.World);
            }
        }

        public string GetIDName()
        {
            ScenarioInfo scenarioInfo = Info;
            return $" {scenarioInfo.id}. {scenarioInfo.year}年 {scenarioInfo.month}月 {scenarioInfo.name}";
        }

        public string GetDateName()
        {
            ScenarioInfo scenarioInfo = Info;
            return $"{scenarioInfo.year}年 {scenarioInfo.month}月 {scenarioInfo.name}";
        }

        public string GetModIDName(string mod)
        {
            ScenarioInfo scenarioInfo = Info;
            return $" {scenarioInfo.id}. {scenarioInfo.year}年 {scenarioInfo.month}月 {scenarioInfo.name}<{mod}>";
        }

        bool needUpdateAppendInfo = true;
        public void NeedUpdateAppendInfo()
        {
            needUpdateAppendInfo = true;
        }
        int _AppendPersonCount;
        int _AssignedPersonCount;
        int _AppendForceCount;
        void UpdateAppendInfo()
        {
            if (!needUpdateAppendInfo)
                return;
            needUpdateAppendInfo = false;
            _AppendPersonCount = 0;
            _AssignedPersonCount = 0;
            _AppendForceCount = 0;
            for (int i = 1; i < personSet.Count; i++)
            {
                ShortPerson shortPerson = personSet[i];
                if (shortPerson != null)
                {
                    if (shortPerson.PersonLib != null)
                    {
                        _AppendPersonCount++;
                        if (shortPerson.BelongCityId > 0)
                            _AssignedPersonCount++;
                    }
                }
            }
            for (int i = 1; i < forceSet.Count; i++)
            {
                ShortForce shortPerson = forceSet[i];
                if (shortPerson != null)
                {
                    if (shortPerson.IsAppend)
                    {
                        _AppendForceCount++;
                    }
                }
            }
        }

        public int AppendPersonCount
        {
            get
            {
                UpdateAppendInfo();
                return _AppendPersonCount;
            }
        }

        public int AssignedPersonCount
        {
            get
            {
                UpdateAppendInfo();
                return _AssignedPersonCount;
            }
        }
        public int AppendForceCount
        {
            get
            {
                UpdateAppendInfo();
                return _AppendForceCount;
            }
        }

        /// <summary>
        /// 查找一个未被占用的旗帜。
        /// </summary>
        public int FindEmptyFlag()
        {
            List<int> used_list = new List<int>();
            forceSet.ForEach(x => used_list.Add(x.Flag));

            for (int i = CommonData.Flags.Count; i > 0; i--)
            {
                Flag flag = CommonData.Flags[i];
                if (flag != null && !used_list.Contains(flag.Id))
                {
                    return flag.Id;
                }
            }
            return 0;
        }
    }


    public class ShortForceSortFunction : Singleton<ShortForceSortFunction>
    {
        public delegate string PersonValueStrGet(ShortForce person);
        public delegate int PersonValueGet(ShortForce person);
        public delegate int PersonSortFunc(ShortForce person1, ShortForce person2);

        /// <summary>
        /// 获取Person对象属性值的object类型代理
        /// </summary>
        /// <param name="person">武将对象</param>
        /// <returns>属性值</returns>
        public delegate object PersonValueObjGet(ShortForce person);

        /// <summary>
        /// 设置Person对象属性值的代理
        /// </summary>
        /// <param name="person">武将对象</param>
        /// <param name="value">新的属性值</param>
        public delegate void PersonValueObjSet(ShortForce person, object value);

        public class SortTitle : ObjectSortTitle
        {
            public PersonValueStrGet valueGetCall;
            public PersonSortFunc personSortFunc;
            public PersonValueObjGet valueObjGet;
            public PersonValueObjSet valueObjSet;

            public override object GetValue(SangoObject obj)
            {
                return valueObjGet?.Invoke((ShortForce)obj);
            }

            public override void SetValue(SangoObject obj, object value)
            {
                valueObjSet?.Invoke((ShortForce)obj, value);
            }

            public override string GetValueStr(SangoObject obj)
            {
                return valueGetCall.Invoke((ShortForce)obj);
            }

            public override int Sort(SangoObject a, SangoObject b)
            {
                return personSortFunc.Invoke((ShortForce)a, (ShortForce)b);
            }

            public SortTitle Copy()
            {
                return new SortTitle
                {
                    name = name,
                    alignment = alignment,
                    width = width,
                    isNameColumn = isNameColumn,
                    nameExtraChars = nameExtraChars,
                    valueGetCall = valueGetCall,
                    personSortFunc = personSortFunc,
                    valueObjGet = valueObjGet,
                    valueObjSet = valueObjSet,
                    editType = editType,
                    dataSetType = dataSetType,
                    minValue = minValue,
                    maxValue = maxValue,
                    customData = customData,
                };
            }
        }

        public static SortTitle SortByName(ShortScenario scenario)
        {

            return new SortTitle
            {
                isNameColumn = true,        // 名字列：宽度按剧本参数"名字最大支持字数"计算(1.05×字数)
                name = "势力",
                width = 3.00f,
                // 君主数据缺失（剧本数据不完整 / 自建势力尚未指定君主）时用占位名，避免列表渲染崩溃
                valueGetCall = x =>
                {
                    ShortPerson person = scenario != null && scenario.personSet != null
                        ? scenario.personSet.Get(x.Governor)
                        : null;
                    return person != null ? person.Name : $"势力{x.Id}";
                },
                personSortFunc = (a, b) => a.Governor.CompareTo(b.Governor),
                valueObjGet = x => x.Governor,
                valueObjSet = null,
            };
        }

        /// <summary>统计某势力的武将数量（按 ShortPerson.BelongForceId 归属现算，不依赖展示缓存）</summary>
        static int CountPerson(ShortScenario scenario, int forceId)
        {
            int count = 0;
            if (scenario != null && scenario.personSet != null)
            {
                scenario.personSet.ForEach(p =>
                {
                    if (p.BelongForceId == forceId)
                        count++;
                });
            }
            return count;
        }

        /// <summary>
        /// 统计某势力的都市数量与资金 / 粮食 / 士兵合计（现算，不依赖展示缓存）。
        /// 自建势力（IsAppend）的城池尚未落地，按每城基准值估算。
        /// </summary>
        static void CollectForceStats(ShortScenario scenario, ShortForce force,
            out int cityCount, out int totalGold, out int totalFood, out int totalTroops)
        {
            cityCount = 0;
            totalGold = 0;
            totalFood = 0;
            totalTroops = 0;
            if (scenario == null || force == null || scenario.citySet == null)
                return;

            // out 参数不能在 lambda 里捕获，这里用局部变量累计后再统一赋值
            int count = 0;
            int gold = 0;
            int food = 0;
            int troops = 0;
            scenario.citySet.ForEach(c =>
            {
                if (c.BelongForceId == force.Id)
                {
                    count++;
                    troops += c.troops;
                    gold += c.gold;
                    food += c.food;
                }
            });

            if (force.IsAppend)
            {
                troops = count * 10000 + 10000;
                gold = count * 4000;
                food = count * 40000;
            }

            cityCount = count;
            totalGold = gold;
            totalFood = food;
            totalTroops = troops;
        }

        public static SortTitle SortByPersonCount(ShortScenario scenario)
        {

            return new SortTitle()
            {
                name = "武将",
                width = 1.40f,
                valueGetCall = x => CountPerson(scenario, x.Id).ToString(),
                // 排序必须现算：列表只渲染可见行，缓存值在未渲染过的势力上还是旧值
                personSortFunc = (a, b) => CountPerson(scenario, a.Id).CompareTo(CountPerson(scenario, b.Id)),
                valueObjGet = x => CountPerson(scenario, x.Id),
                valueObjSet = null,
            };
        }

        public static SortTitle SortByCityCount(ShortScenario scenario)
        {

            return new SortTitle()
            {
                name = "都市",
                width = 1.40f,
                valueGetCall = x =>
                {
                    CollectForceStats(scenario, x, out int cityCount, out _, out _, out _);
                    return cityCount.ToString();
                },
                personSortFunc = (a, b) =>
                {
                    CollectForceStats(scenario, a, out int aCount, out _, out _, out _);
                    CollectForceStats(scenario, b, out int bCount, out _, out _, out _);
                    return aCount.CompareTo(bCount);
                },
                valueObjGet = x =>
                {
                    CollectForceStats(scenario, x, out int cityCount, out _, out _, out _);
                    return cityCount;
                },
                valueObjSet = null,
            };
        }

        public static SortTitle SortByTotalGold(ShortScenario scenario)
        {

            return new SortTitle()
            {
                name = "资金",
                width = 5.00f,
                valueGetCall = x =>
                {
                    CollectForceStats(scenario, x, out _, out int gold, out _, out _);
                    return gold.ToString();
                },
                personSortFunc = (a, b) =>
                {
                    CollectForceStats(scenario, a, out _, out int aGold, out _, out _);
                    CollectForceStats(scenario, b, out _, out int bGold, out _, out _);
                    return aGold.CompareTo(bGold);
                },
                valueObjGet = x =>
                {
                    CollectForceStats(scenario, x, out _, out int gold, out _, out _);
                    return gold;
                },
                valueObjSet = null,
            };
        }

        public static SortTitle SortByTotalFood(ShortScenario scenario)
        {

            return new SortTitle()
            {
                name = "粮食",
                width = 5.00f,
                valueGetCall = x =>
                {
                    CollectForceStats(scenario, x, out _, out _, out int food, out _);
                    return food.ToString();
                },
                personSortFunc = (a, b) =>
                {
                    CollectForceStats(scenario, a, out _, out _, out int aFood, out _);
                    CollectForceStats(scenario, b, out _, out _, out int bFood, out _);
                    return aFood.CompareTo(bFood);
                },
                valueObjGet = x =>
                {
                    CollectForceStats(scenario, x, out _, out _, out int food, out _);
                    return food;
                },
                valueObjSet = null,
            };
        }

        public static SortTitle SortByTotalTroops(ShortScenario scenario)
        {

            return new SortTitle()
            {
                name = "士兵",
                width = 5.00f,
                valueGetCall = x =>
                {
                    CollectForceStats(scenario, x, out _, out _, out _, out int troops);
                    return troops.ToString();
                },
                personSortFunc = (a, b) =>
                {
                    CollectForceStats(scenario, a, out _, out _, out _, out int aTroops);
                    CollectForceStats(scenario, b, out _, out _, out _, out int bTroops);
                    return aTroops.CompareTo(bTroops);
                },
                valueObjGet = x =>
                {
                    CollectForceStats(scenario, x, out _, out _, out _, out int troops);
                    return troops;
                },
                valueObjSet = null,
            };
        }
    }
}
