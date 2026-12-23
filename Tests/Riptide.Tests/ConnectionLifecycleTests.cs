using Riptide.Tests.Infrastructure;
using Riptide.Transports;
using System.Collections.Generic;
using Xunit;

namespace Riptide.Tests
{
    /// <summary>Tests for establishing, refusing, and tearing down connections.</summary>
    public class ConnectionLifecycleTests
    {
        /// <summary>Initializes the tests.</summary>
        public ConnectionLifecycleTests() => TestHelper.SilenceLogging();

        [Fact]
        public void Connecting_EstablishesConnectionOnBothEnds()
        {
            using (TestPair pair = new TestPair().Connect())
            {
                Assert.True(pair.Client.IsConnected);
                Assert.Equal(1, pair.Server.ClientCount);
                Assert.NotNull(pair.ServerToClient);
                Assert.True(pair.ServerToClient.IsConnected);
            }
        }

        [Fact]
        public void ClientDisconnecting_TellsTheServerWhy()
        {
            using (TestPair pair = new TestPair().Connect())
            {
                pair.Client.Disconnect();
                pair.PumpUntil(() => pair.Server.ClientCount == 0);

                Assert.Equal(0, pair.Server.ClientCount);
                Assert.Equal(new[] { DisconnectReason.Disconnected }, pair.ServerDisconnectReasons);
            }
        }

        [Fact]
        public void KickingAClient_ReportsKickedOnBothEnds()
        {
            using (TestPair pair = new TestPair().Connect())
            {
                pair.Server.DisconnectClient(pair.ServerToClient);
                pair.PumpUntil(() => pair.Client.IsNotConnected);

                Assert.True(pair.Client.IsNotConnected);
                Assert.Equal(new[] { DisconnectReason.Kicked }, pair.ServerDisconnectReasons);
                Assert.Equal(new[] { DisconnectReason.Kicked }, pair.ClientDisconnectReasons);
            }
        }

        /// <summary>Stopping a server has to disconnect its clients rather than just forgetting about them.</summary>
        [Fact]
        public void StoppingTheServer_DisconnectsClientsRatherThanDroppingThem()
        {
            using (TestPair pair = new TestPair().Connect())
            {
                Connection serverToClient = pair.ServerToClient;
                pair.Server.Stop();

                Assert.Equal(0, pair.Server.ClientCount);
                Assert.True(serverToClient.IsNotConnected); // Not left in a half disconnected state

                pair.PumpUntil(() => pair.Client.IsNotConnected);
                Assert.True(pair.Client.IsNotConnected);
                Assert.Equal(new[] { DisconnectReason.ServerStopped }, pair.ClientDisconnectReasons);
            }
        }

        /// <summary>Stopping the server cleans connections up without announcing each one, so application code
        /// cannot rely on <see cref="Server.ClientDisconnected"/> to notice its own shutdown.</summary>
        [Fact]
        public void StoppingTheServer_DoesNotRaiseClientDisconnected()
        {
            using (TestPair pair = new TestPair().Connect())
            {
                pair.Server.Stop();

                Assert.Empty(pair.ServerDisconnectReasons);
            }
        }

        [Fact]
        public void AFullServer_RejectsWithServerFull()
        {
            using (TestPair pair = new TestPair())
            {
                pair.Start(maxClientCount: 0);

                RejectReason? reason = null;
                pair.Client.ConnectionFailed += (s, e) => reason = e.Reason;

                pair.BeginConnect();
                pair.PumpUntil(() => reason != null);

                Assert.Equal(RejectReason.ServerFull, reason);
                Assert.Equal(0, pair.Server.ClientCount);
            }
        }

        [Fact]
        public void RejectingAPendingConnection_DeliversTheCustomData()
        {
            using (TestPair pair = new TestPair())
            {
                pair.Start();
                pair.Server.HandleConnection = (connection, connectMessage) =>
                {
                    Message rejectMessage = Message.Create();
                    rejectMessage.AddString("wrong password");
                    pair.Server.Reject(connection, rejectMessage);
                };

                RejectReason? reason = null;
                string rejectReasonText = null;
                pair.Client.ConnectionFailed += (s, e) =>
                {
                    reason = e.Reason;
                    rejectReasonText = e.Message.GetString();
                };

                pair.BeginConnect();
                pair.PumpUntil(() => reason != null);

                Assert.Equal(RejectReason.Custom, reason);
                Assert.Equal("wrong password", rejectReasonText);
                Assert.Equal(0, pair.Server.ClientCount);
            }
        }

