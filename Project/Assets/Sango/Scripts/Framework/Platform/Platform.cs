/*
'*******************************************************************
'Tank Framework
'*******************************************************************
*/
using System.Collections;
using System.IO;
using System.IO.Compression;
using UnityEngine;
using UnityEngine.Networking;

namespace Sango
{
    static public class Platform
    {
        public const string VersionFile = "version.txt";
        public const string ContentZipFile = "Content.zip";
        public const string ModZipFile = "Mods.zip";

        public enum PlatformName
        {
            Android,
            Ios,
            Window,
            Mac,
            Webgl,
            Webgl_wechat,
            Webgl_tiktok,
        }

        /// <summary>
        /// 当前平台
        /// </summary>
        public static PlatformName targetPlatform;

        /// <summary>
        /// Java类名
        /// </summary>
        static public string JaveClassName = "cn.com.XFramework.XAndroidSDK";

        /// <summary>
        /// Java工具类名
        /// </summary>
        static public string JaveUtilityClassName = "cn.com.XFramework.XAndroidUtility";

        /// <summary>
        /// 资源版本号
        /// </summary>
        static public string ResourceVersion = "0.0.2";

        /// <summary>
        /// 是否使用JIT
        /// </summary>
        public static bool useJit = false;

        /// <summary>
        /// 谁否为编辑器模式
        /// </summary>
        public static bool isEditorMode
        {
            get { return UnityEngine.Application.isEditor; }
        }

        /// <summary>
        /// 平台相关初始化
        /// </summary>
        public static void Init()
        {
            PlatformListener.Init();
        }

        /// <summary>
        /// 获取平台名字
        /// </summary>
        /// <returns></returns>
        static public string GetPlatformName()
        {
            return PlatformUtility.GetPlatformName();
        }

        // A content update may ship under the same application version.
        static string InstalledVersion => PlatformUtility.GetApplicationVersion() + "/" + ResourceVersion;

        static public bool CheckAppVersion()
        {
            string versionFilePath = System.IO.Path.Combine(Path.SaveRootPath, VersionFile);
            return File.Exists(versionFilePath) && File.ReadAllText(versionFilePath) == InstalledVersion;
        }

        static public void SaveAppVersion()
        {
            string versionFilePath = System.IO.Path.Combine(Path.SaveRootPath, VersionFile);
            File.WriteAllText(versionFilePath, InstalledVersion);
        }

        /// <summary>
        /// 重启游戏(按平台分别处理)
        ///
        /// 用途:模组启用列表/模组数据、资源内容等修改后必须重启才能生效的场合,统一走这里。
        /// 注意不要各处直接调用 Application.Quit:那只是退出进程,不会重新拉起游戏。
        /// </summary>
        public static void RestartGame()
        {
            Sango.Log.Info($"重启游戏,当前平台: {GetPlatformName()}");

#if UNITY_EDITOR
            // 编辑器下没有独立的游戏进程,无法自动重启,只能退出播放模式,由开发者重新运行
            Sango.Log.Warning("编辑器模式不支持自动重启游戏,已退出播放模式");
            UnityEditor.EditorApplication.isPlaying = false;
#elif UNITY_ANDROID
            // Android:先走原生重启接口(原生侧未实现时会自动回退到标准重启方式),
            // 全部失败则退化为直接退出游戏
            if (!PlatformUtility.Restart())
                Application.Quit();
#elif UNITY_IOS
            // iOS:系统不允许应用自我重启,只能退出进程并提示玩家手动重新打开
            Sango.Log.Warning("iOS平台不支持自动重启游戏,请玩家手动重新打开游戏");
            Application.Quit();
#elif UNITY_WEBGL
            // WebGL:没有进程概念,打开当前页面地址即相当于重新进入游戏(会新开一个标签页)
            Application.OpenURL(Application.absoluteURL);
#else
            // 桌面端(Windows/Mac):重新拉起自身可执行文件,再退出当前进程
            RestartStandalone();
#endif
        }

        /// <summary>
        /// 桌面端重启:重新拉起自身的可执行文件,失败时退化为直接退出游戏
        /// </summary>
        static void RestartStandalone()
        {
            try
            {
                string exePath = System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName;
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = exePath,
                    WorkingDirectory = System.IO.Directory.GetCurrentDirectory(),
                    UseShellExecute = true,
                });
            }
            catch (System.Exception e)
            {
                Sango.Log.Error("重启游戏失败,将直接退出游戏: " + e.Message);
            }

