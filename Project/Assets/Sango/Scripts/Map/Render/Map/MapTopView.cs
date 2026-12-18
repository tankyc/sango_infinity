using UnityEngine;

namespace Sango.Render
{
    /// <summary>游戏镜头唯一的缩放驱动。输入只改变目标值，实际姿态在 MapCamera.Update 前提交。</summary>
    public class MapTopView : MapProperty
    {
        public struct CameraPose
        {
            /// <summary>观察点世界坐标（y 恒为 0，地形高度由距离覆盖）</summary>
            public Vector3 lookPosition;
            /// <summary>相机到观察点的距离</summary>
            public float distance;
            /// <summary>欧拉角：x = 俯仰（90 = 垂直向下），y = 朝向</summary>
            public Vector3 rotate;
        }

        public float margin = 1.03f;

        /// <summary>俯仰角到这个值就认为"完全垂直"，此时跳过 LookAt（见 MapCamera.Update）。</summary>
        public const float VerticalPitch = 90f;

        public float Blend { get; private set; }
        public bool isActive { get; private set; }
        public float UserPitch => initialized ? pitch : Cam.lookRotate.x;
        public float ZoomLevel => Mathf.InverseLerp(Mathf.Log(Near), Mathf.Log(MaxDistance), Mathf.Log(Mathf.Max(Near, Cam.distance)));
        MapCamera Cam => map.mapCamera;
        float Near => Mathf.Max(1, Cam.limitDistance.x);
        float StartDistance => Mathf.Max(Near, Mathf.Min(Cam.limitDistance.y, previousMax * .72f));
        float EndDistance => Mathf.Min(StartDistance * 2.15f, previousMax);
        float MaxDistance => Mathf.Max(Near + 1, CalcTopViewPose().distance);
        float pitch, target, previousMax, returnDistance;
        bool initialized, anchored;
        Vector2 anchorPixel;
        Vector3 anchorWorld;
        Vector3? focusTarget;
        public System.Func<Vector2, bool> TrySelectMarker;

        public void Focus(Vector3 point, bool tactical = false)
        {
            Prepare();
            map.StopSmoothMove();
            anchored = false;
            if (!isActive)
            {
                Pan(point);
                return;
            }
            focusTarget = point;
            target = tactical ? Mathf.Clamp(500, Near, StartDistance)
                : Mathf.Min(target, Mathf.Max(StartDistance, previousMax * .68f));
        }

        public MapTopView(MapRender map) : base(map) { }

        public static float Fit(float width, float height, float yaw, float fov, float aspect)
        {
            float angle = (yaw - MapCamera.NorthYaw) * Mathf.Deg2Rad;
            float c = Mathf.Abs(Mathf.Cos(angle)), s = Mathf.Abs(Mathf.Sin(angle));
            float span = Mathf.Max(width * s + height * c, (width * c + height * s) / Mathf.Max(.1f, aspect));
            return span * .5f / Mathf.Tan(Mathf.Clamp(fov, 1, 179) * .5f * Mathf.Deg2Rad);
        }

        public CameraPose CalcTopViewPose()
        {
            if (map?.mapData == null || Cam?.camera == null) return default;
            float w = map.mapData.world_width, h = map.mapData.world_height;
            float yaw = Cam.lookRotate.y;
            return new CameraPose {
                lookPosition = new Vector3(h * .5f, 0, w * .5f),
                rotate = new Vector3(VerticalPitch, yaw, 0),
                distance = Fit(w, h, yaw, Cam.camera.fieldOfView, Cam.camera.aspect) * Mathf.Max(1, margin)
            };
        }

        void Prepare()
        {
            if (initialized) return;
            initialized = true;
            previousMax = MaxDistance;
            pitch = Mathf.Clamp(Cam.lookRotate.x, Cam.limitAngle.x, Cam.limitAngle.y);
            target = Mathf.Clamp(Cam.distance, Near, previousMax);
            returnDistance = Mathf.Min(target, StartDistance);
        }

