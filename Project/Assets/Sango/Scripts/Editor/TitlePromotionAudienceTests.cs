using NUnit.Framework;
using Sango.Render;
using Ceremony = Sango.Render.TitlePromotionEvent.Ceremony;

namespace Sango.Tests.EditMode
{
    public sealed class TitlePromotionAudienceTests
    {
        [TestCase(1, true, false, false, "Decree")]
        [TestCase(6, true, true, false, "Decree")]
        [TestCase(6, false, false, false, "SelfAppointment")]
        [TestCase(7, true, true, false, "Court")]
        [TestCase(8, true, false, false, "Decree")]
        [TestCase(8, false, false, false, "Acclamation")]
        [TestCase(9, true, true, true, "Abdication")]
        [TestCase(9, true, true, false, "Usurpation")]
        [TestCase(9, false, false, false, "Accession")]
        public void RanksAndEmperorSelectTheCorrectCeremony(int rank, bool emperor, bool protects, bool willing, string kind)
        {
            Ceremony ceremony = TitlePromotionEvent.SelectCeremony(rank, emperor, protects, willing);
            Assert.AreEqual(kind, ceremony.ToString());
        }
    }
}
