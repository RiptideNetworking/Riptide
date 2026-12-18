using Riptide.Tests.Infrastructure;
using System.Collections.Generic;
using Xunit;

namespace Riptide.Tests
{
    /// <summary>Tests for the static message pool, which every peer in the process shares.</summary>
    public class MessagePoolTests
    {
        /// <summary>Initializes the tests.</summary>
        public MessagePoolTests() => TestHelper.SilenceLogging();

        /// <summary>Reads how many instances are currently sitting in the pool.</summary>
        /// <returns>The number of pooled instances.</returns>
        private static int PooledInstances()
        {
            return TestHelper.GetStaticField<List<Message>>(typeof(Message), "pool").Count;
        }

        /// <summary>A peer which has just started should not have to allocate a message the first time it sends one.
        /// The pool is topped up on start rather than only being trimmed on stop.</summary>
        [Fact]
        public void StartingAPeerStocksThePool()
        {
            Message.TrimPool(); // Empties the pool outright while no peer is running
            Assert.Equal(0, PooledInstances());

            using (TestPair pair = new TestPair())
            {
                pair.Start();
                Assert.Equal(Message.InstancesPerPeer, PooledInstances());

                pair.BeginConnect();
                pair.PumpUntil(() => pair.Client.IsConnected);

                // Two peers are running now, though some instances are checked out mid handshake
                Assert.True(PooledInstances() <= Message.InstancesPerPeer * 2);
            }
        }

        [Fact]
        public void StoppingEveryPeerEmptiesThePool()
        {
            using (TestPair pair = new TestPair().Connect())
            {
                Assert.True(PooledInstances() > 0);
            }

            Assert.Equal(0, PooledInstances());
        }

        [Fact]
        public void PoolingHandsTheSameInstanceBackOut()
        {
            Message message = Message.Create();
            message.Release();

            Message reused = Message.Create();

            Assert.Same(message, reused);

            reused.Release();
        }

        /// <summary>Sending releases the message by default, so holding onto one afterwards means reading whatever
        /// the next user of that instance wrote.</summary>
        [Fact]
        public void SendingReleasesTheMessageUnlessToldOtherwise()
        {
            using (TestPair pair = new TestPair().Connect())
            {
                Message released = Message.Create(MessageSendMode.Unreliable, 1);
                pair.ClientToServer.Send(released);

                Message next = Message.Create();
                Assert.Same(released, next); // It went straight back into the pool
                next.Release();

                Message kept = Message.Create(MessageSendMode.Unreliable, 1);
                pair.ClientToServer.Send(kept, shouldRelease: false);

                Message other = Message.Create();
                Assert.NotSame(kept, other);
                other.Release();
                kept.Release();
            }
        }

        [Fact]
        public void ChangingTheMaxPayloadSizeClearsThePool()
        {
            Message message = Message.Create();
            message.Release();
            Assert.True(PooledInstances() > 0);

            int originalPayloadSize = Message.MaxPayloadSize;
            try
            {
                Message.MaxPayloadSize = 400;

                // Pooled instances were sized against the old value, so keeping them would corrupt later sends
                Assert.Equal(0, PooledInstances());
            }
            finally
            {
                Message.MaxPayloadSize = originalPayloadSize;
            }
        }
    }
}
