using NUnit.Framework;
using Sango.Core;

namespace Sango.Tests.EditMode
{
    public class DiplomacyAgreementTests
    {
        static Alliance AddAgreement(Force a, Force b, AllianceType type, int turns)
        {
            var agreement = new Alliance { allianceType = type, leftCount = turns };
            agreement.ForceList.Add(a);
            agreement.ForceList.Add(b);
            a.AllianceList.Add(agreement);
            b.AllianceList.Add(agreement);
            return agreement;
        }

        [TestCase(AllianceType.Alliance)]
        [TestCase(AllianceType.Truce)]
        public void OneSidedLookupRequiresBothParticipants(AllianceType type)
        {
            var a = new Force { Id = 1 };
            var b = new Force { Id = 2 };
            var c = new Force { Id = 3 };
            AddAgreement(b, c, type, 9);

            Assert.IsNull(a.GetBestAgreement(b));
            Assert.AreEqual("—", ForceSortFunction.GetSortByAgreement(a).GetValueStr(b));
            Assert.AreEqual("—", ForceSortFunction.GetSortByAgreementLeftCount(a).GetValueStr(b));

            var ab = AddAgreement(a, b, type, 3);
            a.AllianceList.Remove(ab);
            Assert.AreSame(ab, a.GetAgreement(b, type));
            Assert.AreSame(ab, b.GetAgreement(a, type));
            Assert.AreEqual("3", ForceSortFunction.GetSortByAgreementLeftCount(a).GetValueStr(b));
        }

        [Test]
        public void ThirdPartyAllianceDoesNotHideExpiringTruce()
        {
            var a = new Force { Id = 1 };
            var b = new Force { Id = 2 };
            var c = new Force { Id = 3 };
            AddAgreement(b, c, AllianceType.Alliance, int.MaxValue);
            var truce = AddAgreement(a, b, AllianceType.Truce, 1);
            var column = ForceSortFunction.GetSortByAgreement(a);
            Assert.AreEqual("停战", column.GetValueStr(b));
            truce.OnTurnStart(new Scenario());
            Assert.AreEqual("—", column.GetValueStr(b));
            Assert.IsFalse(b.IsTruce(a));
            Assert.IsTrue(b.IsAlliance(c));
        }

        [Test]
        public void InitialAllianceKeepsItsTermUntilBroken()
        {
            var a = new Force { Id = 1 };
            var b = new Force { Id = 2 };
            var ab = AddAgreement(a, b, AllianceType.Alliance, int.MaxValue);
            var scenario = new Scenario();
            ab.OnTurnStart(scenario);
            Assert.AreEqual("同盟", ForceSortFunction.GetSortByAgreement(a).GetValueStr(b));
            Assert.AreEqual("无期限", ForceSortFunction.GetSortByAgreementLeftCount(b).GetValueStr(a));
            ab.leftCount = 0;
            ab.OnTurnStart(scenario);
            Assert.IsFalse(a.IsAlliance(b));
            Assert.IsNull(b.GetBestAgreement(a));
        }
    }
}
