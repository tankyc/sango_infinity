/*
 * 文件名：RouteDebugOverlay.cs
 * 描述：城际多路径调试叠加层（P0+P1 验证用）。
 *
 * 功能：
 *   · F11 开关；
 *   · 打开时构建窄口索引 + 相邻城对路线缓存；
 *   · 右上角信息面板：窄口数、城对数、多路城对列表；
 *   · 小地图：黄点 = 窄口，青线 = 主路，黄线 = 备用路；
 *   · 游戏画面：为视野内的多路城对叠加路线。
 *
 * 这是调试工具，不参与 AI 决策。
 */

using System.Collections.Generic;
using UnityEngine;

namespace Sango.Core
{
    public class RouteDebugOverlay : MonoBehaviour
    {
        static RouteDebugOverlay instance;
        static Texture2D lineTex;

        /// <summary>每个城对的在途计划数（F11 面板复用容器，避免每帧分配）。</summary>
        static readonly Dictionary<long, int> pairLoad = new Dictionary<long, int>(16);

        static readonly Color[] PairColors =
        {
            new Color(0.2f, 0.9f, 1f),
            new Color(1f, 0.85f, 0.2f),
            new Color(0.5f, 1f, 0.5f),
            new Color(1f, 0.5f, 0.9f),
            new Color(1f, 0.6f, 0.3f),
            new Color(0.7f, 0.7f, 1f),
        };

        public static bool Visible { get; private set; }

        public static void Ensure()
        {
            if (instance != null)
                return;
            GameObject go = new GameObject("[RouteDebugOverlay]");
            UnityEngine.Object.DontDestroyOnLoad(go);
            instance = go.AddComponent<RouteDebugOverlay>();
        }

        public static void DestroyOverlay()
        {
            if (instance == null)
                return;
            UnityEngine.Object.Destroy(instance.gameObject);
            instance = null;
        }

        void Update()
        {
            Scenario s = Scenario.Cur;
            if (s == null)
                return;
            if (Input.GetKeyDown(KeyCode.F11))
                Toggle(s);
            // 打开后按帧预算推进构建，避免一次性卡住 ~190ms。
            if (Visible && !RouteCache.BuildComplete)
                RouteCache.BuildAdjacent(s, 4f);
        }

        static void Toggle(Scenario s)
        {
            Visible = !Visible;
            if (!Visible)
            {
                Sango.Log.Warning("[路线调试] 关闭");
                return;
            }
            // 窄口/路线缓存日志归在 Map 模块，默认只开 AI 模块，这里显式为调试打开。
            Sango.Log.SetEnabled(Sango.LogModule.Map, true);
            ChokepointIndex.Ensure(s);
            RouteCache.BuildAdjacent(s, 4f);
            Sango.Log.Warning("[路线调试] 开启 | 窄口=" + ChokepointIndex.PortalCount
                + " | " + RouteCache.StatsText);
        }

        void OnGUI()
        {
            Scenario s = Scenario.Cur;
            if (!Visible || s == null || s.Map == null)
                return;

            DrawInfoPanel(s);
            // 构建未完成时只显示进度面板，避免 OnGUI 为了画路线而同步算完整张表。
            if (!RouteCache.BuildComplete)
                return;
            DrawMiniMap(s);
            DrawWorldRoutes(s);
            DrawWorldPlans(s);
        }

        static void DrawInfoPanel(Scenario s)
        {
            Rect rect = new Rect(Screen.width - 380, 10, 370, 320);
            GUILayout.BeginArea(rect, GUI.skin.box);
            GUILayout.Label("<b>城际路线调试（F11 关闭）</b>",
                new GUIStyle(GUI.skin.label) { richText = true, fontSize = 14 });
            GUILayout.Label("窄口：" + ChokepointIndex.LastStats);
            GUILayout.Label("缓存：" + RouteCache.StatsText);
            GUILayout.Label("行军：" + TroopRoutePlanService.StatsText);
            GUILayout.Space(2);
            GUILayout.Label("多路城对：");

            int shown = 0;
            for (int i = 0; i < RouteCache.AdjacentPairs.Count && shown < 3; i++)
            {
                CityRoutePair pair = RouteCache.AdjacentPairs[i];
                List<MapRoute> routes = RouteCache.GetRoutes(pair.A, pair.B);
                if (routes == null || routes.Count < 2)
                    continue;
                shown++;
                string line = "· " + pair.A.Name + " <-> " + pair.B.Name + "：" + routes.Count + " 条";
                GUILayout.Label(line);
            }
            if (shown == 0)
                GUILayout.Label("（本剧本相邻城对没有发现第二条口子路线）");

            GUILayout.Space(2);
            GUILayout.Label("城对负载：" + BuildPairLoadText(s));
            GUILayout.Label("在途：" + BuildActivePlanText(s));
            GUILayout.EndArea();
        }

