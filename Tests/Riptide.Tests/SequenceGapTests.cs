using Riptide.Utils;
using Xunit;

namespace Riptide.Tests
{
    /// <summary>Tests for <see cref="Helper.GetSequenceGap"/>, which every sequencing decision is built on.</summary>
    /// <remarks>Sequence IDs are 16 bit and wrap around, so the gap between two of them has to be interpreted as a
    /// signed distance rather than as a subtraction.</remarks>
    public class SequenceGapTests
    {
        [Theory]
        [InlineData(5, 5, 0)]
        [InlineData(6, 5, 1)]
        [InlineData(5, 6, -1)]
        [InlineData(100, 50, 50)]
        [InlineData(50, 100, -50)]
        public void TheGapBetweenNearbyIds_IsTheirDifference(ushort newer, ushort older, int expected)
        {
            Assert.Equal(expected, Helper.GetSequenceGap(newer, older));
        }

        /// <summary>Sequence IDs wrap from 65535 back to 0, and the gap has to follow them across that seam.</summary>
        [Theory]
        [InlineData(1, 65535, 2)]
        [InlineData(65535, 1, -2)]
        [InlineData(0, 65535, 1)]
        [InlineData(65535, 0, -1)]
        [InlineData(10, 65530, 16)]
        [InlineData(65530, 10, -16)]
        public void TheGapAcrossTheWraparound_StaysSmallAndSigned(ushort newer, ushort older, int expected)
        {
            Assert.Equal(expected, Helper.GetSequenceGap(newer, older));
        }

        /// <summary>Walking a sequence ID all the way around never produces a gap other than 1, which is what keeps
        /// a long lived connection from being treated as if it had jumped backwards.</summary>
        [Fact]
        public void SteppingThroughEveryId_AlwaysReportsAGapOfOne()
        {
            ushort previous = 0;
            for (int i = 0; i < ushort.MaxValue * 2; i++)
            {
                ushort current = (ushort)(previous + 1);
                Assert.Equal(1, Helper.GetSequenceGap(current, previous));
                previous = current;
            }
        }

        [Fact]
        public void CorrectForm_PluralizesOnlyWhenNeeded()
        {
            Assert.Equal("message", Helper.CorrectForm(1, "message"));
            Assert.Equal("messages", Helper.CorrectForm(2, "message"));
            Assert.Equal("messages", Helper.CorrectForm(0, "message"));
        }
    }
}
