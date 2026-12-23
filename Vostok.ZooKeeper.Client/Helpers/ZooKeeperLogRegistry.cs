using System;
using System.Collections.Generic;
using System.Diagnostics;
using org.apache.utils;
using Vostok.Logging.Abstractions;
using Vostok.ZooKeeper.Client.Holder;

namespace Vostok.ZooKeeper.Client.Helpers
{
    internal sealed class ZooKeeperLogRegistry : ILogConsumerWithFilter
    {
        private readonly object sync = new object();
        private readonly LinkedList<Registration> registrations = new LinkedList<Registration>();
        private readonly Action<ZooKeeperLogRegistry> initialize;
        private volatile ZooKeeperLogConsumer owner;

        public ZooKeeperLogRegistry(Action<ZooKeeperLogRegistry> initialize = null)
        {
            this.initialize = initialize;
        }

        // The latest live registration owns the global logger; disposal restores the previous one.
        // The global logger keeps this registry installed. Only registration and disposal
        // take a lock; level checks and delivery read a single published owner.
        public bool IsEnabled(TraceLevel severity) => owner?.IsEnabled(severity) ?? false;

        public void Log(TraceLevel severity, string className, string message, Exception exception)
            => owner?.Log(severity, className, message, exception);

        public IDisposable Register(ILog log)
        {
            var registration = new Registration(this, new ZooKeeperLogConsumer(log));
            lock (sync)
            {
                if (registrations.Count == 0)
                    initialize?.Invoke(this);

                registration.Node = registrations.AddLast(registration);
                owner = registration.Consumer;
            }
            return registration;
        }

        private sealed class Registration : IDisposable
        {
            private readonly ZooKeeperLogRegistry registry;
            public readonly ZooKeeperLogConsumer Consumer;
            public LinkedListNode<Registration> Node;

            public Registration(ZooKeeperLogRegistry registry, ZooKeeperLogConsumer consumer)
            {
                this.registry = registry;
                Consumer = consumer;
            }

            public void Dispose()
            {
                lock (registry.sync)
                {
                    if (Node == null)
                        return;

                    registry.registrations.Remove(Node);
                    Node = null;
                    registry.owner = registry.registrations.Last?.Value.Consumer;
                }
            }
        }
    }
}