        [Fact]
        public void AcceptingAPendingConnection_CompletesTheConnection()
        {
            using (TestPair pair = new TestPair())
            {
                pair.Start();

                string greeting = null;
                pair.Server.HandleConnection = (connection, connectMessage) =>
                {
                    greeting = connectMessage.GetString();
                    pair.Server.Accept(connection);
                };

                Message connectMessage = Message.Create();
                connectMessage.AddString("hello");
                pair.BeginConnect(connectMessage);
                pair.PumpUntil(() => pair.Client.IsConnected);

                Assert.Equal("hello", greeting);
                Assert.True(pair.Client.IsConnected);
                Assert.Equal(1, pair.Server.ClientCount);
            }
        }

        /// <summary>Connection attempt data is copied, so the caller keeps ownership of the message it passed in.</summary>
        [Fact]
        public void ConnectMessage_IsCopiedAndStaysUsable()
        {
            using (TestPair pair = new TestPair())
            {
                pair.Start();
                pair.Server.HandleConnection = (connection, connectMessage) => pair.Server.Accept(connection);

                Message message = Message.Create();
                message.AddInt(1234);
                pair.BeginConnect(message);
                pair.PumpUntil(() => pair.Client.IsConnected);

                // The message was never released, so it still holds what the caller wrote and can be read back
                Assert.Equal(1234, message.GetInt());
            }
        }

        /// <summary>A transport can notice a connection has gone before Riptide's own timeout would, and that has to
        /// reach the application with the transport's reason rather than being mistaken for a timeout.</summary>
        [Fact]
        public void ATransportDetectedDisconnect_IsReportedWithItsOwnReason()
        {
            using (TestPair pair = new TestPair().Connect())
            {
                pair.Link.Client.SimulateTransportDisconnect(DisconnectReason.TransportError);

                Assert.True(pair.Client.IsNotConnected);
                Assert.Equal(new[] { DisconnectReason.TransportError }, pair.ClientDisconnectReasons);
            }
        }

        [Fact]
        public void AServerSideTransportDisconnect_RemovesTheClient()
        {
            using (TestPair pair = new TestPair().Connect())
            {
                pair.Link.Server.SimulateTransportDisconnect(DisconnectReason.TransportError);

                Assert.Equal(0, pair.Server.ClientCount);
                Assert.Equal(new[] { DisconnectReason.TransportError }, pair.ServerDisconnectReasons);
            }
        }

        [Fact]
        public void ATransportWhichRefusesToConnect_ReportsFailureWithoutStartingAPeer()
        {
            using (TestPair pair = new TestPair())
            {
                pair.Start();

                bool started = pair.Client.Connect(LoopbackClient.UnreachableHostAddress, useMessageHandlers: false);

                Assert.False(started);
                Assert.True(pair.Client.IsNotConnected);
            }
        }

        /// <summary>Creates a pair whose server transport passes repeated connect packets on, and whose client's first
        /// connect packet arrives twice, as if the server went more than a heartbeat without polling.</summary>
        /// <returns>The unstarted pair.</returns>
        private static TestPair CreatePairWithRepeatedConnect()
        {
            TestPair pair = new TestPair();
            pair.Link.Server.PassesRepeatedConnects = true;
            pair.Link.DuplicateToServer = (index, header) => header == MessageHeader.Connect;
            return pair;
        }

        /// <summary>A repeated connect packet is the client asking again, not a second attempt, so it must not close
        /// the connection the first one set up.</summary>
        [Fact]
        public void ARepeatedConnect_DoesNotCloseTheAcceptedConnection()
        {
            using (TestPair pair = CreatePairWithRepeatedConnect())
            {
                pair.Start();
                pair.BeginConnect();
                pair.Pump(10);

                Assert.True(pair.Client.IsConnected);
                Assert.Equal(1, pair.Server.ClientCount);
                Assert.True(pair.ServerToClient?.IsConnected);
                Assert.Empty(pair.ClientDisconnectReasons);
            }
        }

