using System.Data.Common;
using DlnaServer.Core.Configuration;
using DlnaServer.Core.Contracts;
using DlnaServer.Persistence;
using DlnaServer.Persistence.Repositories;
using Microsoft.EntityFrameworkCore.Diagnostics;
using static DlnaServer.UnitTests.Persistence.PersistenceTestData;

namespace DlnaServer.UnitTests.Persistence
{
    /// <summary>
    /// Pins the exact text a database command is tagged with - <c>-- Class.Method</c> on its first line -
    /// for each kind of command that carries one (ADR 0041). <see cref="UntaggedCommandGuard"/> only checks
    /// that a tag is there.
    /// </summary>
    [TestFixture]
    internal sealed class QueryTagTest
    {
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

        [Test]
        public async Task Commands_StartWithTheClassAndMethodThatSentThem()
        {
            // Arrange
            await using (var seeding = _database.CreateContext())
            {
                _ = await CreateRepository(seeding).AddRangeAsync(
                    files: [CreateFile("/media/movies/Film.mkv")],
                    cancellationToken: CancellationToken.None);
            }

            var capture = new CommandCapture();
            await using var context = _database.CreateContext(capture);
            var repository = CreateRepository(context);

            // Act
            var film = await repository.GetByPathAsync("/media/movies/Film.mkv", CancellationToken.None);
            _ = await repository.ResetCacheExclusionAsync(
                scope: MediaFileScope.ForFile(film!.PublicId),
                cancellationToken: CancellationToken.None);
            await new IndexMaintenance(context).OptimizeAsync(CancellationToken.None);
            _ = await repository.RemoveByPublicIdsAsync(
                publicIds: [film.PublicId],
                cancellationToken: CancellationToken.None);

            // Assert
            capture.FirstLinesOf(CommandSource.LinqQuery).Should().StartWith("-- MediaFileRepository.GetByPathAsync",
                "because a read is tagged with the repository method that sent it - StartWith, not Equal, "
                + "because ResetCacheExclusionAsync and RemoveByPublicIdsAsync send reads of their own after it");
            capture.FirstLinesOf(CommandSource.ExecuteUpdate).Should().Equal(
                ["-- MediaFileRepository.ResetCacheExclusionAsync"],
                "because an ExecuteUpdate is tagged like a read");
            capture.FirstLinesOf(CommandSource.ExecuteSqlRaw).Should().Equal(
                ["-- IndexMaintenance.OptimizeAsync"],
                "because raw SQL carries the same tag as a comment line written into the statement");
            capture.FirstLinesOf(CommandSource.ExecuteDelete).Should().Equal(
                ["-- MediaFileRepository.RemoveByPublicIdsAsync"],
                "because an ExecuteDelete is tagged like a read");
        }

        private static MediaFileRepository CreateRepository(DlnaDbContext context)
        {
            return new MediaFileRepository(
                context,
                new StaticOptionsMonitor<DlnaOptions>(new DlnaOptions()),
                new FixedFolderVisibility(hiddenFromListings: [], hiddenFromDelivery: []));
        }

        private sealed class CommandCapture : DbCommandInterceptor
        {
            private readonly List<(CommandSource Source, string Text)> _commands = [];

            public List<string> FirstLinesOf(CommandSource source)
            {
                return _commands
                    .Where(c => c.Source == source)
                    .Select(static c => c.Text.Split('\n')[0].TrimEnd('\r'))
                    .ToList();
            }

            public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
                DbCommand command,
                CommandEventData eventData,
                InterceptionResult<DbDataReader> result,
                CancellationToken cancellationToken = default)
            {
                _commands.Add((eventData.CommandSource, command.CommandText));

                return ValueTask.FromResult(result);
            }

            public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
                DbCommand command,
                CommandEventData eventData,
                InterceptionResult<int> result,
                CancellationToken cancellationToken = default)
            {
                _commands.Add((eventData.CommandSource, command.CommandText));

                return ValueTask.FromResult(result);
            }
        }
    }
}
