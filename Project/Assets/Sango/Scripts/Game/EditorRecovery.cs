using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using IO = System.IO;
using Entry = Sango.Core.EditorFileBatch.Entry;

namespace Sango.Core
{
    // 每个数据目录独占一把写锁。地图与关联剧本、窗口与标题补丁可以嵌套，
    // 只有最外层把 pending 同目录改名为 committed，整组写入才算完成。
    internal sealed class EditorRecovery : IDisposable
    {
        [ThreadStatic] static EditorRecovery active;
        readonly string pending, committed;
        readonly IO.FileStream writeLock;
        readonly HashSet<string> paths = new HashSet<string>(IO.Path.DirectorySeparatorChar == '\\'
            ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        readonly List<Entry> published = new List<Entry>();
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        // 日志放在本机用户目录，不从模组或导入作品中读取恢复指令。
        internal static string Root
        {
            get
            {
                string profile = Path.SaveRootPath ?? UnityEngine.Application.dataPath;
                string local = Path.PersistentDataPathPath ?? UnityEngine.Application.persistentDataPath;
                using var hash = SHA256.Create();
                string key = BitConverter.ToString(hash.ComputeHash(Utf8.GetBytes(IO.Path.GetFullPath(profile))), 0, 12);
                return IO.Path.Combine(local, "EditorRecovery", key);
            }
        }

        internal EditorRecovery(string root)
        {
            IO.Directory.CreateDirectory(root);
            pending = IO.Path.Combine(root, "pending");
            committed = IO.Path.Combine(root, "committed");
            writeLock = IO.File.Open(IO.Path.Combine(root, "writer.lock"), IO.FileMode.OpenOrCreate,
                IO.FileAccess.ReadWrite, IO.FileShare.None);
        }

        public void Dispose() => writeLock.Dispose();

        static string notice;

        internal static string TakeNotice()
        {
            string result = notice;
            notice = null;
            return result;
        }

        internal static void OnStartup()
        {
            try
            {
                if (!IO.Directory.Exists(Root)) return;
                using var recovery = new EditorRecovery(Root);
                if (!recovery.Recover()) return;
                notice = "上次编辑器保存中断，已恢复到上一次完整保存的版本。请重新检查最近的修改。";
                Log.Info(notice);
            }
            catch (Exception error)
            {
                notice = "上次编辑器保存未能自动恢复。请先保留原文件和备份，检查后重启。\n" + error.Message;
                Log.Warning(notice);
            }
        }

        internal static void Commit(List<Entry> entries, System.Action afterPublish)
        {
            if (active != null)
            {
                active.Publish(entries);
                afterPublish?.Invoke();
                return;
            }
            using var journal = new EditorRecovery(Root);
            if (journal.Recover())
                throw new IO.IOException("已恢复中断的编辑器保存，请重新打开文件后再试");
            active = journal;
            try
            {
                journal.Publish(entries);
                afterPublish?.Invoke();
                journal.Seal();
            }
            catch
            {
                try { journal.Recover(); }
                catch (Exception e) { Log.Warning("恢复未完成，已保留备份 " + e.Message); }
                throw;
            }
            finally { active = null; }
            // 清理失败不能让已提交的数据被误判为保存失败。下次启动会继续清理。
            try { Clean(journal.committed, journal.published); }
            catch (Exception e) { Log.Warning("延后清理编辑器备份 " + e.Message); }
        }

        internal void Prepare(List<Entry> entries)
        {
            foreach (var item in entries)
            {
                if (!paths.Add(item.path)) throw new IO.IOException("本次保存的路径重复 " + item.path);
                item.Prepare();
            }
            IO.Directory.CreateDirectory(pending);
            string temp = IO.Path.Combine(pending, "manifest.part");
            byte[] bytes = Utf8.GetBytes(JsonConvert.SerializeObject(entries));
            using (var stream = IO.File.Open(temp, IO.FileMode.CreateNew, IO.FileAccess.Write, IO.FileShare.None))
            {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);
            }
            string receipt = published.Count.ToString("D8") + "-" + EditorFileVersion.Digest(temp) + ".txn";
            IO.File.Move(temp, IO.Path.Combine(pending, receipt));
            published.AddRange(entries);
        }

