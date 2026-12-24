using System;
using System.Collections.Generic;
using IO = System.IO;

namespace Sango.Core
{
    /// <summary>自建剧本按文件区分。多个副本可以使用相同的剧本 id、名称和 tag。</summary>
    internal static class CustomScenarioFiles
    {
        static readonly StringComparison PathComparison = IO.Path.DirectorySeparatorChar == '\\'
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        static string FullPath(string path) =>
            IO.Path.GetFullPath(path).Replace(IO.Path.DirectorySeparatorChar, '/');

        static string Root
        {
            get
            {
                if (string.IsNullOrWhiteSpace(Path.CustomEditRootPath))
                    throw new InvalidOperationException("自建剧本目录尚未初始化");
                return FullPath(Path.CustomEditRootPath).TrimEnd('/');
            }
        }

        internal static bool IsCustomPath(string path) =>
            !string.IsNullOrEmpty(path) && !string.IsNullOrEmpty(Path.CustomEditRootPath) &&
            path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) &&
            FullPath(path).StartsWith(Root + "/Scenario/", PathComparison);

        // 目录扫描和编辑器写回都使用正斜杠的完整路径。保留对旧路径分隔符的兼容。
        internal static bool SameFile(string path, string fullPath) =>
            !string.IsNullOrEmpty(path) && (string.Equals(path, fullPath, PathComparison) ||
            string.Equals(path.Replace('\\', '/'), fullPath, PathComparison));

        static void CheckLink(string path)
        {
            if ((IO.File.GetAttributes(path) & IO.FileAttributes.ReparsePoint) != 0)
                throw new IO.IOException("不能通过链接修改剧本文件");
        }

        static void CheckDirectory(string directory)
        {
            string root = Root;
            for (string dir = FullPath(directory); ; dir = IO.Path.GetDirectoryName(dir)?.Replace('\\', '/'))
            {
                if (dir == null || (!dir.StartsWith(root + "/", PathComparison) && !dir.Equals(root, PathComparison)))
                    throw new IO.IOException("剧本文件不在自建目录内");
                CheckLink(dir);
                if (dir.Equals(root, PathComparison)) return;
            }
        }

        internal static bool CanManage(ShortScenario item)
        {
            if (item?.Info == null || item.Info.type != 2 || item.Info.isSave || item.IsOpen311)
                return false;
            try
            {
                if (!IsCustomPath(item.FilePath)) return false;
                string path = FullPath(item.FilePath);
                if ((IO.File.GetAttributes(path) & (IO.FileAttributes.Directory | IO.FileAttributes.ReparsePoint)) != 0)
                    return false;
                CheckDirectory(IO.Path.GetDirectoryName(path));
                return true;
            }
            catch (Exception) { return false; }
        }

        internal static void Save(Scenario scenario, string requestedPath = null, bool saveAsCopy = false)
        {
            if (scenario?.Info == null) throw new InvalidOperationException("当前没有可保存的剧本");
            if (scenario.Info.isSave) throw new InvalidOperationException("不能将游戏存档作为自建剧本保存");
            if (string.IsNullOrWhiteSpace(scenario.Info.name)) throw new InvalidOperationException("请先填写剧本名称");

            bool createNew = false;
            string path;
            if (!string.IsNullOrEmpty(requestedPath))
                path = FullPath(requestedPath);
            else if (!saveAsCopy && IsCustomPath(scenario.FilePath))
                path = FullPath(scenario.FilePath);
            else
            {
                string dir = Root + "/Scenario";
                int id = 1;
                do { path = $"{dir}/Scenario{id++}.json"; }
                while (IO.File.Exists(path) || IO.Directory.Exists(path));
                createNew = true;
            }

            bool custom = IsCustomPath(path);
            if (custom)
            {
                string directory = IO.Path.GetDirectoryName(path);
                IO.Directory.CreateDirectory(Root);
                CheckLink(Root);
                IO.Directory.CreateDirectory(directory);
                CheckDirectory(directory);
                if (IO.File.Exists(path)) CheckLink(path);
            }

            ScenarioInfo info = scenario.Info;
            long previousDate = info.dateTime;
            string previousOverride = info.overrides;
            string previousName = scenario.Name;
            try
            {
                // 从模组复制来的覆盖声明不能让副本在下次启动时顶掉原剧本。
                if (custom) info.overrides = null;
                info.dateTime = DateTime.Now.ToFileTime();
                scenario.Name = info.name;
                scenario.Export(path, createNew);
            }
            catch
            {
                info.dateTime = previousDate;
                info.overrides = previousOverride;
                scenario.Name = previousName;
                throw;
            }

            scenario.FilePath = path;
            if (custom)
            {
                ShortScenarioCache.Invalidate(path);
                Register(path, info.Clone(), true);
            }
            Log.Info("剧本已保存 " + path);
        }

