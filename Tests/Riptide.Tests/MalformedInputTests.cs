using Riptide.Tests.Infrastructure;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;

namespace Riptide.Tests
{
    /// <summary>Tests for input a peer does not control: message IDs and payloads chosen by whoever is on the other
    /// end of the connection.</summary>
    public class MalformedInputTests
    {
        /// <summary>Initializes the tests.</summary>
        public MalformedInputTests() => TestHelper.SilenceLogging();

        /// <summary>The relay filter is indexed by a message ID which arrives over the wire, so a client can name any
        /// ID it likes, including ones past the end of the filter.</summary>
        [Fact]
        public void ARelayFilterIsNotIndexedOutOfRangeByAnUnknownMessageId()
        {
            using (TestPair pair = new TestPair().Connect())
            {
                pair.Server.RelayFilter = new MessageRelayFilter(10);

                pair.ClientToServer.Send(Message.Create(MessageSendMode.Unreliable, 60000));
                pair.Pump(4);

                Assert.True(pair.Client.IsConnected);
                Assert.Equal(1, pair.Server.ClientCount);
            }
        }

        [Fact]
        public void ARelayFilterOnlyRelaysWhatWasEnabled()
        {
            MessageRelayFilter filter = new MessageRelayFilter(10);

            Assert.False(filter.ShouldRelay(3));

            filter.EnableRelay(3);
            Assert.True(filter.ShouldRelay(3));

            filter.DisableRelay(3);
            Assert.False(filter.ShouldRelay(3));
        }

        [Fact]
        public void ARelayFilterTreatsIdsBeyondItsSizeAsNotRelayed()
        {
            MessageRelayFilter filter = new MessageRelayFilter(10, 1, 2, 3);

            Assert.True(filter.ShouldRelay(2));
            Assert.False(filter.ShouldRelay(9999));
            Assert.False(filter.ShouldRelay(ushort.MaxValue));
        }

        /// <summary>Reading past the end of a message logs and returns a default rather than throwing, so that a
        /// short or hostile payload cannot take a peer down through its message handler.</summary>
        [Fact]
        public void ReadingPastTheEndOfAMessageYieldsDefaults()
        {
            Message message = Message.Create(MessageSendMode.Reliable);
            message.AddByte(1);

            Assert.Equal(1, message.GetByte());
            Assert.Equal(0, message.GetByte());
            Assert.Equal(0, message.GetInt());
            Assert.Equal("", message.GetString());

            message.Release();
        }

        /// <summary>Over-reads after the first are almost always a knock-on effect of it, so logging each one would
        /// only add allocations. A message taken from the pool starts with a clean slate.</summary>
        [Fact]
        public void OnlyAMessagesFirstOverReadIsLogged()
        {
            int loggedBefore = TestHelper.LoggedWarningsAndErrors.Count;

            Message message = Message.Create(MessageSendMode.Reliable);
            message.GetInt();
            message.GetString();
            message.GetBytes(4);
            message.SkipBits(3);
            message.Release();

            Assert.Equal(loggedBefore + 1, TestHelper.LoggedWarningsAndErrors.Count);

            message = Message.Create(MessageSendMode.Reliable);
            message.GetInt();
            message.Release();

            Assert.Equal(loggedBefore + 2, TestHelper.LoggedWarningsAndErrors.Count);
        }

        [Fact]
        public void ThrowOnOverReadThrowsInsteadOfReturningDefaults()
        {
            Message.ThrowOnOverRead = true;
            try
            {
                Message message = Message.Create(MessageSendMode.Reliable);
                message.AddByte(1);

                Assert.Equal(1, message.GetByte());
                Assert.Throws<EndOfStreamException>(() => message.GetInt());
                Assert.Throws<EndOfStreamException>(() => message.GetString());
                Assert.Throws<EndOfStreamException>(() => message.GetBits(3, out byte _));
                Assert.Throws<EndOfStreamException>(() => message.SkipBits(1));

                message.Release();
            }
            finally
            {
                Message.ThrowOnOverRead = false;
            }
        }

