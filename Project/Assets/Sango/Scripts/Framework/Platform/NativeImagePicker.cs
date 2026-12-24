using System;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Sango
{
    /// <summary>
    /// 跨平台系统相册 / 本地图片选择桥接。
    /// 归属 Sango.Framework，不依赖 Sango.Core / Sango.UI。
    /// </summary>
    public static class NativeImagePicker
    {
        private static string lastPickedDir;
        private static Dispatcher dispatcher;

        private static Action<string> pendingSuccess;
        private static Action pendingCancel;
        private static Action<string> pendingError;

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

            [UnityEngine.Scripting.Preserve]
            public void OnImagePicked(string path)
            {
                Enqueue(() => DeliverSuccess(path));
            }

            [UnityEngine.Scripting.Preserve]
            public void OnImagePickCancelled(string _)
            {
                Enqueue(DeliverCancel);
            }

            [UnityEngine.Scripting.Preserve]
            public void OnImagePickError(string message)
            {
                Enqueue(() => DeliverError(string.IsNullOrEmpty(message) ? "选择图片失败" : message));
            }
        }

        private static Dispatcher EnsureDispatcher()
        {
            if (dispatcher != null) return dispatcher;
            var go = new GameObject("NativeImagePickerDispatcher");
            UnityEngine.Object.DontDestroyOnLoad(go);
            dispatcher = go.AddComponent<Dispatcher>();
            return dispatcher;
        }

        private static void StoreCallbacks(Action<string> onSuccess, Action onCancel, Action<string> onError)
        {
            pendingSuccess = onSuccess;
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
        }

        private static string GetInitialDir()
        {
            if (!string.IsNullOrEmpty(lastPickedDir) && System.IO.Directory.Exists(lastPickedDir))
                return lastPickedDir;
            try
            {
                string pics = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
                if (!string.IsNullOrEmpty(pics) && System.IO.Directory.Exists(pics))
                    return pics;
            }
            catch { }
            return null;
        }

        private static string MakeTempOutputPath()
        {
            string cacheDir = Application.temporaryCachePath;
            if (string.IsNullOrEmpty(cacheDir))
                cacheDir = System.IO.Path.GetTempPath();
            return System.IO.Path.Combine(cacheDir, $"portrait_pick_{Guid.NewGuid():N}.png");
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        private sealed class AndroidPickerCallback : AndroidJavaProxy
        {
            // Created on Unity's main thread. Java may report the result on a worker.
            readonly Dispatcher queue = EnsureDispatcher();
            public AndroidPickerCallback() : base("com.sango.picker.SangoImagePicker$Callback") { }

            [UnityEngine.Scripting.Preserve]
            public void onImagePicked(string path)
            {
                queue.Enqueue(() => DeliverSuccess(path));
            }

            [UnityEngine.Scripting.Preserve]
            public void onCancelled()
            {
                queue.Enqueue(DeliverCancel);
            }

            [UnityEngine.Scripting.Preserve]
            public void onError(string message)
            {
                queue.Enqueue(() => DeliverError(string.IsNullOrEmpty(message) ? "从相册读取图片失败" : message));
            }
        }
#endif

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern void SangoPickImage(string outputPath, string callbackGoName);
#endif

        /// <summary>
        /// 打开系统相册/文件选择器选取单张图片，并在 Unity 主线程回调。
        /// </summary>
        public static void PickImage(Action<string> onSuccess, Action onCancel = null, Action<string> onError = null)
        {
            if (pendingSuccess != null)
            {
                onError?.Invoke("请先完成上一次相册选择");
                return;
            }
#if UNITY_EDITOR
            try
            {
                string initialDir = GetInitialDir() ?? string.Empty;
                string selected = UnityEditor.EditorUtility.OpenFilePanel("从相册选择图片", initialDir, "png,jpg,jpeg,bmp");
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
                    "选择图片",
                    initialDir,
                    "图片文件 (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp|所有文件 (*.*)|*.*",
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
                string outputPath = MakeTempOutputPath();
                using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var picker = new AndroidJavaClass("com.sango.picker.SangoImagePicker"))
                {
                    if (activity == null)
                    {
                        DeliverError("无法获取当前 Activity");
                        return;
                    }
                    picker.CallStatic("pickImage", activity, outputPath, new AndroidPickerCallback());
                }
            }
            catch (Exception e)
            {
                DeliverError("调用 Android 相册失败: " + e.Message);
            }
#elif UNITY_IOS
            try
            {
                var d = EnsureDispatcher();
                StoreCallbacks(onSuccess, onCancel, onError);
                string outputPath = MakeTempOutputPath();
                SangoPickImage(outputPath, d.gameObject.name);
            }
            catch (Exception e)
            {
                DeliverError("调用 iOS 相册失败: " + e.Message);
            }
#else
            onError?.Invoke("当前平台暂不支持从相册选择图片");
#endif
        }
    }
}
