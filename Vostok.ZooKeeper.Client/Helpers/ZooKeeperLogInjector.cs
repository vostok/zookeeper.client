using System;
using System.Diagnostics;
using org.apache.utils;
using Vostok.Logging.Abstractions;
using ZooKeeperNetExClient = org.apache.zookeeper.ZooKeeper;

namespace Vostok.ZooKeeper.Client.Helpers
{
    internal static class ZooKeeperLogInjector
    {
        private static readonly ZooKeeperLogRegistry registry = new ZooKeeperLogRegistry(InjectLogging);

        public static IDisposable Register(ILog log) => registry.Register(log);

        private static void InjectLogging(ILogConsumerWithFilter consumer)
        {
            ZooKeeperNetExClient.LogToFile = false;
            ZooKeeperNetExClient.LogToTrace = false;
            ZooKeeperNetExClient.LogLevel = TraceLevel.Verbose;
            ZooKeeperNetExClient.CustomLogConsumer = consumer;
        }
    }
}