        /// <summary>An over-read in the application's own code throws from that code, where Riptide catches and logs
        /// it like any other exception thrown by a subscriber, so the peer keeps running.</summary>
        [Fact]
        public void ThrowOnOverReadInASubscriberIsCaughtAndLogged()
        {
            Message.ThrowOnOverRead = true;
            try
            {
                using (TestPair pair = new TestPair().Connect())
                {
                    int received = 0;
                    pair.Server.MessageReceived += (sender, e) =>
                    {
                        received++;
                        e.Message.GetInt();
                    };

                    int loggedBefore = TestHelper.LoggedWarningsAndErrors.Count;
                    pair.ClientToServer.Send(Message.Create(MessageSendMode.Unreliable, 1));
                    pair.Pump(4);

                    Assert.Equal(1, received);
                    Assert.Contains(TestHelper.LoggedWarningsAndErrors.Skip(loggedBefore), log => log.Contains(nameof(EndOfStreamException)));
                    Assert.True(pair.Client.IsConnected);
                }
            }
            finally
            {
                Message.ThrowOnOverRead = false;
            }
        }

        /// <summary>A packet too short to hold the sequencing data its header promises is dropped instead of being
        /// read out of bounds. Notify and reliable both carry sequencing data, so a lone header byte is not enough.</summary>
        [Fact]
        public void TruncatedPacketsAreDroppedWithoutDisturbingTheConnection()
        {
            using (TestPair pair = new TestPair().Connect())
            {
                int received = 0;
                pair.Server.MessageReceived += (sender, e) => received++;

                LoopbackConnection connection = (LoopbackConnection)pair.ClientToServer;
                foreach (MessageSendMode sendMode in new[] { MessageSendMode.Notify, MessageSendMode.Reliable })
                    connection.SendRaw(new byte[] { (byte)sendMode });

                pair.Pump(4);

                Assert.Equal(0, received);
                Assert.True(pair.Client.IsConnected);
                Assert.Equal(1, pair.Server.ClientCount);

                // The connection still works afterwards
                pair.ClientToServer.Send(Message.Create(MessageSendMode.Unreliable, 1));
                pair.Pump(4);
                Assert.Equal(1, received);
            }
        }

        /// <summary>Unreliable messages always carry a message ID, so a lone header byte is malformed. Like any other
        /// read past the end of a message, the missing ID is logged and read as a default, so the message reaches the
        /// application with an ID of zero.</summary>
        [Fact]
        public void AnUnreliablePacketMissingItsMessageIdIsHandledAsIdZero()
        {
            using (TestPair pair = new TestPair().Connect())
            {
                ushort? receivedId = null;
                pair.Server.MessageReceived += (sender, e) => receivedId = e.MessageId;

                LoopbackConnection connection = (LoopbackConnection)pair.ClientToServer;
                connection.SendRaw(new byte[] { (byte)MessageSendMode.Unreliable });

                pair.Pump(4);

                Assert.Equal((ushort)0, receivedId);
                Assert.True(pair.Client.IsConnected);
            }
        }

        /// <summary>The number of bytes which follow the length prefix in the messages built by <see cref="CreateWithLengthPrefix"/>.</summary>
        private const int PayloadBytes = 16;
        /// <summary>The number of bits which follow the length prefix in the messages built by <see cref="CreateWithLengthPrefix"/>.</summary>
        private const int PayloadBits = PayloadBytes * 8;
        /// <summary>A generous upper bound on what reading one length-prefixed value from a <see cref="PayloadBytes"/>
        /// byte payload should allocate. Trusting a hostile length would allocate gigabytes.</summary>
        private const long MaxAllocatedBytes = 64 * 1024;

