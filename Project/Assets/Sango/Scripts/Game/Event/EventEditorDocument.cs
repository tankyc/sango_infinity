using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using IO = System.IO;

namespace Sango.Core.Event
{
    /// <summary>编辑原始行的副本，保留模组扩展字段、备注和同文件中的其他事件。</summary>
    public sealed class EventEditorDocument
    {
        public readonly int Id;
        public readonly JObject Data;
        public readonly string Source;
        public bool Custom => Source == "自建";
        public bool Override => Source == "内置";

        readonly string originalFile;
        readonly string originalText;
        // 只保留裁切后的 PNG。用唯一的相对文件名，副本换图不会影响原事件或命中旧贴图缓存。
        readonly Dictionary<string, byte[]> pictures = new Dictionary<string, byte[]>();

        EventEditorDocument(JObject data, string source, string file = null, string text = null)
        {
            Data = data;
            Id = data.Value<int>("Id");
            Source = source;
            originalFile = file;
            originalText = text;
        }

        public static int NextId(EventDatabase database)
        {
            int id = 10000;
            while (database.Get(id) != null) id++;
            return id;
        }

        public static EventEditorDocument New(int id)
        {
            return new EventEditorDocument(new JObject
            {
                ["Id"] = id, ["Name"] = "", ["Category"] = "Common", ["Enabled"] = true,
                ["Trigger"] = new JObject { ["Kind"] = "TurnStart", ["Scope"] = "AnyForce", ["Once"] = true, ["Chance"] = 100 },
                ["Slots"] = new JArray(new JObject { ["Key"] = "ActionForce", ["Label"] = "玩家势力", ["Type"] = "Force", ["Source"] = "PlayerForce" }),
                ["Stages"] = new JArray(new JObject { ["Op"] = "End" })
            }, "新建");
        }

        public EventEditorDocument Copy(int id)
        {
            var data = (JObject)Data.DeepClone();
            data["Id"] = id;
            data["Name"] = data.Value<string>("Name") + "（副本）";
            // 副本默认跟随玩家的常规剧情开关。
            data["AlwaysEnabled"] = false;
            var copy = new EventEditorDocument(data, "副本");
            foreach (var pair in pictures) copy.pictures.Add(pair.Key, pair.Value);
            return copy;
        }

        internal void AttachPicture(JObject parameters, byte[] png)
        {
            if (png == null || png.Length == 0) throw new IO.IOException("图片编码失败");
            if (parameters.Root != Data) throw new InvalidOperationException("当前指令已失效");
            string name = $"event_{Id}_{Guid.NewGuid():N}.png";
            pictures.Add(name, png);
            parameters["Image"] = name;
            PrunePictures();
        }

        internal bool TryGetPicture(string name, out byte[] png) => pictures.TryGetValue(name, out png);

        void PrunePictures()
        {
            if (pictures.Count == 0) return;
            var referenced = new HashSet<string>(Data.Descendants().OfType<JProperty>()
                .Where(p => p.Name == "Image" && p.Value.Type == JTokenType.String).Select(p => (string)p.Value));
            foreach (string name in pictures.Keys.Where(k => !referenced.Contains(k)).ToArray()) pictures.Remove(name);
        }

        void WritePictures(string root, List<string> created)
        {
            PrunePictures();
            if (pictures.Count == 0) return;
            string dir = IO.Path.Combine(root, "Assets", "EventPicture");
            IO.Directory.CreateDirectory(dir);
            foreach (var pair in pictures)
            {
                string path = IO.Path.Combine(dir, pair.Key);
                using var output = new IO.FileStream(path, IO.FileMode.CreateNew, IO.FileAccess.Write);
                created.Add(path);
                output.Write(pair.Value, 0, pair.Value.Length);
            }
        }

        static JArray Rows(string text)
        {
            using var reader = new JsonTextReader(new IO.StringReader(text)) { DateParseHandling = DateParseHandling.None };
            var rows = JArray.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
            if (reader.Read()) throw new JsonException("事件数组后存在额外内容");
            return rows;
        }

        static JObject Find(JArray rows, int id)
        {
            var matches = rows.OfType<JObject>().Where(x => x.Value<int>("Id") == id).ToList();
            if (matches.Count != 1) throw new IO.InvalidDataException($"事件 {id} 不存在或编号重复，请检查源文件");
            return matches[0];
        }

        public static EventEditorDocument Open(EventDefinition source)
        {
            string text = IO.File.ReadAllText(source.SourceFile);
            var row = Find(Rows(text), source.Id);
            return new EventEditorDocument((JObject)row.DeepClone(), source.SourceTag, source.SourceFile, text);
        }

        public void Save(string customRoot, EventDatabase database)
        {
            if (Source == "Mod") throw new InvalidOperationException("请先复制模组事件");
            if (Data.Value<int>("Id") != Id) throw new InvalidOperationException("不能修改事件编号");
            EventEditorValidator.Validate(Data, database);
            Write(customRoot, database, false);
        }

        public void Delete(string customRoot, EventDatabase database)
        {
            if (!Custom) throw new InvalidOperationException("只能删除自建事件");
            Write(customRoot, database, true);
        }

        void Write(string root, EventDatabase database, bool delete)
        {
            if (string.IsNullOrWhiteSpace(root)) throw new IO.IOException("自建目录尚未就绪");
            var active = database.Get(Id);
            if (active?.SourceFile != originalFile || (active != null && active.SourceTag != Source))
                throw new IO.IOException("事件来源已变化或编号已占用，请重新打开事件库");

            string dir = IO.Path.GetFullPath(IO.Path.Combine(root, EventDatabase.EventFolder));
            string file = Custom ? IO.Path.GetFullPath(originalFile) : IO.Path.Combine(dir, $"event_{Id}.json");
            if (!file.StartsWith(dir + IO.Path.DirectorySeparatorChar, StringComparison.Ordinal))
                throw new IO.IOException("目标文件不在自建事件目录中");

            var rows = Custom ? Rows(originalText) : new JArray();
            if (Custom)
            {
                var row = Find(rows, Id);
                if (delete) row.Remove();
                else row.Replace(Data.DeepClone());
            }
            else rows.Add(Data.DeepClone());

            IO.Directory.CreateDirectory(dir);
            string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            var created = new List<string>();
            try
            {
                if (rows.Count > 0)
                {
                    string json = rows.ToString(Formatting.Indented);
                    // 按游戏加载器的格式整文件复读，失败时绝不覆盖旧文件。
                    JsonConvert.DeserializeObject<EventDefinition[]>(json);
                    IO.File.WriteAllText(temp, json, new System.Text.UTF8Encoding(false));
                }
                // 最后才发布 JSON。写入失败时只回滚本次新建的图片，保留草稿供重试。
                if (!delete) WritePictures(root, created);
                if (Custom && IO.File.ReadAllText(file) != originalText)
                    throw new IO.IOException("源文件已在外部修改，请重新打开事件");
                if (!Custom) IO.File.Move(temp, file);
                else if (rows.Count == 0) IO.File.Delete(file);
                else IO.File.Replace(temp, file, null);
                pictures.Clear();
            }
            catch
            {
                foreach (string path in created) IO.File.Delete(path);
                throw;
            }
            finally
            {
                if (IO.File.Exists(temp)) IO.File.Delete(temp);
            }
        }
    }
}
