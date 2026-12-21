using Riptide.Transports;
using System;
using System.Collections.Generic;

namespace Riptide.Tests.Infrastructure
{
    /// <summary>An in-memory link between a <see cref="LoopbackServer"/> and a <see cref="LoopbackClient"/>.</summary>
    /// <remarks>
    ///   Packets are delivered by <see cref="IPeer.Poll"/> rather than by a socket, so a test controls exactly when
    ///   data arrives and which packets are dropped. No real time, ports, or threads are involved.
    /// </remarks>
    internal class LoopbackLink
    {
        /// <summary>The server end of the link.</summary>
        internal readonly LoopbackServer Server;
        /// <summary>The client end of the link.</summary>
        internal readonly LoopbackClient Client;

        /// <summary>How many packets the client has sent.</summary>
        internal int SentToServer;
        /// <summary>How many packets the server has sent.</summary>
        internal int SentToClient;
        /// <summary>How many client to server packets were dropped.</summary>
        internal int DroppedToServer;
        /// <summary>How many server to client packets were dropped.</summary>
        internal int DroppedToClient;

        /// <summary>Decides whether to drop a client to server packet, based on its index and header.</summary>
        internal Func<int, MessageHeader, bool> DropToServer;
        /// <summary>Decides whether to drop a server to client packet, based on its index and header.</summary>
        internal Func<int, MessageHeader, bool> DropToClient;
        /// <summary>Decides whether to deliver a client to server packet twice, based on its index and header.</summary>
        internal Func<int, MessageHeader, bool> DuplicateToServer;

        /// <summary>Packets waiting for the server to poll them.</summary>
        private readonly Queue<byte[]> toServer = new Queue<byte[]>();
        /// <summary>Packets waiting for the client to poll them.</summary>
        private readonly Queue<byte[]> toClient = new Queue<byte[]>();

        /// <summary>Creates a link and the pair of transports which use it.</summary>
        internal LoopbackLink()
        {
            Server = new LoopbackServer(this);
            Client = new LoopbackClient(this);
        }

        /// <summary>Reads the header out of a packet.</summary>
        /// <param name="data">The packet to read the header of.</param>
        /// <returns>The header of the given packet.</returns>
        internal static MessageHeader HeaderOf(byte[] data) => (MessageHeader)(data[0] & Message.HeaderBitmask);

        /// <summary>Queues a packet for delivery, unless the relevant drop function rejects it.</summary>
        /// <param name="dataBuffer">The array containing the data.</param>
        /// <param name="amount">The number of bytes to send.</param>
        /// <param name="towardServer">Whether the packet is travelling to the server or to the client.</param>
        internal void Enqueue(byte[] dataBuffer, int amount, bool towardServer)
        {
            // The sender reuses its buffer, so the bytes have to be copied out of it right away
            byte[] data = new byte[amount];
            Buffer.BlockCopy(dataBuffer, 0, data, 0, amount);
            MessageHeader header = HeaderOf(data);

            if (towardServer)
            {
                int index = SentToServer++;
                if (DropToServer != null && DropToServer(index, header))
                {
                    DroppedToServer++;
                    return;
                }

                toServer.Enqueue(data);
                if (DuplicateToServer != null && DuplicateToServer(index, header))
                    toServer.Enqueue(data);
            }
            else
            {
                int index = SentToClient++;
                if (DropToClient != null && DropToClient(index, header))
                {
                    DroppedToClient++;
                    return;
                }

                toClient.Enqueue(data);
            }
        }

        /// <summary>Removes every packet which is still in flight.</summary>
        internal void ClearInFlight()
        {
            toServer.Clear();
            toClient.Clear();
        }

        /// <summary>Takes the packets which are currently waiting to be delivered to one end of the link.</summary>
        /// <param name="towardServer">Whether to take the packets headed for the server or those headed for the client.</param>
        /// <returns>The packets to deliver.</returns>
        internal List<byte[]> TakeArrived(bool towardServer)
        {
            Queue<byte[]> queue = towardServer ? toServer : toClient;

            // Handling a packet can queue up more of them, so only what has already arrived is taken
            List<byte[]> arrived = new List<byte[]>(queue.Count);
            while (queue.Count > 0)
                arrived.Add(queue.Dequeue());

            return arrived;
        }
    }

    /// <summary>A connection which sends data over a <see cref="LoopbackLink"/>.</summary>
    internal class LoopbackConnection : Connection
    {
        /// <summary>The link to send data over.</summary>
        private readonly LoopbackLink link;
        /// <summary>Whether this connection sends toward the server or toward the client.</summary>
        private readonly bool towardServer;

        /// <summary>Initializes the connection.</summary>
        /// <param name="link">The link to send data over.</param>
        /// <param name="towardServer">Whether this connection sends toward the server or toward the client.</param>
        internal LoopbackConnection(LoopbackLink link, bool towardServer)
        {
            this.link = link;
            this.towardServer = towardServer;
        }

        /// <inheritdoc/>
        protected internal override void Send(byte[] dataBuffer, int amount)
        {
            link.Enqueue(dataBuffer, amount, towardServer);
        }

        /// <summary>Sends bytes which did not come from a <see cref="Message"/>, for testing what a peer does with
        /// input it would never have produced itself.</summary>
        /// <param name="data">The exact bytes to deliver.</param>
        internal void SendRaw(byte[] data)
        {
            link.Enqueue(data, data.Length, towardServer);
        }

