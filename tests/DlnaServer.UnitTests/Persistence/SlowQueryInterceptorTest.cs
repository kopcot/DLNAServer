using DlnaServer.Core.Configuration;
using DlnaServer.Persistence;
using DlnaServer.Persistence.Interceptors;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;

namespace DlnaServer.UnitTests.Persistence
{
    /// <summary>
    /// Guards the logger category the host filters on to route slow queries into their own log file.
    /// </summary>
    [TestFixture]
    internal sealed class SlowQueryInterceptorTest
    {
        /// <summary>
        /// The category is a literal because the interceptor is internal, so nothing but this test stops
        /// a namespace or type rename from silently emptying <c>logs/slowQuery.log</c> - the filter would
        /// match nothing and the entries would quietly fall back into the application log.
        /// </summary>
        [Test]
        public void SlowQueryLogCategory_MatchesTheInterceptorType()
        {
            // Arrange
            // Act
            var actual = typeof(SlowQueryInterceptor).FullName;

            // Assert
            actual.Should().Be(PersistenceServiceCollectionExtensions.SlowQueryLogCategory,
                "because the host filters the slow-query sink on this exact source context, and a "
                + "mismatch disables that log file without any error");
        }

        /// <summary>
        /// ExecuteUpdateAsync, ExecuteDeleteAsync and ExecuteSqlRawAsync report on the async non-query path,
        /// which the interceptor once left to the base class - so a slow bulk statement was never logged.
        /// The duration is set on the event rather than timed, so the test cannot be flaky.
        /// </summary>
        [Test]
        public async Task NonQueryExecutedAsync_OverTheThreshold_LogsTheCommand()
        {
            // Arrange
            var options = new DlnaOptions();
            options.Database.SlowQueryThresholdInMilliseconds = 50;
            var logger = new RecordingLogger();
            var interceptor = new SlowQueryInterceptor(new StaticOptionsMonitor<DlnaOptions>(options), logger);
            await using var connection = new SqliteConnection();
            await using var command = new SqliteCommand("-- Repo.Method\n\nUPDATE \"Files\" SET \"X\" = 1", connection);
            var eventData = new CommandExecutedEventData(
                eventDefinition: null!,
                messageGenerator: null!,
                connection: connection,
                command: command,
                context: null,
                executeMethod: DbCommandMethod.ExecuteNonQuery,
                commandId: Guid.NewGuid(),
                connectionId: Guid.NewGuid(),
                result: 1,
                async: true,
                logParameterValues: false,
                startTime: DateTimeOffset.UtcNow,
                duration: TimeSpan.FromMilliseconds(80),
                commandSource: CommandSource.ExecuteUpdate);

            // Act
            var result = await interceptor.NonQueryExecutedAsync(
                command: command,
                eventData: eventData,
                result: 1,
                cancellationToken: CancellationToken.None);

            // Assert
            result.Should().Be(1,
                "because the interceptor observes the command and never changes its result");
            logger.Messages.Should().ContainSingle(
                    "because an 80 ms bulk statement is over the 50 ms threshold and must reach the slow-query log")
                .Which.Should().Contain("-- Repo.Method  UPDATE",
                    "because the entry carries the command text, tag included, collapsed to one line");
        }

        private sealed class RecordingLogger : ILogger<SlowQueryInterceptor>
        {
            public List<string> Messages { get; } = [];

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
                Messages.Add(formatter(state, exception));
            }
        }
    }
}
