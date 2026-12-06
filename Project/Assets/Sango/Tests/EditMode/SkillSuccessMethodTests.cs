using NUnit.Framework;
using Sango.Core;

namespace Sango.Tests
{
    /// <summary>
    /// 战法成功率公式的公共部分曾出现过"双方智力为 0 时除零"的问题，
    /// 这里固定住该分支的行为，防止后续公式重构再次引入除零。
    /// </summary>
    public class SkillSuccessMethodTests
    {
        private sealed class Probe : SkillSuccessMethod
        {
            public override int Calculate(SkillInstance skillInstance, Troop troop, Cell spellCell)
            {
                return 0;
            }

            public static int Ratio(int a, int b)
            {
                return CalcIntelligenceRatioPart(a, b);
            }
        }

        [Test]
        public void IntelligenceRatio_ZeroDenominator_ReturnsZero()
        {
            Assert.AreEqual(0, Probe.Ratio(0, 0));
        }

        [Test]
        public void IntelligenceRatio_NegativeInput_IsClampedToZero()
        {
            Assert.AreEqual(0, Probe.Ratio(-10, -20));
            Assert.AreEqual(Probe.Ratio(0, 10), Probe.Ratio(-10, 10));
        }

        [Test]
        public void IntelligenceRatio_EqualIntelligence_MatchesKnownValue()
        {
            Assert.AreEqual(500, Probe.Ratio(100, 100));
        }

        [Test]
        public void Factory_RegisterAndCreate()
        {
            const string key = "__unit_test_probe__";
            SkillSuccessMethod.Register(key, () => new Probe());

            Assert.IsInstanceOf<Probe>(SkillSuccessMethod.Create(key));
            Assert.IsNull(SkillSuccessMethod.Create(""));
            Assert.IsNull(SkillSuccessMethod.Create("__no_such_method__"));
        }
    }
}
