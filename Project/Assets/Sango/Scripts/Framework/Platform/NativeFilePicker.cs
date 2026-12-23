using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Sango
{
    /// <summary>
    /// 跨平台系统文件管理器 / 本地 zip 文件选择桥接。
    /// - Android：支持零临时副本流式直解（ZipInputStream 直接解压到目标临时目录并回报真实字节进度）。
    /// - iOS：支持原地打开安全作用域路径（asCopy:NO），由 C# 直接流式解压，完成后调用 ReleasePickedFile 释放。
    /// - Windows / Editor：直接返回原文件路径流式解压。
    /// 归属 Sango.Framework，不依赖 Sango.Core / Sango.Mod / Sango.UI。
    /// </summary>
    public static class NativeFilePicker
    {
        private static string lastPickedDir;
        private static Dispatcher dispatcher;

        private static Action<string> pendingSuccess;
        private static Action pendingCancel;
        private static Action<string> pendingError;

        private static Action pendingExtractStarted;
        private static Action<float> pendingExtractProgress;
        private static Action<string> pendingExtractComplete;

        /// <summary>
        /// 当前平台是否支持原生层零临时副本直接流式解压（Android 真机）。
        /// </summary>
        public static bool SupportsDirectZipStreamExtract
        {
            get
            {
#if UNITY_ANDROID && !UNITY_EDITOR
                return true;
#else
                return false;
#endif
            }
        }

        private sealed class Dispatcher : MonoBehaviour
        {
            private readonly ConcurrentQueue<Action> queue = new ConcurrentQueue<Action>();

            public void Enqueue(Action action)
            {
                if (action != null) queue.Enqueue(action);
            }

            private void Update()
            {
                while (queue.TryDequeue(out var action))
                {
                    try
                    {
                        action?.Invoke();
                    }
                    catch (Exception e)
                    {
                        Debug.LogException(e);
                    }
                }
            }

            public void OnFilePicked(string path)
            {
                Enqueue(() => DeliverSuccess(path));
            }

            public void OnFilePickCancelled(string _)
            {
                Enqueue(DeliverCancel);
            }

            public void OnFilePickError(string message)
            {
                Enqueue(() => DeliverError(string.IsNullOrEmpty(message) ? "选择文件失败" : message));
            }
        }

        private static Dispatcher EnsureDispatcher()
        {
            if (dispatcher != null) return dispatcher;
            var go = new GameObject("NativeFilePickerDispatcher");
            UnityEngine.Object.DontDestroyOnLoad(go);
            dispatcher = go.AddComponent<Dispatcher>();
            return dispatcher;
        }

        private static void StoreCallbacks(Action<string> onSuccess, Action onCancel, Action<string> onError)
        {
            pendingSuccess = onSuccess;
            pendingCancel = onCancel;
            pendingError = onError;
            pendingExtractStarted = null;
            pendingExtractProgress = null;
            pendingExtractComplete = null;
        }

        private static void StoreExtractCallbacks(Action onStarted, Action<float> onProgress, Action<string> onExtracted,
            Action onCancel, Action<string> onError)
        {
            pendingSuccess = null;
            pendingExtractStarted = onStarted;
            pendingExtractProgress = onProgress;
            pendingExtractComplete = onExtracted;
            pendingCancel = onCancel;
            pendingError = onError;
        }

        private static void DeliverSuccess(string path)
        {
            var cb = pendingSuccess;
            ClearCallbacks();
            if (!string.IsNullOrEmpty(path))
            {
                try
                {
                    lastPickedDir = System.IO.Path.GetDirectoryName(path);
                }
                catch { }
            }
            cb?.Invoke(path);
        }

        private static void DeliverExtractStarted()
        {
            pendingExtractStarted?.Invoke();
        }

        private static void DeliverExtractProgress(float progress)
        {
            pendingExtractProgress?.Invoke(Mathf.Clamp01(progress));
        }

        private static void DeliverExtractComplete(string extractDir)
        {
            var cb = pendingExtractComplete;
            ClearCallbacks();
            cb?.Invoke(extractDir);
        }

        private static void DeliverCancel()
        {
            var cb = pendingCancel;
            ClearCallbacks();
            cb?.Invoke();
        }

        private static void DeliverError(string message)
        {
            var cb = pendingError;
            ClearCallbacks();
            cb?.Invoke(message);
        }

        private static void ClearCallbacks()
        {
            pendingSuccess = null;
            pendingCancel = null;
            pendingError = null;
            pendingExtractStarted = null;
            pendingExtractProgress = null;
            pendingExtractComplete = null;
        }

        private static string GetInitialDir()
        {
            if (!string.IsNullOrEmpty(lastPickedDir) && System.IO.Directory.Exists(lastPickedDir))
                return lastPickedDir;
            try
            {
                string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrEmpty(userProfile))
                {
                    string downloads = System.IO.Path.Combine(userProfile, "Downloads");
                    if (System.IO.Directory.Exists(downloads))
                        return downloads;
                }
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                if (!string.IsNullOrEmpty(desktop) && System.IO.Directory.Exists(desktop))
                    return desktop;
            }
            catch { }
            return null;
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        private sealed class AndroidPickerCallback : AndroidJavaProxy
        {
            public AndroidPickerCallback() : base("com.sango.picker.SangoFilePicker$Callback") { }

            public void onFilePicked(string path)
            {
                EnsureDispatcher().Enqueue(() => DeliverSuccess(path));
            }

            public void onCancelled()
            {
                EnsureDispatcher().Enqueue(DeliverCancel);
            }

            public void onError(string message)
            {
                EnsureDispatcher().Enqueue(() => DeliverError(string.IsNullOrEmpty(message) ? "从文件管理器读取文件失败" : message));
            }
        }

        private sealed class AndroidExtractCallback : AndroidJavaProxy
        {
            public AndroidExtractCallback() : base("com.sango.picker.SangoFilePicker$ExtractCallback") { }

            public void onExtractStarted()
            {
                EnsureDispatcher().Enqueue(DeliverExtractStarted);
            }

            public void onProgress(float progress)
            {
                EnsureDispatcher().Enqueue(() => DeliverExtractProgress(progress));
            }

            public void onExtractComplete(string extractDir)
            {
                EnsureDispatcher().Enqueue(() => DeliverExtractComplete(extractDir));
            }

            public void onCancelled()
            {
                EnsureDispatcher().Enqueue(DeliverCancel);
            }

            public void onError(string message)
            {
                EnsureDispatcher().Enqueue(() => DeliverError(string.IsNullOrEmpty(message) ? "流式解压模组失败" : message));
            }
        }
#endif

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern void SangoPickZipFile(string callbackGoName);

        [DllImport("__Internal")]
        private static extern void SangoReleasePickedFile();
#endif

        /// <summary>
        /// 释放原地打开文件的安全作用域资源（仅 iOS 有效，其他平台为空操作）。
        /// 必须在流式读取/解压完成（无论成功或失败）后调用。
        /// </summary>
        public static void ReleasePickedFile()
        {
#if UNITY_IOS && !UNITY_EDITOR
            try { SangoReleasePickedFile(); } catch { }
#endif
        }

        /// <summary>
        /// Android 专用零临时副本流式直解：打开系统文件管理器，选中后直接把 zip 流式解压到 extractTargetDir。
        /// </summary>
        public static void PickAndStreamExtractZip(
            string extractTargetDir,
            Action onStarted,
            Action<float> onProgress,
            Action<string> onExtracted,
            Action onCancel = null,
            Action<string> onError = null)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                EnsureDispatcher();
                StoreExtractCallbacks(onStarted, onProgress, onExtracted, onCancel, onError);
                using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var picker = new AndroidJavaClass("com.sango.picker.SangoFilePicker"))
                {
                    if (activity == null)
                    {
                        DeliverError("无法获取当前 Activity");
                        return;
                    }
                    picker.CallStatic("pickAndExtractZip", activity, extractTargetDir, new AndroidExtractCallback());
                }
            }
            catch (Exception e)
            {
                DeliverError("调用 Android 文件管理器失败: " + e.Message);
            }
