using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using IO = System.IO;

namespace Sango.Core
{
    // 记录打开时的实际内容。时间戳和长度相同的外部修改也必须提示用户。
    internal sealed class EditorFileVersion
    {
        readonly string path;
        readonly string digest;
        internal string ContentDigest => digest ?? "";

        internal EditorFileVersion(string file, string staged = null)
        {
            path = IO.Path.GetFullPath(file);
            digest = Digest(staged ?? path);
        }

        internal static string Digest(string file)
        {
            if (!IO.File.Exists(file)) return null;
            using var stream = IO.File.OpenRead(file);
            return BitConverter.ToString(DigestFromPosition(stream)).Replace("-", "");
        }

        internal static byte[] DigestFromPosition(IO.FileStream stream)
        {
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            if (stream.Length >= 65536)
            {
                long start = stream.Position;
                var digest = WindowsDigest.Compute(stream);
                if (digest != null) return digest;
                stream.Position = start;
            }
#endif
            using var hash = SHA256.Create();
            return hash.ComputeHash(stream);
        }

#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        // Windows 上用系统 SHA-256 流式校验大文件。与托管实现共用同一日志格式。
        static class WindowsDigest
        {
            [ThreadStatic] static byte[] buffer;
            const string Library = "bcrypt.dll";
            [DllImport(Library, CharSet = CharSet.Unicode, ExactSpelling = true)]
            static extern int BCryptOpenAlgorithmProvider(out IntPtr provider, string name, IntPtr implementation, uint flags);
            [DllImport(Library)]
            static extern int BCryptCreateHash(IntPtr provider, out IntPtr hash, IntPtr state, int size, IntPtr secret, int length, uint flags);
            [DllImport(Library)]
            static extern int BCryptHashData(IntPtr hash, [In] byte[] data, int size, uint flags);
            [DllImport(Library)]
            static extern int BCryptFinishHash(IntPtr hash, [Out] byte[] result, int length, uint flags);
            [DllImport(Library)] static extern int BCryptDestroyHash(IntPtr hash);
            [DllImport(Library)] static extern int BCryptCloseAlgorithmProvider(IntPtr provider, uint flags);

            internal static byte[] Compute(IO.Stream source)
            {
                try
                {
                    if (BCryptOpenAlgorithmProvider(out var provider, "SHA256", IntPtr.Zero, 0) != 0) return null;
                    try
                    {
                        if (BCryptCreateHash(provider, out var hash, IntPtr.Zero, 0, IntPtr.Zero, 0, 0) != 0) return null;
                        try
                        {
                            buffer ??= new byte[65536];
                            int count;
                            while ((count = source.Read(buffer, 0, buffer.Length)) > 0)
                                if (BCryptHashData(hash, buffer, count, 0) != 0) return null;
                            byte[] result = new byte[32];
                            return BCryptFinishHash(hash, result, result.Length, 0) == 0 ? result : null;
                        }
                        finally { BCryptDestroyHash(hash); }
                    }
                    finally { BCryptCloseAlgorithmProvider(provider, 0); }
                }
                catch (DllNotFoundException) { return null; }
                catch (EntryPointNotFoundException) { return null; }
            }
        }
#endif

        internal bool MatchesPath(string file) => string.Equals(path, IO.Path.GetFullPath(file),
            IO.Path.DirectorySeparatorChar == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

        internal void Verify(string file)
        {
            if (!MatchesPath(file) || digest != Digest(path))
                throw new IO.IOException($"文件已在外部修改，请重新打开或另存：{IO.Path.GetFileName(path)}");
        }

        internal static JObject ReadObject(string file)
        {
            using var input = IO.File.OpenText(file);
            using var reader = new JsonTextReader(input);
            return ReadObject(reader);
        }

        internal static JObject ReadObject(JsonReader reader)
        {
            reader.DateParseHandling = DateParseHandling.None;
            var data = JObject.Load(reader, new JsonLoadSettings
            {
                DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error
            });
            if (reader.Read()) throw new JsonException("文件末尾存在多余数据");
            return data;
        }
    }

    // 同目录暂存。磁盘上只发布已经刷盘并登记到恢复日志的文件。
    internal sealed class EditorFileBatch : IDisposable
    {
        [JsonObject(MemberSerialization.OptIn)]
        internal sealed class Entry
        {
            [JsonProperty] public string path, id, before, after;
            internal bool remove, createOnly;
            internal string Temp => path + "." + id + ".saving";
            internal string Backup => Temp + ".bak";

            internal void Prepare()
            {
                CheckPath(path);
                if (IO.Directory.Exists(path) || IO.File.Exists(Backup))
                    throw new IO.IOException("保存目标不可用 " + path);
                before = EditorFileVersion.Digest(path);
                if (createOnly && before != null) throw new IO.IOException("文件已存在 " + path);
                if (remove) return;
                CheckPath(Temp);
                using (var stream = IO.File.Open(Temp, IO.FileMode.Open, IO.FileAccess.Write, IO.FileShare.None))
                    stream.Flush(true);
                after = EditorFileVersion.Digest(Temp) ?? throw new IO.IOException("暂存文件已丢失");
            }

            internal void Publish()
            {
                if (before != null)
                {
                    if (after != null)
                    {
                        try { IO.File.Replace(Temp, path, Backup); return; }
                        catch (NotSupportedException) { }
                    }
                    IO.File.Move(path, Backup);
                }
                if (after != null) IO.File.Move(Temp, path);
            }

            internal static void CheckPath(string file)
            {
                if (IO.File.Exists(file) && (IO.File.GetAttributes(file) & IO.FileAttributes.ReparsePoint) != 0)
                    throw new IO.IOException("不能通过链接修改文件 " + file);
            }
        }

        readonly List<Entry> entries = new List<Entry>();

        public string Stage(string path, bool remove = false, bool first = false, bool createOnly = false)
        {
            path = IO.Path.GetFullPath(path);
            Entry.CheckPath(path);
            var item = new Entry { path = path, id = Guid.NewGuid().ToString("N"), remove = remove, createOnly = createOnly };
            if (first) entries.Insert(0, item);
            else entries.Add(item);
            return item.Temp;
        }

        public bool StageOptional(string path, Func<string, bool> write)
        {
            string temp = Stage(path);
            if (write(temp)) return true;
            IO.File.Delete(temp);
            entries.RemoveAt(entries.Count - 1);
            return false;
        }

        public void Commit(System.Action afterPublish = null) => EditorRecovery.Commit(entries, afterPublish);

        public void Dispose()
        {
            foreach (var item in entries)
            {
                try { IO.File.Delete(item.Temp); }
                catch (Exception e) when (e is IO.IOException || e is UnauthorizedAccessException)
                { Log.Warning("清理暂存文件失败 " + item.Temp + " " + e.Message); }
            }
        }
    }
}
