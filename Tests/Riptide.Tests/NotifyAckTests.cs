using Riptide.Tests.Infrastructure;
using Riptide.Transports;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Riptide.Tests
{
    /// <summary>Tests for how notify messages are acknowledged.</summary>
    /// <remarks>
    ///   A notify header carries the latest received sequence ID plus an eight bit field of the ones before it, so a
    ///   single ack describes at most nine sequence IDs. Acks also only travel on notify messages. A peer which sends
    ///   notify traffic less often than it receives it therefore acks in jumps larger than the window, and everything
    ///   past the window is unknown rather than known to be lost. These tests pin that distinction down, because
    ///   treating unknown as lost makes a healthy connection look like it is dropping almost everything.
    /// </remarks>
    public class NotifyAckTests
    {
        /// <summary>How many sequence IDs a single ack can describe.</summary>
        private const int AckWindow = 9;

        /// <summary>Initializes the tests.</summary>
        public NotifyAckTests() => TestHelper.SilenceLogging();

        /// <summary>What an exchange of notify messages produced.</summary>
        private class NotifyExchange
        {
            /// <summary>How many notify messages the server handled.</summary>
            internal int ServerReceived;
            /// <summary>The sequence IDs the client was told were delivered.</summary>
            internal readonly List<ushort> Delivered = new List<ushort>();
            /// <summary>The sequence IDs the client was told were lost.</summary>
            internal readonly List<ushort> Lost = new List<ushort>();
            /// <summary>The sequence IDs which the link actually dropped.</summary>
            internal readonly List<ushort> ActuallyDropped = new List<ushort>();
        }

        /// <summary>Sends notify messages from the client, having the server send its own notify messages back at a
        /// set interval so that acks flow at a controlled rate.</summary>
        /// <param name="pair">The connected pair to exchange messages over.</param>
        /// <param name="clientMessages">How many notify messages the client should send.</param>
        /// <param name="serverAcksEvery">How many client messages the server should send one notify message per. Zero means never.</param>
        /// <param name="shouldDrop">Decides, by message index, whether the link should drop a client message.</param>
        /// <returns>What the exchange produced.</returns>
        private static NotifyExchange Exchange(TestPair pair, int clientMessages, int serverAcksEvery, Func<int, bool> shouldDrop = null)
        {
            NotifyExchange exchange = new NotifyExchange();
            pair.ServerToClient.NotifyReceived += message => exchange.ServerReceived++;
            pair.ClientToServer.NotifyDelivered += sequenceId => exchange.Delivered.Add(sequenceId);
            pair.ClientToServer.NotifyLost += sequenceId => exchange.Lost.Add(sequenceId);

            bool dropNext = false;
            pair.Link.DropToServer = (index, header) => header == MessageHeader.Notify && dropNext;

            for (int i = 0; i < clientMessages; i++)
            {
                if (!pair.Client.IsConnected)
                    break;

                dropNext = shouldDrop != null && shouldDrop(i);
                ushort sequenceId = pair.ClientToServer.Send(Message.Create(MessageSendMode.Notify));
                if (dropNext)
                    exchange.ActuallyDropped.Add(sequenceId);

                dropNext = false;
                pair.Pump(1);

                if (serverAcksEvery > 0 && i % serverAcksEvery == serverAcksEvery - 1 && pair.ServerToClient.IsConnected)
                    pair.ServerToClient.Send(Message.Create(MessageSendMode.Notify));

                pair.Pump(1);
            }

            return exchange;
        }

        /// <summary>The regression which broke live projects: on a link with no loss at all, a peer which acks in
        /// jumps wider than the ack window must not have those gaps counted against it.</summary>
        [Fact]
        public void SparseAcksOnACleanLink_ReportLossWithoutRecordingIt()
        {
            using (TestPair pair = new TestPair().Connect())
            {
                NotifyExchange exchange = Exchange(pair, clientMessages: 300, serverAcksEvery: 30);

                // The server received every single message, so nothing was actually lost
                Assert.Equal(300, exchange.ServerReceived);
                Assert.Empty(exchange.ActuallyDropped);

                // The gaps are still surfaced to the application, which asked to hear about every sequence ID
                Assert.NotEmpty(exchange.Lost);

                // But nothing which was merely unknown may reach the metrics or the quality checks
                Assert.Equal(0, pair.ClientToServer.Metrics.NotifyLost);
                Assert.Equal(0f, pair.ClientToServer.Metrics.RollingNotifyLossRate);
                Assert.True(pair.Client.IsConnected);
            }
        }

        /// <summary>Sparse acks used to close a perfectly healthy connection within a couple of seconds.</summary>
        [Theory]
        [InlineData(10)]
        [InlineData(30)]
        [InlineData(60)]
        public void ACleanLinkSurvives_HoweverRarelyTheOtherEndAcks(int serverAcksEvery)
        {
            using (TestPair pair = new TestPair().Connect())
            {
                NotifyExchange exchange = Exchange(pair, clientMessages: 600, serverAcksEvery: serverAcksEvery);

                Assert.Equal(600, exchange.ServerReceived);
                Assert.True(pair.Client.IsConnected);
                Assert.DoesNotContain(DisconnectReason.PoorConnection, pair.ClientDisconnectReasons);
            }
        }

        /// <summary>Losses the ack bitfield actually covers are known, so they belong in the metrics.</summary>
        [Fact]
        public void LossesInsideTheAckWindow_AreCountedAsLost()
        {
            using (TestPair pair = new TestPair().Connect())
            {
                NotifyExchange exchange = Exchange(pair, clientMessages: 60, serverAcksEvery: 1, shouldDrop: i => i == 20 || i == 40);

                Assert.Equal(2, exchange.ActuallyDropped.Count);
                Assert.Equal(58, exchange.ServerReceived);

                Assert.Equal(2, pair.ClientToServer.Metrics.NotifyLost);
                foreach (ushort droppedSequenceId in exchange.ActuallyDropped)
                    Assert.Contains(droppedSequenceId, exchange.Lost);
            }
        }

        [Fact]
        public void DeliveredMessagesInsideTheAckWindow_AreCountedAsDelivered()
        {
            using (TestPair pair = new TestPair().Connect())
            {
                NotifyExchange exchange = Exchange(pair, clientMessages: 50, serverAcksEvery: 1);

                Assert.Equal(50, exchange.ServerReceived);
                Assert.Empty(exchange.Lost);
                Assert.Equal(0, pair.ClientToServer.Metrics.NotifyLost);
                Assert.True(pair.ClientToServer.Metrics.NotifyDelivered > 0);
                Assert.Equal(exchange.Delivered.Count, pair.ClientToServer.Metrics.NotifyDelivered);
            }
        }

        /// <summary>Every sequence ID has to be reported exactly once, whether as delivered or as lost, so that
        /// application state keyed by sequence ID can be cleaned up.</summary>
        [Fact]
        public void EverySequenceIdIsReportedExactlyOnce()
        {
            using (TestPair pair = new TestPair().Connect())
            {
                NotifyExchange exchange = Exchange(pair, clientMessages: 200, serverAcksEvery: 7, shouldDrop: i => i % 13 == 0);

                List<ushort> reported = exchange.Delivered.Concat(exchange.Lost).ToList();
                Assert.Equal(reported.Count, reported.Distinct().Count());

                // Reporting trails the newest message, since nothing is known about it until an ack comes back
                ushort highestReported = reported.Max();
                for (ushort sequenceId = 1; sequenceId <= highestReported; sequenceId++)
                    Assert.Contains(sequenceId, reported);
            }
        }

        /// <summary>A genuinely bad link still has to be dropped. The evidence is thinner than it used to be, so
        /// this confirms the quality check still fires when the losses are ones the acks actually describe.</summary>
        [Fact]
        public void RealLossStillTriggersAQualityDisconnect()
        {
            using (TestPair pair = new TestPair().Connect())
            {
                Exchange(pair, clientMessages: 4000, serverAcksEvery: 1, shouldDrop: i => i % 3 == 0);

                Assert.True(pair.Client.IsNotConnected);
                Assert.Contains(DisconnectReason.PoorConnection, pair.ClientDisconnectReasons);
            }
        }

        /// <summary>Acks ride on notify messages only, so a peer which sends none never tells the other end anything
        /// about what it received. This is the property that makes the ack window matter in the first place.</summary>
        [Fact]
        public void WithoutNotifyTrafficComingBack_NothingIsEverAcknowledged()
        {
            using (TestPair pair = new TestPair().Connect())
            {
                NotifyExchange exchange = Exchange(pair, clientMessages: 100, serverAcksEvery: 0);

                Assert.Equal(100, exchange.ServerReceived);
                Assert.Empty(exchange.Delivered);
                Assert.Empty(exchange.Lost);
                Assert.Equal(0, pair.ClientToServer.Metrics.NotifyDelivered);
                Assert.Equal(0, pair.ClientToServer.Metrics.NotifyLost);
                Assert.True(pair.Client.IsConnected);
            }
        }

        /// <summary>A single ack describes the newest sequence ID plus the eight before it. The tenth message back
        /// is the first one the bitfield cannot reach.</summary>
        [Fact]
        public void AnAckDescribesNoMoreThanNineSequenceIds()
        {
            using (TestPair pair = new TestPair().Connect())
            {
                // Nothing is dropped, so anything reported as lost was simply out of the ack's reach
                NotifyExchange atTheLimit = Exchange(pair, clientMessages: AckWindow, serverAcksEvery: AckWindow);
                Assert.Empty(atTheLimit.Lost);
            }

            using (TestPair pair = new TestPair().Connect())
            {
                NotifyExchange pastTheLimit = Exchange(pair, clientMessages: AckWindow + 1, serverAcksEvery: AckWindow + 1);
                Assert.Single(pastTheLimit.Lost);
            }
        }

        [Fact]
        public void DuplicateNotifyMessages_AreDiscardedRatherThanHandledTwice()
        {
            using (TestPair pair = new TestPair().Connect())
            {
                int received = 0;
                pair.ServerToClient.NotifyReceived += message => received++;
                pair.Link.DuplicateToServer = (index, header) => header == MessageHeader.Notify;

                for (int i = 0; i < 20; i++)
                {
                    pair.ClientToServer.Send(Message.Create(MessageSendMode.Notify));
                    pair.Pump(2);
                }

                Assert.Equal(20, received);
                Assert.Equal(20, pair.ServerToClient.Metrics.NotifyDiscarded);
                Assert.Equal(40, pair.ServerToClient.Metrics.NotifyIn); // Duplicates still arrived and were measured
            }
        }

        [Fact]
        public void NotifyPayloadsArriveIntact()
        {
            using (TestPair pair = new TestPair().Connect())
            {
                List<int> received = new List<int>();
                pair.ServerToClient.NotifyReceived += message => received.Add(message.GetInt());

                for (int i = 0; i < 50; i++)
                {
                    Message message = Message.Create(MessageSendMode.Notify);
                    message.AddInt(i * 7);
                    pair.ClientToServer.Send(message);
                    pair.Pump(2);
                }

                Assert.Equal(Enumerable.Range(0, 50).Select(i => i * 7), received);
            }
        }
    }
}
