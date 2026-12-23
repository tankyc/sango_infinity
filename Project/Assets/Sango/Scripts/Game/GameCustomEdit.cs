using Newtonsoft.Json;
using Sango.Loader;
using Sango.Mod;
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Sango.Core
{
    public class GameCustomEdit : Singleton<GameCustomEdit>
    {
        /// <summary>
        /// 容貌区间性别分类
        /// </summary>
        public enum HeadSexType
        {
            /// <summary>男性容貌</summary>
            Male = 0,
            /// <summary>女性容貌</summary>
            Female = 1,
            /// <summary>自定义容貌（新武将）</summary>
            Custom = 2
        }

        /// <summary>
        /// 容貌ID区间配置。
        /// 每个区间定义一段连续的容貌ID范围及其性别属性，
        /// 支持配置多段区间以覆盖不连续的自定义头像ID段。
        /// </summary>
        public class HeadIdRange
        {
            /// <summary>区间名称，如"标准男性"、"自定义女性"</summary>
            public string name;

            /// <summary>起始ID（包含）</summary>
            public int startId;

            /// <summary>结束ID（包含）</summary>
            public int endId;

            /// <summary>性别分类</summary>
            public HeadSexType sexType;
        }

        public class HeadEditData
        {
            [JsonProperty]
            public List<HeadIdRange> HeadIdRanges = new List<HeadIdRange>();

        }

        HeadEditData headEditData = new HeadEditData();

        /// <summary>
        /// 所有容貌数据链表。
        /// 按区间配置顺序生成，先男后女排列。
        /// </summary>
        public List<int> headDataList = new List<int>();

        public const int CustomFaceStartId = 50000;
        private static readonly string[] PortraitExtensions = { ".png", ".jpg", ".jpeg" };
        private static readonly Regex CustomFaceFileRegex = new Regex(@"^(\d+)_[12]\.(png|jpg|jpeg)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public int femaleStartIndex = 0;
        public int femaleEndIndex = 0;
        public int maleStartIndex = 0;

        public void LoadFaceData()
        {
            headEditData.HeadIdRanges.Clear();
            string file = Path.ContentRootPath + "/Data/FaceConfig.json";
            if (File.Exists(file))
            {
                HeadEditData data = new HeadEditData();
                Newtonsoft.Json.JsonConvert.PopulateObject(File.ReadAllText(file), data);
                if (data.HeadIdRanges != null)
                    headEditData.HeadIdRanges.AddRange(data.HeadIdRanges);
            }
            // mod在中间
            ModManager.Instance.EnumFiles("Data/FaceConfig.json", (System.Action<string>)(modFile =>
            {
                HeadEditData data = new HeadEditData();
                Newtonsoft.Json.JsonConvert.PopulateObject(File.ReadAllText(modFile), (object)data);
                if (data.HeadIdRanges != null)
                    headEditData.HeadIdRanges.AddRange(data.HeadIdRanges);
            }));
            // CustomEdit自建肖像配置最后加载
            HeadEditData customData = LoadCustomFaceConfig();
            if (customData.HeadIdRanges != null && customData.HeadIdRanges.Count > 0)
            {
                headEditData.HeadIdRanges.AddRange(customData.HeadIdRanges);
            }

            headDataList.Clear();
            HashSet<int> added = new HashSet<int>();
            maleStartIndex = 0;
            foreach (var range in headEditData.HeadIdRanges)
            {
                if (range == null) continue;
                if (range.sexType == HeadSexType.Male)
                {
                    for (int id = range.startId; id <= range.endId; id++)
                    {
                        if (added.Add(id))
                            headDataList.Add(id);
                    }
                }
            }
            femaleStartIndex = headDataList.Count;
            foreach (var range in headEditData.HeadIdRanges)
            {
                if (range == null) continue;
                if (range.sexType == HeadSexType.Female)
                {
                    for (int id = range.startId; id <= range.endId; id++)
                    {
                        if (added.Add(id))
                            headDataList.Add(id);
                    }
                }
            }
            femaleEndIndex = headDataList.Count;
            foreach (var range in headEditData.HeadIdRanges)
            {
                if (range == null) continue;
                if (range.sexType == HeadSexType.Custom)
                {
                    for (int id = range.startId; id <= range.endId; id++)
                    {
                        if (added.Add(id))
                            headDataList.Add(id);
                    }
                }
            }
        }

        private static string ResolveCustomEditRoot(string rootOverride)
        {
            return string.IsNullOrEmpty(rootOverride) ? Path.CustomEditRootPath : rootOverride;
        }

        public string GetCustomFaceConfigPath(string rootOverride = null)
        {
            return ResolveCustomEditRoot(rootOverride) + "/Data/FaceConfig.json";
        }

        public string GetCustomFaceHalfBodyPath(int headId, string rootOverride = null)
        {
            return ResolveCustomEditRoot(rootOverride) + $"/Assets/Face/{headId}_1.png";
        }

        public string GetCustomFaceAvatarPath(int headId, string rootOverride = null)
        {
            return ResolveCustomEditRoot(rootOverride) + $"/Assets/Face/{headId}_2.png";
        }

        public string GetCustomCriticalImagePath(int headId, string rootOverride = null)
        {
            return ResolveCustomEditRoot(rootOverride) + $"/Assets/CriticalImage/{headId}.png";
        }

        /// <summary>
        /// 容错读取 CustomEdit/Data/FaceConfig.json；不存在或损坏时返回空结构。
        /// </summary>
        public HeadEditData LoadCustomFaceConfig(string rootOverride = null)
        {
            HeadEditData data = new HeadEditData();
            string root = ResolveCustomEditRoot(rootOverride);
            if (string.IsNullOrEmpty(root))
                return data;

            string path = GetCustomFaceConfigPath(root);
            if (!System.IO.File.Exists(path))
                return data;

            try
            {
                string json = System.IO.File.ReadAllText(path);
                if (!string.IsNullOrWhiteSpace(json))
                    JsonConvert.PopulateObject(json, data);
                if (data.HeadIdRanges == null)
                    data.HeadIdRanges = new List<HeadIdRange>();
            }
            catch (Exception e)
            {
                Log.Warning($"读取自建 FaceConfig.json 失败，将按空配置处理: {path}, {e.Message}");
                data.HeadIdRanges = new List<HeadIdRange>();
            }
            return data;
        }

        /// <summary>
        /// 展开 CustomEdit/Data/FaceConfig.json 以及 CustomEdit/Assets/Face 中的全部本地自制肖像条目。
        /// 未登记在 FaceConfig.json 中的孤立本地图片也会以 Custom 分类列出，便于查看与删除。
        /// </summary>
        public List<(int headId, HeadSexType sexType)> GetCustomFaceEntries(string rootOverride = null)
        {
            var result = new List<(int headId, HeadSexType sexType)>();
            HeadEditData data = LoadCustomFaceConfig(rootOverride);
            HashSet<int> seen = new HashSet<int>();
            foreach (var range in data.HeadIdRanges)
            {
                if (range == null || range.endId < range.startId) continue;
                for (int id = range.startId; id <= range.endId; id++)
                {
                    if (seen.Add(id))
                        result.Add((id, range.sexType));
                }
            }

            string root = ResolveCustomEditRoot(rootOverride);
            if (!string.IsNullOrEmpty(root))
            {
                string faceDir = root + "/Assets/Face";
                if (System.IO.Directory.Exists(faceDir))
                {
                    try
                    {
                        string[] files = System.IO.Directory.GetFiles(faceDir);
                        for (int i = 0; i < files.Length; i++)
                        {
                            string name = System.IO.Path.GetFileName(files[i]);
                            Match m = CustomFaceFileRegex.Match(name);
                            if (m.Success && int.TryParse(m.Groups[1].Value, out int parsed) && parsed > 0 && seen.Add(parsed))
                                result.Add((parsed, HeadSexType.Custom));
                        }
                    }
                    catch (Exception e)
                    {
                        Log.Warning($"扫描本地自制肖像目录失败: {faceDir}, {e.Message}");
                    }
                }
            }

            result.Sort((a, b) => a.headId.CompareTo(b.headId));
            return result;
        }

        /// <summary>
        /// 判断指定容貌 ID 是否存在本地自制肖像（登记在 CustomEdit/Data/FaceConfig.json，或 CustomEdit 下存在对应图片文件）。
        /// </summary>
        public bool IsCustomFace(int headId, string rootOverride = null)
        {
            if (headId <= 0) return false;
            string root = ResolveCustomEditRoot(rootOverride);
            if (string.IsNullOrEmpty(root)) return false;

            HeadEditData customData = LoadCustomFaceConfig(root);
            foreach (var range in customData.HeadIdRanges)
            {
                if (range == null || range.endId < range.startId) continue;
                if (headId >= range.startId && headId <= range.endId)
                    return true;
            }

            for (int i = 0; i < PortraitExtensions.Length; i++)
            {
                string ext = PortraitExtensions[i];
                if (System.IO.File.Exists($"{root}/Assets/Face/{headId}_1{ext}")
                    || System.IO.File.Exists($"{root}/Assets/Face/{headId}_2{ext}")
                    || System.IO.File.Exists($"{root}/Assets/CriticalImage/{headId}{ext}"))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 获取当前自建武将库中正在使用指定容貌 ID 的武将名称列表。
        /// </summary>
        public List<string> GetCustomPersonNamesUsingHead(int headId)
        {
            var names = new List<string>();
            if (headId <= 0 || SelfScenarioAddon == null || SelfScenarioAddon.PersonLibrary == null)
                return names;

            SelfScenarioAddon.PersonLibrary.ForEach(p =>
            {
                if (p != null && p.headIconID == headId)
                {
                    string display = string.IsNullOrEmpty(p.Name) ? $"ID:{p.Id}" : p.Name;
                    names.Add(display);
                }
            });
            return names;
        }

        /// <summary>
        /// 分配下一个未占用的自建肖像 ID（自 CustomFaceStartId 起步）。
        /// </summary>
        public int AllocateNextCustomFaceId(string rootOverride = null)
        {
            HashSet<int> used = new HashSet<int>();
            int maxCustom = CustomFaceStartId - 1;

            for (int i = 0; i < headDataList.Count; i++)
            {
                int id = headDataList[i];
                used.Add(id);
                if (id >= CustomFaceStartId && id > maxCustom)
                    maxCustom = id;
            }

            HeadEditData customData = LoadCustomFaceConfig(rootOverride);
            foreach (var range in customData.HeadIdRanges)
            {
                if (range == null || range.endId < range.startId) continue;
                for (int id = range.startId; id <= range.endId; id++)
                {
                    used.Add(id);
                    if (id >= CustomFaceStartId && id > maxCustom)
                        maxCustom = id;
                }
            }

            string root = ResolveCustomEditRoot(rootOverride);
            if (!string.IsNullOrEmpty(root))
            {
                string faceDir = root + "/Assets/Face";
                if (System.IO.Directory.Exists(faceDir))
                {
                    string[] files = System.IO.Directory.GetFiles(faceDir);
                    for (int i = 0; i < files.Length; i++)
                    {
                        string name = System.IO.Path.GetFileName(files[i]);
                        Match m = CustomFaceFileRegex.Match(name);
                        if (m.Success && int.TryParse(m.Groups[1].Value, out int parsed))
                        {
                            used.Add(parsed);
                            if (parsed >= CustomFaceStartId && parsed > maxCustom)
                                maxCustom = parsed;
                        }
                    }
                }
            }

            int candidate = Math.Max(CustomFaceStartId, maxCustom + 1);
            while (used.Contains(candidate) || (!string.IsNullOrEmpty(root) && IsCustomFace(candidate, root)))
            {
                candidate++;
            }
            return candidate;
        }

        /// <summary>
        /// 将指定 ID 以目标性别写入或更新到 HeadEditData，自动合并相邻同性别区间并从其他性别区间拆分移除。
        /// </summary>
        public static void UpsertFaceConfigId(HeadEditData data, int headId, HeadSexType sexType)
        {
            if (data == null || headId <= 0) return;
            if (data.HeadIdRanges == null)
                data.HeadIdRanges = new List<HeadIdRange>();

            // 先清理非目标性别中的同 ID
            for (int i = data.HeadIdRanges.Count - 1; i >= 0; i--)
            {
                var range = data.HeadIdRanges[i];
                if (range == null || range.endId < range.startId)
                {
                    data.HeadIdRanges.RemoveAt(i);
                    continue;
                }
                if (range.sexType == sexType) continue;
                if (headId < range.startId || headId > range.endId) continue;

                RemoveIdFromRangeAt(data.HeadIdRanges, i, headId);
            }

            // 检查目标性别是否已包含或相邻
            bool covered = false;
            bool extended = false;
            for (int i = 0; i < data.HeadIdRanges.Count; i++)
            {
                var range = data.HeadIdRanges[i];
                if (range == null || range.sexType != sexType) continue;
                if (headId >= range.startId && headId <= range.endId)
                {
                    covered = true;
                    break;
                }
                if (headId == range.endId + 1)
                {
                    range.endId = headId;
                    extended = true;
                    break;
                }
                if (headId == range.startId - 1)
                {
                    range.startId = headId;
                    extended = true;
                    break;
                }
            }

            if (!covered && !extended)
            {
                string label = sexType == HeadSexType.Female
                    ? "自建女性肖像"
                    : (sexType == HeadSexType.Male ? "自建男性肖像" : "自建肖像");
                data.HeadIdRanges.Add(new HeadIdRange
                {
                    name = label,
                    startId = headId,
                    endId = headId,
                    sexType = sexType
                });
            }

            MergeAdjacentRanges(data.HeadIdRanges);
        }

        /// <summary>
        /// 从 HeadEditData 移除指定 ID（必要时将区间一分为二，空区间直接删除）。
        /// </summary>
        public static bool RemoveFaceConfigId(HeadEditData data, int headId)
        {
            if (data == null || data.HeadIdRanges == null) return false;
            bool removed = false;
            for (int i = data.HeadIdRanges.Count - 1; i >= 0; i--)
            {
                var range = data.HeadIdRanges[i];
                if (range == null || range.endId < range.startId)
                {
                    data.HeadIdRanges.RemoveAt(i);
                    continue;
                }
                if (headId < range.startId || headId > range.endId) continue;
                RemoveIdFromRangeAt(data.HeadIdRanges, i, headId);
                removed = true;
            }
            return removed;
        }

        private static void RemoveIdFromRangeAt(List<HeadIdRange> ranges, int index, int headId)
        {
            var range = ranges[index];
            if (range.startId == range.endId)
            {
                ranges.RemoveAt(index);
            }
            else if (headId == range.startId)
            {
                range.startId++;
            }
            else if (headId == range.endId)
            {
                range.endId--;
            }
            else
            {
                int oldEnd = range.endId;
                range.endId = headId - 1;
                ranges.Insert(index + 1, new HeadIdRange
                {
                    name = range.name,
                    startId = headId + 1,
                    endId = oldEnd,
                    sexType = range.sexType
                });
            }
        }

        private static void MergeAdjacentRanges(List<HeadIdRange> ranges)
        {
            if (ranges.Count <= 1) return;
            ranges.Sort((a, b) =>
            {
                int sexCmp = ((int)a.sexType).CompareTo((int)b.sexType);
                if (sexCmp != 0) return sexCmp;
                int startCmp = a.startId.CompareTo(b.startId);
                if (startCmp != 0) return startCmp;
                return a.endId.CompareTo(b.endId);
            });

            for (int i = ranges.Count - 1; i > 0; i--)
            {
                var prev = ranges[i - 1];
                var cur = ranges[i];
                if (prev.sexType == cur.sexType && cur.startId <= prev.endId + 1)
                {
                    if (cur.endId > prev.endId)
                        prev.endId = cur.endId;
                    ranges.RemoveAt(i);
                }
            }
        }

        private void SaveCustomFaceConfig(HeadEditData data, string rootOverride = null)
        {
            string path = GetCustomFaceConfigPath(rootOverride);
            string dir = System.IO.Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !System.IO.Directory.Exists(dir))
                System.IO.Directory.CreateDirectory(dir);
            string json = JsonConvert.SerializeObject(data, Formatting.Indented);
            System.IO.File.WriteAllText(path, json);
        }

        private void InvalidatePortraitCaches(int headId, string rootOverride = null)
        {
            string halfPath = GetCustomFaceHalfBodyPath(headId, rootOverride).Replace("\\", "/");
            string avatarPath = GetCustomFaceAvatarPath(headId, rootOverride).Replace("\\", "/");
            string critPath = GetCustomCriticalImagePath(headId, rootOverride).Replace("\\", "/");
            string halfSuffix = $"Assets/Face/{headId}_1";
            string avatarSuffix = $"Assets/Face/{headId}_2";
            string critSuffix = $"Assets/CriticalImage/{headId}";

            AssetStore.Instance.RemoveAssetsMatching(key =>
            {
                if (string.IsNullOrEmpty(key)) return false;
                string norm = key.Replace("\\", "/");
                return norm.Equals(halfPath, StringComparison.OrdinalIgnoreCase)
                    || norm.Equals(avatarPath, StringComparison.OrdinalIgnoreCase)
                    || norm.Equals(critPath, StringComparison.OrdinalIgnoreCase)
                    || norm.IndexOf(halfSuffix + ".", StringComparison.OrdinalIgnoreCase) >= 0
                    || norm.EndsWith(halfSuffix, StringComparison.OrdinalIgnoreCase)
                    || norm.IndexOf(avatarSuffix + ".", StringComparison.OrdinalIgnoreCase) >= 0
                    || norm.EndsWith(avatarSuffix, StringComparison.OrdinalIgnoreCase)
                    || norm.IndexOf(critSuffix + ".", StringComparison.OrdinalIgnoreCase) >= 0
                    || norm.EndsWith(critSuffix, StringComparison.OrdinalIgnoreCase);
            });
        }

        /// <summary>
        /// 保存自建肖像（半身像/头像/暴击图）到 CustomEdit，自动更新 FaceConfig.json 并热刷新缓存。
        /// </summary>
        public void SaveCustomPortrait(int headId, HeadSexType sexType, byte[] halfBodyPng, byte[] avatarPng, byte[] criticalPng, string rootOverride = null)
        {
            if (headId <= 0)
                throw new ArgumentOutOfRangeException(nameof(headId), "肖像 ID 必须大于 0");

            string root = ResolveCustomEditRoot(rootOverride);
            string faceDir = root + "/Assets/Face";
            string critDir = root + "/Assets/CriticalImage";
            string dataDir = root + "/Data";
            if (!System.IO.Directory.Exists(faceDir)) System.IO.Directory.CreateDirectory(faceDir);
            if (!System.IO.Directory.Exists(critDir)) System.IO.Directory.CreateDirectory(critDir);
            if (!System.IO.Directory.Exists(dataDir)) System.IO.Directory.CreateDirectory(dataDir);

            if (halfBodyPng != null && halfBodyPng.Length > 0)
                System.IO.File.WriteAllBytes(GetCustomFaceHalfBodyPath(headId, root), halfBodyPng);
            if (avatarPng != null && avatarPng.Length > 0)
                System.IO.File.WriteAllBytes(GetCustomFaceAvatarPath(headId, root), avatarPng);
            if (criticalPng != null && criticalPng.Length > 0)
                System.IO.File.WriteAllBytes(GetCustomCriticalImagePath(headId, root), criticalPng);

            HeadEditData customData = LoadCustomFaceConfig(root);
            UpsertFaceConfigId(customData, headId, sexType);
            SaveCustomFaceConfig(customData, root);

            InvalidatePortraitCaches(headId, root);
            if (string.IsNullOrEmpty(rootOverride))
                LoadFaceData();
        }

        /// <summary>
        /// 删除指定自建肖像的所有本地图片文件（.png/.jpg/.jpeg）与 FaceConfig.json 记录，并热刷新缓存。
        /// </summary>
        public bool DeleteCustomPortrait(int headId, string rootOverride = null)
        {
            if (headId <= 0) return false;
            string root = ResolveCustomEditRoot(rootOverride);
            if (string.IsNullOrEmpty(root)) return false;

            bool deletedAny = false;
            for (int i = 0; i < PortraitExtensions.Length; i++)
            {
                string ext = PortraitExtensions[i];
                string[] paths =
                {
                    $"{root}/Assets/Face/{headId}_1{ext}",
                    $"{root}/Assets/Face/{headId}_2{ext}",
                    $"{root}/Assets/CriticalImage/{headId}{ext}"
                };
                for (int j = 0; j < paths.Length; j++)
                {
                    if (System.IO.File.Exists(paths[j]))
                    {
                        System.IO.File.Delete(paths[j]);
                        deletedAny = true;
                    }
                }
            }

            HeadEditData customData = LoadCustomFaceConfig(root);
            if (RemoveFaceConfigId(customData, headId))
            {
                SaveCustomFaceConfig(customData, root);
                deletedAny = true;
            }

            InvalidatePortraitCaches(headId, root);
            if (string.IsNullOrEmpty(rootOverride))
                LoadFaceData();

            return deletedAny;
        }

        public ScenarioAddon CoreScenarioAddon { get; private set; }
        public ScenarioAddon ModScenarioAddon { get; private set; }
        public ScenarioAddon SelfScenarioAddon { get; private set; }

        public PersonLib TargetEditPerson;
        public List<PersonLib> ModedPersonLibList = new List<PersonLib>();
        public List<PersonLib> CorePersonLibList = new List<PersonLib>();


        public void Init()
        {
            needUpdate_all = true;
            // core武将库ID 1-10000  预留10000个应该够了
            CoreScenarioAddon = LoadScenarioAddon("Data/PersonLibrary.json");
            CoreScenarioAddon.PersonLibrary.ForEach(x =>
            {
                CorePersonLibList.Add(x);
            });

            // Mod武将库 10001 - 20000 预留10000个
            ModScenarioAddon = new ScenarioAddon();
            ModScenarioAddon.PersonLibrary.offset = 10000;
            ModManager.Instance.EnumFiles("Data/CustomPerson.json", (mod, file) =>
            {
                int count = ModScenarioAddon.PersonLibrary.Count;
                ModScenarioAddon.Load(mod, count - 10000, file);
            });
            ModScenarioAddon.PersonLibrary.ForEach(x =>
            {
                ModedPersonLibList.Add(x);
                if (x.BrotherListId == null || x.BrotherListId.Length == 0)
                {
                    if (x.BrotherId > 0)
                        x.BrotherId = 0;
                    return;
                }

                for (int i = 0; i < x.BrotherListId.Length; i++)
                {
                    int b = x.BrotherListId[i];
                    PersonLib coreB = FindPersonLib(b);
                    if (coreB != null && coreB.BrotherId > 0)
                        return;
                }

                x.BrotherId = x.Id;
                for (int i = 0; i < x.BrotherListId.Length; i++)
                {
                    int b = x.BrotherListId[i];
                    PersonLib coreB = FindPersonLib(b);
                    if (coreB != null)
                        coreB.BrotherId = x.Id;
                }
            });

            // 自建武将ID 20001起步
            SelfScenarioAddon = new ScenarioAddon();
            SelfScenarioAddon.PersonLibrary.offset = 20000;
            if (File.Exists(Path.CustomEditRootPath + "/CustomPerson.json"))
                SelfScenarioAddon.Load(Path.CustomEditRootPath + "/CustomPerson.json");
            SelfScenarioAddon.Load(Path.CustomEditRootPath + "/Data/CustomPerson.json");
            SelfScenarioAddon.PersonLibrary.ForEach(x =>
            {
                if (x.Id <= 20000)
                    x.Id += 20000;
            });
            LoadFaceData();
        }

        public PersonLib FindPersonLib(int id)
        {
            // 三张库的初始化有先后顺序(遍历 Mod 库时 SelfScenarioAddon 尚未创建)，
            // 任一张未就绪时返回 null，由调用方按“查无此人”处理，避免空引用中断初始化。
            if (id <= 10000)
            {
                return CoreScenarioAddon?.PersonLibrary.Get(id);
            }
            else if (id <= 20000)
            {
                return ModScenarioAddon?.PersonLibrary.Get(id);
            }
            else
            {
                return SelfScenarioAddon?.PersonLibrary.Get(id);
            }
        }

        List<PersonLib> all_personLibs = new List<PersonLib>();
        bool needUpdate_all = true;
        /// <summary>
        /// 注意这个是每次都会新建一个List
        /// </summary>
        public List<PersonLib> AllPersonLibs
        {
            get
            {
                if (needUpdate_all)
                {
                    needUpdate_all = false;
                    all_personLibs.Clear();
                    all_personLibs.AddRange(CorePersonLibList);
                    all_personLibs.AddRange(ModedPersonLibList);
                    SelfScenarioAddon.PersonLibrary.ForEach(x => all_personLibs.Add(x));
                }
                return all_personLibs;
            }
        }

        public void NeedUpdatePersonLib()
        {
            needUpdate_all = true;
        }

        public ScenarioAddon LoadScenarioAddon(string path)
        {
            ScenarioAddon scenarioAddon = new ScenarioAddon();
            string dst = $"{Path.ContentRootPath}/{path}";
            if (File.Exists(dst))
            {
                scenarioAddon.Load(dst);
            }
            ModManager.Instance.EnumFiles(dst, file =>
            {
                scenarioAddon.Load(file);
            });
            return scenarioAddon;
        }

        /// <summary>
        /// 将当前自建武将数据序列化保存到本地文件。
        /// </summary>
        public void SaveScenarioAddon()
        {
            if (SelfScenarioAddon == null) return;

            if (File.Exists(Path.CustomEditRootPath + "/CustomPerson.json"))
                File.Delete(Path.CustomEditRootPath + "/CustomPerson.json");

            string path = Sango.Path.CustomEditRootPath + "/Data/CustomPerson.json";
            string dir = System.IO.Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !System.IO.Directory.Exists(dir))
                System.IO.Directory.CreateDirectory(dir);
            string json = JsonConvert.SerializeObject(SelfScenarioAddon, Formatting.Indented);
            File.WriteAllText(path, json);
            needUpdate_all = true;
        }
    }
}
