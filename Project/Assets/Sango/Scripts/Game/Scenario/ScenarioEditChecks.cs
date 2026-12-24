using System.Collections.Generic;

namespace Sango.Core
{
    // Only check stored IDs. Prepared objects can have fallback references that hide broken links.
    internal static class ScenarioEditChecks
    {
        internal readonly struct Issue
        {
            internal readonly int Page;
            internal readonly SangoObject Row;
            internal readonly string Message;

            internal Issue(int page, SangoObject row, string message)
            {
                Page = page;
                Row = row;
                Message = message;
            }
        }

        internal static int Count<T>(SangoObjectSet<T> set) where T : SangoObject, new()
        {
            int result = 0;
            if (set != null)
                for (int i = 1; i < set.objects.Length; i++)
                    if (set[i] != null && (!(set[i] is City city) || city.IsCity())) result++;
            return result;
        }

        internal static List<Issue> Inspect(Scenario scenario, ISet<string> maps)
        {
            var issues = new List<Issue>();
            var info = scenario.Info;
            void Info(string message) => issues.Add(new Issue(0, null, message));
            if (string.IsNullOrWhiteSpace(info.name)) Info("请填写剧本名称");
            if (info.year < 1 || info.year > 9999 || info.month < 1 || info.month > 12 || info.day < 1 || info.day > 30)
                Info("请检查开局年月日，每月按 30 天计算");
            if (string.IsNullOrWhiteSpace(info.mapType) || maps != null && !maps.Contains(info.mapType))
                Info("本地未找到关联地图 " + info.mapType);
            if (Count(scenario.citySet) == 0) issues.Add(new Issue(4,null,"没有城市，请导入城市数据"));
            if (Count(scenario.forceSet) == 0) issues.Add(new Issue(2,null,"还没有势力，请创建君主和都城"));

            void Link<T>(int page, SangoObject row, string field, int id, SangoObjectSet<T> set, bool required = false)
                where T : SangoObject, new()
            {
                if (id <= 0 && !required || id > 0 && set?.Get(id) != null) return;
                string msg = id > 0 ? "引用了不存在的编号 " + id : "未指定";
                issues.Add(new Issue(page, row, $"#{row.Id}  {row.Name}   {field}{msg}"));
            }

            scenario.forceSet?.ForEach((Force f) =>
            {
                Link(2,f,"君主",f.Governor,scenario.personSet,true);
                Link(2,f,"军师",f.Counsellor,scenario.personSet);
            });
            scenario.corpsSet?.ForEach((Corps c) =>
            {
                Link(3,c,"所属势力",c.BelongForceId,scenario.forceSet,true);
                Link(3,c,"军团长",c.Comander,scenario.personSet,true);
            });
            scenario.citySet?.ForEach((City c) =>
            {
                if (!c.IsCity()) return;
                Link(4,c,"所属势力",c.BelongForceId,scenario.forceSet);
                Link(4,c,"所属军团",c.BelongCorpsId,scenario.corpsSet);
            });
            scenario.personSet?.ForEach((Person p) =>
            {
                Link(1,p,"所属势力",p.BelongForceId,scenario.forceSet);
                Link(1,p,"所属军团",p.BelongCorpsId,scenario.corpsSet);
                Link(1,p,"所属城市",p.BelongCityId,scenario.citySet);
                Link(1,p,"所在城市",p.CurrentCityId,scenario.citySet);
            });
            return issues;
        }
    }
}
