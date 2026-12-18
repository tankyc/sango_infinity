using Sango.Render;
using Sango.UI;
using System.Collections.Generic;
using UnityEngine;
using ContextMenu = Sango.UI.ContextMenu;

namespace Sango.Core.Player
{
    [GameSystem]
    public class TroopActionAttack : TroopActionBase
    {
        protected List<Cell> MovePath { get; set; }
        protected List<Cell> spellRangeCell = new List<Cell>();

        internal static bool HasHiddenTarget(Cell c)
        {
            return c == null || (c.troop != null && !FogIntel.CanSeeTroop(c.troop))
                || (c.building != null && !FogIntel.CanSeeBuilding(c.building));
        }
        protected Cell spellCell;
        protected SkillInstance spellSkill;
        protected bool isShow = false;
        protected bool isMoving = false;
        protected string iconRes;
        protected List<GameObject> spellIconList = new List<GameObject>();

        public TroopActionAttack()
        {
            iconRes = "Assets/UI/Prefab/worldIcon_1.prefab"; 
            customMenuName = "攻击";
            customMenuOrder = 10;
        }

        public override bool IsValid
        {
            get
            {
                // 系统在退出/切换过程中可能已被销毁，TargetTroop 为空时直接判定不可用。
                if (TargetTroop == null)
                    return false;

                bool hasTarget = false;
                // 攻击范围内必须有可攻击目标
                Cell stayCell = ActionCell;
                spellRangeCell.Clear();
                List<Cell> rangeCell = new List<Cell>();
                if (TargetTroop.NormalSkill != null)
                {
                    SkillInstance skill = TargetTroop.NormalSkill;
                    if (skill.CanBeSpell(TargetTroop))
                    {
                        skill.GetSpellRange(TargetTroop, stayCell, rangeCell);
                        foreach (Cell c in rangeCell)
                        {
                            if (HasHiddenTarget(c)) continue;
                            if (skill.CanSpellToHere(TargetTroop, c))
                            {
                                spellRangeCell.Add(c);
                                hasTarget = true;
                            }
                        }
                    }
                }
                rangeCell.Clear();
                if (TargetTroop.NormalRangeSkill != null)
                {
                    SkillInstance skill = TargetTroop.NormalRangeSkill;
                    if (skill.CanBeSpell(TargetTroop))
                    {

                        skill.GetSpellRange(TargetTroop, stayCell, rangeCell);
                        foreach (Cell c in rangeCell)
                        {
                            if (HasHiddenTarget(c)) continue;
                            if (skill.CanSpellToHere(TargetTroop, c))
                            {
                                spellRangeCell.Add(c);
                                hasTarget = true;
                            }
                        }
                    }
                }

                return hasTarget;
            }
        }

        public override void OnEnter()
        {
            base.OnEnter();
            spellSkill = null;
            isShow = false;
            isMoving = false;
            ContextMenu.SetVisible(false);
            TroopSystem troopSystem = GameSystem.GetSystem<TroopSystem>();
            MovePath = troopSystem != null ? troopSystem.movePath : null;
            ShowSpellRange();
        }

        protected void ShowSpellRange()
        {
            MapRender mapRender = MapRender.Instance;
            mapRender.SetDarkMask(true);
            if (spellRangeCell.Count == 0) return;
            for (int i = 0, count = spellRangeCell.Count; i < count; ++i)
            {
                Cell c = spellRangeCell[i];
                if (MovePath == null || !MovePath.Contains(c))
                    mapRender.SetGridMaskColor(c.x, c.y, Color.red);
                mapRender.SetDarkMaskColor(c.x, c.y, Color.black);

                GameObject resObj = PoolManager.Create(iconRes);
                if (resObj != null)
                {
                    spellIconList.Add(resObj);
                    resObj.transform.SetParent(null);
                    resObj.transform.position = c.Position;
                    if (!resObj.activeSelf)
                        resObj.SetActive(true);
                }

            }
            mapRender.EndSetGridMask();
            mapRender.EndSetDarkMask();
        }

