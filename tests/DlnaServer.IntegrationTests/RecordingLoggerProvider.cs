using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// Keeps every log entry written through it, so a test can assert that an event was logged.
    /// </summary>
    /// <remarks>
    /// Registered with <c>services.AddLogging(b => b.AddProvider(provider))</c> by the fixtures that
    /// assert a log line. It records every entry the logging filter lets through, so a fixture asserting a
    /// Debug event lowers the minimum level as well.
    /// </remarks>
    internal sealed class RecordingLoggerProvider : ILoggerProvider
    {
        private readonly ConcurrentQueue<Entry> _entries = new();

        public IReadOnlyCollection<Entry> Entries => _entries;

        public ILogger CreateLogger(string categoryName)
        {
            return new RecordingLogger(categoryName, _entries);
        }

        public void Dispose()
        {
        }

        internal sealed record Entry(
            string Category,
            EventId EventId,
            LogLevel Level,
            string Message,
            Exception? Exception);

        private sealed class RecordingLogger : ILogger
        {
            private readonly string _category;
            private readonly ConcurrentQueue<Entry> _entries;

            public RecordingLogger(
                string category,
                ConcurrentQueue<Entry> entries)
            {
                _category = category;
                _entries = entries;
            }

            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull
            {
                return null;
            }

            public bool IsEnabled(LogLevel logLevel)
            {
                return true;
            }

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                _entries.Enqueue(new Entry(_category, eventId, logLevel, formatter(state, exception), exception));
            }
        }
    }
}