        public void Restore(float distance, float userPitch, float level = -1f)
        {
            focusTarget = null;
            initialized = anchored = false;
            Prepare();
            pitch = Mathf.Clamp(userPitch, Cam.limitAngle.x, Cam.limitAngle.y);
            target = level >= 0 ? Mathf.Exp(Mathf.Lerp(Mathf.Log(Near), Mathf.Log(previousMax), level))
                : Mathf.Clamp(distance, Near, previousMax);
            returnDistance = Mathf.Min(StartDistance, target);
            Apply(target, previousMax);
        }

        public void Zoom(float logDelta, Vector2? pixel = null)
        {
            focusTarget = null;
            Prepare();
            map.StopSmoothMove();
            anchored = false;
            if (pixel.HasValue)
            {
                anchorPixel = pixel.Value;
                Ray ray = Cam.camera.ScreenPointToRay(anchorPixel);
                Plane ground = new Plane(Vector3.up, Cam.position);
                if (ground.Raycast(ray, out float t))
                {
                    anchorWorld = ray.GetPoint(t);
                    anchored = true;
                }
            }
            if (target <= StartDistance && Blend <= 0) returnDistance = Cam.distance;
            target = Mathf.Clamp(target * Mathf.Exp(-logDelta), Near, MaxDistance);
        }

        public void Rotate(Vector2 degrees)
        {
            focusTarget = null;
            Prepare();
            anchored = false;
            map.StopSmoothMove();
            Vector3 rotation = Cam.lookRotate;
            rotation.y += degrees.x;
            if (Blend < .01f)
                pitch = Mathf.Clamp(pitch - degrees.y, Cam.limitAngle.x, Cam.limitAngle.y);
            rotation.x = Mathf.Lerp(pitch, VerticalPitch, Blend);
            Cam.lookRotate = rotation;
        }

        public void ResetNorth()
        {
            Prepare();
            anchored = false;
            focusTarget = null;
            // 小尺寸地图的俯视过渡区间会随朝向变化，归位时保留区间内的进度。
            float progress = Mathf.InverseLerp(StartDistance, EndDistance, Cam.distance);
            bool fullMap = Mathf.Abs(Cam.distance - previousMax) < .1f;
            Vector3 rotation = Cam.lookRotate;
            rotation.y = MapCamera.NorthYaw;
            Cam.lookRotate = rotation;
            previousMax = MaxDistance;
            if (fullMap) target = previousMax;
            else if (progress <= 0) target = Mathf.Min(Cam.distance, StartDistance);
            else if (progress >= 1) target = Mathf.Clamp(Cam.distance, EndDistance, previousMax);
            else target = Mathf.Lerp(StartDistance, EndDistance, progress);
            Apply(target, previousMax);
        }

        public void Pan(Vector3 point)
        {
            focusTarget = null;
            map.StopSmoothMove();
            anchored = false;
            // 全图刚好铺满时中心被限制在地图中央。开始拖动即回到可平移的最远档。
            if (isActive && target >= previousMax * .999f && (point - Cam.position).sqrMagnitude > .001f)
            {
                target = Mathf.Max(StartDistance, previousMax * .68f);
                focusTarget = point;
                return;
            }
            Cam.position = point;
        }

        public void Enter()
        {
            focusTarget = null;
            Prepare();
            if (Blend <= 0) returnDistance = Cam.distance;
            map.StopSmoothMove();
            anchored = false;
            target = MaxDistance;
        }

        public void Exit()
        {
            Prepare();
            anchored = false;
            target = Mathf.Clamp(returnDistance, Near, StartDistance);
        }

        public void Toggle()
        {
            if (isActive || target > StartDistance) Exit();
            else Enter();
        }

