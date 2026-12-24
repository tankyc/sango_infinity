using System;
using System.Collections.Generic;
using IO = System.IO;
using Sango.Core;
using Sango.Render;
using UnityEngine;

namespace Sango.Tools
{
    // File names and resource keys are single components on both Android and Windows.
    internal static class MapEditorStorage
    {
        internal static readonly StringComparer FileComparer = IO.Path.DirectorySeparatorChar == '\\'
            ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

        internal static string Folder(string name)
        {
            if (string.IsNullOrEmpty(Path.CustomEditRootPath))
                throw new InvalidOperationException("自建目录尚未初始化");
            return IO.Path.Combine(Path.CustomEditRootPath, name);
        }

        internal static string Name(string value)
        {
            value = value?.Trim();
            if (string.IsNullOrEmpty(value) || value.Length > 120 || value.EndsWith(".") ||
                value.IndexOfAny("\\/:*?\"<>|".ToCharArray()) >= 0 || Array.Exists(value.ToCharArray(), char.IsControl))
                throw new IO.InvalidDataException("名称不能为空，也不能包含路径或特殊字符");
            string first = value.Split('.')[0].TrimEnd().ToUpperInvariant();
            if (first == "CON" || first == "PRN" || first == "AUX" || first == "NUL" ||
                first.Length == 4 && (first.StartsWith("COM") || first.StartsWith("LPT")) && char.IsDigit(first[3]))
                throw new IO.InvalidDataException("请更换名称，当前名称为系统保留字");
            return value;
        }

        internal static string Target(string name)
        {
            name = name.Trim();
            if (name.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4);
            return IO.Path.Combine(Folder("Map"), Name(name) + ".bin");
        }

        internal static bool IsLocalMap(string path)
        {
            return !string.IsNullOrEmpty(path) && FileComparer.Equals(IO.Path.GetDirectoryName(IO.Path.GetFullPath(path)),
                IO.Path.GetFullPath(Folder("Map"))) && path.EndsWith(".bin", StringComparison.OrdinalIgnoreCase);
        }

        internal static bool SamePath(string left, string right) =>
            !string.IsNullOrEmpty(left) && !string.IsNullOrEmpty(right) &&
            FileComparer.Equals(IO.Path.GetFullPath(left), IO.Path.GetFullPath(right));

        internal static bool IsBackupPath(string path) =>
            !string.IsNullOrEmpty(path) && FileComparer.Equals(
                IO.Path.GetFileName(IO.Path.GetDirectoryName(IO.Path.GetFullPath(path))), "AutoSaveMap");

        internal static bool WouldReplaceScenario(string mapPath, string currentScenario)
        {
            string companion = IO.Path.ChangeExtension(mapPath, ".scenario.json");
            return IO.File.Exists(companion) && !SamePath(companion, currentScenario);
        }

