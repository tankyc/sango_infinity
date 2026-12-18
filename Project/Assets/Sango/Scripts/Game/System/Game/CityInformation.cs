using Sango.Core.Player;
using Sango.UI;
using System.Collections.Generic;

namespace Sango.Core
{
    /// <summary>
    /// 城池治安系统逻辑
    /// </summary>
    [GameSystem]
    public class CityInformation : GameSystem
    {
        public City Target;
        public List<SangoObject> default_objects = new List<SangoObject>();
        public List<SangoObject> all_objects = new List<SangoObject>();
        protected string windowName = "window_information_city";

        public void Start(City target)
        {
            Start(target, default_objects);
        }

        public void Start(City target, List<SangoObject> city_list)
        {
            if (!IsExplored(target)) return;
            Target = target;
            all_objects = FogIntel.IsActive ? city_list.FindAll(IsExplored) : city_list;
            if (!all_objects.Contains(target)) all_objects = new List<SangoObject> { target };
            Push();
        }

        protected static bool IsExplored(SangoObject obj)
        {
            return FogIntel.GetCityVisibility(obj as City) >= FogVisibility.Explored;
        }

        public override void Init()
        {
            Name = "都市情报";
            Clear();
            GameEvent.OnCityRightMouseButtonContextMenuShow += OnCityRightMouseButtonContextMenuShow;
            GameEvent.OnGameInformationContextMenuShow += OnGameSettingContextMenuShow;

#if UNITY_ANDROID || UNITY_IPHONE
            GameEvent.OnCityContextMenuShow += OnCityContextMenuShow;
#endif
            GameEvent.OnScenarioInit += OnScenarioInit;
        }
        protected virtual bool CityMenuCanShow()
        {
            return Target.IsCity();
        }

        public override void Clear()
        {
            GameEvent.OnGameInformationContextMenuShow -= OnGameSettingContextMenuShow;
#if UNITY_ANDROID || UNITY_IPHONE
            GameEvent.OnCityContextMenuShow -= OnCityContextMenuShow;
#endif
            GameEvent.OnCityRightMouseButtonContextMenuShow -= OnCityRightMouseButtonContextMenuShow;
            GameEvent.OnScenarioInit -= OnScenarioInit;
        }
#if UNITY_ANDROID || UNITY_IPHONE


        protected virtual void OnCityContextMenuShow(IContextMenuData menuData, City city)
        {
            if (!IsExplored(city)) return;
            Target = city;
            if (CityMenuCanShow())
                CityMenuOrder.Add(menuData, "情报", 5000, city, OnClickMenuItem, true);
        }
#endif
        protected virtual void OnGameSettingContextMenuShow(IContextMenuData menuData)
        {
            Target = default_objects.Find(IsExplored) as City;
            menuData.Add("全都市", 200, null, OnClickMenuItem, Target != null);
        }

        protected virtual void OnCityRightMouseButtonContextMenuShow(IContextMenuData menuData, City city)
        {
            if (!IsExplored(city)) return;
            Target = city;
            if (CityMenuCanShow())
                menuData.Add("详细情报", 0, null, OnClickMenuItem, true);
        }

        protected virtual void OnClickMenuItem(IContextMenuItem contextMenuItem)
        {
            ContextMenu.CloseAll();
            Start(Target);
        }

        protected virtual void OnClickMenuItem_PortGat(IContextMenuItem contextMenuItem)
        {
            ContextMenu.CloseAll();

            List<SangoObject> port_gate_list = new List<SangoObject>();
            Scenario.Cur.citySet.ForEach(city =>
            {
                if (!city.IsCity() && IsExplored(city))
                    port_gate_list.Add(city);
            });

            if (port_gate_list.Count == 0) return;
            all_objects = port_gate_list;
            Target  = all_objects[0] as City;
            Push();
        }

        public virtual void OnScenarioInit(Scenario scenario)
        {
            default_objects.Clear();
            scenario.citySet.ForEach(city =>
            {
                if (city.IsCity())
                    default_objects.Add(city);
            });
        }

        public override void OnEnter()
        {
            Window.Instance.Open(windowName, this);
        }

        public override void OnBack(ICommandEvent whoGone)
        {
            // 子窗口(如城市编辑)返回后重新显示,并刷新窗口数据(编辑过的属性要立刻反映出来)
            var win = Window.Instance.GetWindow(windowName);
            if (win == null) return;
            win.SetVisible(true);
            win.Refresh();
        }

        public override void OnExit()
        {
            Window.Instance.SetVisible(windowName, false);
        }

        public override void OnDestroy()
        {
            Window.Instance.Close(windowName);
        }

        public override void HandleEvent(CommandEventType eventType, Cell cell, UnityEngine.Vector3 clickPosition, bool isOverUI)
        {
            switch (eventType)
            {
                case CommandEventType.Cancel:
                case CommandEventType.RClick:
                    {
                        Back();
                        break;
                    }
            }
        }
    }
}
