using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Vostok.Logging.Abstractions;
using Vostok.ZooKeeper.Client.Helpers;
using Vostok.ZooKeeper.Client.Holder;

namespace Vostok.ZooKeeper.Client.Tests
{
    [TestFixture]
    internal class ZooKeeperLogging_Tests
    {
        private readonly List<IDisposable> registrations = new List<IDisposable>();
        private ZooKeeperLogRegistry registry;
        private ZooKeeperLogRegistry Consumer => registry;

        [SetUp]
        public void SetUp() => registry = new ZooKeeperLogRegistry();

        [TearDown]
        public void Cleanup()
        {
            foreach (var registration in registrations)
                registration.Dispose();
            registrations.Clear();
            Assert.That(Consumer.IsEnabled(TraceLevel.Verbose), Is.False, "No disposed owner should be retained.");
        }

        private IDisposable Register(ILog log)
        {
            var result = registry.Register(log);
            registrations.Add(result);
            return result;
        }

        [TestCase(TraceLevel.Verbose, LogLevel.Debug)]
        [TestCase(TraceLevel.Info, LogLevel.Info)]
        [TestCase(TraceLevel.Warning, LogLevel.Warn)]
        [TestCase(TraceLevel.Error, LogLevel.Error)]
        public void Adapter_maps_levels_and_preserves_messages_and_exceptions(TraceLevel severity, LogLevel expected)
        {
            var sink = new RecordingLog();
            var consumer = new ZooKeeperLogConsumer(sink);
            var error = new InvalidOperationException("diagnostic");
            Assert.That(consumer.IsEnabled(severity), Is.True);
            consumer.Log(severity, "source", "{payload}", error);
            var message = sink.Events.Single();
            Assert.That(message.Level, Is.EqualTo(expected));
            Assert.That(message.MessageTemplate, Is.EqualTo("{{payload}}"));
            Assert.That(message.Exception, Is.SameAs(error));
        }

        [Test]
        public void Adapter_skips_disabled_levels_and_off()
        {
            var sink = new RecordingLog();
            var consumer = new ZooKeeperLogConsumer(sink.WithMinimumLevel(LogLevel.Info));
            Assert.That(consumer.IsEnabled(TraceLevel.Verbose), Is.False);
            Assert.That(consumer.IsEnabled(TraceLevel.Off), Is.False);
            consumer.Log(TraceLevel.Verbose, "source", "disabled debug", null);
            consumer.Log(TraceLevel.Off, "source", "off", null);
            Assert.That(sink.Events, Is.Empty);
        }

        [TestCase(LogLevel.Debug, 3)]
        [TestCase(LogLevel.Info, 3)]
        [TestCase(LogLevel.Warn, 2)]
        [TestCase(LogLevel.Error, 1)]
        [TestCase(LogLevel.Fatal, 0)]
        public void Info_warn_error_respect_minimum_level(LogLevel minimum, int expectedCount)
        {
            var sink = new RecordingLog();
            Register(sink.WithMinimumLevel(minimum));
            var error = new InvalidOperationException("diagnostic");
            Consumer.Log(TraceLevel.Info, "source", "info", error);
            Consumer.Log(TraceLevel.Warning, "source", "warn", error);
            Consumer.Log(TraceLevel.Error, "source", "error", error);
            Assert.That(sink.Events.Count, Is.EqualTo(expectedCount));
            Assert.That(sink.Events.All(e => e.Exception == error && e.Level >= minimum), Is.True);
        }

        [Test]
        public void Initialization_runs_once_per_nonempty_period_and_consumer_stays_the_same()
        {
            var consumers = new List<ZooKeeperLogRegistry>();
            var localRegistry = new ZooKeeperLogRegistry(consumers.Add);
            using (localRegistry.Register(new RecordingLog()))
            using (localRegistry.Register(new RecordingLog()))
                Assert.That(consumers.Count, Is.EqualTo(1));
            using (localRegistry.Register(new RecordingLog()))
            {
                Assert.That(consumers.Count, Is.EqualTo(2));
                Assert.That(consumers[1], Is.SameAs(consumers[0]));
            }
        }

