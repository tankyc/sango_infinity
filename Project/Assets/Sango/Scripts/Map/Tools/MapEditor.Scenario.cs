using Sango.Core;
using UnityEngine;

namespace Sango.Tools
{
    public partial class MapEditor
    {
        static readonly string[] StartDays = { "1 日", "11 日", "21 日" };
        static readonly string[] LifeRules = { "跟随参数", "史实", "长寿", "虚构", "无死亡" };
        const string AdvancedLabel = "高级属性与对象列表";

        // The map owns this document. Editing metadata must not reload the grid, prepare a
        // game session, or change the map key before a successful paired save.
        void DrawScenario()
        {
            if (scenario?.Info == null)
            {
                form.Label("当前地图尚未关联剧本。");
                if (form.Button("载入已有剧本",primary:true)) OpenScenarioDialog(false);
                if (form.Button("新建关联剧本")) CreateLinkedScenario();
                if (form.Button("打开独立属性窗口")) OpenScenarioMakerWindow();
            }
            else
            {
                var info = scenario.Info;
                form.Section("剧本名称");
                string name = form.Field(info.name ?? "");
                form.BeginRow();
                form.Label("编号",56);
                int id = form.Integer(info.id);
                form.EndRow();
                form.Section("开局日期");
                form.BeginRow();
                int year = form.Integer(info.year);
                form.Label("年",28);
                int month = form.Integer(info.month);
                form.Label("月",28);
                form.EndRow();
                int oldDay = info.day == 1 ? 0 : info.day == 11 ? 1 : info.day == 21 ? 2 : -1;
                int day = form.Choices(oldDay,StartDays,3);
                form.Section("寿命模式");
                int life = form.Choices(info.lifeMode+1,LifeRules,3)-1;
                if (name != (info.name ?? "") || year != info.year || month != info.month ||
                    id != info.id || day != oldDay || life != info.lifeMode)
                {
                    if (string.IsNullOrWhiteSpace(name) || year < 1 || year > 9999 || month < 1 ||
                        month > 12 || id < 0 || id > 999999)
                        autoSave.ShowSaveNotification("请检查名称、编号与年月");
                    else
                    {
                        info.name = name;
                        info.id = id;
                        if (year != info.year) info.startYear = info.year = year;
                        info.month = month;
                        if (day != oldDay) info.day = 1 + day*10;
                        info.lifeMode = life;
                        autoSave.MarkDirty();
                    }
                }
                form.Section("联动编辑");
                form.Label("保存地图时同步保存关联剧本。");
                if (form.Button("地图与剧本另存为",primary:true)) SaveMapAsDialog();
                if (form.Button("检查城池与地图归属")) OpenCorrection();
                if (form.Button(AdvancedLabel)) OpenScenarioMakerWindow();
            }
            if (form.Button("返回文件")) OpenDrawer(Drawer.File);
        }

        void CreateLinkedScenario()
        {
            if (scenario != null || !IsMapReady) return;
            try
            {
                string name = string.IsNullOrEmpty(lastSavedPath) ? map.WorkContent :
                    System.IO.Path.GetFileNameWithoutExtension(lastSavedPath);
                var next = new Scenario { Info = new ScenarioInfo {
                    id = 1, name = "新剧本", year = 190, startYear = 190, month = 1, day = 1,
                    description = "", mapType = name, playerForceList = System.Array.Empty<int>()
                }, Variables = new ScenarioVariables(), View = new ScenarioView() };
                next.LoadForMapEditor(blank:true);
                scenario = next;
                Sango.ScenarioMaker.ScenarioMaker.Instance.SetScenario(next);
                InvalidateCorrections();
                autoSave.MarkDirty();
                studio.Panel.Reset();
            }
            catch (System.Exception error) { autoSave.ShowSaveNotification("新建剧本失败 " + error.Message); }
        }
    }
}
