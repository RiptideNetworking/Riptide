using System;
using System.Collections.Generic;
using Xunit;
using PriorityQueue = Riptide.Utils.PriorityQueue<string, long>;

namespace Riptide.Tests
{
    /// <summary>Tests for <see cref="Riptide.Utils.PriorityQueue{TElement, TPriority}"/>, which orders the delayed
    /// events that drive heartbeats and reliable resends.</summary>
    public class PriorityQueueTests
    {
        [Fact]
        public void ElementsComeOutInPriorityOrder()
        {
            PriorityQueue queue = new PriorityQueue();
            queue.Enqueue("third", 30);
            queue.Enqueue("first", 10);
            queue.Enqueue("second", 20);

            Assert.Equal("first", queue.Dequeue());
            Assert.Equal("second", queue.Dequeue());
            Assert.Equal("third", queue.Dequeue());
            Assert.Equal(0, queue.Count);
        }

        /// <summary>The queue holds far more delayed events than its starting capacity during a busy moment, so it
        /// has to keep its ordering across a resize.</summary>
        [Fact]
        public void OrderingHoldsAcrossResizesAndRandomInput()
        {
            PriorityQueue queue = new PriorityQueue();
            Random random = new Random(1234);

            for (int i = 0; i < 5000; i++)
                queue.Enqueue(i.ToString(), random.Next(0, 1000));

            Assert.Equal(5000, queue.Count);

            long previousPriority = long.MinValue;
            for (int i = 0; i < 5000; i++)
            {
                Assert.True(queue.TryDequeue(out string _, out long priority));
                Assert.True(priority >= previousPriority, $"Priority {priority} came out after {previousPriority}!");
                previousPriority = priority;
            }

            Assert.Equal(0, queue.Count);
        }

        [Fact]
        public void PeekingReturnsTheNextElementWithoutRemovingIt()
        {
            PriorityQueue queue = new PriorityQueue();
            queue.Enqueue("later", 20);
            queue.Enqueue("sooner", 10);

            Assert.Equal("sooner", queue.Peek());
            Assert.Equal(10, queue.PeekPriority());
            Assert.Equal(2, queue.Count);
        }

        /// <summary>An empty queue has to refuse rather than hand back whatever is left in its array. Peer.Update
        /// guards its own calls, but a silent wrong answer here would corrupt the queue for everything else.</summary>
        [Fact]
        public void AnEmptyQueue_RefusesToDequeueOrPeek()
        {
            PriorityQueue queue = new PriorityQueue();

            Assert.Throws<InvalidOperationException>(() => queue.Dequeue());
            Assert.Throws<InvalidOperationException>(() => queue.Peek());
            Assert.Throws<InvalidOperationException>(() => queue.PeekPriority());
        }

        [Fact]
        public void ADrainedQueue_RefusesToDequeueAndStaysUsable()
        {
            PriorityQueue queue = new PriorityQueue();
            queue.Enqueue("only", 1);
            Assert.Equal("only", queue.Dequeue());

            Assert.Throws<InvalidOperationException>(() => queue.Dequeue());
            Assert.Equal(0, queue.Count); // The failed dequeue must not have driven the count negative

            queue.Enqueue("next", 2);
            Assert.Equal(1, queue.Count);
            Assert.Equal("next", queue.Dequeue());
        }

        [Fact]
        public void TryDequeue_ReportsFailureOnAnEmptyQueueInsteadOfThrowing()
        {
            PriorityQueue queue = new PriorityQueue();

            Assert.False(queue.TryDequeue(out string element, out long priority));
            Assert.Null(element);
            Assert.Equal(0, priority);
            Assert.Equal(0, queue.Count);
        }

        [Fact]
        public void Clear_EmptiesTheQueueButLeavesItUsable()
        {
            PriorityQueue queue = new PriorityQueue();
            queue.Enqueue("a", 1);
            queue.Enqueue("b", 2);

            queue.Clear();

            Assert.Equal(0, queue.Count);
            Assert.Throws<InvalidOperationException>(() => queue.Peek());

            queue.Enqueue("c", 3);
            Assert.Equal("c", queue.Dequeue());
        }

        [Fact]
        public void EqualPrioritiesAreAllReturned()
        {
            PriorityQueue queue = new PriorityQueue();
            for (int i = 0; i < 20; i++)
                queue.Enqueue(i.ToString(), 5);

            HashSet<string> returned = new HashSet<string>();
            while (queue.Count > 0)
                returned.Add(queue.Dequeue());

            Assert.Equal(20, returned.Count);
        }

        [Fact]
        public void ACustomComparerDecidesTheOrdering()
        {
            Riptide.Utils.PriorityQueue<string, long> queue =
                new Riptide.Utils.PriorityQueue<string, long>(Comparer<long>.Create((a, b) => b.CompareTo(a)));

            queue.Enqueue("low", 10);
            queue.Enqueue("high", 30);
            queue.Enqueue("middle", 20);

            Assert.Equal("high", queue.Dequeue());
            Assert.Equal("middle", queue.Dequeue());
            Assert.Equal("low", queue.Dequeue());
        }
    }
}