        [Test]
        public void Concurrent_first_registrations_do_not_install_a_stale_consumer()
        {
            using (var entered = new ManualResetEventSlim())
            using (var release = new ManualResetEventSlim())
            {
                var initialized = 0;
                var localRegistry = new ZooKeeperLogRegistry(consumer =>
                {
                    Interlocked.Increment(ref initialized);
                    entered.Set();
                    release.Wait();
                });
                var first = new RecordingLog();
                var second = new RecordingLog();
                var firstRegistration = Task.Run(() => localRegistry.Register(first.WithMinimumLevel(LogLevel.Info)));
                Task<IDisposable> secondRegistration;
                try
                {
                    Assert.That(entered.Wait(TimeSpan.FromSeconds(10)), Is.True);
                    secondRegistration = Task.Run(() => localRegistry.Register(second));
                }
                finally { release.Set(); }
                using (firstRegistration.GetAwaiter().GetResult())
                using (secondRegistration.GetAwaiter().GetResult())
                {
                    Assert.That(initialized, Is.EqualTo(1));
                    Assert.That(localRegistry.IsEnabled(TraceLevel.Verbose), Is.True);
                    localRegistry.Log(TraceLevel.Info, "source", "latest owner", null);
                    Assert.That(first.Events, Is.Empty);
                    Assert.That(second.Events.Count, Is.EqualTo(1));
                }
            }
        }

        [Test]
        public void Latest_registration_controls_level_and_routing_and_disposal_restores_previous_owner()
        {
            var first = new RecordingLog();
            var second = new RecordingLog();
            var third = new RecordingLog();
            var firstOwner = Register(first.WithMinimumLevel(LogLevel.Info));
            Assert.That(Consumer.IsEnabled(TraceLevel.Verbose), Is.False);
            var secondOwner = Register(second.WithMinimumLevel(LogLevel.Debug));
            Assert.That(Consumer.IsEnabled(TraceLevel.Verbose), Is.True);
            Consumer.Log(TraceLevel.Verbose, "source", "second", null);
            Assert.That(second.Events.Single().MessageTemplate, Is.EqualTo("second"));
            Assert.That(first.Events, Is.Empty);

            var thirdOwner = Register(third.WithMinimumLevel(LogLevel.Error));
            Assert.That(Consumer.IsEnabled(TraceLevel.Verbose), Is.False);
            Assert.That(Consumer.IsEnabled(TraceLevel.Info), Is.False);
            Consumer.Log(TraceLevel.Info, "source", "filtered", null);
            Consumer.Log(TraceLevel.Error, "source", "third", null);
            Assert.That(third.Events.Single().MessageTemplate, Is.EqualTo("third"));

            thirdOwner.Dispose();
            Assert.That(Consumer.IsEnabled(TraceLevel.Verbose), Is.True);
            Consumer.Log(TraceLevel.Verbose, "source", "second restored", null);
            Assert.That(second.Events.Last().MessageTemplate, Is.EqualTo("second restored"));
            thirdOwner.Dispose(); // Double disposal must not remove the restored owner.
            Assert.That(Consumer.IsEnabled(TraceLevel.Verbose), Is.True);

            secondOwner.Dispose();
            Assert.That(Consumer.IsEnabled(TraceLevel.Verbose), Is.False);
            Consumer.Log(TraceLevel.Info, "source", "first restored", null);
            Assert.That(first.Events.Single().MessageTemplate, Is.EqualTo("first restored"));
            firstOwner.Dispose();
            Assert.That(Consumer.IsEnabled(TraceLevel.Info), Is.False);

            var fourth = new RecordingLog();
            Register(fourth);
            Consumer.Log(TraceLevel.Verbose, "source", "fourth", null);
            Assert.That(fourth.Events.Count, Is.EqualTo(1));
        }

