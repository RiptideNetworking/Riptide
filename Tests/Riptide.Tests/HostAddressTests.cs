using Riptide.Transports.Udp;
using Riptide.Utils;
using System;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Xunit;

namespace Riptide.Tests
{
    /// <summary>Tests for <see cref="HostAddress"/>, which turns the string passed to <see cref="Client.Connect"/> into something a transport can connect to.</summary>
    public class HostAddressTests
    {
        /// <summary>The port always follows the last colon, and whatever comes before it is the host, minus any
        /// brackets around an IPv6 address.</summary>
        [Theory]
        [InlineData("127.0.0.1:7777", "127.0.0.1", 7777)]
        [InlineData("[::1]:7777", "::1", 7777)]
        [InlineData("::1:7777", "::1", 7777)]
        [InlineData("[fe80::1%3]:7777", "fe80::1%3", 7777)]
        [InlineData("localhost:7777", "localhost", 7777)]
        [InlineData("play.example.com:65535", "play.example.com", 65535)]
        public void ValidHostAddressesSplitIntoHostAndPort(string hostAddress, string expectedHost, int expectedPort)
        {
            Assert.True(HostAddress.TryParse(hostAddress, out string host, out ushort port));
            Assert.Equal(expectedHost, host);
            Assert.Equal(expectedPort, port);
        }

        /// <summary>A missing host or port, or a port that doesn't fit in a ushort, has to be rejected rather than
        /// produce a connection attempt to the wrong place.</summary>
        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("127.0.0.1")]
        [InlineData("localhost")]
        [InlineData(":7777")]
        [InlineData("127.0.0.1:")]
        [InlineData("127.0.0.1:65536")]
        [InlineData("[::1]")]
        [InlineData("[::1]7777")]
        [InlineData("[]:7777")]
        public void InvalidHostAddressesAreRejected(string hostAddress)
        {
            Assert.False(HostAddress.TryParse(hostAddress, out _, out _));
        }

        /// <summary>An IP address needs no lookup, so it has to come back exactly as given.</summary>
        [Theory]
        [InlineData("127.0.0.1:7777", "127.0.0.1")]
        [InlineData("[::1]:7777", "::1")]
        public void IPAddressesResolveToThemselves(string hostAddress, string expectedIP)
        {
            Assert.True(HostAddress.TryResolve(hostAddress, out IPAddress[] addresses, out ushort port, out string error), error);
            Assert.Equal(new[] { IPAddress.Parse(expectedIP) }, addresses);
            Assert.Equal(7777, port);
        }

        /// <summary>localhost usually resolves to both ::1 and 127.0.0.1, and IPv4 must come first since a server
        /// that only accepts IPv4 would otherwise leave a UDP client waiting for a timeout.</summary>
        [Fact]
        public void HostNamesResolveWithIPv4First()
        {
            Assert.True(HostAddress.TryResolve("localhost:7777", out IPAddress[] addresses, out _, out string error), error);
            Assert.Equal(IPAddress.Loopback, addresses[0]);
        }

        /// <summary>Addresses that the socket mode can't connect to have to be rejected up front with an explanation.</summary>
        [Theory]
        [InlineData("[::1]:7777", SocketMode.IPv4Only)]
        [InlineData("127.0.0.1:7777", SocketMode.IPv6Only)]
        public void AddressesTheSocketModeDisallowsAreRejected(string hostAddress, SocketMode mode)
        {
            Assert.False(HostAddress.TryResolve(hostAddress, out _, out _, out string error, mode));
            Assert.Contains("only mode", error);
        }

        /// <summary>The .invalid top-level domain is reserved and never resolves, which has to produce an error rather
        /// than an exception.</summary>
        [Fact]
        public void UnresolvableHostsProduceAnError()
        {
            Assert.False(HostAddress.TryResolve("riptide.invalid:7777", out _, out _, out string error));
            Assert.Contains("riptide.invalid", error);
        }

        /// <summary>The result is meant to be combined with a port and passed to <see cref="Client.Connect"/>, which has to
        /// work even for IPv6, where nothing puts brackets around the address.</summary>
        [Theory]
        [InlineData("localhost", "127.0.0.1")]
        [InlineData("127.0.0.1", "127.0.0.1")]
        [InlineData("::1", "::1")]
        public async Task ResolvingAsyncProducesAConnectableIPAddress(string host, string expectedIP)
        {
            IPAddress resolved = await HostAddress.ResolveAsync(host);

            Assert.Equal(IPAddress.Parse(expectedIP), resolved);
            Assert.True(HostAddress.TryResolve($"{resolved}:7777", out IPAddress[] addresses, out ushort port, out string error), error);
            Assert.Equal(new[] { resolved }, addresses);
            Assert.Equal(7777, port);
        }

        /// <summary>Resolving asynchronously can't report failures through a return value, so they have to throw instead.</summary>
        [Fact]
        public async Task ResolvingAsyncThrowsWhenNoAddressCanBeProduced()
        {
            await Assert.ThrowsAnyAsync<SocketException>(() => HostAddress.ResolveAsync("riptide.invalid"));
            await Assert.ThrowsAsync<SocketException>(() => HostAddress.ResolveAsync("::1", SocketMode.IPv4Only));
        }
    }
}