        /// <summary>Lengths a peer could claim: one far too large, one which overflows an <see cref="int"/> once it is
        /// converted to bits, one which turns negative when cast to an <see cref="int"/>, and the largest a varint holds.</summary>
        private static readonly ulong[] HostileLengths = { int.MaxValue, 0x2000_0001, 1UL << 31, ulong.MaxValue };

        /// <summary>Every getter which reads its array length off the wire, along with the fewest bits each element
        /// can occupy.</summary>
        private static readonly Dictionary<string, (int MinElementBits, Func<Message, Array> Get)> ArrayGetters = new Dictionary<string, (int, Func<Message, Array>)>
        {
            ["Bytes"] = (8, message => message.GetBytes()),
            ["SBytes"] = (8, message => message.GetSBytes()),
            ["Bools"] = (1, message => message.GetBools()),
            ["Shorts"] = (16, message => message.GetShorts()),
            ["UShorts"] = (16, message => message.GetUShorts()),
            ["Ints"] = (32, message => message.GetInts()),
            ["UInts"] = (32, message => message.GetUInts()),
            ["Longs"] = (64, message => message.GetLongs()),
            ["ULongs"] = (64, message => message.GetULongs()),
            ["Floats"] = (32, message => message.GetFloats()),
            ["Doubles"] = (64, message => message.GetDoubles()),
            ["Strings"] = (8, message => message.GetStrings()),
            ["Serializables"] = (1, message => message.GetSerializables<ByteSerializable>()),
        };

        /// <summary>Every array getter paired with every hostile length.</summary>
        public static IEnumerable<object[]> ArrayGetterCases =>
            from getter in ArrayGetters.Keys
            from length in HostileLengths
            select new object[] { getter, length };

        /// <summary>Every hostile length.</summary>
        public static IEnumerable<object[]> HostileLengthCases => HostileLengths.Select(length => new object[] { length });

        /// <summary>Every array getter.</summary>
        public static IEnumerable<object[]> ArrayGetterNames => ArrayGetters.Keys.Select(getter => new object[] { getter });

        /// <summary>A length read off the wire is capped at what the unread bits could hold, so a hostile one can neither
        /// force a huge allocation nor throw from an overflowing cast. The data that is there is still read.</summary>
        [Theory]
        [MemberData(nameof(ArrayGetterCases))]
        public void AHostileArrayLengthIsCappedAtWhatTheUnreadBitsCouldHold(string getter, ulong claimedLength)
        {
            (int minElementBits, Func<Message, Array> get) = ArrayGetters[getter];
            Message message = CreateWithLengthPrefix(claimedLength, CountingPayload());
            int loggedBefore = TestHelper.LoggedWarningsAndErrors.Count;

            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            Array array = get(message);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;

            Assert.InRange(array.Length, 0, PayloadBits / minElementBits);
            Assert.InRange(allocated, 0, MaxAllocatedBytes);
            Assert.Equal(0, message.UnreadBits);
            Assert.Equal(loggedBefore + 1, TestHelper.LoggedWarningsAndErrors.Count);

            message.Release();
        }

        /// <summary>Fixed-size elements are read until the unread bits run out, so the capped array holds exactly what
        /// was sent.</summary>
        [Theory]
        [MemberData(nameof(HostileLengthCases))]
        public void AHostileByteArrayLengthStillYieldsTheBytesThatWereSent(ulong claimedLength)
        {
            byte[] payload = CountingPayload();
            Message message = CreateWithLengthPrefix(claimedLength, payload);

            Assert.Equal(payload, message.GetBytes());

            message.Release();
        }

        /// <summary>Overloads which fill a caller's array read the same capped length, so a hostile one neither throws
        /// from the array bounds check nor from a negative copy length.</summary>
        [Theory]
        [MemberData(nameof(HostileLengthCases))]
        public void AHostileLengthDoesNotThrowWhenFillingAnExistingArray(ulong claimedLength)
        {
            byte[] payload = CountingPayload();
            Message message = CreateWithLengthPrefix(claimedLength, payload);
            byte[] array = new byte[PayloadBytes * 2];

            message.GetBytes(array);

            Assert.Equal(payload, array.Take(PayloadBytes));
            Assert.All(array.Skip(PayloadBytes), value => Assert.Equal(0, value));

            message.Release();
        }