        internal static bool CanQuickSave(string path)
        {
            if (string.IsNullOrEmpty(path) || IsBackupPath(path)) return false;
            if (MapEditor.TouchMode) return IsLocalMap(path);
            string file = IO.Path.GetFullPath(path);
            bool Under(string root) => !string.IsNullOrEmpty(root) &&
                file.StartsWith(IO.Path.GetFullPath(root).TrimEnd(IO.Path.DirectorySeparatorChar) +
                    IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            return !Under(Path.ContentRootPath) && !Under(Path.ModRootPath);
        }

        internal static void ValidateSize(int width, int height)
        {
            if (width <= 0 || height <= 0 || width % 4 != 0 || height % 4 != 0)
                throw new IO.InvalidDataException("宽高必须是 4 的正整数倍");
            int edge = SystemInfo.maxTextureSize;
            if (edge <= 0) edge = 16384;
            if (width > edge || height > edge || (width + 1L) * (height + 1L) * 4 > int.MaxValue)
                throw new IO.InvalidDataException("地图超出设备纹理或顶点容量");
        }

        internal static void ValidateNewSize(int width, int height)
        {
            // MapTerrain.CreateCells only emits complete 64 × 64 terrain blocks.
            if (width <= 0 || height <= 0 || width % 64 != 0 || height % 64 != 0)
                throw new IO.InvalidDataException("新地图宽高必须是 64 的正整数倍，才能覆盖完整地形块");
            ValidateSize(width, height);
        }

        // Backups are PNGs exported from RGB canvases, capped at 4096 px by TerrainBrush.
        // Bound both the file buffer and the native decode before allocating either.
        internal static void ValidateBackupImage(string path)
        {
            using var file = IO.File.OpenRead(path);
            using var reader = new IO.BinaryReader(file);
            if (file.Length < 24 || file.Length > 64L * 1024 * 1024 ||
                reader.ReadUInt64() != 0x0A1A0A0D474E5089UL || reader.ReadUInt32() != 0x0D000000 ||
                reader.ReadUInt32() != 0x52444849)
                throw new IO.InvalidDataException("备份底图不是有效的 PNG 文件");
            int ReadDimension() => System.Net.IPAddress.NetworkToHostOrder(reader.ReadInt32());
            int w = ReadDimension(), h = ReadDimension();
            int edge = SystemInfo.maxTextureSize > 0 ? Mathf.Min(4096, SystemInfo.maxTextureSize) : 4096;
            if (w <= 0 || h <= 0 || w > edge || h > edge)
                throw new IO.InvalidDataException("备份底图尺寸超出设备限制");
        }

        // Validate before MapRender.LoadMap clears the active document. No full file copy.
        internal static void ValidateMap(string path)
        {
            if (!IO.File.Exists(path)) throw new IO.FileNotFoundException("找不到地图文件");
            using var file = IO.File.OpenRead(path);
            using var reader = new IO.BinaryReader(file);
            int version = reader.ReadInt32();
            if (version < 0 || version > MapRender.VERSION)
                throw new IO.InvalidDataException($"不支持地图版本 {version}");
            if (version >= 6)
            {
                // A valid key fits in a two-byte 7-bit encoded UTF8 length prefix.
                int length = reader.ReadByte();
                if (length >= 128) length = (length & 127) + (reader.ReadByte() << 7);
                if (length > 480) throw new IO.InvalidDataException("地图标识过长");
                Name(System.Text.Encoding.UTF8.GetString(reader.ReadBytes(length)));
            }
            if (version <= 2) reader.ReadInt32();
            int w = reader.ReadInt32(), h = reader.ReadInt32();
            ValidateSize(w, h);
            long vertices = (w + 1L) * (h + 1L) * 3;
            if (version >= 6)
            {
                int size = reader.ReadInt32();
                if (size <= 0) throw new IO.InvalidDataException("无效地格尺寸");
                size = Math.Max(5, size);
                long count = (long)(w * 5 / size) * (h * 5 / size);
                if (count <= 0) throw new IO.InvalidDataException("无效地格尺寸");
                long cells = count * (version >= 8 ? 7 : version == 7 ? 5 : 1);
                if (file.Length - file.Position < cells + vertices + 9)
                    throw new IO.InvalidDataException("地图文件不完整，缺少顶点或地格数据");
                file.Position += cells;
                // The grid's texture name is a length-prefixed UTF8 string. Skip it without
                // allocating a buffer based on an untrusted length.
                int bytes = reader.ReadByte();
                if (bytes >= 128) bytes = (bytes & 127) + (reader.ReadByte() << 7);
                if (bytes >= 16384 || file.Length - file.Position < bytes + vertices + 8)
                    throw new IO.InvalidDataException("地格贴图名称或长度无效");
                file.Position += bytes;
            }
            if (version > 2 && reader.ReadInt32() <= 0)
                throw new IO.InvalidDataException("无效顶点间距");
            if (file.Length - file.Position < vertices + sizeof(int))
                throw new IO.InvalidDataException("地图文件不完整，缺少顶点或图层数据");
            file.Position += vertices;
            // One byte indexes terrain layers. The final water layer is separate.
            // Each layer needs at least a flag, two floats and twelve string prefixes.
            int layers = reader.ReadInt32();
            if (layers < 1 || layers > 257 || file.Length - file.Position < 21L * layers)
                throw new IO.InvalidDataException("地图图层数量或长度无效");
        }

        static void RejectLink(string path)
        {
            if ((IO.File.GetAttributes(path) & IO.FileAttributes.ReparsePoint) != 0)
                throw new IO.IOException("不能通过链接写入地图");
        }

        internal static void Write(MapRender map, string path, bool doubled = false, Action beforeCommit = null)
        {
            Name(map.WorkContent);
            if (doubled) ValidateSize(checked(map.mapWidth * 2), checked(map.mapHeight * 2));
            string dir = IO.Path.GetDirectoryName(IO.Path.GetFullPath(path));
            IO.Directory.CreateDirectory(dir);
            if (MapEditor.TouchMode)
            {
                RejectLink(Path.CustomEditRootPath);
                RejectLink(dir);
            }
            if (IO.File.Exists(path)) RejectLink(path);
            WriteFamily(map, path, doubled ? 2 : 1, beforeCommit);
        }

        // Stage next to each destination. If a later publish (including the scenario)
        // fails, restore already-published members in reverse order.
        sealed class ExportFile
        {
            readonly string path, backup;
            internal readonly string Temp;
            bool published, previous;

            internal ExportFile(string path)
            {
                this.path = path;
                if (IO.File.Exists(path)) RejectLink(path);
                Temp = path + "." + Guid.NewGuid().ToString("N") + ".saving";
                backup = Temp + ".bak";
            }

            internal void Publish()
            {
                previous = IO.File.Exists(path);
                if (previous)
                {
                    try
                    {
                        IO.File.Replace(Temp, path, backup);
                        published = true;
                        return;
                    }
                    catch (NotSupportedException) { IO.File.Move(path, backup); }
                }
                IO.File.Move(Temp, path);
                published = true;
            }

            internal void Finish(bool committed)
            {
                try
                {
                    if (!committed)
                    {
                        if (published) IO.File.Delete(path);
                        if (previous && IO.File.Exists(backup)) IO.File.Move(backup, path);
                    }
                    else if (previous) IO.File.Delete(backup);
                    IO.File.Delete(Temp);
                }
                catch (IO.IOException e) { Log.Warning("导出文件清理失败，请检查 " + backup + " " + e.Message); }
                catch (UnauthorizedAccessException e) { Log.Warning("导出文件清理失败，请检查 " + backup + " " + e.Message); }
            }
        }

        static void WriteFamily(MapRender map, string path, int scale, Action saveScenario)
        {
            if (scale > 1 && SamePath(map.FileName, path)) throw new IO.IOException("放大导出不能覆盖当前地图");
            var files = new List<ExportFile>(7);
            var seasons = new List<(int season, string target)>(4);
            void StageSeason(int season, string target, RenderTexture canvas)
            {
                var png = new ExportFile(target);
                files.Add(png);
                MapBaseColor.Export(canvas, png.Temp);
                seasons.Add((season, target));
            }
            bool committed = false;
            void Stage(string extension, string source, bool dirty, Func<MapRender, int, string, bool> write)
            {
                string target = IO.Path.ChangeExtension(path, extension);
                if (scale == 1 && !dirty)
                {
                    // Unmodified attachments are byte copies. In particular an invalid or
                    // unsupported attachment must not be replaced by a blank editor view.
                    if (!IO.File.Exists(source) || IO.File.Exists(target)) return;
                    var copy = new ExportFile(target);
                    files.Add(copy);
                    IO.File.Copy(source, copy.Temp);
                    return;
                }
                if (scale > 1 && SamePath(target, source))
                    throw new IO.IOException("放大导出不能覆盖源地图附件");
                var attachment = new ExportFile(target);
                files.Add(attachment);
                if (write(map, scale, attachment.Temp)) return;
                if (dirty || IO.File.Exists(target))
                    throw new IO.IOException("目标包含不匹配的 " + extension + " 附件，请更换文件名");
                files.RemoveAt(files.Count - 1);
            }

            try
            {
                Stage(".sky", San11Sky.Locate(map.FileName), map.mapSkyBox.SkyDirty, San11Sky.WriteScaled);
                Stage(".effects.json", MapEffectConfig.Locate(map.FileName),
                    map.mapModels.effectEdits?.Dirty == true, MapEffectConfig.WriteScaled);
                var terrain = new ExportFile(path);
                // Always clean up the temporary map, even on a texture encoding failure.
                // Register it last so readers see the terrain only after its attachments.
                try { map.SaveScaleMap(terrain.Temp, scale, StageSeason); }
                finally { files.Add(terrain); }
                ValidateMap(terrain.Temp);
                foreach (var file in files) file.Publish();
                saveScenario?.Invoke();
                committed = true;
                if (scale == 1 && string.IsNullOrEmpty(map.mapBaseColor.BackupPath))
                {
                    map.mapSkyBox.MarkSkySaved();
                    map.mapModels.effectEdits?.MarkSaved();
                }
                foreach (var item in seasons) map.mapBaseColor.SeasonSaved(item.season, item.target);
            }
            finally
            {
                for (int i = files.Count - 1; i >= 0; --i) files[i].Finish(committed);
            }
        }

        internal static void CopyCompanions(string source, string target)
        {
            CopyCompanion(source, target, ".sky");
            CopyCompanion(source, target, ".effects.json");
        }

        static void CopyCompanion(string source, string target, string extension)
        {
            string from = IO.Path.ChangeExtension(source, extension);
            string to = IO.Path.ChangeExtension(target, extension);
            if (IO.File.Exists(from) && !IO.File.Exists(to))
                Scenario.WriteFileSafely(to, temp => IO.File.Copy(from, temp));
        }

        internal const string Marker = "_auto_save_";
        static readonly string[] BackupExtensions =
        {
            ".json", ".sky", ".effects.json", ".BaseMap0.png", ".BaseMap1.png", ".BaseMap2.png", ".BaseMap3.png"
        };

        // A backup is a new family of files. Neither a failed write nor retention should
        // delete an older snapshot or a texture that belongs to the live document.
        internal static void WriteBackup(MapRender map, string path, Action<string> saveScenario)
        {
            WriteBackupFiles(map.mapBaseColor, path, () =>
            {
                // Only .bin is listed in the restore dialog. It is the last file to become visible.
                Write(map, path, beforeCommit: () => saveScenario?.Invoke(IO.Path.ChangeExtension(path, ".json")));
            });
        }

        internal static void WriteBackupFiles(MapBaseColor layer, string path, Action write)
        {
            if (IO.File.Exists(path)) throw new IO.IOException("同名地图备份已存在");
            foreach (string extension in BackupExtensions)
                if (IO.File.Exists(IO.Path.ChangeExtension(path, extension)))
                    throw new IO.IOException("同名备份附件已存在");
            string previousPath = layer.BackupPath;
            try
            {
                layer.BackupPath = path;
                write();
            }
            catch
            {
                try { DeleteBackup(path); }
                catch (Exception e) { Log.Warning("清理未完成的备份失败 " + e.Message); }
                throw;
            }
            finally { layer.BackupPath = previousPath; }
        }

        static void DeleteBackup(string path)
        {
            IO.File.Delete(path);
            foreach (string extension in BackupExtensions)
                IO.File.Delete(IO.Path.ChangeExtension(path, extension));
        }

        internal static void TrimBackups(string folder, string stem, int keep)
        {
            // Only prune this map's own timestamped snapshots. Never touch Assets or BaseTex.
            string prefix = stem + Marker;
            var backups = new List<string>();
            foreach (string path in IO.Directory.EnumerateFiles(folder, "*.bin"))
            {
                string name = IO.Path.GetFileNameWithoutExtension(path);
                if (name.StartsWith(prefix, StringComparison.Ordinal) &&
                    DateTime.TryParseExact(name.Substring(prefix.Length), "yyyyMMdd_HHmmss_fff",
                        System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _))
                    backups.Add(path);
            }
            backups.Sort(StringComparer.Ordinal);
            for (int i = 0; i < backups.Count - Math.Max(1, keep); ++i)
                DeleteBackup(backups[i]);
        }
    }
}
