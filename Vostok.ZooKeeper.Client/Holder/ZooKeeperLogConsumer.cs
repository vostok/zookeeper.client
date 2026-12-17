using System;
using System.Diagnostics;
using org.apache.utils;
using Vostok.Commons.Formatting;
using Vostok.Logging.Abstractions;

namespace Vostok.ZooKeeper.Client.Holder
{
    internal class ZooKeeperLogConsumer : ILogConsumerWithFilter
    {
        private readonly ILog log;

        public ZooKeeperLogConsumer(ILog log)
        {
            this.log = log;
        }

        public bool IsEnabled(TraceLevel severity)
        {
            switch (severity)
            {
                case TraceLevel.Error: return log.IsEnabledFor(LogLevel.Error);
                case TraceLevel.Warning: return log.IsEnabledFor(LogLevel.Warn);
                case TraceLevel.Info: return log.IsEnabledFor(LogLevel.Info);
                case TraceLevel.Verbose: return log.IsEnabledFor(LogLevel.Debug);
                default: return false;
            }
        }

        public void Log(TraceLevel severity, string className, string message, Exception exception)
        {
            if (!IsEnabled(severity))
                return;

            var escapedMessage = MessageTemplateEscaper.Escape(message);
            switch (severity)
            {
                case TraceLevel.Error:
                    log.Error(exception, escapedMessage);
                    break;
                case TraceLevel.Info:
                    log.Info(exception, escapedMessage);
                    break;
                case TraceLevel.Verbose:
                    log.Debug(exception, escapedMessage);
                    break;
                case TraceLevel.Warning:
                    log.Warn(exception, escapedMessage);
                    break;
            }
        }
    }
}