        /// <summary>A string's byte count comes off the wire too. Converting a large one to bits used to overflow and
        /// slip past the check on the unread bits.</summary>
        [Theory]
        [MemberData(nameof(HostileLengthCases))]
        public void AHostileStringLengthYieldsTheBytesThatWereSent(ulong claimedLength)
        {
            Message message = CreateWithLengthPrefix(claimedLength, Encoding.UTF8.GetBytes("riptide"));
            int loggedBefore = TestHelper.LoggedWarningsAndErrors.Count;

            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            string value = message.GetString();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;

            Assert.Equal("riptide", value);
            Assert.InRange(allocated, 0, MaxAllocatedBytes);
            Assert.Equal(loggedBefore + 1, TestHelper.LoggedWarningsAndErrors.Count);

            message.Release();
        }

        [Theory]
        [MemberData(nameof(ArrayGetterNames))]
        public void ThrowOnOverReadThrowsForAHostileArrayLength(string getter)
        {
            Message.ThrowOnOverRead = true;
            try
            {
                Message message = CreateWithLengthPrefix(int.MaxValue, CountingPayload());

                Assert.Throws<EndOfStreamException>(() => ArrayGetters[getter].Get(message));

                message.Release();
            }
            finally
            {
                Message.ThrowOnOverRead = false;
            }
        }

        [Fact]
        public void ThrowOnOverReadThrowsForAHostileStringLength()
        {
            Message.ThrowOnOverRead = true;
            try
            {
                Message message = CreateWithLengthPrefix(int.MaxValue, Encoding.UTF8.GetBytes("riptide"));

                Assert.Throws<EndOfStreamException>(() => message.GetString());

                message.Release();
            }
            finally
            {
                Message.ThrowOnOverRead = false;
            }
        }

        /// <summary>A length which exactly fills the unread bits is legitimate and must not count as an over-read.</summary>
        [Fact]
        public void ALengthWhichExactlyFillsTheUnreadBitsIsNotAnOverRead()
        {
            Message message = Message.Create();
            message.AddBytes(CountingPayload());
            message.AddBools(new bool[7]);
            int loggedBefore = TestHelper.LoggedWarningsAndErrors.Count;

            Assert.Equal(CountingPayload(), message.GetBytes());
            Assert.Equal(7, message.GetBools().Length);
            Assert.Equal(loggedBefore, TestHelper.LoggedWarningsAndErrors.Count);

            message.Release();
        }

        /// <summary>Creates a message which holds <paramref name="claimedLength"/> as a length prefix, followed by
        /// <paramref name="payload"/>.</summary>
        /// <param name="claimedLength">The length to write as the prefix.</param>
        /// <param name="payload">The bytes to write after the prefix.</param>
        /// <returns>The message.</returns>
        private static Message CreateWithLengthPrefix(ulong claimedLength, byte[] payload)
        {
            Message message = Message.Create();
            message.AddVarULong(claimedLength);
            message.AddBytes(payload, includeLength: false);
            return message;
        }

        /// <summary>Creates a <see cref="PayloadBytes"/> byte payload holding 1, 2, 3 and so on.</summary>
        /// <returns>The payload.</returns>
        private static byte[] CountingPayload() => Enumerable.Range(1, PayloadBytes).Select(value => (byte)value).ToArray();

        /// <summary>A serializable which occupies a single byte.</summary>
        private struct ByteSerializable : IMessageSerializable
        {
            /// <summary>The serialized value.</summary>
            private byte value;

            /// <inheritdoc/>
            public void Serialize(Message message) => message.AddByte(value);

            /// <inheritdoc/>
            public void Deserialize(Message message) => value = message.GetByte();
        }
    }
}
