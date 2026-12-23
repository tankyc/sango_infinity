using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.UnityLinker;

namespace Sango.UI.Editor
{
    // 组件表通过类型名添加脚本。IL2CPP 必须同时保留事件调用的方法和 JSON 字段。
    public sealed class JsonWindowLinker : IUnityLinkerProcessor
    {
        public int callbackOrder => 0;

        public string GenerateAdditionalLinkXmlFile(BuildReport report, UnityLinkerBuildPipelineData data)
        {
            var types = new HashSet<Type> { typeof(JsonWindowLayout), typeof(JsonWindowLayout.Node) };
            foreach (var guid in AssetDatabase.FindAssets("t:JsonWindowBindings"))
            {
                var table = AssetDatabase.LoadAssetAtPath<JsonWindowBindings>(AssetDatabase.GUIDToAssetPath(guid));
                foreach (var entry in table.entries) types.Add(Type.GetType(entry.type, true));
            }
            var file = new XElement("linker",
                types.OrderBy(t => t.FullName, StringComparer.Ordinal).GroupBy(t => t.Assembly.GetName().Name)
                .Select(group => new XElement("assembly", new XAttribute("fullname", group.Key),
                    group.Select(t => new XElement("type", new XAttribute("fullname", t.FullName.Replace('+', '/')),
                        new XAttribute("preserve", "all"))))));
            string path = System.IO.Path.GetFullPath("Temp/JsonWindowLink.xml");
            file.Save(path);
            return path;
        }
    }
}
