using Riptide.Tests.Infrastructure;
using System.IO;
using System.Linq;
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
    }
}
