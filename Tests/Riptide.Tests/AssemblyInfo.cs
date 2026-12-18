using Xunit;

// Riptide keeps static state in Message.pool, Message.MaxSize and Peer.ActiveCount, all of which tests
// start peers against. Running test classes in parallel would let them corrupt each other's setup
[assembly: CollectionBehavior(DisableTestParallelization = true)]