        // 强制镜头接管时同步清掉未完成的手势和平滑目标。
        public void Cancel()
        {
            focusTarget = null;
            if (!initialized) return;
            anchored = false;
            if (Blend > 0)
                Cam.SetPoseRaw(Cam.position, Mathf.Min(returnDistance, StartDistance), new Vector3(pitch, Cam.lookRotate.y, 0));
            initialized = false;
            Blend = 0;
            SetStrategic(false);
        }

        public override void Update()
        {
            if (Sango.Tools.MapEditor.IsEditOn || Cam?.camera == null || map.mapData == null) return;
            Prepare();
            float max = MaxDistance;
            bool resize = !Mathf.Approximately(max, previousMax);
            float distance = Mathf.Max(Near, Cam.distance);
            if (resize)
            {
                if (Mathf.Abs(target - previousMax) < .1f) target = max;
                if (Mathf.Abs(distance - previousMax) < .1f) distance = max;
                previousMax = max;
                Cam.NeedUpdateCamera();
            }
            target = Mathf.Clamp(target, Near, max);
            if (!resize && distance == target && Blend == 0 && !focusTarget.HasValue) return;
            float t = 1 - Mathf.Exp(-Time.unscaledDeltaTime / .075f);
            distance = Mathf.Exp(Mathf.Lerp(Mathf.Log(distance), Mathf.Log(target), t));
            if (Mathf.Abs(distance - target) < .0001f * target) distance = target;
            Apply(Mathf.Min(distance, max), max);
            if (distance == target) anchored = false;
        }

        void Apply(float distance, float max)
        {
            float start = StartDistance;
            Blend = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(start, EndDistance, distance));
            Vector3 rotation = new Vector3(Mathf.Lerp(pitch, VerticalPitch, Blend), Cam.lookRotate.y, 0);
            Vector3 focus = focusTarget ?? Cam.position;
            if (distance == target) focusTarget = null;
            float fit = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(Mathf.Max(start, max * .7f), max, distance));
            if (anchored)
            {
                // 用本帧实际姿态求交，避免使用上一帧 transform 导致双指中心漂移。
                Vector3 v = Cam.camera.ScreenToViewportPoint(anchorPixel);
                float k = Mathf.Tan(Cam.camera.fieldOfView * Mathf.Deg2Rad * .5f);
                Quaternion q = Quaternion.Euler(rotation);
                Vector3 dir = q * new Vector3((2*v.x-1)*k*Cam.camera.aspect, (2*v.y-1)*k, 1);
                Vector3 offset = q * Vector3.forward * distance;
                if (dir.y < -.001f)
                    focus = Vector3.Lerp(anchorWorld + offset - dir * (offset.y / dir.y), focus, fit);
            }
            Vector3 half = new Vector3(map.mapData.world_height * .5f, 0, map.mapData.world_width * .5f);
            float x = Mathf.Max(0, half.x - Cam.safeBoder) * (1-fit);
            float z = Mathf.Max(0, half.z - Cam.safeBoder) * (1-fit);
            focus.x = Mathf.Clamp(focus.x, half.x-x, half.x+x);
            focus.z = Mathf.Clamp(focus.z, half.z-z, half.z+z);
            if (Cam.distance != distance || Cam.lookRotate != rotation || Cam.position != focus)
                Cam.SetPoseRaw(focus, distance, rotation);
            SetStrategic(Blend >= (isActive ? .36f : .55f));
        }

        void SetStrategic(bool value)
        {
            if (value == isActive) return;
            isActive = value;
            if (MapRender.modelRoot != null) MapRender.modelRoot.gameObject.SetActive(!value);
            if (map.mapModels != null) map.mapModels.renderEnabled = !value;
            Sango.Core.GameParticales.EffectEnabled = !value;
            SpriteSequenceEffect.EffectEnabled = !value;
            map.onTopViewChange?.Invoke(value);
        }

        public override void Clear()
        {
            SetStrategic(false);
            base.Clear();
        }
    }
}
