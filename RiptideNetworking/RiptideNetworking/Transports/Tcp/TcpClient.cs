// This file is provided under The MIT License as part of RiptideNetworking.
// Copyright (c) Tom Weiland
// For additional information please see the included LICENSE.md file or view it on GitHub:
// https://github.com/RiptideNetworking/Riptide/blob/main/LICENSE.md

using Riptide.Utils;
using System;
using System.Net;
using System.Net.Sockets;

namespace Riptide.Transports.Tcp
{
    /// <summary>A client which can connect to a <see cref="TcpServer"/>.</summary>
    public class TcpClient : TcpPeer, IClient
    {
        /// <inheritdoc/>
        public event EventHandler Connected;
        /// <inheritdoc/>
        public event EventHandler ConnectionFailed;
        /// <inheritdoc/>
        public event EventHandler<DataReceivedEventArgs> DataReceived;

        /// <summary>The connection to the server.</summary>
        private TcpConnection tcpConnection;

        /// <summary>Initializes the transport.</summary>
        /// <param name="socketBufferSize">How big the socket's send and receive buffers should be.</param>
        public TcpClient(int socketBufferSize = DefaultSocketBufferSize) : base(socketBufferSize) { }

        /// <inheritdoc/>
        /// <remarks>Expects the host address to consist of an IP and port, separated by a colon. For example: <c>127.0.0.1:7777</c>.</remarks>
        public bool Connect(string hostAddress, out Connection connection, out string connectError)
        {
            connectError = HostAddress.InvalidFormatError(hostAddress);
            if (!HostAddress.TryParse(hostAddress, out string host, out ushort port) || !IPAddress.TryParse(host, out IPAddress ip))
            {
                connection = null;
                return false;
            }

            PrepareBuffers();

            IPEndPoint remoteEndPoint = new IPEndPoint(ip, port);
            socket = new Socket(SocketType.Stream, ProtocolType.Tcp)
            {
                SendBufferSize = socketBufferSize,
                ReceiveBufferSize = socketBufferSize,
                NoDelay = true,
            };
            
            try
            {
                socket.Connect(remoteEndPoint); // TODO: do something about the fact that this is a blocking call
            }
            catch (SocketException)
            {
                // The connection failed, but invoking the transports ConnectionFailed event from
                // inside this method will cause problems, so we're just goint to eat the exception,
                // call OnConnected(), and let Riptide detect that no connection was established.
            }

            connection = tcpConnection = new TcpConnection(socket, remoteEndPoint, this);
            OnConnected();
            return true;
        }

        /// <inheritdoc/>
        public void Poll()
        {
            if (tcpConnection != null)
                tcpConnection.Receive();
        }

        /// <inheritdoc/>
        public void Disconnect()
        {
            socket.Close();
            tcpConnection = null;
        }

        /// <summary>Invokes the <see cref="Connected"/> event.</summary>
        protected virtual void OnConnected()
        {
            Connected?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Invokes the <see cref="ConnectionFailed"/> event.</summary>
        protected virtual void OnConnectionFailed()
        {
            ConnectionFailed?.Invoke(this, EventArgs.Empty);
        }

        /// <inheritdoc/>
        protected internal override void OnDataReceived(int amount, TcpConnection fromConnection)
        {
            DataReceived?.Invoke(this, new DataReceivedEventArgs(ReceiveBuffer, amount, fromConnection));
        }
    }
}
