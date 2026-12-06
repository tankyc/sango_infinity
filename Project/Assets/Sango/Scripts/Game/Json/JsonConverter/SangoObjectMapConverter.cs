using Newtonsoft.Json;
using System;

namespace Sango.Core
{
    public class SangoObjectMapConverter<T> : JsonConverter<SangoObjectMap<T>> where T : SangoObject, new()
    {
        public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
        {
            writer.WriteStartObject();
            SangoObjectMap<T> dest = value as SangoObjectMap<T>;
            dest.ForEach(x =>
            {
                writer.WritePropertyName(x.Id.ToString());
                serializer.Serialize(writer, x);
            });
            writer.WriteEndObject();
        }
        public override object ReadJson(JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
        {
            if(existingValue == null)
                existingValue = Create(objectType);
            SangoObjectMap<T> dest = existingValue as SangoObjectMap<T>;
            string lastPropertyName = null;
            while (reader.Read())
            {
                if (reader.TokenType == JsonToken.PropertyName)
                {
                    lastPropertyName = reader.Value.ToString();
                }
                else if (reader.TokenType == JsonToken.StartObject)
                {
                    if (!string.IsNullOrEmpty(lastPropertyName))
                    {
                        // 模组配置里可能混入注释 / 元数据节点（键不是数字）。
                        // 旧实现直接 int.Parse 会抛 FormatException 并中断整个模组加载
                        //（实战崩栈：SkillConfigManager.LoadModSkillConfigs）。
                        // 这类节点不是有效条目，跳过即可。
                        if (!int.TryParse(lastPropertyName, out int Id))
                        {
                            Sango.Log.Warning($"忽略非数字键的配置节点: {lastPropertyName}");
                            reader.Skip();
                            continue;
                        }
                        T exsist = dest.Get(Id);
                        if (exsist != null)
                        {
                            serializer.Populate(reader, exsist);
                            continue;
                        }
                    }
                    T v = serializer.Deserialize<T>(reader);
                    dest.Add(v);
                }
                else if (reader.TokenType == JsonToken.EndObject)
                {
                    return dest;
                }
            }
            return dest;
        }
    }
}
