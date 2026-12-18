using Riptide.Tests.Infrastructure;
using System;
using Xunit;

namespace Riptide.Tests
{
    /// <summary>Tests for <see cref="Message"/>, which reads and writes at the bit level rather than the byte level.</summary>
    public class MessageTests
    {
        /// <summary>Initializes the tests.</summary>
        public MessageTests() => TestHelper.SilenceLogging();

        [Fact]
        public void EveryPrimitiveRoundTrips()
        {
            Message message = Message.Create(MessageSendMode.Reliable);
            message.AddBool(true)
                .AddByte(200)
                .AddSByte(-100)
                .AddShort(-30000)
                .AddUShort(60000)
                .AddInt(-2000000000)
                .AddUInt(4000000000)
                .AddLong(-9000000000000000000)
                .AddULong(18000000000000000000)
                .AddFloat(3.14159f)
                .AddDouble(2.718281828459045)
                .AddString("hello world");

            Assert.True(message.GetBool());
            Assert.Equal(200, message.GetByte());
            Assert.Equal(-100, message.GetSByte());
            Assert.Equal(-30000, message.GetShort());
            Assert.Equal(60000, message.GetUShort());
            Assert.Equal(-2000000000, message.GetInt());
            Assert.Equal(4000000000, message.GetUInt());
            Assert.Equal(-9000000000000000000, message.GetLong());
            Assert.Equal(18000000000000000000, message.GetULong());
            Assert.Equal(3.14159f, message.GetFloat());
            Assert.Equal(2.718281828459045, message.GetDouble());
            Assert.Equal("hello world", message.GetString());

            message.Release();
        }

        [Fact]
        public void ArraysRoundTrip()
        {
            int[] ints = { 1, -2, 3, -4, int.MaxValue, int.MinValue };
            bool[] bools = { true, false, true, true, false };
            string[] strings = { "one", "", "three" };

            Message message = Message.Create(MessageSendMode.Reliable);
            message.AddInts(ints).AddBools(bools).AddStrings(strings);

            Assert.Equal(ints, message.GetInts());
            Assert.Equal(bools, message.GetBools());
            Assert.Equal(strings, message.GetStrings());

            message.Release();
        }

        [Fact]
        public void ArraysWithoutALengthPrefixRoundTripWhenTheLengthIsKnown()
        {
            byte[] bytes = { 1, 2, 3, 4, 5 };

            Message message = Message.Create(MessageSendMode.Reliable);
            message.AddBytes(bytes, includeLength: false);

            Assert.Equal(bytes, message.GetBytes(bytes.Length));

            message.Release();
        }

        [Fact]
        public void StringsWithMultiByteCharactersRoundTrip()
        {
            const string value = "café 日本語 \U0001F30A";

            Message message = Message.Create(MessageSendMode.Reliable);
            message.AddString(value);

            Assert.Equal(value, message.GetString());

            message.Release();
        }

        /// <summary>Variable length values change how many bytes they occupy at each seven bit boundary, which is
        /// where an off by one would show up.</summary>
        [Theory]
        [InlineData(0ul)]
        [InlineData(1ul)]
        [InlineData(127ul)]
        [InlineData(128ul)]
        [InlineData(16383ul)]
        [InlineData(16384ul)]
        [InlineData(2097151ul)]
        [InlineData(2097152ul)]
        [InlineData(ulong.MaxValue)]
        public void VarULongRoundTripsAcrossItsSizeBoundaries(ulong value)
        {
            Message message = Message.Create(MessageSendMode.Reliable);
            message.AddVarULong(value);

            Assert.Equal(value, message.GetVarULong());

            message.Release();
        }

        [Theory]
        [InlineData(0L)]
        [InlineData(-1L)]
        [InlineData(63L)]
        [InlineData(-64L)]
        [InlineData(1000000L)]
        [InlineData(-1000000L)]
        public void VarLongRoundTripsSignedValues(long value)
        {
            Message message = Message.Create(MessageSendMode.Reliable);
            message.AddVarLong(value);

            Assert.Equal(value, message.GetVarLong());

            message.Release();
        }

        /// <summary>VarLong goes through zig zag encoding, so its extremes only round trip if the decoder handles
        /// values whose encoded form uses the high bit.</summary>
        [Theory]
        [InlineData(long.MaxValue)]
        [InlineData(long.MinValue)]
        public void VarLongRoundTripsItsWholeRange(long value)
        {
            Message message = Message.Create(MessageSendMode.Reliable);
            message.AddVarLong(value);

            Assert.Equal(value, message.GetVarLong());

            message.Release();
        }

        /// <summary>A message ID is written into the payload as a variable length value rather than living in the
        /// header, so it is the first thing a reader gets back and notify messages carry no ID at all.</summary>
        [Fact]
        public void AMessageIdIsTheFirstThingInThePayload()
        {
            Message withId = Message.Create(MessageSendMode.Reliable, 5000);
            withId.AddInt(7);

            Assert.Equal(5000ul, withId.GetVarULong());
            Assert.Equal(7, withId.GetInt());

            Message withoutId = Message.Create(MessageSendMode.Notify);
            withoutId.AddInt(7);
            Assert.Equal(7, withoutId.GetInt());

            withId.Release();
            withoutId.Release();
        }

