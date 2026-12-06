using Newtonsoft.Json;
using NUnit.Framework;
using Sango.Core;

namespace Sango.Tests
{
    /// <summary>
    /// 剧本参数是存档与配置共同依赖的数据结构，先锁定其 JSON 往返能力。
    /// </summary>
    public class ScenarioVariablesJsonTests
    {
        [Test]
        public void RoundTrip_PreservesConfiguredValues()
        {
            ScenarioVariables source = new ScenarioVariables();
            source.maxNameLength = 7;
            source.ActionPointLimit = 128;

            string json = JsonConvert.SerializeObject(source);
            ScenarioVariables restored = JsonConvert.DeserializeObject<ScenarioVariables>(json);

            Assert.IsNotNull(restored);
            Assert.AreEqual(7, restored.maxNameLength);
            Assert.AreEqual(128, restored.ActionPointLimit);
        }
    }
}