        [Test]
        public void Disposing_middle_registration_does_not_change_owner_or_restore_disposed_log()
        {
            var first = new RecordingLog();
            var middle = new RecordingLog();
            var latest = new RecordingLog();
            Register(first.WithMinimumLevel(LogLevel.Info));
            var middleOwner = Register(middle.WithMinimumLevel(LogLevel.Error));
            var latestOwner = Register(latest.WithMinimumLevel(LogLevel.Debug));
            middleOwner.Dispose();
            Assert.That(Consumer.IsEnabled(TraceLevel.Verbose), Is.True);
            Consumer.Log(TraceLevel.Verbose, "source", "latest", null);
            Assert.That(latest.Events.Count, Is.EqualTo(1));
            latestOwner.Dispose();
            Assert.That(Consumer.IsEnabled(TraceLevel.Info), Is.True);
            Assert.That(Consumer.IsEnabled(TraceLevel.Verbose), Is.False);
            Consumer.Log(TraceLevel.Info, "source", "first restored", null);
            Assert.That(first.Events.Count, Is.EqualTo(1));
            Assert.That(middle.Events, Is.Empty);
        }

        [Test]
        public void Dynamic_effective_level_is_not_cached()
        {
            var sink = new RecordingLog();
            var minimum = (int)LogLevel.Info;
            Register(sink.WithMinimumLevel(() => (LogLevel)Volatile.Read(ref minimum)));
            Assert.That(Consumer.IsEnabled(TraceLevel.Verbose), Is.False);
            Consumer.Log(TraceLevel.Verbose, "source", "debug", null);
            Volatile.Write(ref minimum, (int)LogLevel.Debug);
            Assert.That(Consumer.IsEnabled(TraceLevel.Verbose), Is.True);
            Consumer.Log(TraceLevel.Verbose, "source", "debug", null);
            Volatile.Write(ref minimum, (int)LogLevel.Error);
            Assert.That(Consumer.IsEnabled(TraceLevel.Verbose), Is.False);
            Consumer.Log(TraceLevel.Verbose, "source", "debug", null);
            Assert.That(sink.Events.Count, Is.EqualTo(1));
        }

        [Test]
        public void Concurrent_register_and_dispose_leave_a_live_owner_and_no_stale_owner()
        {
            // Temporary owners overlap and may finish in any order. Each message must
            // reach one live destination, and the original owner must be restored afterward.
            var first = new RecordingLog();
            var firstOwner = Register(first.WithMinimumLevel(LogLevel.Info));
            var temporary = Enumerable.Range(0, 1000).Select(_ => new RecordingLog()).ToArray();
            Parallel.For(0, temporary.Length, i =>
            {
                using (registry.Register(temporary[i].WithMinimumLevel(LogLevel.Info)))
                {
                    Assert.That(Consumer.IsEnabled(TraceLevel.Verbose), Is.False);
                    Consumer.Log(TraceLevel.Info, "source", "owned", null);
                }
            });
            Assert.That(first.Events.Count + temporary.Sum(log => log.Events.Count), Is.EqualTo(1000));
            Consumer.Log(TraceLevel.Info, "source", "original restored", null);
            Assert.That(first.Events.Last().MessageTemplate, Is.EqualTo("original restored"));
            firstOwner.Dispose();
            for (var iteration = 0; iteration < 50; iteration++)
            {
                var next = new RecordingLog();
                IDisposable nextOwner = null;
                var previous = Register(new RecordingLog().WithMinimumLevel(LogLevel.Info));
                using (var barrier = new Barrier(2))
                    Parallel.Invoke(
                        () => { barrier.SignalAndWait(); previous.Dispose(); },
                        () => { barrier.SignalAndWait(); nextOwner = registry.Register(next); });
                using (nextOwner)
                {
                    Consumer.Log(TraceLevel.Verbose, "source", "new owner", null);
                    Assert.That(next.Events.Count, Is.EqualTo(1));
                }
                Assert.That(Consumer.IsEnabled(TraceLevel.Verbose), Is.False);
            }
        }

