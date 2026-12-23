using System.Collections.Generic;
using UnityEngine;
using Sango;
using System;

namespace Sango.Loader
{
    /// <summary>
    /// 通过弱引用缓存资源
    /// 同时带有生命周期管理：存储或获取资源时会刷新访问时间，
    /// 超过存活时间仍未被访问的资源会被自动释放
    /// </summary>
    public class AssetStore : Singleton<AssetStore>
    {
        /// <summary>
        /// 缓存资源项，记录资源的弱引用与最后一次被访问的时间
        /// </summary>
        private class AssetEntry
        {
            /// <summary>
            /// 资源弱引用，允许垃圾回收在外部无引用时回收该资源
            /// </summary>
            public WeakReference<UnityEngine.Object> assetRef;

            /// <summary>
            /// 最后一次被访问的时间(Time.realtimeSinceStartup)
            /// </summary>
            public float lastAccessTime;
        }

        /// <summary>
        /// 资源缓存表：键为资源路径，值为缓存资源项
        /// </summary>
        private Dictionary<string, AssetEntry> assetsMap = new Dictionary<string, AssetEntry>();

        /// <summary>
        /// 资源存活时间(秒)，超过该时间未被访问的资源会被释放，小于等于0表示不进行生命周期管理
        /// </summary>
        public float lifeTime = 300f;

        /// <summary>
        /// 扫描过期资源的间隔(秒)，避免每帧都遍历整个缓存表
        /// </summary>
        public float checkInterval = 10f;

        /// <summary>
        /// 上一次扫描过期资源的时间
        /// </summary>
        private float lastCheckTime;

        /// <summary>
        /// 扫描过期资源时使用的临时列表，避免每次扫描都产生新的GC
        /// </summary>
        private List<string> expiredKeys = new List<string>();

        Transform root;

        public AssetStore()
        {
            // 编辑器预览 JSON 元件时只需要资源缓存，不能在用户场景留下宿主对象。
            if (!Application.isPlaying) return;
            GameObject go = new GameObject("AssetStore");
            UnityTools.DontDestroyOnLoad(go);
            root = go.transform;
        }

        public UnityEngine.Object StoreAsset(string key, UnityEngine.Object obj)
        {
            float now = Time.realtimeSinceStartup;
            AssetEntry entry;
            if (assetsMap.TryGetValue(key, out entry))
            {
                UnityEngine.Object get_obj = null;
                if (entry.assetRef.TryGetTarget(out get_obj) && get_obj != null)
                {
                    Log.Warning(string.Format("已经存在{0}, 舍弃", key));
                    // 缓存的都是资源对象，使用Destroy会报"不允许销毁资源"的错误
                    // 必须使用DestroyImmediate并显式允许销毁资源
                    if (obj != get_obj) UnityEngine.Object.DestroyImmediate(obj, false);
                    // 刷新访问时间
                    entry.lastAccessTime = now;
                    return get_obj;
                }
                else
                {
                    // 旧的弱引用已失效，重新指向新的资源
                    entry.assetRef.SetTarget(obj);
                    // 刷新访问时间
                    entry.lastAccessTime = now;
                    return obj;
                }
            }
            else
            {
                entry = new AssetEntry();
                entry.assetRef = new WeakReference<UnityEngine.Object>(obj);
                entry.lastAccessTime = now;
                assetsMap.Add(key, entry);
                //GameObject go = obj as GameObject;
                //if (go != null)
                //{
                //    go.transform.SetParent(root);
                //    go.SetActive(false);
                //}
                return obj;
            }
        }

        public T CheckAsset<T>(string key) where T : UnityEngine.Object
        {
            return GetAsset(key) as T;
        }

        public UnityEngine.Object GetAsset(string key)
        {
            AssetEntry entry;
            if (assetsMap.TryGetValue(key, out entry))
            {
                UnityEngine.Object get_obj = null;
                if (entry.assetRef.TryGetTarget(out get_obj) && get_obj != null)
                {
                    // 刷新访问时间，延长资源的存活时间
                    entry.lastAccessTime = Time.realtimeSinceStartup;
                    return get_obj;
                }
                else
                {
                    assetsMap.Remove(key);
                    return null;
                }
            }
            return null;
        }

        /// <summary>
        /// 从缓存表移除指定键，使下次加载重新读取磁盘资源。
        /// </summary>
        public bool RemoveAsset(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            return assetsMap.Remove(key);
        }

        /// <summary>
        /// 按谓词批量移除缓存项，用于自建资源覆盖/删除后的热刷新。
        /// 不在此处销毁 Unity 对象，避免正在显示该纹理的 UI 出现空引用或粉块。
        /// </summary>
        public int RemoveAssetsMatching(Func<string, bool> predicate)
        {
            if (predicate == null) return 0;
            List<string> toRemove = null;
            foreach (var kv in assetsMap)
            {
                if (predicate(kv.Key))
                {
                    if (toRemove == null) toRemove = new List<string>();
                    toRemove.Add(kv.Key);
                }
            }
            if (toRemove == null) return 0;
            for (int i = 0; i < toRemove.Count; i++)
                assetsMap.Remove(toRemove[i]);
            return toRemove.Count;
        }

        /// <summary>
        /// 清理失效弱引用。仍有引用的对象可能正在渲染，不能仅凭缓存访问时间销毁。
        /// 由 Game 的主循环每帧驱动调用，内部按 checkInterval 控制实际扫描频率
        /// </summary>
        public void CheckExpired()
        {
            // 未开启生命周期管理时直接返回
            if (lifeTime <= 0f) return;

            float now = Time.realtimeSinceStartup;
            // 未到达扫描间隔，跳过本次检查
            if (now - lastCheckTime < checkInterval) return;
            lastCheckTime = now;

            expiredKeys.Clear();

            foreach (var kv in assetsMap)
            {
                if (now - kv.Value.lastAccessTime >= lifeTime &&
                    (!kv.Value.assetRef.TryGetTarget(out var target) || target == null))
                    expiredKeys.Add(kv.Key);
            }

            foreach (string key in expiredKeys)
                assetsMap.Remove(key);
            expiredKeys.Clear();
        }
    }
}
