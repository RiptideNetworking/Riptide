using Riptide.Utils;
using System;
using System.Collections.Generic;
using Xunit;

namespace Riptide.Tests
{
    /// <summary>Tests for <see cref="Bitfield"/>, which backs duplicate filtering and ack tracking.</summary>
    public class BitfieldTests
    {
        /// <summary>How many bits fit in one of the bitfield's segments.</summary>
        private const int SegmentSize = 32;
        /// <summary>The most segments a dynamic bitfield is allowed to grow to.</summary>
        private const int MaxSegments = 32;

        /// <summary>Reads the number of segments a bitfield has allocated.</summary>
        /// <param name="bitfield">The bitfield to inspect.</param>
        /// <returns>The number of allocated segments.</returns>
        private static int SegmentCountOf(Bitfield bitfield)
        {
            return Infrastructure.TestHelper.GetField<List<uint>>(bitfield, "segments").Count;
        }

        /// <summary>Bits which the bitfield has no knowledge of read as set, so that anything older than what is
        /// still tracked is filtered out as a duplicate rather than handled twice.</summary>
        [Fact]
        public void BitsBeyondWhatIsTracked_ReadAsSet()
        {
            Bitfield bitfield = new Bitfield();

            Assert.True(bitfield.IsSet(1));

            bitfield.ShiftBy(4);
            Assert.False(bitfield.IsSet(4)); // Now tracked, and never set
            Assert.True(bitfield.IsSet(5)); // Still past the end of what is tracked
        }

        [Fact]
        public void SetBits_ReadBackAsSet()
        {
            Bitfield bitfield = new Bitfield();
            bitfield.ShiftBy(10);

            bitfield.Set(3);
            bitfield.Set(7);

            Assert.True(bitfield.IsSet(3));
            Assert.True(bitfield.IsSet(7));
            Assert.False(bitfield.IsSet(1));
            Assert.False(bitfield.IsSet(10));
        }

        [Fact]
        public void SettingOrCheckingBitZero_Throws()
        {
            Bitfield bitfield = new Bitfield();
            bitfield.ShiftBy(4);

            Assert.Throws<ArgumentOutOfRangeException>(() => bitfield.Set(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => bitfield.IsSet(0));
        }

        [Fact]
        public void ShiftingMovesBitsAcrossSegmentBoundaries()
        {
            Bitfield bitfield = new Bitfield();
            bitfield.ShiftBy(1);
            bitfield.Set(1);

            // Push the set bit well past the first segment
            bitfield.ShiftBy(40);

            Assert.True(bitfield.IsSet(41));
            Assert.False(bitfield.IsSet(40));
        }

        [Fact]
        public void First8AndFirst16_ExposeTheNewestBits()
        {
            Bitfield bitfield = new Bitfield();
            bitfield.ShiftBy(16);
            for (int bit = 1; bit <= 8; bit++)
                bitfield.Set(bit);

            Assert.Equal(0xFF, bitfield.First8);
            Assert.Equal(0x00FF, bitfield.First16);
        }

        [Fact]
        public void Combine_OrsTheGivenBitsIn()
        {
            Bitfield bitfield = new Bitfield();
            bitfield.ShiftBy(16);
            bitfield.Set(1);

            bitfield.Combine(0b0100);

            Assert.True(bitfield.IsSet(1));
            Assert.True(bitfield.IsSet(3));
        }

        /// <summary>A dynamic bitfield grows to hold what it is given, but only up to a hard cap. Without the cap a
        /// peer which stops acking would make it grow until it exhausted memory.</summary>
        [Fact]
        public void ADynamicBitfield_StopsGrowingAtItsMaximumSize()
        {
            Bitfield bitfield = new Bitfield();

            bool discardedBits = bitfield.ShiftBy(SegmentSize * MaxSegments * 4);

            Assert.True(discardedBits); // Bits which were never received got pushed out
            Assert.Equal(MaxSegments, SegmentCountOf(bitfield));
        }

        [Fact]
        public void RepeatedOversizedShifts_DoNotKeepAllocating()
        {
            Bitfield bitfield = new Bitfield();

            for (int i = 0; i < 50; i++)
                bitfield.ShiftBy(5000);

            Assert.Equal(MaxSegments, SegmentCountOf(bitfield));
        }

        [Fact]
        public void ShiftingWithinCapacity_DiscardsNothing()
        {
            Bitfield bitfield = new Bitfield();

            Assert.False(bitfield.ShiftBy(10));
            Assert.False(bitfield.ShiftBy(10));
        }

        /// <summary>Trimming stops at the oldest unset bit, so a run of acknowledged messages frees up room while
        /// anything still unacknowledged keeps its place.</summary>
        [Fact]
        public void ShiftingTrimsAcknowledgedBitsToMakeRoom()
        {
            Bitfield bitfield = new Bitfield();
            bitfield.ShiftBy(SegmentSize);

            // Every tracked bit is set, so all of them can be trimmed away
            for (int bit = 1; bit <= SegmentSize; bit++)
                bitfield.Set(bit);

            Assert.False(bitfield.ShiftBy(SegmentSize));
            Assert.Equal(1, SegmentCountOf(bitfield));
        }

        /// <summary>A fixed capacity bitfield never grows, which is what lets the reliable sequencer notice that a
        /// message is about to fall out of the tracking window and resend it.</summary>
        [Fact]
        public void AFixedCapacityBitfield_NeverGrows()
        {
            Bitfield bitfield = new Bitfield(false);

            bitfield.ShiftBy(SegmentSize * 10);

            Assert.Equal(1, SegmentCountOf(bitfield));
        }

        [Fact]
        public void HasCapacityFor_ReportsHowManyBitsWouldBePushedOut()
        {
            Bitfield bitfield = new Bitfield();
            bitfield.ShiftBy(SegmentSize - 2);

            Assert.True(bitfield.HasCapacityFor(1, out int _));

            // Filling the last of the capacity already counts as having none left, hence an overflow of 0
            Assert.False(bitfield.HasCapacityFor(2, out int exactlyFull));
            Assert.Equal(0, exactlyFull);

            Assert.False(bitfield.HasCapacityFor(6, out int overflow));
            Assert.Equal(4, overflow);
        }

        [Fact]
        public void CheckAndTrimLast_ReportsTheOldestBitAndDropsIt()
        {
            Bitfield bitfield = new Bitfield(false);
            bitfield.ShiftBy(4);
            bitfield.Set(4); // The oldest of the tracked bits

            Assert.True(bitfield.CheckAndTrimLast(out int checkedPosition));
            Assert.Equal(4, checkedPosition);

            // The next oldest bit was never set
            Assert.False(bitfield.CheckAndTrimLast(out checkedPosition));
            Assert.Equal(3, checkedPosition);
        }
    }
}
