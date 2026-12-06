using NUnit.Framework;

namespace Sango.Tests
{
    /// <summary>
    /// 六边形坐标是地图与寻路的基础数学，纯函数，适合作为回归测试的最底层。
    /// </summary>
    public class HexCoordinatesTests
    {
        [Test]
        public void Constructor_ComputesYAsNegativeSum()
        {
            HexCoordinates coord = new HexCoordinates(3, 4);

            Assert.AreEqual(3, coord.X);
            Assert.AreEqual(4, coord.Z);
            Assert.AreEqual(-7, coord.Y);
        }

        [Test]
        public void FromOffsetCoordinates_PreservesXAndZ()
        {
            HexCoordinates coord = HexCoordinates.FromOffsetCoordinates(-2, 5);

            Assert.AreEqual(-2, coord.X);
            Assert.AreEqual(5, coord.Z);
            Assert.AreEqual(-3, coord.Y);
        }
    }
}