        /// <summary>按城对统计在途计划数，显示最多的 3 个。</summary>
        static string BuildPairLoadText(Scenario s)
        {
            pairLoad.Clear();
            if (s == null || s.troopsSet == null)
                return "（暂无）";

            int total = 0;
            for (int i = 0; i < s.troopsSet.Count; i++)
            {
                Troop troop = s.troopsSet[i];
                if (troop == null || !troop.IsAlive || troop.routePlan == null || !troop.routePlan.IsValid)
                    continue;
                long key = ((long)troop.routePlan.fromCityId << 32) | (uint)troop.routePlan.toCityId;
                int count;
                pairLoad.TryGetValue(key, out count);
                pairLoad[key] = count + 1;
                total++;
            }
            if (total == 0)
                return "（暂无）";

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int rank = 0; rank < 3; rank++)
            {
                long bestKey = 0;
                int bestCount = 0;
                foreach (KeyValuePair<long, int> kv in pairLoad)
                {
                    if (kv.Value > bestCount)
                    {
                        bestCount = kv.Value;
                        bestKey = kv.Key;
                    }
                }
                if (bestCount == 0)
                    break;

                City from = s.citySet != null ? s.citySet.Get((int)(bestKey >> 32)) : null;
                City to = s.citySet != null ? s.citySet.Get((int)(uint)bestKey) : null;
                if (sb.Length > 0)
                    sb.Append("  ");
                sb.Append(from != null ? from.Name : "?").Append('-')
                  .Append(to != null ? to.Name : "?").Append('×').Append(bestCount);
                pairLoad[bestKey] = -bestCount;     // 标记已输出，避免下次重复
            }
            return sb.ToString();
        }

        /// <summary>列出最多 3 条在途计划的部队 / 目标 / 进度 / 主备。</summary>
        static string BuildActivePlanText(Scenario s)
        {
            if (s == null || s.troopsSet == null)
                return "（暂无）";

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            int shown = 0;
            for (int i = 0; i < s.troopsSet.Count && shown < 3; i++)
            {
                Troop troop = s.troopsSet[i];
                if (troop == null || !troop.IsAlive || troop.routePlan == null || !troop.routePlan.IsValid)
                    continue;
                TroopRoutePlan plan = troop.routePlan;
                City to = s.citySet != null ? s.citySet.Get(plan.toCityId) : null;
                if (sb.Length > 0)
                    sb.Append("  ");
                sb.Append(troop.Name).Append('→')
                  .Append(to != null ? to.Name : "?")
                  .Append(' ').Append(plan.cursor).Append('/').Append(plan.guide.Length)
                  .Append(plan.routeIndex > 0 ? "备" : "主");
                shown++;
            }
            return sb.Length > 0 ? sb.ToString() : "（暂无）";
        }

        static void DrawMiniMap(Scenario s)
        {
            Rect rect = new Rect(Screen.width - 380, 340, 370, 330);
            GUI.Box(rect, GUIContent.none);

            int mapW = s.Map.Width;
            int mapH = s.Map.Height;
            if (mapW <= 0 || mapH <= 0)
                return;

            float scale = Mathf.Min((rect.width - 20) / mapW, (rect.height - 30) / mapH);
            float originX = rect.x + (rect.width - mapW * scale) * 0.5f;
            float originY = rect.y + 20 + (rect.height - 20 - mapH * scale) * 0.5f;

            // 窄口
            for (int i = 0; i < ChokepointIndex.Portals.Count; i++)
            {
                MapPortal portal = ChokepointIndex.Portals[i];
                if (portal.Center == null)
                    continue;
                Vector2 p = MapToMini(portal.Center, originX, originY, scale);
                GUI.color = new Color(1f, 0.85f, 0.2f, 0.9f);
                GUI.DrawTexture(new Rect(p.x - 2f, p.y - 2f, 4f, 4f), LineTex);
                GUI.color = Color.white;
            }

            // 多路城对
            int drawn = 0;
            for (int i = 0; i < RouteCache.AdjacentPairs.Count && drawn < 6; i++)
            {
                CityRoutePair pair = RouteCache.AdjacentPairs[i];
                List<MapRoute> routes = RouteCache.GetRoutes(pair.A, pair.B);
                if (routes == null || routes.Count < 2)
                    continue;

                for (int r = 0; r < routes.Count; r++)
                {
                    Color color = PairColors[drawn % PairColors.Length];
                    if (r > 0)
                        color = new Color(color.r * 0.75f + 0.25f, color.g * 0.75f, color.b * 0.6f);

                    List<Cell> cells = routes[r].Cells;
                    for (int c = 0; c + 3 < cells.Count; c += 3)
                    {
                        Vector2 a = MapToMini(cells[c], originX, originY, scale);
                        Vector2 b = MapToMini(cells[c + 3], originX, originY, scale);
                        DrawLine(a, b, color);
                    }
                }
                drawn++;
            }

            GUI.Label(new Rect(rect.x + 8, rect.y + rect.height - 20, rect.width - 16, 18),
                "小地图：黄点=窄口  青/彩线=主路  同色暗线=备用路");
        }

