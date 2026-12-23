using Riptide.Utils;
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
    }
}
