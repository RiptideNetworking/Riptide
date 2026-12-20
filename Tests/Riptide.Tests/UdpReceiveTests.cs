using Riptide.Transports.Udp;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Xunit;

namespace Riptide.Tests
{
    /// <summary>Tests for how the UDP transport reads datagrams off a real socket. Anyone who can reach the port can
    /// send it anything, so no single datagram may stop the ones queued behind it from being read.</summary>
    public class UdpReceiveTests
    {
        /// <summary>On Linux, a UDP socket's available byte count is only the size of the next datagram, so an empty
        /// datagram reads as nothing to receive even when more is queued behind it.</summary>
        [Fact]
        public void AnEmptyDatagramDoesNotBlockTheQueue()
        {
            using (ReceiveProbe probe = new ReceiveProbe())
            {
                probe.Send(new byte[0]);
                probe.Send(new byte[10]);

                Assert.Equal(new[] { 10 }, probe.PollUntilReceived(1));
            }
        }

        /// <summary>Windows reports a datagram too big for the receive buffer as an error, while Linux silently
        /// truncates it. Either way it must be dropped without holding up the rest of the queue.</summary>
        [Fact]
        public void AnOversizedDatagramIsDroppedWithoutBlockingTheQueue()
        {
            using (ReceiveProbe probe = new ReceiveProbe())
            {
                probe.Send(new byte[Message.MaxSize + 100]);
                probe.Send(new byte[10]);

                Assert.Equal(new[] { 10 }, probe.PollUntilReceived(1));
            }
        }

        [Fact]
        public void ADatagramOfTheMaximumMessageSizeIsDelivered()
        {
            using (ReceiveProbe probe = new ReceiveProbe())
            {
                probe.Send(new byte[Message.MaxSize]);

                Assert.Equal(new[] { Message.MaxSize }, probe.PollUntilReceived(1));
            }
        }

        /// <summary>A UDP transport bound to loopback which records the size of every datagram it passes on.</summary>
        private class ReceiveProbe : UdpPeer, IDisposable
        {
            /// <summary>How long to keep polling for datagrams before giving up, in milliseconds.</summary>
            private const int PollTimeoutMs = 2000;

            /// <summary>The sizes of the datagrams the transport passed on, in the order it did so.</summary>
            private readonly List<int> received = new List<int>();
            /// <summary>The socket which test datagrams are sent from.</summary>
            private readonly Socket sender = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            /// <summary>The endpoint the transport is listening on.</summary>
            private readonly IPEndPoint endPoint;

            /// <summary>Opens the transport on a free loopback port.</summary>
            internal ReceiveProbe() : base(SocketMode.IPv4Only, DefaultSocketBufferSize)
            {
                ushort port = FindFreePort();
                OpenSocket(IPAddress.Loopback, port);
                endPoint = new IPEndPoint(IPAddress.Loopback, port);
            }

            /// <summary>Sends a datagram to the transport.</summary>
            /// <param name="data">The datagram's contents.</param>
            internal void Send(byte[] data) => sender.SendTo(data, endPoint);

            /// <summary>Polls the transport until it has passed on <paramref name="count"/> datagrams or the timeout runs out.</summary>
            /// <param name="count">How many datagrams to wait for.</param>
            /// <returns>The sizes of the datagrams passed on so far.</returns>
            internal List<int> PollUntilReceived(int count)
            {
                Stopwatch stopwatch = Stopwatch.StartNew();
                while (received.Count < count && stopwatch.ElapsedMilliseconds < PollTimeoutMs)
                {
                    Poll();
                    Thread.Sleep(1);
                }

                return received;
            }

            /// <inheritdoc/>
            protected override void OnDataReceived(byte[] dataBuffer, int amount, IPEndPoint fromEndPoint) => received.Add(amount);

            /// <summary>Closes both sockets.</summary>
            public void Dispose()
            {
                CloseSocket();
                sender.Close();
            }

            /// <summary>Finds a loopback port which nothing is currently bound to.</summary>
            /// <returns>The port.</returns>
            private static ushort FindFreePort()
            {
                using (Socket socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
                    return (ushort)((IPEndPoint)socket.LocalEndPoint).Port;
                }
            }
        }
    }
}