        protected void ClearShowSpellRange()
        {
            for (int i = 0, count = spellIconList.Count; i < count; ++i)
            {
                PoolManager.Recycle(spellIconList[i]);
            }
            spellIconList.Clear();
            MapRender mapRender = MapRender.Instance;
            mapRender.SetDarkMask(false);
            if (spellRangeCell.Count == 0) return;
            for (int i = 0, count = spellRangeCell.Count; i < count; ++i)
            {
                Cell c = spellRangeCell[i];
                if (MovePath == null || !MovePath.Contains(c))
                    mapRender.SetGridMaskColor(c.x, c.y, Color.black);
                mapRender.SetDarkMaskColor(c.x, c.y, Color.clear);

            }
            mapRender.EndSetGridMask();
            mapRender.EndSetDarkMask();
        }

        public override void OnDestroy()
        {
            ClearShowSpellRange();
            spellRangeCell.Clear();
        }

        protected void OnMoveDone()
        {
            isMoving = false;
        }

        public override void Update()
        {
            if (isShow)
            {
                if (!isMoving)
                {
                    if (TargetTroop == null || spellSkill == null || spellCell == null)
                        return;
                    if (TargetTroop.SpellSkill(spellSkill, spellCell))
                    {
                        TargetTroop.ActionOver = true;
                        TargetTroop.Render?.UpdateRender();
                        Done();
                    }
                }
            }
        }

        void Action(Cell stayCell)
        {
            if (TargetTroop == null || MovePath == null || MovePath.Count == 0)
                return;
            GameSystem.GetSystem<TroopActionMenu>()?.troopRender?.Clear();
            ContextMenu.CloseAll();
            Cell start = TargetTroop.cell;

            if (start == stayCell)
            {
                isShow = true;
                isMoving = false;
                return;
            }

            isShow = true;
            isMoving = true;
            PlayerTroopMoveRunner.StartMove(TargetTroop, MovePath, reached =>
            {
                isMoving = false;
                if (!reached)
                {
                    isShow = false;
                    TargetTroop?.Render?.UpdateRender();
                    Done();
                }
            });
        }

        public override void HandleEvent(CommandEventType eventType, Cell cell, UnityEngine.Vector3 clickPosition, bool isOverUI)
        {
            if (isShow) return;

            switch (eventType)
            {
                case CommandEventType.Cancel:
                case CommandEventType.RClick:
                    {
                        GameSystemManager.Instance.BackTo(GameSystem.GetSystem<TroopSystem>());
                        break;
                    }

                case CommandEventType.Click:
                    {
                        if (isOverUI || cell == null || TargetTroop == null
                            || MovePath == null || MovePath.Count == 0)
                            return;

                        if (!HasHiddenTarget(cell) && spellRangeCell.Contains(cell))
                        {

                            Cell stayCell = MovePath[MovePath.Count - 1];
                            spellCell = cell;
                            if (spellSkill == null)
                            {
                                if (spellCell.Distance(stayCell) == 1)
                                    spellSkill = TargetTroop.NormalSkill;
                                else
                                    spellSkill = TargetTroop.NormalRangeSkill;
                            }

                            // 主将没有可用技能（NormalSkill / NormalRangeSkill 都为空）时直接忽略本次点击，
                            // 不能对 null 调 CanSpellToHere。
                            if (spellSkill == null || !spellSkill.CanSpellToHere(TargetTroop, cell))
                                return;

//#if UNITY_ANDROID || UNITY_IPHONE
//                            ContextMenuData.MenuData.Clear();
//                            ContextMenuData.MenuData.Add("确认", 0, TargetTroop, (item)=> {
//                                Action(stayCell);
//                            });
//                            ContextMenuData.MenuData.Add("返回", 1, TargetTroop, (item) => {
//                                ContextMenu.CloseAll();
//                                GameSystemManager.Instance.BackTo(GameSystem.GetSystem<TroopSystem>());
//                            });
//                            ContextMenu.Show(ContextMenuData.MenuData, clickPosition);
//#else
//                            Action(stayCell);
//#endif
                            Action(stayCell);

                        }
                        break;
                    }
            }
        }
    }
}
