using Sango.Core.San11;
using Sango.Hexagon;
using Sango.Render;
using Sango.Render.Model;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sango
{
    /// <summary>
    /// 集群2D小兵部队渲染器,采用GUPInstance渲染
    /// </summary>
    public class TroopsRender : MonoBehaviour
    {
        public enum TroopAniType : int
        {
            Move = 0,
            Attack = 1,
            Max = 2,
        }

        /// <summary>
        /// 顶点偏移,以底部中间为基准
        /// </summary>
        public static Vector3[] offset =
        {
            new Vector2(-0.5f, 0f),
            new Vector2(0.5f, 0f),
            new Vector2(0.5f, 1f),
            new Vector2(-0.5f, 1f)
        };
        public static Vector2[] uvs =
        {
            new Vector2(1f, 0f),
            new Vector2(0f, 0f),
            new Vector2(0f, 1f),
            new Vector2(1f, 1f)
        };

        private float[] mRandomSmoothTime;
        private bool mSmoothFlag = false;
        private Vector3 mSmoothPosition;
        private float mSmoothTime = 0.3f;
        private float mCurSmoothTime = 0f;

        public static int[] tangents = { 0, 1, 3, 1, 2, 3 };
        private Vector3 lastPosition = Vector3.zero;
        private Vector3[] mPositions;
        private Vector3[] mHexPositions;
        Matrix4x4[] _matrixes;
        float[] _ani_start_time;
        MaterialPropertyBlock _mpb, individualProperties;
        static readonly int VerticalIndexId = Shader.PropertyToID("_VerticalIndex");
        static readonly int StartTimeId = Shader.PropertyToID("_StartTime");

        /// <summary>战争迷雾裁切开关的 Shader 属性 Id。</summary>
        static readonly int FogClipDisabledId = Shader.PropertyToID("_FogClipDisabled");

        /// <summary>
        /// 是否跳过逐像素迷雾裁切。部队显隐由 FogSystem 按逻辑格写入 MapObject.fogHidden，
        /// 移动插值期间不能再用兵模当前像素位置裁切，否则会闪断。
        /// </summary>
        bool fogClipDisabled;

        private Mesh mesh;
        public Material material;
        public Material[] aniMaterials = new Material[(int)TroopAniType.Max];
        (Material source, Material instance)[] animationMaterials;
        Material selectedTemplate;
        int animationSlot = -1;
        float flashFactor = 1;
        public Transform[] aniNode = new Transform[60];

        public float meshScale = 1;
        public float totalScale = 1;
        public int elementCount = 60;
        public int showCount = 60;
        public ParticleSystem smoke;
        private bool isAniEnabled = false;

        public void ResetPoisitonCheck()
        {
            lastPosition = Vector3.zero;
        }

        public void SetShowCount(int count)
        {
            if (count < 0 || count > elementCount)
                return;
            showCount = count;
        }
        public void SetShowPercent(float p)
        {
            p = Mathf.Clamp01(p);
            int count = Mathf.CeilToInt(p * elementCount);
            if (count < 0)
                count = 1;
            else if (count > elementCount)
                count = elementCount;
            showCount = count;
        }
        public void SetMat(Material mat)
        {
            animationSlot = -1;
            selectedTemplate = null;
            material = mat;
        }
        public void SetMeshScale(float s)
        {
            meshScale = s;
            UpdateMatrixes();
        }
        public void SetSize(Vector2 s)
        {
            size = s;
            origin = size * -0.5f;

            if (mesh == null) return;

            int count = elementCount;
            Vector3 srcScale = transform.lossyScale * totalScale;
            for (int i = 0; i < count; ++i)
            {
                mPositions[i] = transform.rotation * Vector3.Scale(HexToPosition(hexList[i]), srcScale);
            }
            UpdateMatrixes();
        }

        public void UpdateHexPosition()
        {
            if (mesh == null) return;
            int count = elementCount;
            Vector3 srcScale = transform.lossyScale * totalScale;
            for (int i = 0; i < count; ++i)
            {
                mHexPositions[i] = Vector3.Scale(HexToPosition(hexList[i]), srcScale);
            }
        }

        public void UpdateTroopsPosition()
        {
            if (mesh == null) return;
            int count = elementCount;
            for (int i = 0; i < count; ++i)
            {
                mPositions[i] = transform.rotation * mHexPositions[i];
            }
        }

        public void SetMainTexture(Texture tex)
        {
            var mat = WritableMaterial();
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            else mat.mainTexture = tex;
        }
        public void SetMaskTexture(Texture tex)
        {
            WritableMaterial().SetTexture("_MaskTex", tex);
        }
        public void SetAlpha(float a)
        {
            WritableMaterial().SetFloat("_Alpha", a);
        }

        /// <summary>
        /// 设置兵模实例是否跳过迷雾裁切。这里保留原有的动画 MaterialPropertyBlock，
        /// 只在同一个块里追加开关，不额外增加 draw call。
        /// </summary>
        /// <param name="disabled">true 跳过 shader 逐像素裁切，交由 CPU 按逻辑格隐藏</param>
        public void SetFogClipDisabled(bool disabled)
        {
            fogClipDisabled = disabled;
            if (_mpb != null)
                _mpb.SetFloat(FogClipDisabledId, disabled ? 1f : 0f);
        }

        public void SetMaskColor(Color c)
        {
            WritableMaterial().SetColor("_MaskColor", c);
        }

        public void SetGrid(int c, int cmax, int r)
        {
            var mat = WritableMaterial();
            mat.SetFloat("_HorizontalAmount", c);
            mat.SetFloat("_HorizontalMax", cmax);
            mat.SetFloat("_VerticalAmount", r);
        }

        public void SetSpeed(float s)
        {
            WritableMaterial().SetFloat("_Speed", s);
        }

        public void SetAniData(Texture main, Texture mask, int c, int cmax, int r, float time, float scale)
        {
            SetMainTexture(main);
            SetMaskTexture(mask);
            SetGrid(c, cmax, r);
            SetSpeed(time);
            SetMeshScale(scale);
        }

        void UpdateMatrixes()
        {
            if (mesh == null) return;

            //Vector3 srcPosition = transform.position;
            Vector3 srcScale = transform.lossyScale * totalScale;
            for (int i = 0; i < _matrixes.Length; i++)
            {
                var mx = _matrixes[i];
                Transform node = aniNode[i];
                mx.SetTRS(
                    node.position,
                    Quaternion.identity,
                    srcScale * meshScale
                    );
                _matrixes[i] = mx;
            }
        }

        internal static Mesh CreateSoldierQuad()
        {
            var quad = new Mesh();
            quad.vertices = offset;
            quad.uv = uvs;
            quad.triangles = tangents;
            quad.RecalculateBounds();
            return quad;
        }

        internal static int FacingRow(Vector3 forward, Vector3 toCamera)
        {
            toCamera.y = 0;
            toCamera.Normalize();
            float dir = Vector3.Dot(forward, toCamera);
            if (dir > 0.6f) return 3;
            if (dir < -0.6f) return 0;
            return Vector3.Cross(forward, toCamera).y >= 0 ? 1 : 2;
        }

        List<Hexagon.Hex> hexList;
        void InitMesh()
        {
            if (!mesh) mesh = CreateSoldierQuad();

            Vector3 srcPosition = transform.position;
            //Vector3 srcScale = transform.lossyScale * totalScale;

            mSmoothPosition = srcPosition;

            int count = elementCount;
            showCount = Mathf.Clamp(showCount, 0, count);
            mPositions = new Vector3[count];
            mHexPositions = new Vector3[count];
            mRandomSmoothTime = new float[count];
            hexList = new List<Hexagon.Hex>();
            GetTargetHex(count, hexList);

            UpdateHexPosition();
            //UpdateTroopsPosition();
            _matrixes = new Matrix4x4[count];
            for (int i = 0; i < _matrixes.Length; i++)
            {
                _matrixes[i] = new Matrix4x4();
            }
            UpdateMatrixes();
            _ani_start_time = new float[count];
            for (int i = 0; i < count; i++)
            {
                _ani_start_time[i] = UnityEngine.Random.Range(0.0f, 0.5f);
                mRandomSmoothTime[i] = UnityEngine.Random.Range(0.0f, mSmoothTime);
            }

            _mpb = new MaterialPropertyBlock();
            _mpb.SetFloatArray(StartTimeId, _ani_start_time);
            // InitMesh 可能在对象池复用后重新执行，这里按当前开关补写一次。
            _mpb.SetFloat(FogClipDisabledId, fogClipDisabled ? 1f : 0f);
        }

        /// <summary>
        /// 兵模是否投射实时阴影。由 <see cref="Sango.Render.MapRenderLod"/> 在镜头拉远时置 false。
        /// 兵模是 instanced 一次性提交的，数量最多的就是它，阴影 pass 的成本也主要落在这里。
        /// </summary>
        public static bool castShadow = true;

        internal Vector3 StageOffset;
        Matrix4x4[] stageMatrices;

        void DrawMesh(int facing)
        {
            if (mesh == null) return;

            // Timeline travel is visual only. Keep the terrain and movement matrices intact.
            var matrices = _matrixes;
            if (StageOffset != Vector3.zero)
            {
                if (stageMatrices == null || stageMatrices.Length != _matrixes.Length)
                    stageMatrices = new Matrix4x4[_matrixes.Length];
                for (int i = 0; i < showCount; ++i)
                {
                    var m = _matrixes[i];
                    m.m03 += StageOffset.x;
                    m.m13 += StageOffset.y;
                    m.m23 += StageOffset.z;
                    stageMatrices[i] = m;
                }
                matrices = stageMatrices;
            }

            if (SystemInfo.supportsInstancing && material.enableInstancing)
            {
                _mpb.SetFloat(VerticalIndexId, facing);
                ShadowCastingMode cast = castShadow ? ShadowCastingMode.On : ShadowCastingMode.Off;
                Graphics.DrawMeshInstanced(mesh, 0, material, matrices, showCount, _mpb, cast, true, 0);
            }
            else
            {
                // A borrowed material may not support instancing. Keep transient values
                // on the draw so a shared material retains its original properties.
                individualProperties ??= new MaterialPropertyBlock();
                individualProperties.SetFloat(VerticalIndexId, facing);
                individualProperties.SetFloat(FogClipDisabledId, fogClipDisabled ? 1f : 0f);
                for (int i = 0; i < showCount; i++)
                {
                    individualProperties.SetFloat(StartTimeId, _ani_start_time[i]);
                    Graphics.DrawMesh(mesh, matrices[i], material, 0, null, 0, individualProperties);
                }
            }
        }

        public void SetForword(Vector3 forward)
        {
            if (transform.forward != forward)
            {
                transform.forward = forward;
                UpdatePosition();
            }
        }

        public void SetSmokeShow(bool b)
        {
            if (smoke != null)
            {
                if (b)
                {
                    //if (!smoke.isPlaying || smoke.isStopped)
                    smoke.Play();

                }
                else
                {
                    //if (!smoke.isStopped)
                    smoke.Stop();
                }
            }
        }

        void UpdatePosition()
        {
            Vector3 nowPosition = transform.position;
            if (lastPosition != nowPosition || animationSlot == (int)TroopAniType.Attack)
            {
                Vector3 srcScale = transform.lossyScale * totalScale;

                for (int i = 0; i < showCount; i++)
                {
                    var mx = _matrixes[i];
                    Transform node = aniNode[i];
                    Vector3 targetPos = node.position;
                    float height;
                    if (!Render.MapRender.QueryHeight(targetPos, out height))
                    {
                        return;
                    }
                    targetPos.y = height;
                    mx.SetTRS(targetPos, Quaternion.identity, srcScale * meshScale);
                    _matrixes[i] = mx;
                }
                lastPosition = nowPosition;
            }
        }

        public void UpdateHeight()
        {
            if (_matrixes == null) return;

            Vector3 nowPosition = transform.position;
            Vector3 srcScale = transform.lossyScale * totalScale;

            for (int i = 0; i < showCount; i++)
            {
                var mx = _matrixes[i];
                Transform node = aniNode[i];
                Vector3 targetPos = node.position;
                float height;
                if (!MapRender.QueryHeight(targetPos, out height))
                {
                    return;
                }
                targetPos.y = height;
                mx.SetTRS(targetPos, Quaternion.identity, srcScale * meshScale);
                _matrixes[i] = mx;
            }
        }

        void Update()
        {
            if (!material || showCount <= 0) return;
            var camera = Camera.main;
            if (!camera) return;
            WritableMaterial();
            if (mesh == null || test == true)
            {
                test = false;
                SetSize(size);
                InitMesh();
                //Add(showCount);
            }

            UpdatePosition();

            DrawMesh(FacingRow(transform.forward, camera.transform.position - transform.position));
        }



        public Vector2 size = new Vector2(0.34f, 0.34f);
        public Vector2 origin = new Vector2(-0.5f, -0.5f);

        public Renderer initTroop;
        public Transform initTroopRoot;
        public SpriteRenderer mainTroop;
        public bool test = false;
        public int testCount = 30;
        public List<UnityEngine.Renderer> initTroopsRenders = new List<UnityEngine.Renderer>();
        private void Awake()
        {
            origin = size * -0.5f;
            if (!material) SetAniType(0);
        }

        public void SetAniType(int id)
        {
            if (aniMaterials == null || id < 0 || id >= aniMaterials.Length)
                return;
            animationSlot = id;
            selectedTemplate = material = aniMaterials[id];
            if (animationMaterials != null && id < animationMaterials.Length &&
                animationMaterials[id].source == material && animationMaterials[id].instance)
                material = animationMaterials[id].instance;
        }

        // The shell selects an animation even when a San11 unit replaces it. Keep the
        // templates shared until the legacy renderer draws or a caller edits this slot.
        Material WritableMaterial()
        {
            int id = animationSlot;
            if (id < 0 || !ReferenceEquals(material, selectedTemplate)) return material;
            if (animationMaterials == null || id >= animationMaterials.Length)
                System.Array.Resize(ref animationMaterials, Mathf.Max(id + 1, aniMaterials?.Length ?? 0));
            San11Renderer.Free(animationMaterials[id].instance);
            var instance = new Material(material) { enableInstancing = SystemInfo.supportsInstancing };
            instance.SetFloat(ModelFlash.Factor, flashFactor);
            animationMaterials[id] = (material, instance);
            return material = instance;
        }

        internal void SetFlashFactor(float value)
        {
            flashFactor = value;
            if (animationMaterials == null) return;
            foreach (var slot in animationMaterials)
                if (slot.instance) slot.instance.SetFloat(ModelFlash.Factor, value);
        }

        void OnDestroy()
        {
            San11Renderer.Free(mesh);
            if (animationMaterials == null) return;
            foreach (var slot in animationMaterials) San11Renderer.Free(slot.instance);
        }

        void Add()
        {
            //Hex.Hex hex = GetTargetHex(count++);
            //GameObject go = GameObject.Instantiate(initTroop.gameObject);
            //go.transform.SetParent(transform, false);
            //go.transform.localPosition = HexToPosition(hex);
            //go.SetActive(true);
        }

        void Add(int count)
        {
            List<Hex> hexList = new List<Hex>();
            GetTargetHex(count, hexList);
            Vector3 srcScale = new Vector3(totalScale, totalScale, totalScale);
            for (int i = 0; i < count; ++i)
            {
                GameObject go = GameObject.Instantiate(initTroop.gameObject);
                go.name = i.ToString();
                go.transform.SetParent(initTroopRoot, false);
                go.transform.localPosition = Vector3.Scale(HexToPosition(hexList[i]), srcScale);
                go.transform.localScale = srcScale;
                go.SetActive(true);
                initTroopsRenders.Add(go.GetComponent<Renderer>());
                //float height = NewMap.Map.QueryHeight(go.transform.position);
                //Vector3 pos = go.transform.position;
                //pos.y = height;
                //go.transform.position = pos;
                //Animator anim = go.GetComponent<Animator>();
                //anim.playbackTime = Random.Range(0f, 1f);
                //anim.Play(0, -1, Random.Range(0f, 1f));
            }
        }

        public Vector3 HexToPosition(Hexagon.Hex hex)
        {
            int col = hex.q;
            int row = hex.r + (int)Mathf.Floor((hex.q - (hex.q & 1)) / 2.0f);
            float px = col * size.x + size.y * 0.5f;
            float py = row * size.y + (col & 1) * size.y * 0.5f + size.y * 0.5f;
            return new Vector3(px + origin.x, 0, py + origin.y);
        }
        public void GetTargetHex(int count, List<Hexagon.Hex> list)
        {
            int ringIndex = count;
            int ringCount = 1;
            while (ringIndex > 6 * ringCount)
            {
                ringIndex -= 6 * ringCount;
                ringCount++;
            }
            int dir = 4;
            for (int k = 0; k < ringCount; k++)
            {
                Hexagon.Hex hex = Hexagon.Hex.Direction(dir).Scale(k + 1);
                int d = dir - 4;
                for (int i = 0; i < 6; ++i)
                {
                    int dir_i = d + i;
                    if (dir_i < 0)
                        dir_i = dir_i + 6;
                    else if (dir_i > 5)
                        dir_i = dir_i - 6;
                    for (int j = 0; j < k + 1; ++j)
                    {
                        if (k < ringCount - 1)
                        {
                            list.Add(hex);
                        }
                        else
                        {
                            ringIndex--;
                            if (ringIndex >= 0)
                            {
                                list.Add(hex);
                            }
                        }
                        hex = hex.Neighbor(dir_i);
                    }
                }
            }
        }
        public Hexagon.Hex GetTargetHex(int index)
        {
            int ringIndex = index;
            int ringCount = 1;
            while (ringIndex > 6 * ringCount)
            {
                ringIndex -= 6 * ringCount;
                ringCount++;
            }
            int dir = 4;
            Hexagon.Hex hex = Hexagon.Hex.Direction(dir).Scale(ringCount);
            int d = dir - 4;
            for (int i = 0; i < 6; ++i)
            {
                int dir_i = d + i;
                if (dir_i < 0)
                    dir_i = dir_i + 6;
                else if (dir_i > 5)
                    dir_i = dir_i - 6;
                for (int j = 0; j < ringCount; ++j)
                {
                    ringIndex--;
                    if (ringIndex < 0)
                        return hex;
                    hex = hex.Neighbor(dir_i);
                }
            }

            return hex;
        }


        [ContextMenu("test")]
        private void Test()
        {
            Add(showCount);
        }
    }
}
