/*
'*******************************************************************
'Tank Framework
'*******************************************************************
*/
using System;
using System.Collections;
using System.IO;
using UnityEngine.SocialPlatforms;
using UnityEngine.Windows;

namespace Sango
{
    public static class Directory
    {
        /// <summary>
        /// 创建文件夹
        /// </summary>
        /// <param name="path"></param>
        /// <param name="isDir"></param>
        static public void Create(string path, bool isDir = true)
        {
            if (isDir)
            {
                if (!System.IO.Directory.Exists(path))
                    System.IO.Directory.CreateDirectory(path);
            }
            else
            {
                string dir = System.IO.Path.GetDirectoryName(path);
                if (!System.IO.Directory.Exists(dir))
                    System.IO.Directory.CreateDirectory(dir);
            }
        }

        /// <summary>
        /// 文件夹是否存在
        /// </summary>
        /// <param name="path"></param>
        /// <returns></returns>
        public static bool Exists(string path)
        {
            return System.IO.Directory.Exists(path);
        }

        /// <summary>
        /// 移动文件
        /// </summary>
        /// <param name="path"></param>
        /// <param name="dest"></param>
        /// <returns></returns>
        static public void Move(string path, string dest)
        {
            System.IO.Directory.Move(path, dest);
        }

        static private string[] ReplacePath(string[] paths)
        {
            if (paths == null) return null;
            for (int i = 0; i < paths.Length; i++)
            {
                string dir = paths[i];
                paths[i] = dir.Replace("\\", "/");
            }
            return paths;
        }

        /// <summary>
        /// 获取所有子文件夹
        /// </summary>
        /// <param name="path"></param>
        /// <param name="searchPattern"></param>
        /// <returns></returns>
        static public string[] GetDirectories(string path)
        {
            return ReplacePath(System.IO.Directory.GetDirectories(path));
        }

        static public string[] GetDirectories(string path, string searchPattern)
        {
            return ReplacePath(System.IO.Directory.GetDirectories(path, searchPattern));
        }

        static public string[] GetDirectories(string path, string searchPattern, SearchOption searchOption)
        {
            return ReplacePath(System.IO.Directory.GetDirectories(path, searchPattern, searchOption));
        }

        static public string GetDirectoryName(string path)
        {
            return System.IO.Path.GetFileNameWithoutExtension(path);
        }

        /// <summary>
        /// 获取文件夹里所有的文件
        /// </summary>
        /// <param name="path"></param>
        /// <param name="searchPattern"></param>
        /// <param name="searchOption"></param>
        /// <returns></returns>
        public static string[] GetFiles(string path, string searchPattern, SearchOption searchOption)
        {
            return ReplacePath(System.IO.Directory.GetFiles(path, searchPattern, searchOption));
        }

        /// <summary>
        /// 删除文件夹（递归）
        /// </summary>
        /// <param name="path">要删除的目录</param>
        /// <returns></returns>
        static public void Delete(string path)
        {
            if (string.IsNullOrEmpty(path))
                return;

            if (!System.IO.Directory.Exists(path))
                return;

            // 【异常修复】Android 分存储 / 权限受限时，Exists 可能返回 true，
            // 但 Delete 仍会抛 DirectoryNotFoundException / UnauthorizedAccessException / IOException
            // （实战崩栈：ModManager.ClearAll → Sango.Directory.Delete → System.IO.Directory.Delete）。
            // 清理流程不能因为某个目录删不掉就整体中断（后面的 Mod / 缓存都清不完），
            // 这里兜住异常并记录日志，由调用方继续处理剩余目录。
            try
            {
                System.IO.Directory.Delete(path, true);
            }
            catch (Exception e)
            {
                Sango.Log.Warning($"[Directory] 删除目录失败: {path} ({e.GetType().Name}: {e.Message})");
            }
        }

        static public void EnumFiles(string path, Action<string> action)
        {
            EnumFiles(path, "*", SearchOption.AllDirectories, action);
        }

        static public void EnumFiles(string path, string searchPattern, SearchOption searchOption, Action<string> action)
        {
            if (!Directory.Exists(path))
                return;

            string[] files = GetFiles(path, searchPattern, searchOption);
            foreach (string file in files)
            {
                try
                {
                    action(file);

                }
                catch (Exception e)
                {
                    Sango.Log.Error(e.Message + e.StackTrace);
                }
            }
        }
        static public void EnumDirectories(string path, string searchPattern, SearchOption searchOption, Action<string> action)
        {
            if (!Directory.Exists(path))
                return;

            string[] files = GetDirectories(path, searchPattern, searchOption);
            foreach (string file in files)
            {
                try
                {
                    action(file);

                }
                catch (Exception e)
                {
                    Sango.Log.Error(e.Message + e.StackTrace);
                }
            }
        }
    }
}