#else
            onError?.Invoke("当前平台不支持原生流式直解");
#endif
        }

        /// <summary>
        /// 调用系统文件管理器/文件对话框选取单个模组 .zip 压缩包路径（零临时副本），并在 Unity 主线程回调。
        /// </summary>
        public static void PickZipFile(Action<string> onSuccess, Action onCancel = null, Action<string> onError = null)
        {
#if UNITY_EDITOR
            try
            {
                string initialDir = GetInitialDir() ?? string.Empty;
                string selected = UnityEditor.EditorUtility.OpenFilePanel("选择模组压缩包 (.zip)", initialDir, "zip");
                if (!string.IsNullOrEmpty(selected))
                {
                    try { lastPickedDir = System.IO.Path.GetDirectoryName(selected); } catch { }
                    onSuccess?.Invoke(selected);
                }
                else
                {
                    onCancel?.Invoke();
                }
            }
            catch (Exception e)
            {
                onError?.Invoke(e.Message);
            }
#elif UNITY_STANDALONE_WIN
            try
            {
                string initialDir = GetInitialDir();
                string[] files = WindowDialog.OpenFileDialog(
                    "选择模组压缩包",
                    initialDir,
                    "模组压缩包 (*.zip)|*.zip|所有文件 (*.*)|*.*",
                    false);
                if (files != null && files.Length > 0 && !string.IsNullOrEmpty(files[0]))
                {
                    try { lastPickedDir = System.IO.Path.GetDirectoryName(files[0]); } catch { }
                    onSuccess?.Invoke(files[0]);
                }
                else
                {
                    onCancel?.Invoke();
                }
            }
            catch (Exception e)
            {
                onError?.Invoke(e.Message);
            }
#elif UNITY_ANDROID
            try
            {
                EnsureDispatcher();
                StoreCallbacks(onSuccess, onCancel, onError);
                string fallbackPath = System.IO.Path.Combine(Application.temporaryCachePath, $"mod_import_{Guid.NewGuid():N}.zip");
                using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var picker = new AndroidJavaClass("com.sango.picker.SangoFilePicker"))
                {
                    if (activity == null)
                    {
                        DeliverError("无法获取当前 Activity");
                        return;
                    }
                    picker.CallStatic("pickZipFile", activity, fallbackPath, new AndroidPickerCallback());
                }
            }
            catch (Exception e)
            {
                DeliverError("调用 Android 文件管理器失败: " + e.Message);
            }
#elif UNITY_IOS
            try
            {
                var d = EnsureDispatcher();
                StoreCallbacks(onSuccess, onCancel, onError);
                SangoPickZipFile(d.gameObject.name);
            }
            catch (Exception e)
            {
                DeliverError("调用 iOS 文件管理器失败: " + e.Message);
            }
#else
            onError?.Invoke("当前平台暂不支持从文件管理器选择文件");
#endif
        }
    }
}
