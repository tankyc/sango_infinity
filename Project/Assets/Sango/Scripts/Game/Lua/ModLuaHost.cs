using System;
using System.Text;
using Sango.UI;
using IO = System.IO;

namespace Sango.Core
{
    // 只传给包内的 ModLoader，由它给模组提供纯 Lua 接口。
    public sealed partial class ModLuaHost
    {
        public const int MaxBytes = 1024 * 1024;
        readonly string root;
        public string Id { get; }
        public string Version { get; }
        public string ScenarioName => Scenario.Cur?.Info?.name;
        public int Turn => Scenario.Cur?.Info?.turnCount ?? 0;
        public int Year => Scenario.Cur?.Info?.year ?? 0;
        public int Month => Scenario.Cur?.Info?.month ?? 0;
        public int Day => Scenario.Cur?.Info?.day ?? 0;

        internal ModLuaHost(Mod.Mod mod)
        {
            Id = mod.Id;
            Version = mod.Version;
            root = IO.Path.GetFullPath(mod.ModDir);
        }

        public void Log(string message) => GameLuaApi.Info($"[{Id}] {message}");

        public bool Open(string name) => !string.IsNullOrEmpty(name) &&
            JsonWindowLayout.IsCustomWindow(name) && Window.Instance.OpenModWindow(name);

        public string ReadModule(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length > 240)
                throw new IO.InvalidDataException("无效的 Lua 模块名");
            string[] parts = name.Split('.');
            if (parts.Length > 16) throw new IO.InvalidDataException("Lua 模块层级过深");
            foreach (var part in parts)
                if (!ModAssetPath.IsValidPrivateKey(part))
                    throw new IO.InvalidDataException("模块名只支持英文、数字、下划线、短横线和点");

            string path = IO.Path.Combine(root, "Lua");
            if (!IO.Directory.Exists(path) || !Exists(root)) return null;
            if (!Exists(path)) return null;
            for (int i = 0; i < parts.Length; i++)
            {
                path = IO.Path.Combine(path, parts[i] + (i == parts.Length - 1 ? ".lua" : ""));
                if (!Exists(path)) return null;
            }
            using var stream = IO.File.OpenRead(path);
            if (stream.Length > MaxBytes) throw new IO.InvalidDataException(name + ".lua 超过 1 MiB");
            using var reader = new IO.StreamReader(stream, new UTF8Encoding(false, true), false);
            return reader.ReadToEnd().TrimStart('\uFEFF');
        }

        static bool Exists(string path)
        {
            try
            {
                if ((IO.File.GetAttributes(path) & IO.FileAttributes.ReparsePoint) != 0)
                    throw new IO.IOException("Lua 目录与脚本不允许符号链接");
                return true;
            }
            catch (IO.FileNotFoundException) { return false; }
            catch (IO.DirectoryNotFoundException) { return false; }
        }
    }
}
