using System.IO;
using UnityEngine;

namespace Sango.Render
{

    public class MapLayer : MapProperty
    {
        private Material waterMat;
        public class LayerData
        {
            public MapLayer layer;
            public string[] diffuseTexName = new string[4];
            public string[] normalTexName = new string[4];
            public string[] maskTexName = new string[4];
            public bool isLit = false;

            /// <summary>
            /// 是否水面层（layerDatas 的最后一层）。
            /// 水面层使用 Sango/water_urp 着色器，任何情况下都不该被换成地表着色器，
            /// 因此 SetLit / ApplyLitShader 需要据此跳过。
            /// </summary>
            public bool isWaterLayer = false;

            /// <summary>
            /// 法线着色器是否已就绪（见 ApplyLitShader）。
            /// 用于避免每帧重复切换着色器、重复写 _NormalScale / 平坦法线。
            /// </summary>
            private bool litShaderReady = false;
            public Texture[] diffuse = new Texture[4];
            public Texture[] normal = new Texture[4];
            public Texture[] mask = new Texture[4];
            public Material material;
            public Vector2 textureScale = Vector2.one;
            // 缩放为各季共用的地图字段。只有尚未指定缩放的新层才从图片尺寸推导。
            bool hasScale;
            Texture2D[] imports;
            //public Mesh combineMesh;


