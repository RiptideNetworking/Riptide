using Riptide.Tests.Infrastructure;
using System;
using System.Diagnostics;
using System.Net.Sockets;
using System.Threading;
using Xunit;

namespace Riptide.Tests
{
    /// <summary>Tests which run a server and client over the built-in transports, using real loopback sockets.</summary>
    public class TransportTests
    {
        /// <summary>How long to keep updating the peers while waiting for something to happen, in milliseconds.</summary>
        private const int PumpTimeoutMs = 2000;

        /// <summary>Initializes the tests.</summary>
        public TransportTests() => TestHelper.SilenceLogging();

        /// <summary>A transport is created along with its server or client, but <see cref="Message.MaxPayloadSize"/> can
        /// still be changed until one of them starts, so the transport's buffers must fit the size in effect at that point.</summary>
        [Theory]
        [InlineData(ProtocolType.Udp)]
        [InlineData(ProtocolType.Tcp)]
        public void AMaxPayloadSizeRaisedAfterCreatingThePeersIsHonoured(ProtocolType protocol)
        {
            int originalPayloadSize = Message.MaxPayloadSize;
            // Written out in full, since System.Net.Sockets has its own TcpClient and UdpClient
            Server server = protocol == ProtocolType.Tcp ? new Server(new Transports.Tcp.TcpServer(), "TEST SERVER") : new Server(new Transports.Udp.UdpServer(), "TEST SERVER");
            Client client = protocol == ProtocolType.Tcp ? new Client(new Transports.Tcp.TcpClient(), "TEST CLIENT") : new Client(new Transports.Udp.UdpClient(), "TEST CLIENT");

            int receivedLength = -1;
            server.MessageReceived += (sender, e) => receivedLength = e.Message.GetBytes().Length;

            try
            {
                Message.MaxPayloadSize = originalPayloadSize * 2;

                ushort port = TestHelper.FindFreePort(protocol);
                server.Start(port, 1, useMessageHandlers: false);
                client.Connect($"127.0.0.1:{port}", useMessageHandlers: false);
                Assert.True(PumpUntil(server, client, () => client.IsConnected), "The client never connected.");

                // Bigger than the original maximum, but well within the new one
                byte[] payload = new byte[originalPayloadSize + 100];
                client.Send(Message.Create(MessageSendMode.Reliable, 1).AddBytes(payload));

                Assert.True(PumpUntil(server, client, () => receivedLength >= 0), "The server never received the message.");
                Assert.Equal(payload.Length, receivedLength);
            }
            finally
            {
                client.Disconnect();
                server.Stop();
                Message.MaxPayloadSize = originalPayloadSize;
            }
        }

        /// <summary>Updates both peers until <paramref name="condition"/> is met or <see cref="PumpTimeoutMs"/> runs out.</summary>
        /// <param name="server">The server to update.</param>
        /// <param name="client">The client to update.</param>
        /// <param name="condition">The condition to wait for.</param>
        /// <returns>Whether <paramref name="condition"/> was met.</returns>
        private static bool PumpUntil(Server server, Client client, Func<bool> condition)
        {
            Stopwatch stopwatch = Stopwatch.StartNew();
            while (!condition() && stopwatch.ElapsedMilliseconds < PumpTimeoutMs)
            {
                server.Update();
                client.Update();
                Thread.Sleep(1);
            }

            return condition();
        }
    }
}
