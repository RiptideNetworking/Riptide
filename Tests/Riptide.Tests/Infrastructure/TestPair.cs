using Riptide.Utils;
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Reflection;

namespace Riptide.Tests.Infrastructure
{
    /// <summary>A server and client joined by a <see cref="LoopbackLink"/>, updated by hand.</summary>
    /// <remarks>
    ///   Riptide keeps static state (the message pool and the active peer count), so every test which starts a peer
    ///   must dispose its pair. Disposal is also what returns the pool to its idle size for the next test.
    /// </remarks>
    internal class TestPair : IDisposable
    {
        /// <summary>The link the pair communicates over.</summary>
        internal readonly LoopbackLink Link;
        /// <summary>The server.</summary>
        internal readonly Server Server;
        /// <summary>The client.</summary>
        internal readonly Client Client;

        /// <summary>The server's connection to the client. Null until the client connects.</summary>
        internal Connection ServerToClient { get; private set; }
        /// <summary>The client's connection to the server. Null until the client connects.</summary>
        internal Connection ClientToServer => Client.Connection;

        /// <summary>The reasons for which the server has seen a client disconnect, in order.</summary>
        internal readonly List<DisconnectReason> ServerDisconnectReasons = new List<DisconnectReason>();
        /// <summary>The reasons for which the client has been disconnected, in order.</summary>
        internal readonly List<DisconnectReason> ClientDisconnectReasons = new List<DisconnectReason>();

        /// <summary>Whether the pair has already been disposed.</summary>
        private bool isDisposed;

        /// <summary>Creates an unstarted pair.</summary>
        internal TestPair()
        {
            Link = new LoopbackLink();
            Server = new Server(Link.Server, "TEST SERVER");
            Client = new Client(Link.Client, "TEST CLIENT");

            Server.ClientConnected += (s, e) => ServerToClient = e.Client;
            Server.ClientDisconnected += (s, e) => ServerDisconnectReasons.Add(e.Reason);
            Client.Disconnected += (s, e) => ClientDisconnectReasons.Add(e.Reason);
        }

        /// <summary>Starts the server and connects the client to it.</summary>
        /// <param name="maxClientCount">The maximum number of clients the server should allow.</param>
        /// <param name="connectMessage">Data to send along with the connection attempt.</param>
        /// <returns>The started, connected pair.</returns>
        /// <exception cref="InvalidOperationException">The connection was not established.</exception>
        internal TestPair Connect(ushort maxClientCount = 4, Message connectMessage = null)
        {
            Start(maxClientCount);
            BeginConnect(connectMessage);

            if (!PumpUntil(() => Client.IsConnected && ServerToClient != null))
                throw new InvalidOperationException("The client never finished connecting to the server!");

            return this;
        }

        /// <summary>Starts the server without connecting the client.</summary>
        /// <param name="maxClientCount">The maximum number of clients the server should allow.</param>
        internal void Start(ushort maxClientCount = 4)
        {
            Server.Start(1, maxClientCount, useMessageHandlers: false);
        }

        /// <summary>Begins a connection attempt without waiting for it to finish.</summary>
        /// <param name="connectMessage">Data to send along with the connection attempt.</param>
        /// <returns>Whether or not a connection attempt will be made.</returns>
        internal bool BeginConnect(Message connectMessage = null)
        {
            return Client.Connect("loopback", maxConnectionAttempts: 5, message: connectMessage, useMessageHandlers: false);
        }

        /// <summary>Updates the server and then the client, the given number of times.</summary>
        /// <param name="rounds">How many times to update each peer.</param>
        internal void Pump(int rounds = 4)
        {
            for (int i = 0; i < rounds; i++)
            {
                Server.Update();
                Client.Update();
            }
        }

        /// <summary>Updates both peers until the given condition holds.</summary>
        /// <param name="condition">The condition to wait for.</param>
        /// <param name="maxRounds">How many rounds to give up after.</param>
        /// <param name="sleepMs">How long to wait between rounds. Needed only where real time has to pass, such as
        /// for a reliable resend to come due.</param>
        /// <returns>Whether or not the condition came to hold.</returns>
        internal bool PumpUntil(Func<bool> condition, int maxRounds = 100, int sleepMs = 0)
        {
            for (int i = 0; i < maxRounds; i++)
            {
                if (condition())
                    return true;

                Pump(1);
                if (sleepMs > 0)
                    System.Threading.Thread.Sleep(sleepMs);
            }

            return condition();
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (isDisposed)
                return;

            isDisposed = true;
            Client.Disconnect();
            Server.Stop();
            Link.ClearInFlight();
        }
    }

    /// <summary>Helpers shared by the test suite.</summary>
    internal static class TestHelper
    {
        /// <summary>Routes Riptide's log output away from the test console.</summary>
        /// <remarks>Errors and warnings are still collected so that a test can assert on them.</remarks>
        internal static readonly List<string> LoggedWarningsAndErrors = new List<string>();

        /// <summary>Whether the logger has been set up yet.</summary>
        private static bool isLoggerInitialized;

        /// <summary>Silences Riptide's logging, collecting warnings and errors instead of printing them.</summary>
        internal static void SilenceLogging()
        {
            if (isLoggerInitialized)
                return;

            isLoggerInitialized = true;
            RiptideLogger.Initialize(
                text => { },
                text => { },
                text => LoggedWarningsAndErrors.Add(text),
                text => LoggedWarningsAndErrors.Add(text),
                false);
        }

        /// <summary>Finds a loopback port which nothing is currently bound to.</summary>
        /// <param name="protocol">The protocol the port is needed for.</param>
        /// <returns>The port.</returns>
        internal static ushort FindFreePort(ProtocolType protocol)
        {
            SocketType socketType = protocol == ProtocolType.Tcp ? SocketType.Stream : SocketType.Dgram;
            using (Socket socket = new Socket(AddressFamily.InterNetwork, socketType, protocol))
            {
                socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
                return (ushort)((IPEndPoint)socket.LocalEndPoint).Port;
            }
        }

        /// <summary>Reads a private or internal instance field.</summary>
        /// <typeparam name="T">The type of the field.</typeparam>
        /// <param name="instance">The object to read the field from.</param>
        /// <param name="name">The name of the field.</param>
        /// <returns>The field's value.</returns>
        internal static T GetField<T>(object instance, string name)
        {
            FieldInfo field = instance.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            if (field == null)
                throw new ArgumentException($"'{instance.GetType().Name}' has no field named '{name}'!", nameof(name));

            return (T)field.GetValue(instance);
        }

        /// <summary>Reads a private or internal static field.</summary>
        /// <typeparam name="T">The type of the field.</typeparam>
        /// <param name="type">The type to read the field from.</param>
        /// <param name="name">The name of the field.</param>
        /// <returns>The field's value.</returns>
        internal static T GetStaticField<T>(Type type, string name)
        {
            FieldInfo field = type.GetField(name, BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Public);
            if (field == null)
                throw new ArgumentException($"'{type.Name}' has no static field named '{name}'!", nameof(name));

            return (T)field.GetValue(null);
        }
    }
}
