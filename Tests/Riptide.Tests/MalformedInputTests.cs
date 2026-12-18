using Riptide.Tests.Infrastructure;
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

        /// <summary>An unreliable header takes up only part of the first byte and is followed by nothing mandatory,
        /// so a single byte is a complete empty message rather than a truncated one. It reaches the application with
        /// a message ID of zero, which is worth knowing when IDs are dispatched on.</summary>
        [Fact]
        public void AHeaderOnlyUnreliablePacketIsAValidEmptyMessage()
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