        internal void Publish(List<Entry> entries)
        {
            if (entries.Count == 0) return;
            Prepare(entries);
            foreach (var item in entries) item.Publish();
        }

        internal void Seal()
        {
            if (published.Count > 0) IO.Directory.Move(pending, committed);
        }

        static List<Entry> Read(string dir)
        {
            var items = new List<Entry>();
            string[] files = IO.Directory.GetFiles(dir, "*.txn");
            Array.Sort(files, StringComparer.Ordinal);
            foreach (string file in files)
            {
                string name = IO.Path.GetFileNameWithoutExtension(file);
                if (name.Length != 73 || name.Substring(9) != EditorFileVersion.Digest(file))
                    throw new IO.InvalidDataException("恢复日志校验失败 " + file);
                var entries = JsonConvert.DeserializeObject<List<Entry>>(IO.File.ReadAllText(file, Utf8));
                if (entries == null || entries.Count == 0) throw new IO.InvalidDataException("空恢复记录 " + file);
                foreach (var item in entries)
                {
                    if (item == null || !Guid.TryParseExact(item.id, "N", out _) ||
                        IO.Path.GetFullPath(item.path) != item.path ||
                        item.before != null && item.before.Length != 64 || item.after != null && item.after.Length != 64)
                        throw new IO.InvalidDataException("恢复记录无效 " + file);
                    Entry.CheckPath(item.path);
                    Entry.CheckPath(item.Backup);
                    Entry.CheckPath(item.Temp);
                    items.Add(item);
                }
            }
            return items;
        }

        // 先检查整组，再逆序恢复。恢复途中再次退出时，已经恢复到旧版本的文件会被跳过。
        internal bool Recover()
        {
            bool sealedGroup = IO.Directory.Exists(committed);
            if (sealedGroup && IO.Directory.Exists(pending))
                throw new IO.InvalidDataException("发现多组未清理的编辑器记录 " + pending);
            if (!sealedGroup && !IO.Directory.Exists(pending)) return false;
            string dir = sealedGroup ? committed : pending;
            var items = Read(dir);
            var restore = new List<Entry>();
            bool complete = sealedGroup;
            foreach (var item in items)
            {
                if (IO.Directory.Exists(item.path)) throw new IO.IOException("目标已变为目录 " + item.path);
                string actual = EditorFileVersion.Digest(item.path);
                if (actual != item.after) complete = false;
                if (actual == item.before) continue;
                if (actual != null && actual != item.after)
                    throw new IO.IOException("文件另有修改，未覆盖 " + item.path);
                restore.Add(item);
            }
            if (!complete)
            {
                foreach (var item in restore)
                    if (item.before != null && EditorFileVersion.Digest(item.Backup) != item.before)
                        throw new IO.IOException("原文件备份缺失或损坏 " + item.Backup);
                for (int i = restore.Count - 1; i >= 0; --i)
                {
                    var item = restore[i];
                    if (item.before == null) IO.File.Delete(item.path);
                    else if (!IO.File.Exists(item.path)) IO.File.Move(item.Backup, item.path);
                    else
                    {
                        try { IO.File.Replace(item.Backup, item.path, null); }
                        catch (NotSupportedException)
                        {
                            IO.File.Delete(item.path);
                            IO.File.Move(item.Backup, item.path);
                        }
                    }
                }
            }
            Clean(dir, items);
            return !complete && restore.Count > 0;
        }

        static void Clean(string dir, List<Entry> items)
        {
            if (!IO.Directory.Exists(dir)) return;
            foreach (var item in items)
            {
                IO.File.Delete(item.Backup);
                IO.File.Delete(item.Temp);
            }
            foreach (string file in IO.Directory.GetFiles(dir, "*.txn")) IO.File.Delete(file);
            IO.File.Delete(IO.Path.Combine(dir, "manifest.part"));
            IO.Directory.Delete(dir);
        }
    }
}
