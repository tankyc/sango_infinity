using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sango.Render.Model
{
    /// <summary>每处设施一个共享网格，路径、步态、立绘帧和脚影完全在 GPU 上更新。</summary>
    public sealed partial class HanPedestrians
    {
        enum Role { Carrier, Trader, Customer, Farmer, Guard, Scholar, Worker, Carpenter }

        readonly struct Route
        {
            public readonly Vector3 start, end;
            public readonly Role role;
            public readonly float speed;

            // 与 HanCityMesh 的建模坐标一致，-Z 街面转到地图的 +X。
            public Route(Role role, float x, float z, float tx, float tz, float ground, float speed = 1.65f)
            {
                this.role = role;
                start = new Vector3(-z, ground + .04f, x);
                end = new Vector3(-tz, ground + .04f, tx);
                this.speed = speed;
            }
        }

        // 摊位、车辆、门洞和梯田间各自留出窄路。不同等级只在有共同空地时复用路径。
        static readonly Route[] Shop = {
            new Route(Role.Carrier, -6.2f,-7.25f,-.28f,-7.92f,.19f,1.36f),
            new Route(Role.Customer, 2.08f,-7.38f,6.65f,-6.31f,.19f),
            new Route(Role.Trader, -4.72f,-.21f,3.63f,-.57f,.19f,1.93f),
            new Route(Role.Scholar, .13f,-5.41f,-.33f,-1.7f,.19f,1.42f)
        };
        static readonly Route Field = new Route(Role.Farmer, 1.14f,-7.63f,6.86f,-8.51f,.09f,1.35f);
        static readonly Route[] RichField = { Field, new Route(Role.Worker,-7.35f,.94f,-1.46f,1.02f,.09f) };
        static readonly Route[] Barracks = { new Route(Role.Guard, -.54f,-6.25f,3.95f,-5.66f,.29f,2.04f) };
        static readonly Route[] Foundry = { new Route(Role.Worker, -.79f,-2.14f,2.14f,-2.27f,.22f,1.39f) };
        static readonly Route[] Stable = { new Route(Role.Farmer, -5.65f,.44f,.11f,.26f,.34f,1.43f) };
        static readonly Route[] Workshop = { new Route(Role.Carpenter,4.96f,-3.98f,6.46f,-3.98f,.28f) };
        static readonly Route[] Shipyard = { new Route(Role.Carpenter,-5.23f,-6.32f,-3.73f,-6.66f,.08f) };
        static readonly Route[] Site = { new Route(Role.Worker, -4.08f,-1.26f,1.57f,-1.39f,.2f,1.96f) };

        static readonly Dictionary<string, Route[]> Routes = new Dictionary<string, Route[]> {
            ["4304"] = new[] { new Route(Role.Guard, .47f,-6.63f,1.51f,2.84f,.29f,1.83f) },
            ["4308"] = new[] { new Route(Role.Guard,-3.11f,-5.92f,3.22f,-5.81f,.29f,1.71f) },
            ["4310"] = new[] { new Route(Role.Guard,-7.22f,-4.45f,-7.22f,4.33f,3.44f,1.85f) },
            ["4312"] = new[] {
                new Route(Role.Guard,-6.89f,-4.36f,-6.89f,4.45f,4.31f,1.79f),
                new Route(Role.Guard,6.89f,4.31f,6.89f,-4.45f,4.31f,1.64f)
            },
            ["4487"] = new[] { new Route(Role.Guard, -.96f,-5.66f,.71f,1.1f,.24f,1.48f) },
            ["bandit_camp"] = new[] { new Route(Role.Guard,1.26f,-5.76f,2.06f,-.97f,.41f,1.7f) },
            ["4610"] = new[] {
                new Route(Role.Carrier, -6.64f,-6.88f,.24f,-7.21f,.19f,1.52f),
                new Route(Role.Trader, -6.91f,.73f,.28f,-.62f,.19f,1.85f),
                new Route(Role.Customer, 5.44f,-5.45f,3.86f,-1.06f,.19f)
            },
            ["4703"] = new[] {
                new Route(Role.Carrier, -.47f,-.59f,3.87f,-.83f,.19f,1.48f),
                new Route(Role.Customer, -6.11f,.69f,1.62f,.89f,.19f,1.77f),
                new Route(Role.Trader, -.83f,-6.28f,-1.47f,-1.91f,.19f),
                new Route(Role.Scholar, .51f,-7.98f,5.89f,-7.24f,.19f,1.32f)
            },
            ["market_3"] = Shop, ["4695"] = Shop,
            ["4697"] = new[] {
                new Route(Role.Carrier, -6.08f,-1.98f,1.07f,-1.74f,.23f,1.32f),
                new Route(Role.Trader, -.52f,-6.78f,5.28f,-7.11f,.19f)
            },
            ["4699"] = new[] { new Route(Role.Trader, -1.71f,-4.37f,2.42f,-4.06f,.19f,1.26f) },
            ["4626"] = new[] { Field }, ["4705"] = RichField, ["farm_3"] = RichField, ["4701"] = RichField,
            ["4608"] = Barracks, ["4707"] = Barracks, ["barracks_3"] = Barracks,
            ["4612"] = Foundry, ["4709"] = Foundry, ["forge_3"] = Foundry,
            ["4618"] = Stable, ["4711"] = Stable, ["stable_3"] = Stable,
            ["4616"] = Workshop, ["workshop_2"] = Workshop, ["workshop_3"] = Workshop,
            ["4638"] = Shipyard, ["shipyard_2"] = Shipyard, ["shipyard_3"] = Shipyard,
            ["4614"] = new[] { new Route(Role.Carrier,-4.3f,-2.12f,2.72f,-2.86f,.25f,1.32f) },
            ["4636"] = new[] { new Route(Role.Worker,-2.64f,.09f,2.92f,.19f,.22f,1.45f) },
            ["4690"] = new[] { new Route(Role.Guard,-5.41f,-3.17f,5.39f,-3.08f,.31f,1.9f) },
            ["4670"] = new[] { new Route(Role.Guard,-3.77f,-5.66f,3.83f,-5.66f,1.22f,1.94f) },
            ["4675"] = new[] { new Route(Role.Scholar,3.63f,-6.86f,3.9f,-.16f,.53f,1.22f) },
            ["4685"] = new[] { new Route(Role.Scholar,-2.82f,-3.33f,2.95f,-3.18f,.95f,1.2f) },
            ["barracks_site"] = Site, ["barracks_frame"] = Site, ["shipyard_site"] = Site, ["shipyard_frame"] = Site,
            ["4624"] = Site, ["market_site"] = Site, ["market_frame"] = Site,
            ["workshop_site"] = Site, ["workshop_frame"] = Site, ["stable_site"] = Site, ["stable_frame"] = Site,
            ["forge_site"] = Site, ["forge_frame"] = Site, ["farm_site"] = Site, ["farm_frame"] = Site
        };

        static readonly Dictionary<Route[], Mesh> Paths = new Dictionary<Route[], Mesh>();
        static Material shared;
        static int owners;
        static float lastClock;
        // 复用 sango_shaderLib 的 UnityPerMaterial 时间参数，每帧所有建筑仅写一次。
        static readonly int Clock = Shader.PropertyToID("_Speed");
        MeshRenderer renderer;
        bool visible = true;
        bool ownsResources;

        public static bool Supports(string id) => id != null && Routes.ContainsKey(id);

        public HanPedestrians(Transform root, string id)
        {
            if (!root || id == null || !Routes.TryGetValue(id, out var routes)) return;
            if (!shared)
            {
                var shader = Resources.Load<Shader>("HanPedestrians");
                if (!shader || !shader.isSupported) return;
                shared = new Material(shader) {
                    name = "Han pedestrians", hideFlags = HideFlags.HideAndDontSave, enableInstancing = true
                };
                shared.SetTexture("_BaseMap", CreateAtlas());
                lastClock = float.NaN;
            }
            if (!Paths.TryGetValue(routes, out var mesh) || !mesh)
                Paths[routes] = mesh = MakeMesh(routes);

            var child = new GameObject("HanPedestrians") { layer = HanFacilityMotion.EffectsLayer, hideFlags = HideFlags.DontSave };
            child.transform.SetParent(root, false);
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            renderer = child.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = shared;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            owners++;
            ownsResources = true;
        }

        public void Tick(Camera camera, float time)
        {
            if (!visible || !renderer || !shared) return;
            if (lastClock != time)
            {
                lastClock = time;
                shared.SetFloat(Clock, time);
            }
        }

        public void SetVisible(bool value)
        {
            visible = value;
            if (renderer && renderer.enabled != value) renderer.enabled = value;
        }

        static void Release(UnityEngine.Object obj)
        {
            if (!obj) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
        }

        public void Dispose()
        {
            if (!ownsResources) return;
            ownsResources = false;
            if (renderer)
            {
                renderer.enabled = false;
                Release(renderer.gameObject);
                renderer = null;
            }
            if (--owners > 0) return;
            if (shared) Release(shared.GetTexture("_BaseMap"));
            Release(shared);
            shared = null;
            foreach (var item in Paths.Values) Release(item);
            Paths.Clear();
        }

        static Mesh MakeMesh(Route[] routes)
        {
            int count = routes.Length;
            var points = new Vector3[count * 8];
            var uv = new Vector2[points.Length];
            var target = new Vector3[points.Length];
            var motion = new Vector4[points.Length];
            var indices = new int[count * 12];
            var bounds = new Bounds(routes[0].start, Vector3.zero);
            // 先画所有脚影，再画立绘。静态缓冲保留路径两端的包围盒，避免镜头边沿消失。
            for (int q = 0; q < count * 2; q++)
            {
                int i = q % count, a = q * 4, t = q * 6;
                var route = routes[i];
                bounds.Encapsulate(route.start);
                bounds.Encapsulate(route.end);
                for (int j = 0; j < 4; j++)
                {
                    points[a+j] = route.start;
                    target[a+j] = route.end;
                    uv[a+j] = new Vector2(j == 0 || j == 1 ? 0 : 1, j == 1 || j == 2 ? 1 : 0);
                    motion[a+j] = new Vector4((int)route.role, route.speed, .353f * i, q < count ? 0 : 1);
                }
                indices[t] = a; indices[t+1] = a+1; indices[t+2] = a+2;
                indices[t+3] = a; indices[t+4] = a+2; indices[t+5] = a+3;
            }
            bounds.Expand(7.8f);
            var mesh = new Mesh { name = "Han pedestrian routes", hideFlags = HideFlags.HideAndDontSave };
            mesh.vertices = points;
            mesh.uv = uv;
            mesh.SetUVs(1, target);
            mesh.SetUVs(2, motion);
            mesh.triangles = indices;
            mesh.bounds = bounds;
            mesh.UploadMeshData(true);
            return mesh;
        }
    }
}
