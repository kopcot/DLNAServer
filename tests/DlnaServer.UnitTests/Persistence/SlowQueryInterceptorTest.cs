using DlnaServer.Core.Configuration;
using DlnaServer.Persistence;
using DlnaServer.Persistence.Interceptors;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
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

        /// <summary>
        /// A read whose cost is in its rows reaches its first row fast, so timing to the first row alone never
        /// logged it. The first row costs nothing and each later row sleeps 100 ms, so the command reaches its
        /// first row far under the 50 ms threshold and reading the other two takes about 200 ms.
        /// </summary>
        [Test]
        public async Task DataReaderDisposing_ARowByRowSlowRead_IsLoggedAsASlowRead()
        {
            // Arrange
            var logger = new RecordingLogger();

            // Act
            var values = await ReadThreeRowsAsync(
                logger: logger,
                slowRow: static value =>
                {
                    if (value > 1)
                    {
                        Thread.Sleep(100);
                    }

                    return value;
                });

            // Assert
            values.Should().Equal([1L, 2L, 3L], "because the interceptor observes the read and never changes its rows");
            logger.EventIds.Should().Equal([2],
                "because only the reading half crossed the threshold: the first row came without any sleep");
            logger.Messages[0].Should().StartWith("Slow database read:",
                    "because a read slow in its rows is reported as a read, not as a slow command")
                .And.Contain("4 read call(s)", "because the line says how often the reader was advanced: three rows and the end")
                .And.Contain("-- test", "because the entry carries the command's tag");
        }

        /// <summary>
        /// The other way round: a command slow to its first row and quick to read after it is a slow command
        /// only. The time before the first row is EventId 1's and must not be reported twice.
        /// </summary>
        [Test]
        public async Task DataReaderDisposing_ASlowFirstRowAndAQuickRead_IsLoggedAsASlowCommandOnly()
        {
            // Arrange
            var logger = new RecordingLogger();

            // Act
            var values = await ReadThreeRowsAsync(
                logger: logger,
                slowRow: static value =>
                {
                    if (value == 1)
                    {
                        Thread.Sleep(100);
                    }

                    return value;
                });

            // Assert
            values.Should().Equal([1L, 2L, 3L], "because the interceptor observes the read and never changes its rows");
            logger.EventIds.Should().Equal([1],
                "because the 100 ms is spent before the first row, which is the command's time, and the rows after "
                + "it are read at once");
        }

        [Test]
        public async Task NonQueryExecutedAsync_OverTheThreshold_LogsTheRowsAffected()
        {
            // Arrange
            var logger = new RecordingLogger();

            // Act
            await LogSlowNonQueryAsync(
                logger: logger,
                commandText: "-- Repo.Method\nDELETE FROM \"Files\"",
                rowsAffected: 7,
                commandSource: CommandSource.ExecuteDelete);

            // Assert
            logger.EventIds.Should().Equal([3],
                "because a statement that returns no rows has its own event, the one that carries the row count");
            logger.Messages[0].Should().Contain("7 row(s) affected: -- Repo.Method DELETE",
                "because the count SQLite reported says how much a slow bulk statement had to touch");
        }

        [Test]
        public async Task NonQueryExecutedAsync_ARawVacuum_LogsNoRowCount()
        {
            // Arrange
            var logger = new RecordingLogger();

            // Act
            await LogSlowNonQueryAsync(
                logger: logger,
                commandText: "-- IndexMaintenance.TryVacuumAsync\nVACUUM;",
                rowsAffected: 3,
                commandSource: CommandSource.ExecuteSqlRaw);

            // Assert
            logger.EventIds.Should().Equal([1],
                "because SQLite reports the previous statement's count for a VACUUM, which says nothing about it");
            logger.Messages[0].Should().NotContain("row(s) affected",
                "because a count that belongs to another statement would send the reader after the wrong one");
        }

        [Test]
        public async Task NonQueryExecutedAsync_ANegativeCount_LogsNoRowCount()
        {
            // Arrange
            var logger = new RecordingLogger();

            // Act
            await LogSlowNonQueryAsync(
                logger: logger,
                commandText: "-- Repo.Method\nDELETE FROM \"Files\"",
                rowsAffected: -1,
                commandSource: CommandSource.ExecuteDelete);

            // Assert
            logger.EventIds.Should().Equal([1],
                "because -1 is the provider saying it has no count, not a count of minus one row");
        }

        [Test]
        public async Task NonQueryExecutedAsync_ACommandOfTheFileSearchsLength_IsLoggedWhole()
        {
            // Arrange
            var logger = new RecordingLogger();
            var commandText = "-- Repo.SearchAsync\nSELECT " + new string('c', 6_300) + " WHERE \"f\".\"Name\" LIKE @p";

            // Act
            await LogSlowNonQueryAsync(
                logger: logger,
                commandText: commandText,
                rowsAffected: 0,
                commandSource: CommandSource.ExecuteUpdate);

            // Assert
            logger.Messages[0].Should().EndWith("WHERE \"f\".\"Name\" LIKE @p",
                "because the file search with every filter is about 6,300 characters and its filters come last");
        }

        [Test]
        public async Task NonQueryExecutedAsync_ACommandOverTheCap_IsCutAt8000Characters()
        {
            // Arrange
            var logger = new RecordingLogger();
            var commandText = "-- Repo.Method\nINSERT " + new string('v', 9_000);

            // Act
            await LogSlowNonQueryAsync(
                logger: logger,
                commandText: commandText,
                rowsAffected: 500,
                commandSource: CommandSource.ExecuteDelete);

            // Assert
            var logged = logger.Messages[0][(logger.Messages[0].IndexOf("-- Repo.Method", StringComparison.Ordinal))..];
            logged.Should().HaveLength(8_003,
                    "because 8,000 characters of the command are kept and three dots mark the cut")
                .And.EndWith("vvv...", "because the cut is at the end, keeping the tag and the statement's start");
        }

        // A threshold of 50 ms and an 80 ms non-query, reported the way a non-query from commandSource reports.
        private static async Task LogSlowNonQueryAsync(
            RecordingLogger logger,
            string commandText,
            int rowsAffected,
            CommandSource commandSource)
        {
            var options = new DlnaOptions();
            options.Database.SlowQueryThresholdInMilliseconds = 50;
            var interceptor = new SlowQueryInterceptor(new StaticOptionsMonitor<DlnaOptions>(options), logger);
            await using var connection = new SqliteConnection();
            await using var command = new SqliteCommand(commandText, connection);
            var eventData = new CommandExecutedEventData(
                eventDefinition: null!,
                messageGenerator: null!,
                connection: connection,
                command: command,
                context: null,
                executeMethod: DbCommandMethod.ExecuteNonQuery,
                commandId: Guid.NewGuid(),
                connectionId: Guid.NewGuid(),
                result: rowsAffected,
                async: true,
                logParameterValues: false,
                startTime: DateTimeOffset.UtcNow,
                duration: TimeSpan.FromMilliseconds(80),
                commandSource: commandSource);

            _ = await interceptor.NonQueryExecutedAsync(
                command: command,
                eventData: eventData,
                result: rowsAffected,
                cancellationToken: CancellationToken.None);
        }

        // A threshold of 50 ms, and a query over three rows whose every row goes through slowRow.
        private static async Task<List<long>> ReadThreeRowsAsync(
            RecordingLogger logger,
            Func<long, long> slowRow)
        {
            using var database = new SqliteTestDatabase();
            var options = new DlnaOptions();
            options.Database.SlowQueryThresholdInMilliseconds = 50;
            var interceptor = new SlowQueryInterceptor(new StaticOptionsMonitor<DlnaOptions>(options), logger);
            await using var context = database.CreateContext(interceptor);
            await context.Database.OpenConnectionAsync(CancellationToken.None);
            ((SqliteConnection)context.Database.GetDbConnection()).CreateFunction("slow_row", slowRow);

            return await context.Database
                .SqlQueryRaw<long>("-- test\nSELECT slow_row(value) AS \"Value\" FROM json_each('[1,2,3]')")
                .ToListAsync(CancellationToken.None);
        }

        private sealed class RecordingLogger : ILogger<SlowQueryInterceptor>
        {
            public List<string> Messages { get; } = [];

            public List<int> EventIds { get; } = [];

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
                EventIds.Add(eventId.Id);
            }
        }
    }
}
