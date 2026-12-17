#if NETCOREAPP
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Vostok.Logging.Abstractions;
using Vostok.ZooKeeper.Client.Abstractions;
using Vostok.ZooKeeper.Client.Abstractions.Model;

namespace Vostok.ZooKeeper.Client.Tests
{
    [TestFixture, NonParallelizable]
    internal class ZooKeeperLogging_AllocationBenchmark : TestsBase
    {
        [Test, Explicit("Allocation benchmark: select this test manually and run in Release with a local ZooKeeper ensemble.")]
        public async Task Disabled_debug_allocations()
        {
            var sink = new Sink();
            var settings = new ZooKeeperClientSettings(Ensemble.ConnectionString)
            {
                Timeout = DefaultTimeout,
                LoggingLevel = LogLevel.Info
            };
            using (var client = new ZooKeeperClient(settings, sink))
            {
                var path = "/logging-benchmark-" + Guid.NewGuid().ToString("N");
                (await client.CreateAsync(path, CreateMode.Ephemeral, new byte[1024]).ConfigureAwait(false)).EnsureSuccess();
                for (var i = 0; i < 1000; i++)
                    (await client.GetDataAsync(path).ConfigureAwait(false)).EnsureSuccess();

                const int iterations = 10000;
                var watch = new Stopwatch();
                // Replies and logging run on worker threads. Count allocations across the
                // process rather than only on the test's current continuation thread.
                var before = GC.GetTotalAllocatedBytes(true);
                watch.Start();
                for (var i = 0; i < iterations; i++)
                    (await client.GetDataAsync(path).ConfigureAwait(false)).EnsureSuccess();
                watch.Stop();
                var allocated = GC.GetTotalAllocatedBytes(true) - before;
                TestContext.Progress.WriteLine($"Runtime: {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}");
                TestContext.Progress.WriteLine($"Reads: {iterations}; process bytes: {allocated}; bytes/read: {(double)allocated / iterations:F2}; elapsed: {watch.ElapsedMilliseconds} ms");
                Assert.That(sink.DebugEvents, Is.Zero);
            }
        }

        private sealed class Sink : ILog
        {
            public int DebugEvents;
            public void Log(LogEvent @event)
            {
                if (@event.Level == LogLevel.Debug)
                    Interlocked.Increment(ref DebugEvents);
            }

            public bool IsEnabledFor(LogLevel level) => level >= LogLevel.Info;
            public ILog ForContext(string context) => this;
        }
    }
}
#endif
