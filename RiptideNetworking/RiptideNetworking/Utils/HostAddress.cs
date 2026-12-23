// This file is provided under The MIT License as part of RiptideNetworking.
// Copyright (c) Tom Weiland
// For additional information please see the included LICENSE.md file or view it on GitHub:
// https://github.com/RiptideNetworking/Riptide/blob/main/LICENSE.md

namespace Riptide.Utils
{
    /// <summary>Parses host addresses, which consist of a host and a port separated by a colon.</summary>
    internal static class HostAddress
    {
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

        /// <summary>Creates the error message for a host address that isn't in a valid format.</summary>
        /// <param name="hostAddress">The invalid host address.</param>
        /// <returns>The error message.</returns>
        internal static string InvalidFormatError(string hostAddress) => $"Invalid host address '{hostAddress}'! Host and port should be separated by a colon, for example: '127.0.0.1:7777' or '[::1]:7777'.";
    }
}
