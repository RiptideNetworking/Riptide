using Riptide.Tests.Infrastructure;
using Riptide.Transports;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Riptide.Tests
{
    /// <summary>Tests for the guarantee that reliable messages make it across, whatever the link does to them.</summary>
    /// <remarks>Resends are scheduled in real milliseconds, so these tests let a little wall clock time pass between
    /// updates rather than spinning as fast as they can.</remarks>
    public class ReliableDeliveryTests
    {
        /// <summary>The message ID the tests send under.</summary>
        private const ushort TestMessageId = 42;

        /// <summary>Initializes the tests.</summary>
        public ReliableDeliveryTests() => TestHelper.SilenceLogging();

        /// <summary>Collects the payloads of every reliable message the server handles.</summary>
        /// <param name="pair">The pair to watch.</param>
        /// <returns>The list which received payloads are added to.</returns>
        private static List<int> CollectServerPayloads(TestPair pair)
        {
            List<int> received = new List<int>();
            pair.Server.MessageReceived += (sender, e) => received.Add(e.Message.GetInt());
            return received;
        }

        /// <summary>Feeds an RTT sample to the connection the same way a received heartbeat does, so it is smoothed as usual.</summary>
        /// <param name="connection">The connection to update.</param>
        /// <param name="rtt">The RTT sample, in milliseconds.</param>
        private static void ReportRtt(Connection connection, short rtt)
        {
            typeof(Connection).GetProperty(nameof(Connection.RTT)).GetSetMethod(true).Invoke(connection, new object[] { rtt });
        }

        [Fact]
        public void ReliableMessagesArriveOnACleanLink()
        {
            using (TestPair pair = new TestPair().Connect())
            {
                List<int> received = CollectServerPayloads(pair);

                for (int i = 0; i < 50; i++)
                    pair.ClientToServer.Send(Message.Create(MessageSendMode.Reliable, TestMessageId).AddInt(i));

                pair.PumpUntil(() => received.Count == 50);

                Assert.Equal(Enumerable.Range(0, 50), received);
            }
        }

        /// <summary>Every reliable message has to arrive exactly once even when a third of the packets never make it.</summary>
        [Fact]
        public void ReliableMessagesSurviveHeavyPacketLoss()
        {
            using (TestPair pair = new TestPair().Connect())
            {
                List<int> received = CollectServerPayloads(pair);

                int reliableCount = 0;
                pair.Link.DropToServer = (index, header) => header == MessageHeader.Reliable && reliableCount++ % 3 == 0;

                for (int i = 0; i < 40; i++)
                    pair.ClientToServer.Send(Message.Create(MessageSendMode.Reliable, TestMessageId).AddInt(i));

                pair.PumpUntil(() => received.Count == 40, maxRounds: 400, sleepMs: 2);

                Assert.Equal(40, received.Count);
                Assert.Equal(Enumerable.Range(0, 40), received.OrderBy(value => value));
                Assert.True(pair.Client.IsConnected);
            }
        }

        /// <summary>Losing the acks rather than the messages leaves the sender resending something the receiver
        /// already handled, so the receiver has to recognise and discard those repeats.</summary>
        [Fact]
        public void LostAcksCauseResendsWhichAreDiscardedAsDuplicates()
        {
            using (TestPair pair = new TestPair().Connect())
            {
                List<int> received = CollectServerPayloads(pair);

                int ackCount = 0;
                pair.Link.DropToClient = (index, header) => header == MessageHeader.Ack && ackCount++ % 2 == 0;

                for (int i = 0; i < 20; i++)
                    pair.ClientToServer.Send(Message.Create(MessageSendMode.Reliable, TestMessageId).AddInt(i));

                pair.PumpUntil(() => received.Count == 20, maxRounds: 400, sleepMs: 2);

                Assert.Equal(20, received.Count);
                Assert.Equal(Enumerable.Range(0, 20), received.OrderBy(value => value));
            }
        }

        /// <summary>A retry which comes due within half an RTT of the last send is pushed back rather than sent. A jump in RTT
        /// between a send and its first retry forces that, and the pushed back retry still has to resend the lost message.</summary>
        [Fact]
        public void LostMessagesAreStillResentAfterAnRttSpike()
        {
            using (TestPair pair = new TestPair().Connect())
            {
                List<int> received = CollectServerPayloads(pair);
                Connection connection = pair.ClientToServer;
                ReportRtt(connection, 2); // Low enough that the first retry comes due after the 10ms minimum

                int reliableCount = 0;
                pair.Link.DropToServer = (index, header) => header == MessageHeader.Reliable && reliableCount++ == 0;

                connection.Send(Message.Create(MessageSendMode.Reliable, TestMessageId).AddInt(0));
                ReportRtt(connection, 600); // Like a heartbeat measured across a frame hitch

                pair.PumpUntil(() => received.Count == 1, maxRounds: 400, sleepMs: 2);

                Assert.Equal(new[] { 0 }, received);
            }
        }

        [Fact]
        public void DuplicateReliablePacketsAreHandledOnlyOnce()
        {
            using (TestPair pair = new TestPair().Connect())
            {
                List<int> received = CollectServerPayloads(pair);
                pair.Link.DuplicateToServer = (index, header) => header == MessageHeader.Reliable;

                for (int i = 0; i < 20; i++)
                {
                    pair.ClientToServer.Send(Message.Create(MessageSendMode.Reliable, TestMessageId).AddInt(i));
                    pair.Pump(2);
                }

                Assert.Equal(20, received.Count);
                Assert.Equal(20, pair.ServerToClient.Metrics.ReliableDiscarded);
            }
        }

        /// <summary>Reliable guarantees delivery but not order, so a message which overtakes another is still handled
        /// rather than being held back or thrown away.</summary>
        [Fact]
        public void OutOfOrderReliableMessagesAreStillHandled()
        {
            using (TestPair pair = new TestPair().Connect())
            {
                List<int> received = CollectServerPayloads(pair);

                // Hold the first message back so the ones behind it arrive first
                int reliableCount = 0;
                pair.Link.DropToServer = (index, header) => header == MessageHeader.Reliable && reliableCount++ == 0;

                for (int i = 0; i < 5; i++)
                    pair.ClientToServer.Send(Message.Create(MessageSendMode.Reliable, TestMessageId).AddInt(i));

                pair.PumpUntil(() => received.Count == 5, maxRounds: 400, sleepMs: 2);

                Assert.Equal(5, received.Count);
                Assert.Equal(Enumerable.Range(0, 5), received.OrderBy(value => value));
                Assert.NotEqual(0, received[0]); // The held back message really did arrive late
            }
        }

        [Fact]
        public void DeliveryIsReportedToTheSender()
        {
            using (TestPair pair = new TestPair().Connect())
            {
                List<ushort> delivered = new List<ushort>();
                pair.ClientToServer.ReliableDelivered += sequenceId => delivered.Add(sequenceId);

                List<ushort> sent = new List<ushort>();
                for (int i = 0; i < 10; i++)
                    sent.Add(pair.ClientToServer.Send(Message.Create(MessageSendMode.Reliable, TestMessageId).AddInt(i)));

                pair.PumpUntil(() => delivered.Count == 10, maxRounds: 200, sleepMs: 1);

                Assert.Equal(sent.OrderBy(id => id), delivered.OrderBy(id => id));
            }
        }

        [Fact]
        public void UnreliableMessagesArriveWithoutAcksOrResends()
        {
            using (TestPair pair = new TestPair().Connect())
            {
                List<int> received = CollectServerPayloads(pair);

                // The handshake itself is reliable, so the counters start from what it left behind
                pair.ServerToClient.Metrics.Reset();

                for (int i = 0; i < 20; i++)
                    pair.ClientToServer.Send(Message.Create(MessageSendMode.Unreliable, TestMessageId).AddInt(i));

                pair.Pump(4);

                Assert.Equal(20, received.Count);
                Assert.Equal(20, pair.ServerToClient.Metrics.UnreliableIn);
                Assert.Equal(0, pair.ServerToClient.Metrics.ReliableIn);
            }
        }

        /// <summary>Dropped unreliable messages are simply gone, which is the whole point of the send mode.</summary>
        [Fact]
        public void DroppedUnreliableMessagesAreNeverResent()
        {
            using (TestPair pair = new TestPair().Connect())
            {
                List<int> received = CollectServerPayloads(pair);

                int unreliableCount = 0;
                pair.Link.DropToServer = (index, header) => header == MessageHeader.Unreliable && unreliableCount++ % 2 == 0;

                for (int i = 0; i < 20; i++)
                    pair.ClientToServer.Send(Message.Create(MessageSendMode.Unreliable, TestMessageId).AddInt(i));

                pair.PumpUntil(() => false, maxRounds: 20, sleepMs: 2);

                Assert.Equal(10, received.Count);
            }
        }
    }
}
