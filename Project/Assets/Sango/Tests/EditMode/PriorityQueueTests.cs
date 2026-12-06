using NUnit.Framework;
using Sango.Tools;

namespace Sango.Tests
{
    /// <summary>
    /// PriorityQueue 是 AI 目标选择、战场评分等逻辑的公共底座，
    /// 这里锁定它的排序语义，避免后续性能重构改变行为。
    /// </summary>
    public class PriorityQueueTests
    {
        [Test]
        public void Higher_ReturnsHighestPriorityFirst()
        {
            PriorityQueue<string> queue = new PriorityQueue<string>();
            queue.Push("low", 10);
            queue.Push("high", 30);
            queue.Push("mid", 20);

            Assert.AreEqual(3, queue.Count);
            Assert.AreEqual(60, queue.GetTotalPriority());

            Assert.AreEqual("high", queue.Higher());
            Assert.AreEqual("mid", queue.Higher());
            Assert.AreEqual("low", queue.Higher());
            Assert.IsNull(queue.Higher());
        }

        [Test]
        public void Lower_ReturnsLowestPriorityFirst()
        {
            PriorityQueue<string> queue = new PriorityQueue<string>();
            queue.Push("high", 30);
            queue.Push("low", 10);
            queue.Push("mid", 20);

            Assert.AreEqual("low", queue.Lower());
            Assert.AreEqual("mid", queue.Lower());
            Assert.AreEqual("high", queue.Lower());
            Assert.IsNull(queue.Lower());
        }

        [Test]
        public void AllHigher_ReturnsAllNodesWithMaxPriority()
        {
            PriorityQueue<string> queue = new PriorityQueue<string>();
            queue.Push("a", 10);
            queue.Push("b", 10);
            queue.Push("c", 5);

            var result = new System.Collections.Generic.List<string>();
            queue.AllHigher(result);

            Assert.AreEqual(2, result.Count);
            CollectionAssert.Contains(result, "a");
            CollectionAssert.Contains(result, "b");
        }

        [Test]
        public void Clear_ResetsCountAndTotalPriority()
        {
            PriorityQueue<string> queue = new PriorityQueue<string>();
            queue.Push("a", 10);
            queue.Push("b", 20);

            queue.Clear();

            Assert.AreEqual(0, queue.Count);
            Assert.AreEqual(0, queue.GetTotalPriority());
        }
    }
}