        static void DrawWorldRoutes(Scenario s)
        {
            Camera cam = GetCamera();
            if (cam == null)
                return;

            int drawn = 0;
            for (int i = 0; i < RouteCache.AdjacentPairs.Count && drawn < 4; i++)
            {
                CityRoutePair pair = RouteCache.AdjacentPairs[i];
                List<MapRoute> routes = RouteCache.GetRoutes(pair.A, pair.B);
                if (routes == null || routes.Count < 2)
                    continue;

                for (int r = 0; r < routes.Count; r++)
                {
                    Color color = PairColors[drawn % PairColors.Length];
                    if (r > 0)
                        color = new Color(color.r * 0.75f + 0.25f, color.g * 0.75f, color.b * 0.6f);

                    List<Cell> cells = routes[r].Cells;
                    bool hasLast = false;
                    Vector2 last = Vector2.zero;
                    for (int c = 0; c < cells.Count; c += 2)
                    {
                        Vector2 p;
                        if (!WorldToGui(cam, cells[c], out p))
                        {
                            hasLast = false;
                            continue;
                        }
                        if (hasLast)
                            DrawLine(last, p, color);
                        last = p;
                        hasLast = true;
                    }
                }
                drawn++;
            }
        }

        static void DrawWorldPlans(Scenario s)
        {
            Camera cam = GetCamera();
            if (cam == null || s.troopsSet == null)
                return;

            int drawnTroops = 0;
            int drawnSegments = 0;
            for (int i = 0; i < s.troopsSet.Count && drawnTroops < 40 && drawnSegments < 300; i++)
            {
                Troop troop = s.troopsSet[i];
                if (troop == null || !troop.IsAlive || troop.routePlan == null)
                    continue;
                TroopRoutePlan plan = troop.routePlan;
                if (!plan.IsValid || plan.guide == null)
                    continue;

                Color color = plan.routeIndex > 0
                    ? new Color(1f, 0.55f, 0.2f, 0.85f)
                    : new Color(0.2f, 1f, 0.65f, 0.85f);

                int width = s.Map.Width;
                bool hasLast = false;
                Vector2 last = Vector2.zero;
                for (int c = Mathf.Max(0, plan.cursor); c < plan.guide.Length && drawnSegments < 300; c += 2)
                {
                    Cell cell = s.Map.GetCell(plan.guide[c] % width, plan.guide[c] / width);
                    if (!WorldToGui(cam, cell, out Vector2 p))
                    {
                        hasLast = false;
                        continue;
                    }
                    if (hasLast)
                    {
                        DrawLine(last, p, color);
                        drawnSegments++;
                    }
                    last = p;
                    hasLast = true;
                }
                drawnTroops++;
            }
        }

        static Vector2 MapToMini(Cell cell, float originX, float originY, float scale)
        {
            return new Vector2(originX + cell.x * scale, originY + cell.y * scale);
        }

        static bool WorldToGui(Camera cam, Cell cell, out Vector2 gui)
        {
            gui = Vector2.zero;
            if (cell == null)
                return false;
            Vector3 sp = cam.WorldToScreenPoint(cell.Position);
            if (sp.z <= 0f)
                return false;
            gui = new Vector2(sp.x, Screen.height - sp.y);
            return gui.x > -80f && gui.x < Screen.width + 80f
                && gui.y > -80f && gui.y < Screen.height + 80f;
        }

        static Camera GetCamera()
        {
            Camera cam = Camera.main;
            if (cam != null)
                return cam;
            Camera[] all = Camera.allCameras;
            return all.Length > 0 ? all[0] : null;
        }

        static Texture2D LineTex
        {
            get
            {
                if (lineTex == null)
                {
                    lineTex = new Texture2D(1, 1);
                    lineTex.SetPixel(0, 0, Color.white);
                    lineTex.Apply();
                }
                return lineTex;
            }
        }

        static void DrawLine(Vector2 a, Vector2 b, Color color)
        {
            float length = Vector2.Distance(a, b);
            if (length < 1f)
                return;
            Matrix4x4 oldMatrix = GUI.matrix;
            Color oldColor = GUI.color;
            float angle = Mathf.Atan2(b.y - a.y, b.x - a.x) * Mathf.Rad2Deg;
            GUI.matrix = Matrix4x4.TRS(a, Quaternion.Euler(0f, 0f, angle), Vector3.one);
            GUI.color = color;
            GUI.DrawTexture(new Rect(0f, 0f, length, 2f), LineTex);
            GUI.color = oldColor;
            GUI.matrix = oldMatrix;
        }
    }
}
