using NUnit.Framework;
using Sango.Core;

namespace Sango.Tests
{
    /// <summary>
    /// 配置表解析是所有剧本数据的入口，先锁定数字/布尔的解析口径。
    /// 注意：失败分支会走 Log.Error，会被 Unity Test Runner 视为错误日志，故此处只测合法输入。
    /// </summary>
    public class DataLoaderTests
    {
        [Test]
        public void TryParse_Int()
        {
            Assert.AreEqual(42, DataLoader.TryParse<int>("42"));
            Assert.AreEqual(-7, DataLoader.TryParse<int>("-7"));
        }

        [Test]
        public void TryParse_Float_UsesInvariantCulture()
        {
            Assert.AreEqual(1.5f, DataLoader.TryParse<float>("1.5"), 0.0001f);
        }

        [Test]
        public void TryParse_Bool()
        {
            Assert.IsTrue(DataLoader.TryParse<bool>("true"));
            Assert.IsFalse(DataLoader.TryParse<bool>("false"));
        }
    }
}
