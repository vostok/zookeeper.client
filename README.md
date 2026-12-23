# Vostok.ZooKeeper.Client

[![Build & Test & Publish](https://github.com/vostok/zookeeper.client/actions/workflows/ci.yml/badge.svg)](https://github.com/vostok/zookeeper.client/actions/workflows/ci.yml)
[![NuGet](https://img.shields.io/nuget/v/Vostok.ZooKeeper.Client.svg)](https://www.nuget.org/packages/Vostok.ZooKeeper.Client)

An implementation of ZooKeeper client.

## Logging

`LoggingLevel` sets the client log's minimum level when the client is constructed. Changes to
an underlying `ILog`'s effective level are checked dynamically. Changing the settings object
after construction does not update that minimum.

ZooKeeperNetEx diagnostics use a global logger: all connections' low-level messages go to the
most recently registered live client's wrapped `ILog`, regardless of which connection produced
them. Disposing that client restores ownership to the most recently registered remaining
client. A message already in flight may finish in the previous destination or be filtered by
the new owner. Both the effective level and destination for all connections' low-level logs
follow the owner. Each client's own log routing is unaffected.

See [the test instructions](Vostok.ZooKeeper.Client.Tests/README.md) for logging regression tests
and the manual allocation benchmark.
