using Sango.Hexagon;
using Sango.Render;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sango.Core
{
    /// <summary>
    /// 单元格类，管理游戏地图中的单个单元格
    /// </summary>
    public class Cell
    {
        /// <summary>
        /// 坐标
        /// </summary>
        public Vector2Int coords;

        /// <summary>
        /// 地形状态
        /// </summary>
        public int terrainState;

        /// <summary>
        /// 天气类型 (待实现)
        /// </summary>
        public int weatherType;

        /// <summary>
        /// 区域ID
        /// </summary>
        public int areaId;

        /// <summary>
        /// 所属城市（这是对象引用，不是 id）
        /// </summary>
        public City BelongCity { get; internal set; }
        /// <summary>
        /// 地形类型对象
        /// </summary>
        public TerrainType TerrainType { get; set; }
        /// <summary>
        /// 立方体坐标
        /// </summary>
        public Hexagon.Hex Cub { get; set; }// { get { return Hexagon.Coord.OffsetToCube(x, y); } }
        /// <summary>
        /// 位置
        /// </summary>
        public Vector3 Position { get; set; }// { get { return Scenario.Cur.Map.Coords2Position(x, y); } }
        /// <summary>
        /// X坐标
        /// </summary>
        public int x { get { return coords.x; } }
        /// <summary>
        /// Y坐标
        /// </summary>
        public int y { get { return coords.y; } }
        //public float Fertility { get; set; }
        //public float Prosperity { get; set; }

        /// <summary>
        /// 部队
        /// </summary>
        public Troop troop;
        /// <summary>
        /// 建筑
        /// </summary>
        public BuildingBase building;
        /// <summary>
        /// 火焰
        /// </summary>
        public Fire fire;
        /// <summary>
        /// 是否可移动
        /// </summary>
        public bool moveAble;
        /// <summary>
        /// 内政模型
        /// </summary>
        public MapObject interiorModel;

        /// <summary>
        /// 成本
        /// </summary>
        internal int _cost = 0;
        /// <summary>
        /// 是否在势力范围
        /// </summary>
        internal bool _isZOC = false;
        /// <summary>
        /// 是否已检查
        /// </summary>
        internal bool _isChecked = false;

        /// <summary>
        /// 从起点到本格的跳数（仅移动范围搜索期间有效，用完清零）。
        /// 用于"深度上限"这个性能保底：移动范围是 BFS 展开，深度越大越慢。
        /// </summary>
        internal int _depth = 0;

        /// <summary>
        /// 是否为内政区域
        /// </summary>
        public bool IsInterior => HasGridState(Sango.Render.MapGrid.GridState.Interior);

        /// <summary>
        /// 是否为贼格
        /// </summary>
        public bool IsThief => HasGridState(Sango.Render.MapGrid.GridState.Thief);


        /// <summary>
        /// 是否是水块
        /// </summary>
        public bool IsWater => TerrainType.isWater;

        /// <summary>
        /// 能否建造
        /// </summary>
        public bool CanBuild => TerrainType.canBuild;

        /// <summary>
        /// 默认构造函数
        /// </summary>
        public Cell()
        {

        }

        /// <summary>
        /// 构造函数
        /// </summary>
        /// <param name="x">X坐标</param>
        /// <param name="y">Y坐标</param>
        public Cell(ushort x, ushort y)
        {
            coords = new Vector2Int()
            {
                x = x,
                y = y
            };
            Cub = Hexagon.Coord.OffsetToCube(x, y);
        }

        /// <summary>
        /// 构造函数
        /// </summary>
        /// <param name="terrainTypeId">地形类型ID</param>
        /// <param name="status">状态</param>
        /// <param name="x">X坐标</param>
        /// <param name="y">Y坐标</param>
        public Cell(byte terrainTypeId, uint status, ushort x, ushort y)
        {
            //terrainType = terrainTypeId;
            coords = new Vector2Int()
            {
                x = x,
                y = y
            };
            Cub = Hexagon.Coord.OffsetToCube(x, y);
        }

        /// <summary>
        /// 初始化单元格
        /// </summary>
        /// <param name="map">地图对象</param>
        public void Init(Map map)
        {
            Vector3 pos = Scenario.Cur.Map.Coords2Position(x, y);
            if (TerrainType.isWater)
                pos.y = MapRender.Instance.mapGrid.GetGridWaterHeight(x, y);
            else
                pos.y = MapRender.Instance.mapGrid.GetGridHeight(x, y);
            Position = pos;
        }

        /// <summary>
        /// 检查部队是否可以通过该单元格（AI 与真实碰撞检测用，忽略迷雾）。
        /// </summary>
        /// <param name="troops">部队</param>
        /// <returns>是否可以通过</returns>
        public bool CanPassThrough(Troop troops)
        {
            return CanPassThrough(troops, false);
        }

        /// <summary>
        /// 检查部队是否可以通过该单元格。
        /// <paramref name="respectFog"/> 为 true 时（仅玩家寻路用），对当前迷雾不可见的部队与非城池建筑视作不阻挡。
        /// </summary>
        public bool CanPassThrough(Troop troops, bool respectFog)
        {
            // 无势力参照：不做拦截，与旧实现的宽松语义保持一致
            if (troops == null || troops.BelongForce == null)
                return true;

            Force self = troops.BelongForce;

            // 【盟友可借道】同盟势力不产生 ZOC（见 Map.IsHostileForce），
            // 若这里仍按"非本势力即不可过"处理，盟友的关隘 / 港口 / 城池会变成一堵
            // 既不能停（CanStay 要求无建筑）、又不能过、还会**截断移动范围向外扩展**
            // （Map.GetMoveRange 用它做展开条件）的墙 —— 部队会永远停在它前一格。
            // 实测反馈：委任军团回城路线被盟友关隘挡住，整支部队原地打转。
            if (this.troop != null
                && (!respectFog || FogIntel.CanSeeTroop(this.troop))
                && this.troop.BelongForce != self
                && !self.IsAlliance(this.troop.BelongForce))
                return false;

            // 无主据点（BelongForce == null）仍不可穿过：它由 TroopAIUtility.TryAttackBlockingCityOnPath
            // 派兵打下来，归本方所有后本条自然放行。
            // 敌方 / 停战方同样不可穿过 —— 停战只保证不主动攻击，不等于开放领土。
            //
            // 【例外】陷阱 / 爆炸物（IsPassableTrap）**可以通过**：
            // 它们在建成后立刻中立（BelongForce == null），若按"非本势力即阻挡"处理，
            // 一颗火球就能截断整条移动范围，部队绕不过也走不过。
            // "不能站立"仍由 CanStay 的"建筑格不可停留"把关，不受本处放行影响。
            if (this.building != null
                && (!respectFog || FogIntel.CanSeeBuilding(this.building))
                && this.building.BelongForce != self
                && !self.IsAlliance(this.building.BelongForce)
                && !(this.building.BuildingType != null && this.building.BuildingType.IsPassableTrap))
                return false;

            return true;
        }
        /// <summary>
        /// 检查部队是否可以移动到该单元格
        /// </summary>
        /// <param name="troops">部队</param>
        /// <returns>是否可以移动</returns>
        public bool CanMove(Troop troops)
        {
            return TerrainType != null && TerrainType.CanMoveBy(troops);
        }
        /// <summary>
        /// 检查部队是否可以停留在该单元格
        /// </summary>
        /// <param name="troops">部队</param>
        /// <returns>是否可以停留</returns>
        public bool CanStay(Troop troops)
        {
            return this.troop == null && this.building == null && CanMove(troops);
        }
        /// <summary>
        /// 检查单元格是否为空
        /// </summary>
        /// <returns>是否为空</returns>
        public bool IsEmpty()
        {
            return this.troop == null && this.building == null;
        }

        /// <summary>
        /// 获取偏移后的单元格
        /// </summary>
        /// <param name="offsetX">X偏移量</param>
        /// <param name="offsetY">Y偏移量</param>
        /// <returns>偏移后的单元格</returns>
        public Cell OffsetCell(int offsetX, int offsetY)
        {
            return Scenario.Cur.Map.GetCell(x + offsetX, y + offsetY);
        }
        /// <summary>
        /// 计算到另一个单元格的距离
        /// </summary>
        /// <param name="other">另一个单元格</param>
        /// <returns>距离</returns>
        public int Distance(Cell other)
        {
            return Cub.Distance(other.Cub);
        }
        /// <summary>
        /// 获取环形区域的单元格
        /// </summary>
        /// <param name="radius">半径</param>
        /// <param name="list">单元格列表</param>
        public void Ring(int radius, List<Cell> list)
        {
            Scenario.Cur.Map.GetRing(this, radius, list);
        }
        /// <summary>
        /// 对环形区域的单元格执行操作
        /// </summary>
        /// <param name="radius">半径</param>
        /// <param name="action">操作</param>
        public void Ring(int radius, Action<Cell> action)
        {
            Scenario.Cur.Map.RingAction(this, radius, action);
        }
        /// <summary>
        /// 对螺旋区域的单元格执行操作
        /// </summary>
        /// <param name="radius">半径</param>
        /// <param name="action">操作</param>
        public void Spiral(int radius, Action<Cell> action)
        {
            Scenario.Cur.Map.SpiralAction(this, radius, action);
        }

        /// <summary>
        /// 对螺旋区域的单元格执行操作
        /// </summary>
        /// <param name="radius">半径</param>
        /// <param name="action">操作</param>
        public bool SpiralHasBuilding(int radius)
        {
            for (int i = 1; i <= radius; i++)
            {
                // 邻居可能为 null（地图边界），必须先判空再继续向外取格，否则空引用
                Cell cell = GetNeighbor(4);
                for (int j = 1; j < i; j++)
                {
                    if (cell == null)
                        break;
                    cell = cell.GetNeighbor(4);
                }

                int dir = 0;
                for (int j = 0; j < 6; j++)
                {
                    if (cell == null)
                        break;
                    int dir_i = dir + j;
                    if (dir_i < 0)
                    {
                        dir_i += 6;
                    }
                    else if (dir_i > 5)
                    {
                        dir_i -= 6;
                    }
                    for (int k = 0; k < i; k++)
                    {
                        if (cell == null)
                            break;
                        if (cell.building != null)
                            return true;
                        cell = cell.GetNeighbor(dir_i);
                    }
                }
            }

            return false;
        }



        /// <summary>
        /// 对螺旋区域的单元格执行操作
        /// </summary>
        /// <param name="radius">半径</param>
        /// <param name="action">操作</param>
        public bool SpiralHasBuilding(int radius, System.Func<BuildingBase, bool> checkFunc)
        {
            for (int i = 1; i <= radius; i++)
            {
                // 邻居可能为 null（地图边界），必须先判空再继续向外取格，否则空引用
                Cell cell = GetNeighbor(4);
                for (int j = 1; j < i; j++)
                {
                    if (cell == null)
                        break;
                    cell = cell.GetNeighbor(4);
                }

                int dir = 0;
                for (int j = 0; j < 6; j++)
                {
                    if (cell == null)
                        break;
                    int dir_i = dir + j;
                    if (dir_i < 0)
                    {
                        dir_i += 6;
                    }
                    else if (dir_i > 5)
                    {
                        dir_i -= 6;
                    }
                    for (int k = 0; k < i; k++)
                    {
                        if (cell == null)
                            break;
                        if (cell.building != null)
                        {
                            if (checkFunc(cell.building))
                                return true;
                        }
                        cell = cell.GetNeighbor(dir_i);
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// 沿方向线对单元格执行操作
        /// </summary>
        /// <param name="to">目标单元格</param>
        /// <param name="length">长度</param>
        /// <param name="action">操作</param>
        public void DirectionLine(Cell to, int length, Action<Cell> action)
        {
            int dir = Cub.DirectionTo(to.Cub);
            if (length < 0)
            {
                dir += 3;
                while (dir > 5)
                    dir -= 6;
            }
            Hex start = Cub;
            int absLength = Math.Abs(length);
            for (int i = 0; i < absLength; ++i)
            {
                start = start.Neighbor(dir);
                Cell cell = Scenario.Cur.Map.GetCell(start);
                if (cell != null && action != null)
                    action(cell);
            }
        }

        /// <summary>
        /// 获取方向线上的单元格
        /// </summary>
        /// <param name="dir">方向</param>
        /// <param name="length">长度</param>
        /// <param name="action">单元格列表</param>
        public void GetDirectionLine(int dir, int length, List<Cell> action)
        {
            Cell dest = this;
            for (int i = 0; i < length; ++i)
            {
                // 走到地图边界后邻居为空，立即停止，避免空引用
                if (dest == null)
                    break;
                dest = dest.GetNeighbor(dir);
                if (dest != null && action != null)
                    action.Add(dest);
            }
        }

        /// <summary>
        /// 沿方向线对单元格执行操作
        /// </summary>
        /// <param name="dir">方向</param>
        /// <param name="length">长度</param>
        /// <param name="action">操作</param>
        public void DirectionLine(int dir, int length, Action<Cell> action)
        {
            Cell dest = this;
            for (int i = 0; i < length; ++i)
            {
                // 走到地图边界后邻居为空，立即停止，避免空引用
                if (dest == null)
                    break;
                dest = dest.GetNeighbor(dir);
                if (dest != null && action != null)
                    action(dest);
            }
        }

        /// <summary>
        /// 获取方向线的有效终点
        /// </summary>
        /// <param name="dir">方向</param>
        /// <param name="length">长度</param>
        /// <returns>终点单元格</returns>
        public Cell DirectionLineValidEnd(int dir, int length)
        {
            Cell dest = this;
            for (int i = 0; i < length; ++i)
            {
                // 走到地图边界后邻居为空，立即停止，避免空引用
                if (dest == null)
                    break;
                dest = dest.GetNeighbor(dir);
            }
            return dest;
        }

        /// <summary>
        /// 获取到另一个单元格的方向
        /// </summary>
        /// <param name="to">目标单元格</param>
        /// <returns>方向</returns>
        public int DirectionTo(Cell to)
        {
            return Cub.DirectionTo(to.Cub);
        }

        /// <summary>
        /// 获取指定方向的邻居单元格
        /// </summary>
        /// <param name="dir">方向</param>
        /// <returns>邻居单元格</returns>
        public Cell GetNeighbor(int dir)
        {
            // 方向归一化到 0~5
            while (dir < 0)
                dir += 6;
            while (dir >= 6)
                dir -= 6;
            // 直接由立方体坐标现算邻居（Hex 为 struct，无堆分配），
            // 地图边界外由 Map.GetCell 统一返回 null，调用方需自行判空
            return Scenario.Cur.Map.GetCell(Cub.Neighbor(dir));
        }

        /// <summary>
        /// 获取所有邻居单元格
        /// </summary>
        /// <param name="predicate">可选的条件过滤器</param>
        /// <returns>邻居单元格列表</returns>
        public List<Cell> GetNeighbors(Func<Cell, bool> predicate = null)
        {
            List<Cell> neighbors = new List<Cell>();
            for (int i = 0; i < 6; i++)
            {
                Cell neighbor = GetNeighbor(i);
                if (neighbor != null)
                {
                    if (predicate == null || predicate(neighbor))
                    {
                        neighbors.Add(neighbor);
                    }
                }
            }
            return neighbors;
        }

        /// <summary>
        /// 获取所有邻居单元格
        /// </summary>
        /// <param name="action">对每个邻居执行的操作</param>
        public void GetNeighbors(Action<Cell> action)
        {
            for (int i = 0; i < 6; i++)
            {
                Cell neighbor = GetNeighbor(i);
                if (neighbor != null)
                {
                    action(neighbor);
                }
            }
        }

        /// <summary>
        /// 检查是否具有指定的网格状态
        /// </summary>
        /// <param name="state">网格状态</param>
        /// <returns>是否具有指定状态</returns>
        public bool HasGridState(MapGrid.GridState state)
        {
            int stateValue = (1 << (int)state);
            return (terrainState & stateValue) == stateValue;
        }

        /// <summary>
        /// 创建内政模型
        /// </summary>
        public void CreateInteriorModel()
        {
            if (interiorModel == null && building == null)
            {
                interiorModel = MapObject.Create($"内政地{x}-{y}");
                interiorModel.objType = MapModels.ObjTypeInterior;
                interiorModel.modelId = 0;
                interiorModel.modelAsset = $"Assets/Model/Prefab/4622.prefab";
                interiorModel.instanceFlag = !Sango.Tools.MapEditor.IsEditOn;
                interiorModel.transform.position = Position + new Vector3(0, 0.7f, 0);
                interiorModel.transform.rotation = Quaternion.Euler(new Vector3(0, GameRandom.Range(0, 10) * 90, 0));
                interiorModel.transform.localScale = Vector3.one;
                interiorModel.bounds = new Sango.Tools.Rect(0, 0, 32, 32);
                MapRender.Instance.AddStatic(interiorModel);
            }
        }

        /// <summary>
        /// 清除内政模型
        /// </summary>
        public void ClearInteriorModel()
        {
            if (interiorModel != null)
            {
                interiorModel.Clear();
                interiorModel = null;
            }
        }

        /// <summary>
        /// 设置内政模型的可见性
        /// </summary>
        /// <param name="b">是否可见</param>
        public void SetInteriorModelVisible(bool b)
        {
            if (interiorModel != null)
            {
                interiorModel.gameObject.SetActive(b);
                if (interiorModel.instanceFlag && interiorModel.manager != null && interiorModel.manager.mapModels != null)
                    interiorModel.manager.mapModels.MarkInstanceDirty(interiorModel);
            }
        }

        /// <summary>
        /// 获取顶点数据
        /// </summary>
        /// <param name="vectors">顶点数组</param>
        public void GetVertexs(Vector3[] vectors)
        {
            MapRender mapRender = MapRender.Instance;
            int x_start = x * 4;
            int y_start = y * 4 - (y % 2) * 2;

            for (int j = 0; j < 5; j++)
            {
                for (int i = 0; i < 5; i++)
                {
                    int vIndex = j * 5 + i;
                    MapData.VertexData vertexData = mapRender.mapData.GetVertexData(x_start + i, y_start + j);
                    Vector3 v = vectors[vIndex];
                    v.y = vertexData.height * 0.5f;
                    vectors[vIndex] = v;
                }
            }
        }

        public bool IsQRSLine(Cell cell)
        {
            Hex otherCub = cell.Cub;
            return (Cub.q == otherCub.q && Cub.s != otherCub.s && Cub.r != otherCub.r) ||
                (Cub.q != otherCub.q && Cub.s == otherCub.s && Cub.r != otherCub.r)
                || (Cub.q != otherCub.q && Cub.s != otherCub.s && Cub.r == otherCub.r);
        }
    }
}