        /// <summary>The client which took the last slot is not competing with itself for it.</summary>
        [Fact]
        public void ARepeatedConnect_FromTheClientInTheLastSlot_IsNotRejectedAsFull()
        {
            using (TestPair pair = CreatePairWithRepeatedConnect())
            {
                pair.Start(maxClientCount: 1);
                pair.BeginConnect();
                pair.Pump(10);

                Assert.True(pair.Client.IsConnected);
                Assert.Equal(1, pair.Server.ClientCount);
                Assert.True(pair.ServerToClient?.IsConnected);
            }
        }

        [Fact]
        public void ARepeatedConnect_WhileTheApplicationDecides_LeavesTheAttemptPending()
        {
            using (TestPair pair = CreatePairWithRepeatedConnect())
            {
                pair.Start();
                int attempts = 0;
                Connection pending = null;
                pair.Server.HandleConnection = (connection, connectMessage) =>
                {
                    attempts++;
                    pending = connection;
                };

                pair.BeginConnect();
                pair.Pump(2);

                Assert.Equal(1, attempts);
                Assert.True(pending.IsPending);
                Assert.True(pair.Client.IsPending);

                pair.Server.Accept(pending);
                pair.PumpUntil(() => pair.Client.IsConnected && pair.ServerToClient != null);

                Assert.True(pending.IsConnected);
                Assert.Equal(1, pair.Server.ClientCount);
            }
        }

        /// <summary>A repeat queued behind an attempt which was rejected must not be offered to the application again,
        /// or accepting it would add a closed connection to the client list.</summary>
        [Fact]
        public void ARepeatedConnect_AfterARejection_IsNotHandledAgain()
        {
            using (TestPair pair = CreatePairWithRepeatedConnect())
            {
                pair.Start();
                int attempts = 0;
                pair.Server.HandleConnection = (connection, connectMessage) =>
                {
                    if (++attempts == 1)
                        pair.Server.Reject(connection);
                    else
                        pair.Server.Accept(connection);
                };

                RejectReason? reason = null;
                pair.Client.ConnectionFailed += (s, e) => reason = e.Reason;

                pair.BeginConnect();
                pair.PumpUntil(() => reason != null);

                Assert.Equal(1, attempts);
                Assert.Equal(RejectReason.Rejected, reason);
                Assert.Equal(0, pair.Server.ClientCount);
            }
        }

        /// <summary>Once connected, the client has already received its welcome, so a stale connect packet gets no
        /// reply. Replying with a reliable welcome each time would let a client make the server queue them at will.</summary>
        [Fact]
        public void ARepeatedConnect_FromAConnectedClient_IsIgnored()
        {
            using (TestPair pair = new TestPair().Connect())
            {
                pair.Link.Server.PassesRepeatedConnects = true;
                int sentBefore = pair.Link.SentToClient;

                for (int i = 0; i < 10; i++)
                    pair.Link.Enqueue(new[] { (byte)MessageHeader.Connect }, 1, true);
                pair.Server.Update();

                Assert.Equal(sentBefore, pair.Link.SentToClient);
                Assert.True(pair.ServerToClient.IsConnected);
            }
        }

        /// <summary>Giving up on a connection attempt goes through the disconnect path rather than the connection
        /// failure path, and has to return the connect message to the pool all the same.</summary>
        [Fact]
        public void DisconnectingWhilePending_ReleasesTheConnectMessage()
        {
            using (TestPair pair = new TestPair())
            {
                pair.Start();
                pair.Server.HandleConnection = (connection, connectMessage) => { }; // Leave the attempt pending

                pair.BeginConnect();
                pair.PumpUntil(() => pair.Client.IsPending);
                Message connectMessage = TestHelper.GetField<Message>(pair.Client, "connectMessage");

                pair.Client.Disconnect();

                Assert.Null(TestHelper.GetField<Message>(pair.Client, "connectMessage"));
                Assert.Contains(connectMessage, TestHelper.GetStaticField<List<Message>>(typeof(Message), "pool"));
            }
        }

        /// <summary>A transport may report a connection failure at any time, including after the connect message has
        /// already been released by a successful connection.</summary>
        [Fact]
        public void ATransportFailingAfterConnecting_DoesNotThrow()
        {
            using (TestPair pair = new TestPair().Connect())
            {
                Assert.Null(Record.Exception(() => pair.Link.Client.SimulateConnectionFailed()));
                Assert.True(pair.Client.IsNotConnected);
            }
        }
    }
}