        [Fact]
        public void BitsRoundTripAtArbitraryWidths()
        {
            Message message = Message.Create(MessageSendMode.Reliable);
            message.AddBits((byte)0b101, 3);
            message.AddBits((ushort)0b1100110011, 10);
            message.AddBits(0xDEADBEEFu, 32);

            message.GetBits(3, out byte threeBits);
            message.GetBits(10, out ushort tenBits);
            message.GetBits(32, out uint thirtyTwoBits);

            Assert.Equal(0b101, threeBits);
            Assert.Equal(0b1100110011, tenBits);
            Assert.Equal(0xDEADBEEFu, thirtyTwoBits);

            message.Release();
        }

        /// <summary>A message which is filled right to the last bit must not run off the end of its backing array,
        /// which is sized with an extra segment specifically so that clearing the trailing bits stays in bounds.</summary>
        [Fact]
        public void AMessageCanBeFilledToItsExactCapacity()
        {
            Message message = Message.Create(MessageSendMode.Unreliable);

            while (message.UnwrittenBits >= 8)
                message.AddByte(0xAB);

            int leftoverBits = message.UnwrittenBits;
            if (leftoverBits > 0)
                message.AddBits((byte)0b1, leftoverBits);

            Assert.Equal(0, message.UnwrittenBits);
            Assert.Equal(Message.MaxSize, message.BytesInUse);

            message.Release();
        }

        [Fact]
        public void WritingPastCapacityThrows()
        {
            Message message = Message.Create(MessageSendMode.Unreliable);

            while (message.UnwrittenBits >= 8)
                message.AddByte(0);

            Assert.Throws<InsufficientCapacityException>(() => message.AddInt(1));

            message.Release();
        }

        [Fact]
        public void AddMessage_CopiesTheUnreadPortion()
        {
            Message source = Message.Create();
            source.AddInt(42).AddString("copied");

            Message destination = Message.Create(MessageSendMode.Reliable);
            destination.AddMessage(source);

            Assert.Equal(42, destination.GetInt());
            Assert.Equal("copied", destination.GetString());

            source.Release();
            destination.Release();
        }

        /// <summary>Pooled instances are handed out again, so creating a message has to leave no trace of whatever
        /// the previous user wrote into it.</summary>
        [Fact]
        public void ACreatedMessageCarriesNoLeftoverData()
        {
            Message first = Message.Create(MessageSendMode.Reliable);
            first.AddString("leftover data which should not survive");
            int writtenBits = first.WrittenBits;
            first.Release();

            Message second = Message.Create(MessageSendMode.Reliable);

            Assert.True(writtenBits > second.WrittenBits);
            Assert.Equal(0, second.UnreadBits); // Nothing of the previous contents is left to read

            // A sendable message starts out positioned past its own header rather than at zero
            Assert.Equal(Message.ReliableHeaderBits, second.ReadBits);
            Assert.Equal(second.ReadBits, second.WrittenBits);

            second.Release();
        }

        [Fact]
        public void ReleasingAMessageTwiceDoesNotPutItInThePoolTwice()
        {
            Message message = Message.Create();
            message.Release();
            message.Release();

            Message first = Message.Create();
            Message second = Message.Create();

            Assert.NotSame(first, second);

            first.Release();
            second.Release();
        }

        /// <summary>Changing the payload size resizes the pooled buffers, so it is refused while a peer could be
        /// holding a message sized against the old value.</summary>
        [Fact]
        public void MaxPayloadSizeCannotChangeWhileAPeerIsRunning()
        {
            using (TestPair pair = new TestPair().Connect())
            {
                Assert.Throws<InvalidOperationException>(() => Message.MaxPayloadSize = 500);
            }
        }

        [Fact]
        public void MaxPayloadSizeCannotBeNegative()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => Message.MaxPayloadSize = -1);
        }

        [Fact]
        public void ChangingMaxPayloadSizeResizesMessages()
        {
            int originalPayloadSize = Message.MaxPayloadSize;
            try
            {
                Message.MaxPayloadSize = 200;

                // Every message reserves room for the largest header there is, which is the notify one
                Assert.Equal(200, Message.MaxPayloadSize);
                int headerBytes = (Message.MaxHeaderSize + 7) / 8; // The header does not land on a byte boundary
                Assert.Equal(200 + headerBytes, Message.MaxSize);

                Message message = Message.Create(MessageSendMode.Notify);
                message.AddBytes(new byte[200], includeLength: false);

                Assert.Equal(Message.MaxSize, message.BytesInUse);

                message.Release();
            }
            finally
            {
                Message.MaxPayloadSize = originalPayloadSize;
            }
        }
    }
}
