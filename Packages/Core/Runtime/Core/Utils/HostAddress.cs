// This file is provided under The MIT License as part of RiptideNetworking.
// Copyright (c) Tom Weiland
// For additional information please see the included LICENSE.md file or view it on GitHub:
// https://github.com/RiptideNetworking/Riptide/blob/main/LICENSE.md

using Riptide.Transports.Udp;
using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace Riptide.Utils
{
    /// <summary>Parses host addresses, which consist of a host and a port separated by a colon, and resolves the host names in them to IP addresses.</summary>
    public static class HostAddress
    {
        /// <summary>Resolves <paramref name="host"/> to an IP address without blocking.</summary>
        /// <param name="host">The host name to resolve, without a port. For example: <c>localhost</c> or <c>play.example.com</c>. An IP is returned as is.</param>
        /// <param name="mode">Which kind of IP address to pick. If the host has both kinds and this is set to <see cref="SocketMode.Both"/>, an IPv4 address is picked.</param>
        /// <returns>The IP address to connect to.</returns>
        /// <remarks>
        ///   <see cref="Client.Connect"/> resolves host names itself, but it blocks while doing so, which can freeze the application for seconds if the DNS lookup is slow.
        ///   Awaiting this method first and passing the result to <see cref="Client.Connect"/> along with the port avoids that.
        /// </remarks>
        /// <exception cref="SocketException">The host couldn't be resolved, or it has no IP address that <paramref name="mode"/> allows.</exception>
        public static async Task<IPAddress> ResolveAsync(string host, SocketMode mode = SocketMode.Both)
        {
            IPAddress[] addresses = IPAddress.TryParse(host, out IPAddress ip) ? new[] { ip } : await Dns.GetHostAddressesAsync(host).ConfigureAwait(false);
            addresses = Prioritize(addresses, mode);
            if (addresses.Length == 0)
                throw new SocketException((int)SocketError.AddressFamilyNotSupported);

            return addresses[0];
        }

        /// <summary>Splits <paramref name="hostAddress"/> into its host and port and finds the IP addresses the host refers to, blocking if that requires a DNS lookup.</summary>
        /// <param name="hostAddress">The host address to resolve.</param>
        /// <param name="addresses">The IP addresses <paramref name="mode"/> allows, in the order they should be tried.</param>
        /// <param name="port">The port.</param>
        /// <param name="error">Why no usable IP address was found, if none was.</param>
        /// <param name="mode">Which kinds of IP address are allowed.</param>
        /// <returns>Whether at least one usable IP address was found.</returns>
        internal static bool TryResolve(string hostAddress, out IPAddress[] addresses, out ushort port, out string error, SocketMode mode = SocketMode.Both)
        {
            addresses = null;
            if (!TryParse(hostAddress, out string host, out port))
            {
                error = InvalidFormatError(hostAddress);
                return false;
            }

            if (IPAddress.TryParse(host, out IPAddress ip))
                addresses = new[] { ip };
            else
            {
                try
                {
                    addresses = Dns.GetHostAddresses(host);
                }
                catch (Exception ex) when (ex is SocketException || ex is ArgumentException)
                {
                    error = $"Could not resolve host '{host}'! {ex.Message}";
                    return false;
                }
            }

            addresses = Prioritize(addresses, mode);
            if (addresses.Length == 0)
            {
                if (mode == SocketMode.IPv4Only)
                    error = $"'{host}' has no IPv4 address, and connecting to IPv6 addresses is not allowed when running in IPv4 only mode!";
                else if (mode == SocketMode.IPv6Only)
                    error = $"'{host}' has no IPv6 address, and connecting to IPv4 addresses is not allowed when running in IPv6 only mode!";
                else
                    error = $"Could not resolve host '{host}'!";

                return false;
            }

            error = null;
            return true;
        }

        /// <summary>Splits <paramref name="hostAddress"/> into its host and port, if possible.</summary>
        /// <param name="hostAddress">The host address to split.</param>
        /// <param name="host">The host, which may be an IP address or a host name.</param>
        /// <param name="port">The port.</param>
        /// <returns>Whether <paramref name="hostAddress"/> was in a valid format.</returns>
        internal static bool TryParse(string hostAddress, out string host, out ushort port)
        {
            host = null;
            port = 0;
            int portSeparator = hostAddress?.LastIndexOf(':') ?? -1;
            if (portSeparator <= 0)
                return false;

            // IPv6 addresses contain colons and can be wrapped in brackets to set them apart from the port, for example [::1]:7777
            if (hostAddress[0] == '[')
            {
                if (hostAddress[portSeparator - 1] != ']')
                    return false;

                host = hostAddress.Substring(1, portSeparator - 2);
            }
            else
                host = hostAddress.Substring(0, portSeparator); // Unbracketed IPv6 like ::1:7777 still works, since the port always follows the last colon

            return host.Length > 0 && ushort.TryParse(hostAddress.Substring(portSeparator + 1), out port);
        }

        /// <summary>Removes the IP addresses that <paramref name="mode"/> doesn't allow and moves IPv4 addresses to the front.</summary>
        /// <param name="addresses">The IP addresses to filter and sort.</param>
        /// <param name="mode">Which kinds of IP address are allowed.</param>
        /// <returns>The remaining IP addresses, in the order they should be tried.</returns>
        /// <remarks>Servers, firewalls, and port forwarding rules often don't accept IPv6, and a timeout is the only feedback for a wrong pick, so IPv4 goes first.</remarks>
        private static IPAddress[] Prioritize(IPAddress[] addresses, SocketMode mode)
        {
            if (mode == SocketMode.IPv4Only)
                return addresses.Where(address => address.AddressFamily == AddressFamily.InterNetwork).ToArray();
            if (mode == SocketMode.IPv6Only)
                return addresses.Where(address => address.AddressFamily == AddressFamily.InterNetworkV6).ToArray();

            return addresses.OrderBy(address => address.AddressFamily != AddressFamily.InterNetwork).ToArray(); // OrderBy is stable, so the resolver's order is kept within each family
        }

        /// <summary>Creates the error message for a host address that isn't in a valid format.</summary>
        /// <param name="hostAddress">The invalid host address.</param>
        /// <returns>The error message.</returns>
        private static string InvalidFormatError(string hostAddress) => $"Invalid host address '{hostAddress}'! Host and port should be separated by a colon, for example: '127.0.0.1:7777', '[::1]:7777' or 'localhost:7777'.";
    }
}