        /// <inheritdoc/>
        public override string ToString() => towardServer ? "loopback server" : "loopback client";
    }

    /// <summary>A server transport which accepts a single <see cref="LoopbackClient"/>.</summary>
    internal class LoopbackServer : IServer
    {
        /// <inheritdoc/>
        public event EventHandler<ConnectedEventArgs> Connected;
        /// <inheritdoc/>
        public event EventHandler<DataReceivedEventArgs> DataReceived;
        /// <inheritdoc/>
        public event EventHandler<Transports.DisconnectedEventArgs> Disconnected;

        /// <inheritdoc/>
        public ushort Port { get; private set; }
        /// <summary>Whether a connect packet from the already connected client reaches the server rather than being dropped.</summary>
        /// <remarks>The built-in transports drop these, but others (such as the Steam transport) pass them on to the server.</remarks>
        internal bool PassesRepeatedConnects { get; set; }

        /// <summary>The link to send and receive data over.</summary>
        private readonly LoopbackLink link;
        /// <summary>The connection to the client, if one has been established.</summary>
        private LoopbackConnection connection;
        /// <summary>Whether or not the transport is accepting data.</summary>
        private bool isRunning;

        /// <summary>Initializes the transport.</summary>
        /// <param name="link">The link to send and receive data over.</param>
        internal LoopbackServer(LoopbackLink link)
        {
            this.link = link;
        }

        /// <inheritdoc/>
        public void Start(ushort port)
        {
            Port = port;
            connection = null;
            isRunning = true;
        }

        /// <inheritdoc/>
        public void Poll()
        {
            if (!isRunning)
                return;

            foreach (byte[] data in link.TakeArrived(true))
            {
                // Mirrors UdpServer, where a connect packet from an already known sender is dropped rather than handled again
                if (LoopbackLink.HeaderOf(data) == MessageHeader.Connect)
                {
                    if (connection == null)
                    {
                        connection = new LoopbackConnection(link, false);
                        Connected?.Invoke(this, new ConnectedEventArgs(connection));
                    }
                    else if (!PassesRepeatedConnects)
                        continue;
                }

                if (connection != null && !connection.IsNotConnected)
                    DataReceived?.Invoke(this, new DataReceivedEventArgs(data, data.Length, connection));
            }
        }

        /// <inheritdoc/>
        public void Close(Connection connection)
        {
            if (ReferenceEquals(this.connection, connection))
                this.connection = null;
        }

        /// <inheritdoc/>
        public void Shutdown()
        {
            isRunning = false;
            connection = null;
        }

        /// <summary>Invokes the <see cref="Disconnected"/> event, simulating a disconnection detected by the transport.</summary>
        /// <param name="reason">The reason for the disconnection.</param>
        internal void SimulateTransportDisconnect(DisconnectReason reason)
        {
            if (connection != null)
                Disconnected?.Invoke(this, new Transports.DisconnectedEventArgs(connection, reason));
        }
    }

    /// <summary>A client transport which connects to a <see cref="LoopbackServer"/>.</summary>
    internal class LoopbackClient : IClient
    {
        /// <inheritdoc/>
        public event EventHandler Connected;
        /// <inheritdoc/>
        public event EventHandler ConnectionFailed;
        /// <inheritdoc/>
        public event EventHandler<DataReceivedEventArgs> DataReceived;
        /// <inheritdoc/>
        public event EventHandler<Transports.DisconnectedEventArgs> Disconnected;

        /// <summary>The host address which makes <see cref="Connect"/> report a failure, for testing that path.</summary>
        internal const string UnreachableHostAddress = "unreachable";

        /// <summary>The link to send and receive data over.</summary>
        private readonly LoopbackLink link;
        /// <summary>The connection to the server, if one has been established.</summary>
        private LoopbackConnection connection;

        /// <summary>Initializes the transport.</summary>
        /// <param name="link">The link to send and receive data over.</param>
        internal LoopbackClient(LoopbackLink link)
        {
            this.link = link;
        }

        /// <inheritdoc/>
        public bool Connect(string hostAddress, out Connection connection, out string connectError)
        {
            if (hostAddress == UnreachableHostAddress)
            {
                connection = null;
                connectError = $"Invalid host address '{hostAddress}'!";
                return false;
            }

            connectError = null;
            connection = this.connection = new LoopbackConnection(link, true);
            Connected?.Invoke(this, EventArgs.Empty);
            return true;
        }

        /// <inheritdoc/>
        public void Poll()
        {
            foreach (byte[] data in link.TakeArrived(false))
            {
                if (connection != null && !connection.IsNotConnected)
                    DataReceived?.Invoke(this, new DataReceivedEventArgs(data, data.Length, connection));
            }
        }

        /// <inheritdoc/>
        public void Disconnect()
        {
            connection = null;
        }

        /// <summary>Invokes the <see cref="ConnectionFailed"/> event, simulating a failure detected by the transport.</summary>
        internal void SimulateConnectionFailed()
        {
            ConnectionFailed?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Invokes the <see cref="Disconnected"/> event, simulating a disconnection detected by the transport.</summary>
        /// <param name="reason">The reason for the disconnection.</param>
        internal void SimulateTransportDisconnect(DisconnectReason reason)
        {
            if (connection != null)
                Disconnected?.Invoke(this, new Transports.DisconnectedEventArgs(connection, reason));
        }
    }
}
