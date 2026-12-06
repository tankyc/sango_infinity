using System.IO;
using System.Text;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using Sango.Core;

namespace Sango.Tests
{
    /// <summary>测试数据生成工具的单元测试。</summary>
    public class ScenarioTestDataTests
    {
        [Test]
        public void CreateTestSave_ClearsPlayers_AndKeepsOtherData()
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sango_test_data");
            System.IO.Directory.CreateDirectory(dir);
            string source = System.IO.Path.Combine(dir, "source.json");
            string dest = System.IO.Path.Combine(dir, "dest.json");

            string json = "{\"Info\":{\"name\":\"原剧本\",\"year\":200,\"month\":3,\"day\":11,"
                + "\"turnCount\":7,\"playerForceList\":[1,2],\"isSave\":false},"
                + "\"Other\":{\"value\":42}}";
            System.IO.File.WriteAllText(source, json, new UTF8Encoding(false));

            ScenarioTestSaveOptions options = new ScenarioTestSaveOptions();
            options.name = "测试存档";
            options.clearPlayers = true;
            options.year = 251;
            options.month = 1;
            options.day = 1;
            options.turnCount = 0;

            string error;
            bool ok = ScenarioTestDataBuilder.CreateTestSave(source, dest, options, out error);
            Assert.IsTrue(ok, error);
            Assert.IsTrue(File.Exists(dest));

            JObject root = JObject.Parse(File.ReadAllText(dest));
            JObject info = root["Info"] as JObject;
            Assert.IsNotNull(info);
            Assert.AreEqual("测试存档", (string)info["name"]);
            Assert.AreEqual(251, (int)info["year"]);
            Assert.AreEqual(1, (int)info["month"]);
            Assert.AreEqual(1, (int)info["day"]);
            Assert.AreEqual(0, (int)info["turnCount"]);
            Assert.AreEqual(0, ((JArray)info["playerForceList"]).Count);
            Assert.AreEqual(true, (bool)info["isSave"]);

            // 其余字段原样保留
            JObject other = root["Other"] as JObject;
            Assert.IsNotNull(other);
            Assert.AreEqual(42, (int)other["value"]);

            File.Delete(source);
            File.Delete(dest);
        }

        [Test]
        public void CreateCooperationPlan_HasExpectedAssertions()
        {
            ScenarioTestPlan plan = ScenarioTestDataBuilder.CreateCooperationPlan(
                "Save/test.json", "Logs/report.json", 20);

            Assert.IsTrue(plan.enabled);
            Assert.AreEqual(20, plan.turns);
            Assert.AreEqual("auto", plan.mode);
            Assert.IsTrue(plan.expectCooperation);
            Assert.AreEqual(1, plan.minMultiTroopPlans);
            Assert.AreEqual(1, plan.minAssaultPlans);
        }
    }
}