            Application.Quit();
        }

        static public void ExtractZipFile(string filePath, string savePath, System.Action<float> progress)
        {
            progress?.Invoke(0);
            using ZipArchive source = ZipFile.Open(filePath, ZipArchiveMode.Read, null);
            DirectoryInfo directoryInfo = System.IO.Directory.CreateDirectory(savePath);
            string text = directoryInfo.FullName;
            int length = text.Length;
            if (length != 0 && text[length - 1] != System.IO.Path.DirectorySeparatorChar)
            {
                text += System.IO.Path.DirectorySeparatorChar;
            }
            int count = source.Entries.Count;
            int cur_count = 0;
            if (count > 0)
            {
                foreach (ZipArchiveEntry entry in source.Entries)
                {
                    string fullPath = System.IO.Path.GetFullPath(System.IO.Path.Combine(text, entry.FullName));
                    if (System.IO.Path.GetFileName(fullPath).Length == 0)
                    {
                        System.IO.Directory.CreateDirectory(fullPath);
                    }
                    else
                    {
                        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(fullPath));
                        entry.ExtractToFile(fullPath, overwrite: false);
                    }
                    cur_count++;
                    progress?.Invoke(0.2f + (float)cur_count / count * 0.4f);
                }
            }
            progress?.Invoke(1);
        }

        // Content.zip includes large random-access archives. Stream to disk directly
        // instead of retaining a download buffer and a second managed byte array.
        static public UnityWebRequest CopyContentAndModZipFile()
        {
            string source = System.IO.Path.Combine(Path.StreamingAssetsPath, ContentZipFile);
            string target = System.IO.Path.Combine(Path.PersistentDataPathPath, ContentZipFile);
            return new UnityWebRequest(new System.Uri(source).AbsoluteUri, UnityWebRequest.kHttpVerbGET,
                new DownloadHandlerFile(target) { removeFileOnAbort = true }, null);
        }

        public static void ExtractContentAndModZipFile(System.Action<float> progress, string directory = null)
        {
            directory ??= Path.PersistentDataPathPath;
            string target = System.IO.Path.Combine(directory, ContentZipFile);
            string root = System.IO.Path.GetFullPath(directory).TrimEnd(System.IO.Path.DirectorySeparatorChar)
                + System.IO.Path.DirectorySeparatorChar;
            using (ZipArchive source = ZipFile.OpenRead(target))
            {
                if (source.Entries.Count == 0) throw new InvalidDataException(ContentZipFile);
                int n = 0;
                foreach (ZipArchiveEntry entry in source.Entries)
                {
                    string relative = entry.FullName.Replace('\\', '/');
                    string full = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, relative));
                    if (!full.StartsWith(root, System.StringComparison.Ordinal))
                        throw new InvalidDataException(entry.FullName);
                    if (relative.EndsWith("/", System.StringComparison.Ordinal))
                        System.IO.Directory.CreateDirectory(full);
                    else
                    {
                        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full));
                        entry.ExtractToFile(full, overwrite: true);
                    }
                    progress?.Invoke(++n / (float)source.Entries.Count);
                }
            }
            System.IO.File.Delete(target);
        }

#if UNITY_EDITOR

        [UnityEditor.MenuItem("Sango/打包/压缩资源包至StreamingAssets", false, 0)]
        public static void ZipContentToStreamingAssets()
        {
            Sango.Path.Init();
            Sango.Directory.Create(Application.streamingAssetsPath);
            string path = System.IO.Path.Combine(Application.streamingAssetsPath, Sango.Platform.ContentZipFile);
            if (Sango.File.Exists(path))
            {
                Sango.File.Delete(path);
            }
            ZipFile.CreateFromDirectory(Sango.Path.ContentRootPath, path, System.IO.Compression.CompressionLevel.Optimal, true);
            //path = System.IO.Path.Combine(Application.streamingAssetsPath, Sango.Platform.ModZipFile);
            //if (Sango.File.Exists(path))
            //{
            //    Sango.File.Delete(path);
            //}
            //ZipFile.CreateFromDirectory(Sango.Path.ModRootPath, path, System.IO.Compression.CompressionLevel.Optimal, true);
            UnityEditor.AssetDatabase.Refresh();
        }
#endif

    }
}
