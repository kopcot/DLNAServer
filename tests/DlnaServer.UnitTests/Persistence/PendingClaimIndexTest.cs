using System.Data.Common;
using DlnaServer.Core.Configuration;
using DlnaServer.Persistence;
using DlnaServer.Persistence.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using static DlnaServer.UnitTests.Persistence.PersistenceTestData;

namespace DlnaServer.UnitTests.Persistence
{
    /// <summary>
    /// Pins that the pending-processing claim is served by the partial index <c>IX_Files_PendingProcessing</c>.
    /// </summary>
    /// <remarks>
    /// SQLite uses a partial index only when a term of the query's WHERE matches the index's filter, and
    /// nothing checks that match at build time: an EF upgrade that changes how it writes the null
    /// compensation of a <c>!=</c>, or an edit to either half, drops the claim back to walking the whole
    /// <c>Files</c> table with no error. So the plan of the command the repository really sends is read
    /// back and asserted - ADR 0051.
    /// </remarks>
    [TestFixture]
    internal sealed class PendingClaimIndexTest
    {
        private const string PendingIndexName = "IX_Files_PendingProcessing";

        private SqliteTestDatabase _database = null!;

        [SetUp]
        public void SetUp()
        {
            _database = new SqliteTestDatabase();
        }

        [TearDown]
        public void TearDown()
        {
            _database.Dispose();
        }

        [TestCase(false, false, true)]
        [TestCase(true, false, true)]
        [TestCase(true, true, true)]
        [TestCase(true, true, false)]
        public async Task GetPendingProcessingAsync_IsPlannedOnThePartialIndex(
            bool isAnalyzed,
            bool hasExcludedFolders,
            bool hasExcludedPublicIds)
        {
            // Arrange
            var options = new DlnaOptions();

            // The NAS shape: the claim filters on ExcludeFolders, which adds terms of its own to the WHERE.
            if (hasExcludedFolders)
            {
                options.Library.ExcludeFolders = [".@__thumb", "@Recycle"];
            }

            await using (var seeding = _database.CreateContext())
            {
                _ = await CreateRepository(seeding, options).AddRangeAsync(
                    files: [CreateFile("/media/a.mkv"), CreateFile("/media/b.mkv"), CreateFile("/media/c.mkv")],
                    cancellationToken: CancellationToken.None);

                if (isAnalyzed)
                {
                    _ = await seeding.Database.ExecuteSqlRawAsync("-- test\nANALYZE;", CancellationToken.None);
                }
            }

            var capture = new PendingCommandCapture();

            await using (var context = _database.CreateContext(capture))
            {
                _ = await CreateRepository(context, options).GetPendingProcessingAsync(
                    maxCount: 25,
                    maxFailureCount: 3,
                    // Null is the idle shape: nothing has failed recently, so nothing waits out a retry delay.
                    excludedPublicIds: hasExcludedPublicIds
                        ? [Guid.NewGuid()]
                        : null,
                    cancellationToken: CancellationToken.None);
            }

            // Act
            var plan = await ExplainAsync(capture.Command!);

            // Assert
            plan.Should().Contain(
                detail => detail.Contains(PendingIndexName, StringComparison.Ordinal),
                "because the claim's predicate must match the partial index's filter, or SQLite walks "
                + "every row of Files in CreatedUtc order to find nothing - the plan was:\n"
                + string.Join("\n", plan) + "\nfor:\n" + capture.Command!.Text);
        }

        private async Task<List<string>> ExplainAsync(CapturedCommand command)
        {
            await using var context = _database.CreateContext();
            var connection = (SqliteConnection)context.Database.GetDbConnection();
            await connection.OpenAsync(CancellationToken.None);

            await using var explain = connection.CreateCommand();
            explain.CommandText = "EXPLAIN QUERY PLAN " + command.Text;

            for (var index = 0; index < command.Parameters.Count; index++)
            {
                var (name, value) = command.Parameters[index];
                _ = explain.Parameters.AddWithValue(name, value ?? DBNull.Value);
            }

            var details = new List<string>();
            await using var reader = await explain.ExecuteReaderAsync(CancellationToken.None);

            while (await reader.ReadAsync(CancellationToken.None))
            {
                details.Add(reader.GetString(3));
            }

            return details;
        }

        private static MediaFileRepository CreateRepository(DlnaDbContext context, DlnaOptions options)
        {
            return new MediaFileRepository(
                context,
                new StaticOptionsMonitor<DlnaOptions>(options),
                new FixedFolderVisibility(hiddenFromListings: [], hiddenFromDelivery: []));
        }

        private sealed record CapturedCommand(string Text, List<(string Name, object? Value)> Parameters);

        private sealed class PendingCommandCapture : DbCommandInterceptor
        {
            public CapturedCommand? Command { get; private set; }

            public override ValueTask<DbDataReader> ReaderExecutedAsync(
                DbCommand command,
                CommandExecutedEventData eventData,
                DbDataReader result,
                CancellationToken cancellationToken = default)
            {
                if (command.CommandText.StartsWith(
                    "-- " + nameof(MediaFileRepository) + "." + nameof(MediaFileRepository.GetPendingProcessingAsync),
                    StringComparison.Ordinal))
                {
                    var parameters = new List<(string Name, object? Value)>(command.Parameters.Count);

                    foreach (DbParameter parameter in command.Parameters)
                    {
                        parameters.Add((parameter.ParameterName, parameter.Value));
                    }

                    Command = new CapturedCommand(command.CommandText, parameters);
                }

                return base.ReaderExecutedAsync(command, eventData, result, cancellationToken);
            }
        }
    }
}
