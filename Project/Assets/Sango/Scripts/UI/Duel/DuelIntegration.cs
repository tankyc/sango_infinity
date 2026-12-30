/*
 * 文件名：DuelIntegration.cs
 * 描述：单挑系统与游戏 / UI 的集成点
 *
 * 职责：
 *   · 把"单挑要用的表现层怎么创建、怎么销毁"接到 DuelManager 上。
 *   · window_duel 负责输入与HUD，按场地创建三维演出，缺包时保留卡牌。
 */

using Sango.UI;
using UnityEngine;

namespace Sango.Core.Duel
{
    /// <summary>单挑系统集成入口</summary>
    public static class DuelIntegration
    {
        /// <summary>单挑窗口名</summary>
        public const string DuelWindowName = "window_duel";

        private static bool s_installed = false;

        /// <summary>安装单挑与游戏的集成（由 Game.Init 调用一次即可）</summary>
        public static void Install()
        {
            if (s_installed) return;
            s_installed = true;

            DuelManager.CreateViewHandler = CreateCardView;
            DuelManager.ReleaseViewHandler = ReleaseCardView;
            DuelManager.ResolveStageHandler ??= ResolveStage;

            // 把"事件发起的单挑"接到统一发起流程（是否应战 / 是否观看都在那里处理）
            DuelChallengeFlow.Install();

            // 战法释放完成后按概率挑起单挑（战法自身开关 Skill.canTriggerDuel + 概率 = Troop.duelChance）
            DuelSkillTrigger.Install();
        }

        // 589F70, 5899F0, 589A30. Infinity terrain 6 corresponds to PK terrain 5.
        internal static int ResolveStage(Troop attacker, Troop defender)
        {
            var cell = defender?.cell;
            if (cell == null || Scenario.Cur?.Map == null) return (int)DuelStage.DuelStage_Grassland;
            if (cell.SpiralHasBuilding(2, b => b.IsCity() || b.IsPortOrGate()))
                return (int)DuelStage.DuelStage_Rampart;
            if (cell.TerrainType?.Id == 6) return (int)DuelStage.DuelStage_Forest;
            for (int i=0; i<6; i++)
                if (cell.GetNeighbor(i)?.TerrainType?.Id == 6) return (int)DuelStage.DuelStage_Forest;
            return (int)DuelStage.DuelStage_Grassland;
        }

        /// <summary>创建单挑窗口</summary>
        private static IDuelView CreateCardView(Duel duel)
        {
            Window.WindowInterface wi = Window.Instance.Open(DuelWindowName);
            UGUIWindow win = wi != null ? wi.ugui_instance : null;
            if (win == null)
            {
                Sango.Log.Warning("单挑窗口 window_duel 打开失败，本次单挑将无表现层。");
                return null;
            }

            CardDuelView view = win.GetComponent<CardDuelView>();
            if (view == null)
            {
                // prefab 上预留的脚本槽位可能是空的，这里兜底补挂，保证表现层一定存在
                view = win.gameObject.AddComponent<CardDuelView>();
            }

            var active = SelectView(view);
            if (duel != null)
                active.Bind(duel);
            return active;
        }

        // Resolve once per window, after the current mod search paths have been mounted.
        internal static DuelWindowBase SelectView(CardDuelView legacy)
        {
            var modern = legacy.GetComponent<San11DuelView>();
            if (modern) modern.Release();
            if (string.IsNullOrEmpty(Sango.Path.FindFileExact("Assets/san11pkres.bin")))
                return legacy;
            if (!modern) modern = legacy.gameObject.AddComponent<San11DuelView>();
            modern.Activate(legacy);
            return modern;
        }

        /// <summary>关闭卡牌表现层</summary>
        private static void ReleaseCardView()
        {
            Window.Instance.Close(DuelWindowName);
        }
    }
}
