using Riptide.Utils;
using System;
using Xunit;

namespace Riptide.Tests
{
    /// <summary>Tests for <see cref="Converter"/>, the bit packing every message is built out of.</summary>
    public class ConverterTests
    {
        /// <summary>Masks a value down to the given number of bits.</summary>
        /// <param name="value">The value to mask.</param>
        /// <param name="bits">How many bits to keep.</param>
        /// <returns>The masked value.</returns>
        private static ulong Mask(ulong value, int bits) => bits == 64 ? value : value & ((1ul << bits) - 1);

        /// <summary>Values have to survive a write and read back at any bit offset, including offsets which put them
        /// across a byte or segment boundary.</summary>
        [Fact]
        public void BitsRoundTripAtEveryOffsetAndWidth()
        {
            const ulong pattern = 0xF0E1D2C3B4A59687;

            for (int amount = 1; amount <= 64; amount++)
            {
                for (int startBit = 0; startBit <= 70; startBit++)
                {
                    byte[] bytes = new byte[32];
                    ulong expected = Mask(pattern, amount);

                    Converter.SetBits(expected, amount, bytes, startBit);
                    Converter.GetBits(amount, bytes, startBit, out ulong actual);

                    Assert.Equal(expected, actual);
                }
            }
        }

        /// <summary>A message stores its data in a ulong array while transports hand over a byte array, and the
        /// header is read straight out of the latter. Both views of the same bits must agree.</summary>
        [Fact]
        public void TheByteAndUlongViewsOfTheSameBitsAgree()
        {
            const ulong pattern = 0x123456789ABCDEF0;

            for (int amount = 1; amount <= 64; amount++)
            {
                for (int startBit = 0; startBit <= 70; startBit++)
                {
                    byte[] bytes = new byte[32];
                    ulong[] segments = new ulong[4];
                    ulong value = Mask(pattern, amount);

                    Converter.SetBits(value, amount, bytes, startBit);
                    Converter.SetBits(value, amount, segments, startBit);

                    byte[] segmentsAsBytes = new byte[32];
                    Buffer.BlockCopy(segments, 0, segmentsAsBytes, 0, segmentsAsBytes.Length);
                    Assert.Equal(bytes, segmentsAsBytes);

                    Converter.GetBits(amount, bytes, startBit, out ulong fromBytes);
                    Converter.GetBits(amount, segments, startBit, out ulong fromSegments);
                    Assert.Equal(value, fromBytes);
                    Assert.Equal(value, fromSegments);
                }
            }
        }

        /// <summary>Notify headers are read out of the raw receive buffer at fixed bit offsets, so the typed helpers
        /// used there have to agree with each other about where those bits live.</summary>
        [Fact]
        public void HeaderSizedReadsMatchWhatWasWritten()
        {
            byte[] bytes = new byte[16];

            Converter.UShortToBits(0xBEEF, bytes, 4);
            Converter.ByteToBits(0x5A, bytes, 20);

            Assert.Equal(0xBEEF, Converter.UShortFromBits(bytes, 4));
            Assert.Equal(0x5A, Converter.ByteFromBits(bytes, 20));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(-1)]
        [InlineData(1234567)]
        [InlineData(-1234567)]
        [InlineData(1073741823)] // The largest value whose encoded form leaves the high bit clear
        [InlineData(-1073741824)] // The smallest value whose encoded form leaves the high bit clear
        public void ZigZagRoundTripsSignedInts(int value)
        {
            Assert.Equal(value, Converter.ZigZagDecode(Converter.ZigZagEncode(value)));
        }

        [Theory]
        [InlineData(0L)]
        [InlineData(1L)]
        [InlineData(-1L)]
        [InlineData(4611686018427387903L)] // The largest value whose encoded form leaves the high bit clear
        [InlineData(-4611686018427387904L)] // The smallest value whose encoded form leaves the high bit clear
        [InlineData(4611686018427387904L)]
        [InlineData(long.MaxValue)]
        [InlineData(long.MinValue)]
        public void ZigZagRoundTripsSignedLongs(long value)
        {
            Assert.Equal(value, Converter.ZigZagDecode(Converter.ZigZagEncode(value)));
        }

        /// <summary>Values whose encoded form uses the high bit only decode correctly if the decoder shifts a zero in
        /// rather than extending the sign bit.</summary>
        [Theory]
        [InlineData(int.MaxValue)]
        [InlineData(int.MinValue)]
        [InlineData(1073741824)]
        public void ZigZagRoundTripsTheWholeSignedRange(int value)
        {
            Assert.Equal(value, Converter.ZigZagDecode(Converter.ZigZagEncode(value)));
        }

        /// <summary>Zig zag encoding exists so that small negative numbers stay small once encoded, which is what
        /// makes them cheap to write as variable length values.</summary>
        [Fact]
        public void ZigZagKeepsSmallNegativesSmall()
        {
            Assert.Equal(0, Converter.ZigZagEncode(0));
            Assert.Equal(1, Converter.ZigZagEncode(-1));
            Assert.Equal(2, Converter.ZigZagEncode(1));
            Assert.Equal(3, Converter.ZigZagEncode(-2));
        }

        [Fact]
        public void BoolsRoundTripThroughSingleBits()
        {
            byte[] bytes = new byte[4];

            Converter.BoolToBit(true, bytes, 3);
            Converter.BoolToBit(false, bytes, 4);

            Assert.True(Converter.BoolFromBit(bytes, 3));
            Assert.False(Converter.BoolFromBit(bytes, 4));
        }

        [Fact]
        public void UShortsRoundTripThroughWholeBytes()
        {
            byte[] bytes = new byte[8];

            Converter.FromUShort(0xABCD, bytes, 2);

            Assert.Equal(0xABCD, Converter.ToUShort(bytes, 2));
        }
    }
}
