
using Sango.Core;
using Sango.Tools;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace Sango.Render
{

    public class MapGrid : MapProperty
    {
        /// 我们的地图是一个odd-q排列的地格
        public Sango.Hexagon.HexWorld hexWorld;
        public Vector2Int bounds;
        public int gridSize = -1;
        public int gridVertexCount;
        public Texture gridTexture;
        public string gridTextureName = "grid";
        private int quadSize = 20;
        public Texture2D GridMaskTexture;   // a为是否显示r红色格子g绿色格子b蓝色格子
        public Texture2D RangeMaskTexture;  // a为是否显示r为当前选择地格g为我方范围b为敌方范围
        public Texture2D DarkMaskTexture;  // a为是否显示

        /// <summary>
        /// 战争迷雾遮罩：R=已探索(0/1)，G=当前可见(0/1)，A=1。
        /// 与临时压暗用的 DarkMaskTexture 完全独立，避免攻击/建造预览把持久迷雾冲掉。
        /// </summary>
        public Texture2D FogMaskTexture;

        /// <summary>
        /// 解析软迷雾遮罩：R=已探索(0/1)，G=当前可见软 alpha。
        /// 硬边 FogMaskTexture 继续给物件裁切/水面使用；地形与雷达只采样这张软遮罩。
        /// G 通道由 FogSystem 按“半径内全亮、半径外一圈按真实世界距离衰减”生成，
        /// 不再做逐格高斯卷积，因此不会出现六边形错列造成的水平间隔条纹。
        /// </summary>
        public Texture2D FogSoftTexture;

        // ---- 迷雾增量缓存 ---------------------------------------------------
        // 部队每走一格都会 Commit 一次；硬遮罩和软遮罩都只把发生变化的格写回纹理，
        // 避免移动端每次 Commit 都全图 GetPixels32 + SetPixels32 + Apply 造成同步 GPU 停顿。
        Color32[] fogMaskPixels;
        bool fogMaskInitialized;
        Color32[] fogSoftPixels;
        bool fogSoftInitialized;
        // 最近一次软遮罩更新的脏矩形（纹理坐标）：雷达地图据此只重算、上传变化区。
        int fogSoftDirtyMinX;
        int fogSoftDirtyMinY;
        int fogSoftDirtyMaxX;
        int fogSoftDirtyMaxY;
        bool fogSoftHasDirty;
        // 遮罩脏矩形上传复用的像素块缓冲（硬 / 软遮罩按 set→apply 顺序复用同一块）。
        Color32[] fogDirtyPatch;

        /// <summary>供雷达地图复用的软遮罩像素缓存（与 FogSoftTexture 同序）。</summary>
        internal Color32[] FogSoftPixels { get { return fogSoftPixels; } }

        /// <summary>取最近一次软遮罩更新的纹理像素脏矩形；本次无变化时返回 false。</summary>
        internal bool TryGetFogSoftDirtyRect(out int minX, out int minY, out int maxX, out int maxY)
        {
            minX = fogSoftDirtyMinX;
            minY = fogSoftDirtyMinY;
            maxX = fogSoftDirtyMaxX;
            maxY = fogSoftDirtyMaxY;
            return fogSoftHasDirty;
        }

        /// <summary>迷雾是否启用（写入 shader 全局 _FogEnabled）</summary>
        bool fogEnabled;

        private GridData[][] gridDatas;
        public enum GridState : int
        {
            None = 0,
            Defence = 1,
            Interior = 2,
            Thief = 3,
        }

        public class San11GridData
        {
            // HeadInfo = "SHEX0008";

            // 311结构
            public byte tType;     // 地形类型 (值)
            public byte areaId;    // 区域ID (值)
            public byte lpB;       // lpB (值)
            public byte trap;      // 陷阱 0:无 1堤防 2落石
            public byte dir;       // 方向 0:左上 1:上 2右上 3左下 4下 5右下 6无
            public byte interior;  // 内政
            public byte defence;   // 防守
            public byte thief;     // 贼
            public byte flood;     // 水淹
            public byte fire;      // 火焰的智力(值),为0则没有火,否则为放火者的智力值0-255
            public byte ruins;     // 庙与遗迹 

            public void OnLoad(int versionCode, BinaryReader reader)
            {
                tType = reader.ReadByte();
                areaId = reader.ReadByte();
                lpB = reader.ReadByte();
                trap = reader.ReadByte();
                dir = reader.ReadByte();
                interior = reader.ReadByte();
                defence = reader.ReadByte();
                thief = reader.ReadByte();
                flood = reader.ReadByte();
                fire = reader.ReadByte();
                ruins = reader.ReadByte();
            }
            public void OnSave(BinaryWriter writer)
            {
                writer.Write(tType);
                writer.Write(areaId);
                writer.Write(lpB);
                writer.Write(trap);
                writer.Write(dir);
                writer.Write(interior);
                writer.Write(defence);
                writer.Write(thief);
                writer.Write(flood);
                writer.Write(fire);
                writer.Write(ruins);
            }
        }

        public class GridData
        {
            public byte terrainType;
            public int terrainState;
            public ushort areaId;


            public UnityEngine.UI.Text textObj;
            public bool visible;

            //public int terrainState;
#if UNITY_STANDALONE_WIN
            public San11GridData san11GridData;
#endif
            public GridData()
            {
#if UNITY_STANDALONE_WIN

                san11GridData = new San11GridData()
                {
                    tType = 31,
                    dir = 6
                };
#endif
            }
            public void SetTerrainType(byte v)
            {
                terrainType = v;
            }


            public void SetGridState(GridState state, bool b)
            {
                int stateValue = (1 << (int)state);
                if (b)
                {
                    if ((terrainState & stateValue) == stateValue)
                        return;
                    terrainState |= (1 << (int)state);
                }
                else
                {
                    if ((terrainState & stateValue) != stateValue)
                        return;
                    terrainState ^= (1 << (int)state);
                }
            }
            public bool HasGridState(GridState state)
            {
                int stateValue = (1 << (int)state);
                return (terrainState & stateValue) == stateValue;
            }

            public void OnLoad(int versionCode, BinaryReader reader)
            {
                terrainType = reader.ReadByte();
                if (versionCode >= 7)
                    terrainState = reader.ReadInt32();
                if (versionCode >= 8)
                    areaId = reader.ReadUInt16();

                if (versionCode < 5)
                {
                    reader.ReadInt32();
                    if (versionCode > 0)
                    {
                        San11GridData sanData = new San11GridData();
                        sanData.OnLoad(versionCode, reader);
                        terrainType = (byte)(sanData.tType + 1);
                        areaId = (ushort)(sanData.areaId + 1);
                        if (sanData.defence > 0)
                            SetGridState(GridState.Defence, true);
                        if (sanData.thief > 0)
                            SetGridState(GridState.Thief, true);
                        if (sanData.interior > 0)
                            SetGridState(GridState.Interior, true);
                    }
                }
            }
            public void OnSave(BinaryWriter writer)
            {
                writer.Write(terrainType);
                writer.Write(terrainState);
                writer.Write(areaId);
                //san11GridData.OnSave(writer);
            }
        }

        public MapGrid(MapRender map) : base(map)
        {
            hexWorld = new Hexagon.HexWorld(new Hexagon.Point(gridSize, gridSize), new Hexagon.Point(0, 0));
        }
        public override void Init()
        {
            base.Init();
            if (gridSize <= 0)
                Create(quadSize);
            SetGridTexture("grid");
            ShowGrid(true);
            SetDarkMask(false);
        }
        public override void Clear()
        {
            base.Clear();
            Shader.SetGlobalTexture("_GridMask", null);
            Shader.SetGlobalTexture("_RangeMask", null);
            Shader.SetGlobalTexture("_FogMask", null);
            Shader.SetGlobalTexture("_FogSoftMask", null);
            Shader.SetGlobalFloat("_FogEnabled", 0f);
            if (FogMaskTexture != null)
            {
                GameObject.Destroy(FogMaskTexture);
                FogMaskTexture = null;
            }
            if (FogSoftTexture != null)
            {
                GameObject.Destroy(FogSoftTexture);
                FogSoftTexture = null;
            }
            ResetSoftFogCache();
            fogEnabled = false;
            gridDatas = null;
        }

        public void Create(int size)
        {
            Sango.Log.Info(string.Format("创建格子: size: {0}", size), Sango.Log.LogType.World);

            // 【防御】地图数据未初始化 / 宽高不是 4 的倍数时，MapData.Create 会静默返回，
            // world_width / world_height 保持 0，bounds 也就是 0；
            // 此时 Texture2D(0,0) + SetPixels32 会抛
            // "texture data is either not readable, corrupted or does not exist"
            //（实战崩栈：MapEditor.CreateNewMap → MapGrid.Create）。
            if (map == null || map.mapData == null || map.mapData.vertexDatas == null
                || map.mapData.world_width <= 0 || map.mapData.world_height <= 0)
            {
                Sango.Log.Error("[地图格子] 地图数据尚未就绪，跳过格子纹理创建");
                return;
            }

            gridSize = Mathf.Max(size, map.mapData.quadSize);
            gridVertexCount = gridSize / map.mapData.quadSize;
            bounds = new Vector2Int(map.mapData.world_width / gridSize, map.mapData.world_height / gridSize);
            if (bounds.x <= 0 || bounds.y <= 0)
            {
                Sango.Log.Error($"[地图格子] 地图尺寸非法({map.mapData.world_width}x{map.mapData.world_height})，跳过格子纹理创建");
                return;
            }
            hexWorld.InitLayout(new Hexagon.Point(gridSize, gridSize), new Hexagon.Point(0, 0));

            if (GridMaskTexture != null)
            {
                GameObject.Destroy(GridMaskTexture);
            }
            GridMaskTexture = new Texture2D(bounds.x, bounds.y, TextureFormat.ARGB32, false);
            GridMaskTexture.wrapMode = TextureWrapMode.Clamp;
            GridMaskTexture.filterMode = FilterMode.Point;

            if (RangeMaskTexture != null)
            {
                GameObject.Destroy(RangeMaskTexture);
            }

            RangeMaskTexture = new Texture2D(bounds.x, bounds.y, TextureFormat.ARGB32, false);
            RangeMaskTexture.wrapMode = TextureWrapMode.Clamp;
            RangeMaskTexture.filterMode = FilterMode.Point;

            DarkMaskTexture = new Texture2D(bounds.x, bounds.y, TextureFormat.ARGB32, false);
            DarkMaskTexture.wrapMode = TextureWrapMode.Clamp;
            DarkMaskTexture.filterMode = FilterMode.Point;

            if (FogMaskTexture != null)
            {
                GameObject.Destroy(FogMaskTexture);
            }
            FogMaskTexture = new Texture2D(bounds.x, bounds.y, TextureFormat.ARGB32, false);
            FogMaskTexture.wrapMode = TextureWrapMode.Clamp;
            FogMaskTexture.filterMode = FilterMode.Point;

            if (FogSoftTexture != null)
            {
                GameObject.Destroy(FogSoftTexture);
            }
            FogSoftTexture = new Texture2D(bounds.x, bounds.y, TextureFormat.ARGB32, false);
            FogSoftTexture.wrapMode = TextureWrapMode.Clamp;
            FogSoftTexture.filterMode = FilterMode.Bilinear;
            ResetSoftFogCache();

            // 【性能】三张蒙版纹理用 SetPixels32 一次性清空，
            // 替代原先逐像素 SetPixel（数十万次原生调用）
            Color32[] clearPixels = new Color32[bounds.x * bounds.y];
            GridMaskTexture.SetPixels32(clearPixels);
            RangeMaskTexture.SetPixels32(clearPixels);
            DarkMaskTexture.SetPixels32(clearPixels);
            GridMaskTexture.Apply(false);
            RangeMaskTexture.Apply(false);
            DarkMaskTexture.Apply(false);

            // 迷雾纹理初始为全 0（R=0 未探索 / G=0 不可见），shader 开关默认关闭，
            // 因此不开启迷雾的剧本画面与改动前完全一致。
            FogMaskTexture.SetPixels32(new Color32[bounds.x * bounds.y]);
            FogMaskTexture.Apply(false);
            FogSoftTexture.SetPixels32(new Color32[bounds.x * bounds.y]);
            FogSoftTexture.Apply(false);

            Shader.SetGlobalTexture("_GridMask", GridMaskTexture);
            Shader.SetGlobalTexture("_RangeMask", RangeMaskTexture);
            Shader.SetGlobalTexture("_DarkMask", DarkMaskTexture);
            Shader.SetGlobalTexture("_FogMask", FogMaskTexture);
            Shader.SetGlobalTexture("_FogSoftMask", FogSoftTexture);
            Shader.SetGlobalFloat("_GridSize", gridSize);
            Shader.SetGlobalFloat("_FogEnabled", 0f);




            gridDatas = new GridData[bounds.x][];
            for (int x = 0; x < gridDatas.Length; ++x)
            {
                GridData[] yTable = new GridData[bounds.y];
                for (int y = 0; y < yTable.Length; ++y)
                {
                    yTable[y] = new GridData
                    {
                        terrainType = 31,
                        //terrainState = 0
                    };
                }
                gridDatas[x] = yTable;
            }

        }
        public void ClearGridData()
        {
            for (int x = 0; x < gridDatas.Length; ++x)
            {
                GridData[] yTable = gridDatas[x];
                for (int y = 0; y < yTable.Length; ++y)
                {
                    GridData data = yTable[y];
                    data.terrainType = 0;
                    //data.terrainState = 0;
                    yTable[y] = data;
                    SetMovable(x, y, false);
                }
            }
        }
        public void SetGridTexture(string name)
        {
            gridTextureName = name;
            Texture tex = map.CreateTexture("Grid/" + gridTextureName);
            gridTexture = tex;
            tex.mipMapBias = -1110.4f;
            Shader.SetGlobalTexture("_GridTex", gridTexture);
        }
        //public void LoadFrom311GridData(string filename)
        //{
        //    FileStream fs = new FileStream(filename, FileMode.Open, FileAccess.Read);
        //    BinaryReader binr = new BinaryReader(fs);
        //    binr.ReadBytes(8);
        //    for (int i = 0; i < 40000; ++i) {
        //        int y = i % 200;
        //        int x = i / 200;
        //        GridData data = gridDatas[x + 28][y + 28];
        //        data.san11GridData.OnLoad(0, binr);
        //    }
        //}
        public void SaveTo311GridData(string filename)
        {
            FileStream fs = new FileStream(filename, FileMode.Create, FileAccess.ReadWrite);
            BinaryWriter binr = new BinaryWriter(fs);
            //SHEX0008
            binr.Write('S');
            binr.Write('H');
            binr.Write('E');
            binr.Write('X');
            binr.Write('0');
            binr.Write('0');
            binr.Write('0');
            binr.Write('8');
            for (int i = 0; i < 40000; ++i)
            {
                int y = i % 200;
                int x = i / 200;
                GridData data = gridDatas[x + 28][y + 28];
#if UNITY_STANDALONE_WIN

                if (data.san11GridData != null)
                {
                    data.san11GridData.tType = (byte)(data.terrainType - 1);
                    data.san11GridData.areaId = (byte)(data.areaId - 1);
                    data.san11GridData.defence = (byte)(data.HasGridState(GridState.Defence) ? 1 : 0);
                    data.san11GridData.thief = (byte)(data.HasGridState(GridState.Thief) ? 1 : 0);
                    data.san11GridData.interior = (byte)(data.HasGridState(GridState.Interior) ? 1 : 0);
                    data.san11GridData.OnSave(binr);
                }
#endif
            }
        }

        public void LoadFrom311GridData(string filename)
        {
            FileStream fs = new FileStream(filename, FileMode.Open, FileAccess.Read);
            BinaryReader binr = new BinaryReader(fs);
            binr.ReadBytes(8);
            for (int i = 0; i < 40000; ++i)
            {
                int y = i % 200;
                int x = i / 200;
                GridData data = gridDatas[x + 28][y + 28];
#if UNITY_STANDALONE_WIN

                San11GridData sanData = new San11GridData();
                sanData.OnLoad(0, binr);
                data.terrainType = (byte)(sanData.tType + 1);
                data.areaId = (ushort)(sanData.areaId + 1);
                data.SetGridState(GridState.Defence, sanData.defence > 0);
                data.SetGridState(GridState.Thief, sanData.thief > 0);
                data.SetGridState(GridState.Interior, sanData.interior > 0);
                data.san11GridData = sanData;
#endif
            }
        }

        internal override void OnSave(BinaryWriter writer)
        {
            writer.Write(gridSize);
            for (int x = 0; x < gridDatas.Length; ++x)
            {
                GridData[] yTable = gridDatas[x];
                for (int y = 0; y < yTable.Length; ++y)
                {
                    GridData data = yTable[y];
                    data.OnSave(writer);
                }
            }
            if (string.IsNullOrEmpty(gridTextureName))
                writer.Write("");
            else
                writer.Write(gridTextureName);
        }

        internal override void OnSaveScale(BinaryWriter writer, int scale)
        {
            writer.Write(gridSize);

            int scaleLength = gridDatas.Length * scale;
            for (int x = 0; x < scaleLength; ++x)
            {
                GridData[] yTable = gridDatas[x / 2];
                int y_scaleLength = yTable.Length * scale;
                for (int y = 0; y < y_scaleLength; ++y)
                {
                    GridData data = yTable[y / 2];
                    data.OnSave(writer);
                }
            }
            if (string.IsNullOrEmpty(gridTextureName))
                writer.Write("");
            else
                writer.Write(gridTextureName);
        }

        internal override void OnLoad(int versionCode, BinaryReader reader)
        {
            string gridTexName = null;
            if (versionCode < 6)
                gridTexName = reader.ReadString();
            int size = reader.ReadInt32();

            Create(size);
            map.OnInitGrid();

            if (versionCode >= 5)
            {
                // 【性能】新版格式每格字节数固定，一次性 ReadBytes 读入内存再解析，
                // 替代原先数十万次 BinaryReader 调用；
                // 蒙版纹理也改为 GetPixels32 整块取出 → 内存中改 alpha → SetPixels32 一次写回，
                // 替代原先每格一次 GetPixel + SetPixel 的原生纹理调用（这是原加载的最大热点）。
                // 每格字节数: terrainType(1) + terrainState(4,仅v>=7) + areaId(2,仅v>=8)
                int bytesPerCell = 1;
                if (versionCode >= 7) bytesPerCell += 4;
                if (versionCode >= 8) bytesPerCell += 2;

                int width = gridDatas.Length;
                int height = gridDatas[0].Length;
                long totalCells = (long)width * height;
                long totalBytes = totalCells * bytesPerCell;
                byte[] cellBuffer = reader.ReadBytes((int)totalBytes);
                if (cellBuffer.Length < totalBytes)
                {
                    // 数据不足说明地图文件损坏，给出明确的中文日志
                    Sango.Log.Error("地图格子数据不完整,文件可能已损坏!", Sango.Log.LogType.World);
                    return;
                }

                Color32[] maskPixels = GridMaskTexture.GetPixels32();
                int maskWidth = GridMaskTexture.width;

                int offset = 0;
                for (int x = 0; x < width; ++x)
                {
                    GridData[] yTable = gridDatas[x];
                    for (int y = 0; y < height; ++y)
                    {
                        GridData data = yTable[y];
                        data.terrainType = cellBuffer[offset];
                        offset += 1;
                        if (versionCode >= 7)
                        {
                            data.terrainState = cellBuffer[offset]
                                | (cellBuffer[offset + 1] << 8)
                                | (cellBuffer[offset + 2] << 16)
                                | (cellBuffer[offset + 3] << 24);
                            offset += 4;
                        }
                        if (versionCode >= 8)
                        {
                            data.areaId = (ushort)(cellBuffer[offset] | (cellBuffer[offset + 1] << 8));
                            offset += 2;
                        }

                        TerrainType terrainType = GameData.Instance.ScenarioCommonData.TerrainTypes.Get(data.terrainType);
                        if (terrainType != null && terrainType.moveable)
                        {
                            // 纹理按垂直翻转存储（与旧逻辑保持一致）
                            int py = GridMaskTexture.height - y - 1;
                            maskPixels[py * maskWidth + x].a = 255;
                        }

                        map.OnBindGridData(x, y, data);
                    }
                }
                GridMaskTexture.SetPixels32(maskPixels);
            }
            else
            {
                // 旧版本(<5)每格结构不固定（含 311 结构），保留逐格读取
                for (int x = 0; x < gridDatas.Length; ++x)
                {
                    GridData[] yTable = gridDatas[x];
                    for (int y = 0; y < yTable.Length; ++y)
                    {
                        GridData data = yTable[y];
                        data.OnLoad(versionCode, reader);
                        yTable[y] = data;
                        TerrainType terrainType = GameData.Instance.ScenarioCommonData.TerrainTypes.Get(data.terrainType);
                        if (terrainType != null && terrainType.moveable)
                        {
                            int py = GridMaskTexture.height - y - 1;
                            Color c = GridMaskTexture.GetPixel(x, py);
                            c.a = 1;
                            GridMaskTexture.SetPixel(x, py, c);
                        }

                        map.OnBindGridData(x, y, data);
                    }
                }
            }

            if (versionCode >= 6)
                gridTexName = reader.ReadString();
            SetGridTexture(string.IsNullOrEmpty(gridTexName) ? "grid" : gridTexName);
            ApplyGridMask();
        }
        public void ShowGrid(bool b)
        {
            Shader.SetGlobalFloat("_GridFlag", b ? 1 : 0);
        }
        public void SetDarkMask(bool b)
        {
            Shader.SetGlobalFloat("_DarkFlag", b ? 1 : 0);
        }
        public void SetGridEnable(int x, int y, bool b, bool init = false)
        {
            y = GridMaskTexture.height - y - 1;
            if (!init)
            {
                Color c = GridMaskTexture.GetPixel(x, y);
                c.a = b ? 1 : 0;
                GridMaskTexture.SetPixel(x, y, c);
            }
            else
            {
                GridMaskTexture.SetPixel(x, y, b ? Color.black : Color.clear);
            }
        }
        public bool GetMovable(GridData data)
        {
            TerrainType terrainType = GameData.Instance.ScenarioCommonData.TerrainTypes.Get(data.terrainType);
            return terrainType.moveable;
        }

        public void BeginUpdateMovable(int x, int y)
        {
            GridData data = gridDatas[x][y];
            bool moveable = GetMovable(data);
            y = GridMaskTexture.height - y - 1;
            Color c = GridMaskTexture.GetPixel(x, y);
            c.a = moveable ? 1 : 0;
            GridMaskTexture.SetPixel(x, y, c);
        }

        public void SetMovable(int x, int y, bool b)
        {
            //GridData data = gridDatas[x][y];
            //data.SetGridState(GridState.Moveable, b);
            //gridDatas[x][y] = data;

            y = GridMaskTexture.height - y - 1;
            Color c = GridMaskTexture.GetPixel(x, y);
            c.a = b ? 1 : 0;
            GridMaskTexture.SetPixel(x, y, c);
        }
        public void EndUpdateMovable()
        {
            ApplyGridMask();
        }

        public void SetTerrainType(int x, int y, int t)
        {
            // 与 GetGridData 同口径判空：地图生成窗口在"网格尚未 Create 完成"的中间态
            // 就会写回地形（MapGenContext.ApplyCellTerrain）。旧写法 `gridDatas[x][y]`
            // 在 gridDatas 或 gridDatas[x] 为 null 时抛 NullReferenceException，
            // 直接中断整个地形写回流程（实战崩栈：MapGrid.SetTerrainType ← MapGenContext.ApplyCellTerrain）。
            if (gridDatas == null || x < 0 || x >= gridDatas.Length)
                return;

            GridData[] yTable = gridDatas[x];
            if (yTable == null || y < 0 || y >= yTable.Length)
                return;

            GridData data = yTable[y];
            data.terrainType = (byte)t;
            yTable[y] = data;
        }
        public void SetGridMaskColor(int x, int y, Color c)
        {
            y = GridMaskTexture.height - y - 1;
            GridMaskTexture.SetPixel(x, y, c);
        }
        public void ApplyGridMask()
        {
            GridMaskTexture.Apply(false);
        }
        public void SetRangMaskColor(int x, int y, Color c)
        {
            y = RangeMaskTexture.height - y - 1;
            RangeMaskTexture.SetPixel(x, y, c);
        }
        public void ApplyRangMask()
        {
            RangeMaskTexture.Apply(false);
        }
        public void SetDarkMaskColor(int x, int y, Color c)
        {
            y = DarkMaskTexture.height - y - 1;
            DarkMaskTexture.SetPixel(x, y, c);
        }
        public void ApplyDarkMask()
        {
            DarkMaskTexture.Apply(false);
        }

        #region 战争迷雾遮罩

        /// <summary>切换迷雾 shader 全局开关。关闭时地形 shader 完全跳过迷雾采样。</summary>
        public void SetFogEnabled(bool enabled)
        {
            fogEnabled = enabled;
            Shader.SetGlobalFloat("_FogEnabled", enabled ? 1f : 0f);
        }

        /// <summary>
        /// 同步更新硬迷雾遮罩（FogMaskTexture）与软迷雾遮罩（FogSoftTexture）。
        /// 单次遍历同时更新两份像素缓存并记录各自脏矩形，无变化时不上传纹理。
        /// 【坐标】与 SetDarkMaskColor 保持一致：纹理 y 轴与逻辑 y 轴相反，需要翻转。
        /// </summary>
        /// <param name="explored">已探索位图（扁平下标 x*height+y）</param>
        /// <param name="visible">当前可见位图</param>
        /// <param name="landmarks">城池所在格位图（黑雾区保留显示的物件）</param>
        /// <param name="width">逻辑地图宽</param>
        /// <param name="height">逻辑地图高</param>
        public void SetFogMask(System.Collections.BitArray explored, System.Collections.BitArray visible,
            System.Collections.BitArray landmarks, int width, int height)
        {
            if (FogMaskTexture == null || FogSoftTexture == null || explored == null || visible == null)
                return;
            if (width <= 0 || height <= 0)
                return;

            int texW = FogMaskTexture.width;
            int texH = FogMaskTexture.height;
            int softW = FogSoftTexture.width;
            int softH = FogSoftTexture.height;
            int pixelCount = texW * texH;
            if (fogMaskPixels == null || fogMaskPixels.Length != pixelCount)
            {
                fogMaskPixels = new Color32[pixelCount];
                fogMaskInitialized = false;
            }

            bool sameSize = texW == softW && texH == softH && softW > 0 && softH > 0;
            if (sameSize && (fogSoftPixels == null || fogSoftPixels.Length != pixelCount))
            {
                fogSoftPixels = new Color32[pixelCount];
                fogSoftInitialized = false;
            }

            int minX = texW, minY = texH, maxX = -1, maxY = -1;
            int softMinX = softW, softMinY = softH, softMaxX = -1, softMaxY = -1;
            int maxCellsX = System.Math.Min(width, texW);
            int maxCellsY = System.Math.Min(height, texH);
            for (int x = 0; x < maxCellsX; x++)
            {
                for (int y = 0; y < maxCellsY; y++)
                {
                    int idx = x * height + y;
                    if (idx >= explored.Length || idx >= visible.Length)
                        break;
                    byte r = explored[idx] ? (byte)255 : (byte)0;
                    byte g = visible[idx] ? (byte)255 : (byte)0;
                    byte b = landmarks != null && idx < landmarks.Length && landmarks[idx] ? (byte)255 : (byte)0;
                    int py = texH - y - 1;
                    int texIdx = py * texW + x;
                    Color32 pixel = new Color32(r, g, b, 255);
                    Color32 old = fogMaskPixels[texIdx];
                    if (!fogMaskInitialized || old.r != pixel.r || old.g != pixel.g
                        || old.b != pixel.b || old.a != pixel.a)
                    {
                        fogMaskPixels[texIdx] = pixel;
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (py < minY) minY = py;
                        if (py > maxY) maxY = py;
                    }

                    if (sameSize)
                    {
                        Color32 softOld = fogSoftPixels[texIdx];
                        if (!fogSoftInitialized || softOld.r != r || softOld.g != g)
                        {
                            fogSoftPixels[texIdx] = new Color32(r, g, 0, 255);
                            if (x < softMinX) softMinX = x;
                            if (x > softMaxX) softMaxX = x;
                            if (py < softMinY) softMinY = py;
                            if (py > softMaxY) softMaxY = py;
                        }
                    }
                }
            }

            // 硬遮罩有变化才上传；无变化时完全不碰 GPU。
            if (maxX >= 0)
            {
                if (!fogMaskInitialized)
                {
                    minX = 0;
                    minY = 0;
                    maxX = texW - 1;
                    maxY = texH - 1;
                    fogMaskInitialized = true;
                }

                int dirtyW = maxX - minX + 1;
                int dirtyH = maxY - minY + 1;
                Color32[] dirtyPatch = EnsureFogDirtyPatch(dirtyW * dirtyH);
                for (int y = minY; y <= maxY; y++)
                {
                    int src = y * texW + minX;
                    int dst = (y - minY) * dirtyW;
                    System.Array.Copy(fogMaskPixels, src, dirtyPatch, dst, dirtyW);
                }
                FogMaskTexture.SetPixels32(minX, minY, dirtyW, dirtyH, dirtyPatch);
                FogMaskTexture.Apply(false);
            }

            if (sameSize)
                UploadSoftFogDirtyRect(softW, softH, softMinX, softMinY, softMaxX, softMaxY);
            else
                BuildSoftFogMask(explored, visible, width, height);
        }

        void UploadSoftFogDirtyRect(int texW, int texH, int minX, int minY, int maxX, int maxY)
        {
            if (maxX < 0)
            {
                fogSoftHasDirty = false;
                return;
            }

            if (!fogSoftInitialized)
            {
                minX = 0;
                minY = 0;
                maxX = texW - 1;
                maxY = texH - 1;
                fogSoftInitialized = true;
            }

            if (minX < 0) minX = 0;
            if (minY < 0) minY = 0;
            if (maxX >= texW) maxX = texW - 1;
            if (maxY >= texH) maxY = texH - 1;
            fogSoftDirtyMinX = minX;
            fogSoftDirtyMinY = minY;
            fogSoftDirtyMaxX = maxX;
            fogSoftDirtyMaxY = maxY;
            fogSoftHasDirty = maxX >= minX && maxY >= minY;

            int dirtyW = maxX - minX + 1;
            int dirtyH = maxY - minY + 1;
            Color32[] dirtyPatch = EnsureFogDirtyPatch(dirtyW * dirtyH);
            for (int y = minY; y <= maxY; y++)
            {
                int src = y * texW + minX;
                int dst = (y - minY) * dirtyW;
                System.Array.Copy(fogSoftPixels, src, dirtyPatch, dst, dirtyW);
            }
            FogSoftTexture.SetPixels32(minX, minY, dirtyW, dirtyH, dirtyPatch);
            FogSoftTexture.Apply(false);
        }

        /// <summary>取足够容纳 count 个像素的复用脏矩形上传缓冲。</summary>
        Color32[] EnsureFogDirtyPatch(int count)
        {
            if (fogDirtyPatch == null || fogDirtyPatch.Length < count)
                fogDirtyPatch = new Color32[count];
            return fogDirtyPatch;
        }

        /// <summary>清空硬 / 软遮罩增量缓存：换地图 / 清地图时调用。</summary>
        void ResetSoftFogCache()
        {
            fogMaskPixels = null;
            fogMaskInitialized = false;
            fogSoftPixels = null;
            fogSoftInitialized = false;
            fogSoftHasDirty = false;
            fogSoftDirtyMinX = 0;
            fogSoftDirtyMinY = 0;
            fogSoftDirtyMaxX = 0;
            fogSoftDirtyMaxY = 0;
            fogDirtyPatch = null;
        }

        /// <summary>
        /// 增量写入软遮罩：R=已探索位，G=当前可见位，均与第一层同样靠双线性采样做柔边。
        /// 第二层迷雾直接使用 G 的插值结果（explored * (1 - visibleNow)），与第一层柔边口径一致。
        ///
        /// 【坐标约定】纹理按逻辑格 x/y 平铺，py = texH - y - 1；shader 必须用无半列偏移的
        /// 逻辑格 UV 采样这张软遮罩，否则奇偶列会各采到不同行，条纹会重新出现。
        /// </summary>
        void BuildSoftFogMask(System.Collections.BitArray explored, System.Collections.BitArray visible,
            int width, int height)
        {
            if (FogSoftTexture == null || explored == null || visible == null)
                return;

            int texW = FogSoftTexture.width;
            int texH = FogSoftTexture.height;
            if (texW <= 0 || texH <= 0)
                return;

            int pixelCount = texW * texH;
            if (fogSoftPixels == null || fogSoftPixels.Length != pixelCount)
            {
                fogSoftPixels = new Color32[pixelCount];
                fogSoftInitialized = false;
            }

            // 第一遍：比较新旧通道值，记录变化格的纹理空间外接矩形。
            int minX = texW;
            int minY = texH;
            int maxX = -1;
            int maxY = -1;
            int maxCellsX = System.Math.Min(width, texW);
            int maxCellsY = System.Math.Min(height, texH);
            for (int x = 0; x < maxCellsX; x++)
            {
                for (int y = 0; y < maxCellsY; y++)
                {
                    int idx = x * height + y;
                    if (idx >= explored.Length || idx >= visible.Length)
                        break;

                    // 第二层与第一层使用同一套柔边：写入硬位图，由纹理双线性采样插值出边缘渐变。
                    byte r = explored[idx] ? (byte)255 : (byte)0;
                    byte g = visible[idx] ? (byte)255 : (byte)0;

                    int py = texH - y - 1;
                    int texIdx = py * texW + x;
                    Color32 pixel = new Color32(r, g, 0, 255);
                    if (fogSoftInitialized && fogSoftPixels[texIdx].r == pixel.r
                        && fogSoftPixels[texIdx].g == pixel.g)
                        continue;

                    fogSoftPixels[texIdx] = pixel;
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (py < minY) minY = py;
                    if (py > maxY) maxY = py;
                }
            }

            UploadSoftFogDirtyRect(texW, texH, minX, minY, maxX, maxY);
        }

        /// <summary>设置两级遮罩颜色（线性空间 RGB，A 为混合强度）。</summary>
        public void SetFogColors(Color unexplored, Color explored)
        {
            Shader.SetGlobalColor("_FogUnexploredColor", unexplored);
            Shader.SetGlobalColor("_FogExploredColor", explored);
        }

        #endregion

        /// <summary>
        /// 取地格数据。
        ///
        /// 【为什么判空】<c>gridDatas</c> 只在 <see cref="Create"/> 里分配，<see cref="Clear"/> 会把它置 null；
        /// 而 <c>bounds</c> 可能来自存档 / 上一次 Create 的残留尺寸，与实际行数不一致。
        /// 地图生成窗口（MapEditor → MapGen）在"地图尚未 Create 完成"的中间态就会遍历全图取格，
        /// 旧写法 `gridDatas[x][y]` 会抛 NullReferenceException（gridDatas[x] 为 null）并中断 OnGUI。
        /// 这里统一返回 null，调用方按"该格无数据"处理（MapGenContext.BuildMaterialTable 已判空）。
        /// </summary>
        /// <param name="x">列坐标</param>
        /// <param name="y">行坐标</param>
        /// <returns>地格数据；数据未就绪或坐标越界时返回 null</returns>
        public GridData GetGridData(int x, int y)
        {
            if (gridDatas == null || x < 0 || x >= gridDatas.Length)
                return null;

            GridData[] yTable = gridDatas[x];
            if (yTable == null || y < 0 || y >= yTable.Length)
                return null;

            return yTable[y];
        }
        public float GetGridHeight(int x, int y)
        {
            int xCount = gridVertexCount * x + gridVertexCount / 2;
            int yCount = gridVertexCount * y + (x % 2) * gridVertexCount / 2 + gridVertexCount / 2;
            return map.mapData.GetHeight(xCount, yCount);
        }

        public float GetGridWaterHeight(int x, int y)
        {
            int xCount = gridVertexCount * x + gridVertexCount / 2;
            int yCount = gridVertexCount * y + (x % 2) * gridVertexCount / 2 + gridVertexCount / 2;
            return map.mapData.GetWaterHeight(xCount, yCount);
        }

        public Vector3 CoordsToPosition(int c, int r)
        {
            return hexWorld.CoordsToPosition(c, r);
        }
        public Vector2Int PositionToCoords(float x, float y)
        {
            return hexWorld.PositionToCoords(new Vector3(x, 0, y));
        }

        public Vector2Int PositionToCoords(Vector3 vector3)
        {
            return hexWorld.PositionToCoords(vector3);
        }

        //#if SANGO_DEBUG

        List<GridData> last;
        List<GridData> temp1 = new List<GridData>();
        List<GridData> temp2 = new List<GridData>();

        int switchIndex = 1;
        Transform textROOT;

        public void Update(Tools.Rect rect)
        {
            if (!MapEditor.IsEditOn) return;
            //if (GameDebug.enabled == false) return;
            if (last != null)
            {
                for (int i = 0; i < last.Count; i++)
                {
                    last[i].visible = false;
                }
            }

            List<GridData> temp = switchIndex % 2 == 0 ? temp1 : temp2;
            Vector2Int lt = map.PositionToCoords(rect.xMin, rect.yMin);
            Vector2Int rb = map.PositionToCoords(rect.xMax, rect.yMax);
            StringBuilder stringBuilder = new StringBuilder();
            for (int x = lt.x; x <= rb.x; ++x)
            {
                for (int y = lt.y; y <= rb.y; ++y)
                {
                    if (x >= 0 && x < bounds.x && y >= 0 && y < bounds.y)
                    {
                        GridData gridData = GetGridData(x, y);
                        bool has = false;
                        stringBuilder.Clear();
                        if (gridData.HasGridState(GridState.Defence))
                        {
                            stringBuilder.AppendLine("<color=#1100ff>防</color>");
                            has = true;
                        }
                        if (gridData.HasGridState(GridState.Interior))
                        {
                            stringBuilder.AppendLine("<color=#11ff00>内</color>");
                            has = true;
                        }
                        if (gridData.HasGridState(GridState.Thief))
                        {
                            stringBuilder.AppendLine("<color=#ff0011>贼</color>");
                            has = true;
                        }
                        TerrainType terrainType = Sango.Core.GameData.Instance.ScenarioCommonData.TerrainTypes.Get(gridData.terrainType);
                        if (terrainType == null)
                            terrainType = Sango.Core.GameData.Instance.ScenarioCommonData.TerrainTypes[0];
                        if (terrainType.moveable && has)
                        {
                            if (gridData.textObj == null)
                            {
                                if (textROOT == null)
                                {
                                    textROOT = GameObject.Find("GridTextRoot").transform;
                                }

                                GameObject obj = GameObject.Instantiate(Resources.Load<GameObject>("GridText")) as GameObject;
                                obj.transform.SetParent(textROOT, false);
                                UnityEngine.UI.Text text = obj.GetComponent<UnityEngine.UI.Text>();

                                gridData.textObj = text;
                                Vector3 pos = map.CoordsToPosition(x, y);
                                pos.y = GetGridHeight(x, y) + 5f;
                                obj.transform.localPosition = pos;
                                temp.Add(gridData);
                                gridData.visible = true;
                                gridData.textObj.text = stringBuilder.ToString();
                            }
                            else
                            {
                                if (!gridData.textObj.gameObject.activeInHierarchy)
                                    gridData.textObj.gameObject.SetActive(true);
                                gridData.visible = true;
                                temp.Add(gridData);
                                gridData.textObj.text = stringBuilder.ToString();
                            }
                        }
                    }
                }
            }

            if (last != null)
            {
                for (int i = 0; i < last.Count; i++)
                {
                    GridData gridData = last[i];
                    if (!gridData.visible)
                    {
                        gridData.textObj.gameObject.SetActive(false);
                    }
                }
                last.Clear();
            }
            if (switchIndex == 1)
                switchIndex = 2;
            else
                switchIndex = 1;
            last = temp;
        }
        //#endif
    }
}