        internal static string MoveToTrash(ShortScenario item)
        {
            // 确认弹窗可能晚于另一次保存返回。只有列表中原来的那一项仍在时才可操作。
            if (!CanManage(item) || !ShortScenario.all_scenario_info_list.Exists(s => ReferenceEquals(s, item)))
                throw new InvalidOperationException("该剧本已变更或不属于自建目录，请重新选择");

            string path = FullPath(item.FilePath);
            string trash = Root + "/ScenarioTrash";
            IO.Directory.CreateDirectory(trash);
            CheckDirectory(trash);
            string folder = $"{trash}/{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}";
            IO.Directory.CreateDirectory(folder);
            string destination = folder + "/" + IO.Path.GetFileName(path);
            IO.File.Move(path, destination);

            ShortScenarioCache.Invalidate(path);
            RemoveEntries(path);
            UpdateSelection(path, null, null);
            Log.Info("剧本已移入回收目录 " + destination);
            return path;
        }

        internal static void RegisterFromDisk(string path)
        {
            // 启动时只读一次文件头，不解析地图、武将，也不重复打开同一份 JSON。
            path = FullPath(path);
            var scenario = new Scenario(path);
            if (scenario.Info == null || scenario.Info.isSave) return;
            Register(path, scenario.Info, false, scenario);
        }

        static void Register(string path, ScenarioInfo info, bool replace, Scenario full = null)
        {
            info.sourceId = info.id;
            full = full ?? new Scenario { FilePath = path, Info = info, Name = info.name };
            var summary = ShortScenario.FromInfo(info.Clone(), path);
            summary.Info.type = 2;
            summary.ModName = "<color=#22ff22>自定义</color>";

            // 启动扫描结束后统一排序；编辑器保存只重排这一份，丢弃旧摘要的地图和武将缓存。
            if (!replace)
            {
                Scenario.all_scenario_list.Add(full);
                ShortScenario.all_scenario_info_list.Add(summary);
                return;
            }
            RemoveEntries(path);
            Insert(Scenario.all_scenario_list, full, s => s?.Info);
            Insert(ShortScenario.all_scenario_info_list, summary, s => s?.Info);
            UpdateSelection(path, full, summary);
        }

        static void Insert<T>(List<T> list, T item, Func<T, ScenarioInfo> getInfo)
        {
            int i = list.Count;
            ScenarioInfo info = getInfo(item);
            while (i > 0 && Scenario.CompareScenarioInfo(getInfo(list[i - 1]), info) > 0) i--;
            list.Insert(i, item);
        }

        static void RemoveEntries(string path)
        {
            Scenario.all_scenario_list.RemoveAll(s => SameFile(s?.FilePath, path));
            ShortScenario.all_scenario_info_list.RemoveAll(s => SameFile(s?.FilePath, path));
        }

        static void UpdateSelection(string path, Scenario full, ShortScenario summary)
        {
            if (SameFile(Scenario.CurSelected?.FilePath, path)) Scenario.CurSelected = full;
            if (SameFile(ShortScenario.CurSelected?.FilePath, path)) ShortScenario.CurSelected = summary;
            ShortScenario.ForgetPreview(path);
        }
    }
}
