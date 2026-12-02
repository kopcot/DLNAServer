using Microsoft.Extensions.Logging;

namespace DlnaServer.UnitTests
{
    /// <summary>
    /// A logger that records the EventId of every line written, at every level, so a test can assert which
    /// decision a class logged.
    /// </summary>
    internal sealed class EventIdLogger<T> : ILogger<T>
    {
        public List<int> EventIds { get; } = [];

        /// <summary>
        /// Called with each EventId as it is logged, on the logging thread, before the logging call returns.
        /// </summary>
        public Action<int>? OnLogged { get; init; }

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
            EventIds.Add(eventId.Id);
            OnLogged?.Invoke(eventId.Id);
        }
    }
}