        [Test]
        public void Concurrent_double_dispose_of_latest_owner_restores_previous_owner_once()
        {
            var previous = new RecordingLog();
            Register(previous);
            var owner = Register(new RecordingLog().WithMinimumLevel(LogLevel.Info));
            using (var barrier = new Barrier(2))
                Parallel.Invoke(
                    () => { barrier.SignalAndWait(); owner.Dispose(); },
                    () => { barrier.SignalAndWait(); owner.Dispose(); });
            Assert.That(Consumer.IsEnabled(TraceLevel.Verbose), Is.True);
            Consumer.Log(TraceLevel.Verbose, "source", "previous restored", null);
            Assert.That(previous.Events.Single().MessageTemplate, Is.EqualTo("previous restored"));
        }

        [Test]
        public void Simultaneous_registrations_publish_one_consistent_owner()
        {
            for (var iteration = 0; iteration < 50; iteration++)
            {
                var info = new RecordingLog();
                var debug = new RecordingLog();
                IDisposable infoOwner = null;
                IDisposable debugOwner = null;
                using (var barrier = new Barrier(2))
                    Parallel.Invoke(
                        () => { barrier.SignalAndWait(); infoOwner = registry.Register(info.WithMinimumLevel(LogLevel.Info)); },
                        () => { barrier.SignalAndWait(); debugOwner = registry.Register(debug); });
                using (infoOwner)
                using (debugOwner)
                {
                    Consumer.Log(TraceLevel.Info, "source", "identify owner", null);
                    Assert.That(info.Events.Count + debug.Events.Count, Is.EqualTo(1));
                    var debugOwns = debug.Events.Count == 1;
                    Assert.That(Consumer.IsEnabled(TraceLevel.Verbose), Is.EqualTo(debugOwns));
                    if (debugOwns)
                    {
                        debugOwner.Dispose();
                        Assert.That(Consumer.IsEnabled(TraceLevel.Verbose), Is.False);
                        Consumer.Log(TraceLevel.Info, "source", "handoff", null);
                        Assert.That(info.Events.Count, Is.EqualTo(1));
                    }
                    else
                    {
                        infoOwner.Dispose();
                        Assert.That(Consumer.IsEnabled(TraceLevel.Verbose), Is.True);
                        Consumer.Log(TraceLevel.Verbose, "source", "handoff", null);
                        Assert.That(debug.Events.Count, Is.EqualTo(1));
                    }
                }
                Assert.That(Consumer.IsEnabled(TraceLevel.Verbose), Is.False);
            }
        }

        [Test]
        public void Logging_can_overlap_owner_handoff_without_deadlock_or_stale_final_state()
        {
            var first = new RecordingLog();
            Register(first);
            var second = new RecordingLog();
            var secondOwner = Register(second);
            using (var barrier = new Barrier(2))
                Parallel.Invoke(
                    () => { barrier.SignalAndWait(); for (var i = 0; i < 1000; i++) Consumer.Log(TraceLevel.Verbose, "source", "in flight", null); },
                    () => { barrier.SignalAndWait(); secondOwner.Dispose(); });
            Consumer.Log(TraceLevel.Verbose, "source", "after handoff", null);
            Assert.That(first.Events.Last().MessageTemplate, Is.EqualTo("after handoff"));
            Assert.That(first.Events.Count + second.Events.Count, Is.EqualTo(1001));
        }

        internal sealed class RecordingLog : ILog
        {
            public readonly ConcurrentQueue<LogEvent> Events = new ConcurrentQueue<LogEvent>();
            public void Log(LogEvent e) => Events.Enqueue(e);
            public bool IsEnabledFor(LogLevel level) => true;
            public ILog ForContext(string context) => this;
        }
    }
}