            public LayerData(MapLayer layer)
            {
                this.layer = layer;
                diffuse = new Texture[4] { Texture2D.whiteTexture, Texture2D.whiteTexture, Texture2D.whiteTexture, Texture2D.whiteTexture };
                normal = new Texture[4] { Texture2D.whiteTexture, Texture2D.whiteTexture, Texture2D.whiteTexture, Texture2D.whiteTexture };
                mask = new Texture[4] { Texture2D.blackTexture, Texture2D.blackTexture, Texture2D.blackTexture, Texture2D.blackTexture };
                material = new Material(Shader.Find("Sango/terrain_urp"));
                //combineMesh = new Mesh();
                //combineMesh.MarkDynamic();
                //combineMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            }

            public LayerData(MapLayer layer, Material mat)
            {
                this.layer = layer;
                isWaterLayer = true;        // 走这个构造函数的只有水面层(见 MapLayer 构造/OnLoad)
                diffuse = new Texture[4] { Texture2D.whiteTexture, Texture2D.whiteTexture, Texture2D.whiteTexture, Texture2D.whiteTexture };
                normal = new Texture[4] { Texture2D.whiteTexture, Texture2D.whiteTexture, Texture2D.whiteTexture, Texture2D.whiteTexture };
                mask = new Texture[4] { Texture2D.blackTexture, Texture2D.blackTexture, Texture2D.blackTexture, Texture2D.blackTexture };
                material = mat;
                //combineMesh = new Mesh();
                //combineMesh.MarkDynamic();
                //combineMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            }

            public void AutoLoadDiffuse()
            {
                for (int i = 0; i < 4; ++i)
                {
                    string seasonName = MapRender.SeasonNames[i];

                    Texture tex = layer.map.CreateTexture($"Terrain/{seasonName}/{diffuseTexName[i]}");
                    diffuse[i] = tex;
                    if (!hasScale && i == layer.curSeason) SetDefaultScale(tex);
                    if (i == layer.curSeason)
                    {
                        material.SetTexture("_BaseMap", tex);
                        material.SetTextureScale("_BaseMap", textureScale);
                    }
                }
            }

            public Texture GetDiffuse(int season)
            {
                EnsureSeasonTexture(season);
                return diffuse[season];
            }

            /// <summary>
            /// 【性能】确保指定季节的贴图已加载。
            /// 加载地图时只加载当前季节的贴图（最多 3 张），其余季节在此处按需即时加载，
            /// 避免开局同步解码最多 12 张 PNG（每张约 2MB）造成的加载卡顿。
            /// </summary>
            /// <param name="season">季节索引 0~3</param>
            void EnsureSeasonTexture(int season)
            {
                if (season < 0 || season >= diffuse.Length)
                    return;

                string seasonName = MapRender.SeasonNames[season];
                if (diffuse[season] == null && !string.IsNullOrEmpty(diffuseTexName[season]))
                {
                    Texture tex = layer.map.CreateTexture($"Terrain/{seasonName}/{diffuseTexName[season]}");
                    if (tex != null)
                    {
                        diffuse[season] = tex;
                        if (!hasScale) SetDefaultScale(tex);
                    }
                }
                if (normal[season] == null && !string.IsNullOrEmpty(normalTexName[season]))
                {
                    normal[season] = layer.map.CreateTexture($"Terrain/{seasonName}/{normalTexName[season]}");
                }
                if (mask[season] == null && !string.IsNullOrEmpty(maskTexName[season]))
                {
                    mask[season] = layer.map.CreateTexture($"Terrain/{seasonName}/{maskTexName[season]}");
                }
            }
            public string GetDiffuseName(int season)
            {
                return diffuseTexName[season];
            }
            public string SetDiffuseName(int season)
            {
                return diffuseTexName[season];
            }

            void SetDefaultScale(Texture tex)
            {
                if (!tex || tex == Texture2D.whiteTexture) return;
                textureScale = new Vector2(layer.map.mapData.vertex_width * 32f / tex.width,
                                          -layer.map.mapData.vertex_height * 32f / tex.height);
                hasScale = true;
            }

            public void UpdateDiffuse(int index, Texture tex, bool updateScale = true)
            {
                diffuse[index] = tex;
                if (updateScale) SetDefaultScale(tex);
                if (index == layer.curSeason)
                    UpdateMaterial(layer.curSeason);
            }

            public void UpdateDiffuse(int index, Texture tex, string texName, bool updateScale = true)
            {
                diffuseTexName[index] = texName;
                UpdateDiffuse(index, tex, updateScale);
            }

            // 仅释放编辑器自己解码的图片。共享白图和 AssetStore 持有的原图不归图层管理。
            internal void SetImportedDiffuse(int season, Texture2D image, string name, bool updateScale)
            {
                imports ??= new Texture2D[4];
                ReleaseImport(season);
                imports[season] = image;
                UpdateDiffuse(season, image, name, updateScale);
            }

            internal void ReleaseImport(int season)
            {
                if (imports == null || !imports[season]) return;
                if (diffuse[season] == imports[season]) diffuse[season] = null;
                Release(imports[season]);
                imports[season] = null;
            }

            public void UpdateLayerIndex(int index)
            {
                material.renderQueue = 2000 + index;
            }

            public void UpdateTextureScale(Vector2 scale)
            {
                hasScale = true;
                textureScale = scale;
                if (material.HasProperty("_BaseMap"))
                {
                    material.SetTextureScale("_BaseMap", textureScale);
                }
                if (material.HasProperty("_BumpMap"))
                {
                    material.SetTextureScale("_BumpMap", textureScale);
                }
                if (material.HasProperty("_MaskMap"))
                {
                    material.SetTextureScale("_MaskMap", textureScale);
                }
            }


            public void UpdateMaterial(int season)
            {
                if (material == null) return;

                // isLit(启用 normal/mask) 时必须用带法线采样的着色器变体，
                // 否则 SetTexture("_BumpMap") 设了也没人采样（这是旧代码的实际状态）
                ApplyLitShader();

                // 【性能】非当前季节的贴图未随地图加载，切换到该季节时按需加载
                EnsureSeasonTexture(season);

                if (diffuse != null)
                {
                    material.SetTexture("_BaseMap", diffuse[season]);
                    material.SetTextureScale("_BaseMap", textureScale);
                }
                if (isLit)
                {
                    // normal[] 的初值是 Texture2D.whiteTexture，直接设进去会被当成 (1,1,1) 法线，
                    // 归一化后整个法线场会歪掉。只有拿到真实法线贴图才设置，
                    // 否则保留着色器属性里的平坦默认值（"bump" = (0.5,0.5,1)）
                    Texture normalTex = normal[season];
                    if (normalTex != null && normalTex != Texture2D.whiteTexture)
                    {
                        material.SetTexture("_BumpMap", normalTex);
                        material.SetTextureScale("_BumpMap", textureScale);
                    }

                    // mask[] 的初值是 blackTexture，同理避开未加载的情况
                    Texture maskTex = mask[season];
                    if (maskTex != null && maskTex != Texture2D.blackTexture)
                    {
                        material.SetTexture("_MaskMap", maskTex);
                        material.SetTextureScale("_MaskMap", textureScale);
                    }
                }
            }
            /// <summary>
            /// 按 <see cref="isLit"/> 应用地表着色器。
            ///
            /// 点亮时切到 <c>Sango/terrain_urp_lit</c>：该变体在片元里采样 <c>_BumpMap</c>，
            /// 用扰动后的世界法线参与漫反射（见 sango_shaderLib.hlsl 的 SANGO_TERRAIN_LIT 段）。
            /// 未点亮时**不动**着色器，保持创建时的状态（普通地表 = terrain_urp，水面 = water_urp），
            /// 避免误把水面层换成地表着色器。
            /// 变体缺失（未打进包）时静默退回原着色器，不影响渲染。
            /// </summary>
            public void ApplyLitShader()
            {
                if (material == null || !isLit || isWaterLayer)
                    return;
                if (litShaderReady)
                    return;

                Shader lit = Shader.Find("Sango/terrain_urp_lit");
                if (lit == null)
                    return;

                if (material.shader != lit)
                    material.shader = lit;

                // _NormalScale 材质默认值可能为 0，那样凹凸会被完全压平，这里兜底为 1
                if (material.HasProperty("_NormalScale"))
                    material.SetFloat("_NormalScale", 1f);

                // 兜底：实测 new Material 后 _BumpMap 取到的是 null，
                // 若直接被绑成白色纹理，shader 里 (1,1,1)*2-1 会得到非法法线、整个地形明暗错乱。
                // 这里显式给平坦法线 normalTexture = (0.5,0.5,1)；稍后 EnsureSeasonTexture
                // 加载到真实法线贴图时会被 UpdateMaterial 覆盖。
                if (material.GetTexture("_BumpMap") == null)
                    material.SetTexture("_BumpMap", Texture2D.normalTexture);

                litShaderReady = true;
            }

            public void SetLit(bool b)
            {
                isLit = b;
                litShaderReady = false;     // 状态变了，允许 ApplyLitShader 重新初始化
                if (b)
                {
                    ApplyLitShader();
                }
                else if (material != null && !isWaterLayer)
                {
                    Shader basic = Shader.Find("Sango/terrain_urp");
                    if (basic != null)
                        material.shader = basic;
                }
            }

            internal void OnSaveTexture(BinaryWriter writer, int i)
            {
                if (string.IsNullOrEmpty(diffuseTexName[i]))
                    writer.Write("");
                else
                    writer.Write(diffuseTexName[i]);
                if (string.IsNullOrEmpty(normalTexName[i]))
                    writer.Write("");
                else
                    writer.Write(normalTexName[i]);
                if (string.IsNullOrEmpty(maskTexName[i]))
                    writer.Write("");
                else
                    writer.Write(maskTexName[i]);
            }

            internal void OnSave(BinaryWriter writer)
            {
                writer.Write(isLit);
                writer.Write(textureScale.x);
                writer.Write(textureScale.y);
                for (int i = 0; i < diffuseTexName.Length; i++)
                {
                    OnSaveTexture(writer, i);
                }
            }
            internal void OnLoad(int versionCode, BinaryReader reader)
            {
                isLit = reader.ReadBoolean();
                textureScale.x = reader.ReadSingle();
                textureScale.y = reader.ReadSingle();
                hasScale = true;
                for (int stored = 0; stored < diffuseTexName.Length; stored++)
                {
                    // 旧格式前三季顺序为 2、0、1。先转换槽位再加载，保持文件名和纹理缓存一致。
                    int i = versionCode < 7 && stored < 3 ? (stored + 2) % 3 : stored;
                    diffuseTexName[i] = reader.ReadString();
                    string seasonName = MapRender.SeasonNames[i];

                    if (!string.IsNullOrEmpty(diffuseTexName[i]))
                    {

                        // 老版本名字修复
                        if (versionCode < 6)
                        {
                            string[] fixName = diffuseTexName[i].Split('_');
                            if (fixName.Length > 1)
                            {
                                if (diffuseTexName[i].StartsWith("water"))
                                {
                                    diffuseTexName[i] = "water_" + fixName[1];
                                }
                                else
                                    diffuseTexName[i] = "layer_" + fixName[1];
                            }
                            else
                            {
                                if (diffuseTexName[i] == "water")
                                    diffuseTexName[i] = "water_0";
                            }
                        }

                        // 【性能】只加载当前季节的贴图，其余季节置 null，
                        // 切换季节时由 EnsureSeasonTexture 按需加载（见 UpdateMaterial）
                        if (i == layer.curSeason)
                        {
                            Texture tex = layer.map.CreateTexture($"Terrain/{seasonName}/{diffuseTexName[i]}");
                            diffuse[i] = tex;
                            material.SetTexture("_BaseMap", tex);
                            material.SetTextureScale("_BaseMap", textureScale);
                        }
                        else
                        {
                            diffuse[i] = null;
                        }
                    }

                    normalTexName[i] = reader.ReadString();
                    if (!string.IsNullOrEmpty(normalTexName[i]))
                    {
                        // 【性能】只加载当前季节的贴图，其余季节按需加载
                        if (i == layer.curSeason)
                        {
                            Texture tex = layer.map.CreateTexture($"Terrain/{seasonName}/{normalTexName[i]}");
                            normal[i] = tex;
                            // 贴图缺失时 CreateTexture 会返回 null，绝不能把 null 塞进 _BumpMap：
                            // 那样会被绑成白色纹理，(1,1,1)*2-1 得到非法法线，整个地形明暗错乱。
                            // 此时保留 ApplyLitShader 里设好的平坦法线即可。
                            if (tex != null)
                            {
                                material.SetTexture("_BumpMap", tex);
                                material.SetTextureScale("_BumpMap", textureScale);
                            }
                        }
                        else
                        {
                            normal[i] = null;
                        }
                    }
                    maskTexName[i] = reader.ReadString();
                    if (!string.IsNullOrEmpty(maskTexName[i]))
                    {
                        // 【性能】只加载当前季节的贴图，其余季节按需加载
                        if (i == layer.curSeason)
                        {
                            Texture tex = layer.map.CreateTexture($"Terrain/{seasonName}/{maskTexName[i]}");
                            mask[i] = tex;
                            material.SetTexture("_MaskMap", tex);
                            material.SetTextureScale("_MaskMap", textureScale);
                        }
                        else
                        {
                            mask[i] = null;
                        }
                    }
                }

            }
        }

        public LayerData[] layerDatas;
        public MapLayer(MapRender map) : base(map)
        {
            waterMat = new Material(Shader.Find("Sango/water_urp"));
            layerDatas = new LayerData[2];
            layerDatas[0] = new LayerData(this);
            layerDatas[1] = new LayerData(this, waterMat);
        }

        public override void Init()
        {
            base.Init();
        }

        static void Release(UnityEngine.Object resource)
        {
            if (!resource) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(resource);
            else UnityEngine.Object.DestroyImmediate(resource);
        }

        void ReleaseGroundLayers()
        {
            foreach (var layer in layerDatas)
            {
                if (layer == null) continue;
                for (int s = 0; s < 4; s++) layer.ReleaseImport(s);
                if (!layer.isWaterLayer) Release(layer.material);
            }
        }

        public override void Clear()
        {
            base.Clear();
            ReleaseGroundLayers();
            Release(waterMat);
        }

        internal override void OnSave(BinaryWriter writer)
        {
            if (layerDatas != null)
                writer.Write(layerDatas.Length);
            else
                writer.Write(0);


            for (int i = 0; i < layerDatas.Length; i++)
            {
                LayerData data = layerDatas[i];
                data.OnSave(writer);

            }
        }
        internal override void OnLoad(int versionCode, BinaryReader reader)
        {
            int layerSize = reader.ReadInt32();
            ReleaseGroundLayers();
            layerDatas = new LayerData[layerSize];
            for (int i = 0; i < layerDatas.Length; i++)
            {
                if (i < layerDatas.Length - 1)
                    layerDatas[i] = new LayerData(this);
                else
                    layerDatas[i] = new LayerData(this, waterMat);

                layerDatas[i].OnLoad(versionCode, reader);
                layerDatas[i].UpdateLayerIndex(i);
            }
        }

        public void SetNormal(int index, Texture texture)
        {
            if (layerDatas == null || index < 0 || index >= layerDatas.Length)
                return;
            LayerData layerData = layerDatas[index];
            layerData.normal[curSeason] = texture;
            layerData.normalTexName[curSeason] = texture.name;
            layerData.UpdateMaterial(curSeason);
        }

        public void SetMask(int index, Texture texture)
        {
            if (layerDatas == null || index < 0 || index >= layerDatas.Length)
                return;
            LayerData layerData = layerDatas[index];
            layerData.mask[curSeason] = texture;
            layerData.maskTexName[curSeason] = texture.name;
            layerData.UpdateMaterial(curSeason);
        }

        public void SetDiffuse(int index, Texture texture)
        {
            if (layerDatas == null || index < 0 || index >= layerDatas.Length)
                return;
            LayerData layerData = layerDatas[index];
            layerData.diffuse[curSeason] = texture;
            layerData.diffuseTexName[curSeason] = texture.name;
            layerData.UpdateMaterial(curSeason);
        }

        public void SetDiffuse(int index, Texture texture, string texName)
        {
            if (layerDatas == null || index < 0 || index >= layerDatas.Length)
                return;
            LayerData layerData = layerDatas[index];
            layerData.diffuse[curSeason] = texture;
            layerData.diffuseTexName[curSeason] = texName;
            layerData.UpdateMaterial(curSeason);
        }

        public LayerData AddLayer()
        {
            LayerData layer = new LayerData(this);
            int oldLen = layerDatas.Length;
            System.Array.Resize(ref layerDatas, oldLen + 1);
            if (oldLen > 0)
            {
                layerDatas[oldLen] = layerDatas[oldLen - 1];
                layerDatas[oldLen - 1] = layer;
                layer.UpdateLayerIndex(oldLen - 1);
                layerDatas[oldLen].UpdateLayerIndex(oldLen);
            }
            else
            {
                layerDatas[oldLen] = layer;
                layer.UpdateLayerIndex(oldLen);
            }
            return layer;
        }

        public virtual void UpdateLayerRenderQueue()
        {
            for (int i = 0; i < layerDatas.Length; i++)
            {
                LayerData data = layerDatas[i];
                data.UpdateLayerIndex(i);
            }
        }

        public LayerData RemoveLayer(int layerIndex)
        {
            if (layerIndex < 0 || layerIndex >= layerDatas.Length)
                return default(LayerData);

            LayerData[] newLayers = new LayerData[layerDatas.Length - 1];
            LayerData layer = layerDatas[layerIndex];
            System.Array.Copy(layerDatas, 0, newLayers, 0, layerIndex + 1);
            System.Array.Copy(layerDatas, layerIndex + 1, newLayers, layerIndex, layerDatas.Length - layerIndex - 1);
            UpdateLayerRenderQueue();
            return layer;
        }
        public LayerData GetLayer(int layerIndex)
        {
            if (layerIndex < 0 || layerIndex >= layerDatas.Length)
                return default(LayerData);
            return layerDatas[layerIndex];
        }
        public bool SetLayer(int layerIndex, LayerData data)
        {
            if (layerIndex < 0 || layerIndex >= layerDatas.Length)
                return false;
            layerDatas[layerIndex] = data;
            return true;
        }
        public void SwapLayer(int layerIndex1, int layerIndex2)
        {
            if (layerIndex1 < 0 || layerIndex1 >= layerDatas.Length)
                return;
            if (layerIndex2 < 0 || layerIndex2 >= layerDatas.Length)
                return;
            LayerData layer = layerDatas[layerIndex1];
            layerDatas[layerIndex1] = layerDatas[layerIndex2];
            layerDatas[layerIndex2] = layer;
            UpdateLayerRenderQueue();
        }
        public override void UpdateRender()
        {
            for (int i = 0; i < layerDatas.Length; i++)
            {
                LayerData data = layerDatas[i];
                data.UpdateMaterial(curSeason);
                data.UpdateLayerIndex(i);
            }
        }

    }
}
