using DlnaServer.Core.Configuration;
using DlnaServer.Persistence.Interceptors;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DlnaServer.UnitTests.Persistence
{
    /// <summary>
    /// The pragma script runs once per pooled SQLite handle and settings instance, not before every query.
    /// </summary>
    /// <remarks>
    /// Observed through <c>cache_size</c>: the test overwrites it on the handle between two opens, so a
    /// script that ran again would put the configured value back, and one that was skipped leaves the
    /// overwrite in place.
    /// </remarks>
    [TestFixture]
    internal sealed class SqlitePragmaInterceptorTest
    {
        private const int OverwrittenCacheSize = -1234;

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
        public async Task ConnectionOpened_OnAPooledHandleAlreadyConfigured_SkipsTheScript()
        {
            // Arrange
            var monitor = new SwappableOptionsMonitor(CreateOptions(cacheSizeInMegabytes: 2));
            var interceptor = new SqlitePragmaInterceptor(options: monitor, logger: NullLogger<SqlitePragmaInterceptor>.Instance);
            await using var context = _database.CreateContext(interceptor);
            var connection = (SqliteConnection)context.Database.GetDbConnection();

            await context.Database.OpenConnectionAsync(CancellationToken.None);
            var firstHandle = connection.Handle;
            var configured = await ReadCacheSizeAsync(connection);
            await OverwriteCacheSizeAsync(connection);
            await context.Database.CloseConnectionAsync();

            // Act
            await context.Database.OpenConnectionAsync(CancellationToken.None);
            var afterReopen = await ReadCacheSizeAsync(connection);
            var secondHandle = connection.Handle;
            await context.Database.CloseConnectionAsync();

            // Assert
            configured.Should().Be(-2048,
                "because the first open of a handle runs the script, which sets 2 MB as -2048 KiB");
            secondHandle.Should().BeSameAs(firstHandle,
                "because the pool hands the same sqlite3 handle back, which is the premise of skipping");
            afterReopen.Should().Be(OverwrittenCacheSize,
                "because a handle already configured with the current settings must not run the script again");
        }

        [Test]
        public async Task ConnectionOpened_AfterTheSettingsChanged_RunsTheScriptAgain()
        {
            // Arrange
            var monitor = new SwappableOptionsMonitor(CreateOptions(cacheSizeInMegabytes: 2));
            var interceptor = new SqlitePragmaInterceptor(options: monitor, logger: NullLogger<SqlitePragmaInterceptor>.Instance);
            await using var context = _database.CreateContext(interceptor);
            var connection = (SqliteConnection)context.Database.GetDbConnection();

            await context.Database.OpenConnectionAsync(CancellationToken.None);
            await OverwriteCacheSizeAsync(connection);
            await context.Database.CloseConnectionAsync();

            monitor.CurrentValue = CreateOptions(cacheSizeInMegabytes: 4);

            // Act
            await context.Database.OpenConnectionAsync(CancellationToken.None);
            var afterChange = await ReadCacheSizeAsync(connection);
            await context.Database.CloseConnectionAsync();

            // Assert
            afterChange.Should().Be(-4096,
                "because a new options instance - a settings save or reload - must reach every pooled handle "
                + "on its next open");
        }

        [Test]
        public async Task ConnectionOpened_AfterTheSettingsWereTurnedOff_PutsSqliteDefaultsBackOnThePooledHandle()
        {
            // Arrange
            var tuned = CreateOptions(cacheSizeInMegabytes: 4);
            tuned.Database.MemoryMapLimitInMegabytes = 8;
            tuned.Database.UseMemoryTempStore = true;
            tuned.Database.BusyTimeoutInMilliseconds = 5_000;
            var off = CreateOptions(cacheSizeInMegabytes: 0);
            off.Database.MemoryMapLimitInMegabytes = 0;
            off.Database.UseMemoryTempStore = false;
            off.Database.BusyTimeoutInMilliseconds = 0;

            var monitor = new SwappableOptionsMonitor(tuned);
            var interceptor = new SqlitePragmaInterceptor(
                options: monitor,
                logger: NullLogger<SqlitePragmaInterceptor>.Instance);
            await using var context = _database.CreateContext(interceptor);
            var connection = (SqliteConnection)context.Database.GetDbConnection();

            await context.Database.OpenConnectionAsync(CancellationToken.None);
            var tunedCacheSize = await ReadPragmaAsync(connection, "cache_size");
            var tunedMmapSize = await ReadPragmaAsync(connection, "mmap_size");
            var tunedTempStore = await ReadPragmaAsync(connection, "temp_store");
            var tunedBusyTimeout = await ReadPragmaAsync(connection, "busy_timeout");
            await context.Database.CloseConnectionAsync();

            monitor.CurrentValue = off;

            // Act
            await context.Database.OpenConnectionAsync(CancellationToken.None);
            var cacheSize = await ReadPragmaAsync(connection, "cache_size");
            var mmapSize = await ReadPragmaAsync(connection, "mmap_size");
            var tempStore = await ReadPragmaAsync(connection, "temp_store");
            var busyTimeout = await ReadPragmaAsync(connection, "busy_timeout");
            await context.Database.CloseConnectionAsync();

            // Assert
            tunedCacheSize.Should().Be(-4096,
                "because the tuned settings must have reached the handle first, or turning them off proves nothing");
            tunedMmapSize.Should().Be(8L * 1024 * 1024,
                "because the 8 MB memory-map limit is on the handle while the tuned settings are on");
            tunedTempStore.Should().Be(2,
                "because temp_store=MEMORY reads back as 2 while the tuned settings are on");
            tunedBusyTimeout.Should().Be(5_000,
                "because the 5-second busy timeout is on the handle while the tuned settings are on");
            cacheSize.Should().Be(-2000,
                "because turning the cache setting off must put SQLite's default back on a handle that still had 4 MB");
            mmapSize.Should().Be(0,
                "because turning memory mapping off must unmap a pooled handle, not leave the earlier limit");
            tempStore.Should().Be(0,
                "because turning the memory temp store off must return the handle to the compiled default");
            busyTimeout.Should().Be(0,
                "because a busy timeout set to 0 must reach a pooled handle that still waited 5 seconds");
        }

        [Test]
        public async Task ConnectionOpened_ConcurrentlyOnSeveralHandles_ConfiguresEachOne()
        {
            // Arrange
            var monitor = new SwappableOptionsMonitor(CreateOptions(cacheSizeInMegabytes: 2));
            var interceptor = new SqlitePragmaInterceptor(options: monitor, logger: NullLogger<SqlitePragmaInterceptor>.Instance);
            var contexts = Enumerable.Range(0, 8).Select(_ => _database.CreateContext(interceptor)).ToList();

            try
            {
                // Act
                var sizes = await Task.WhenAll(contexts.Select(async context =>
                {
                    await context.Database.OpenConnectionAsync(CancellationToken.None);
                    return await ReadCacheSizeAsync((SqliteConnection)context.Database.GetDbConnection());
                }));

                // Assert
                sizes.Should().AllSatisfy(size => size.Should().Be(-2048,
                    "because every handle opened at the same time still gets the script on its first open"));
            }
            finally
            {
                foreach (var context in contexts)
                {
                    await context.DisposeAsync();
                }
            }
        }

        private static DlnaOptions CreateOptions(int cacheSizeInMegabytes)
        {
            var options = new DlnaOptions();
            options.Database.CacheSizeInMegabytes = cacheSizeInMegabytes;

            return options;
        }

        private static async Task<long> ReadCacheSizeAsync(SqliteConnection connection)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA cache_size;";

            return (long)(await command.ExecuteScalarAsync(CancellationToken.None))!;
        }

        private static async Task<long> ReadPragmaAsync(SqliteConnection connection, string name)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = $"PRAGMA {name};";

            return (long)(await command.ExecuteScalarAsync(CancellationToken.None))!;
        }

        private static async Task OverwriteCacheSizeAsync(SqliteConnection connection)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = $"PRAGMA cache_size={OverwrittenCacheSize};";
            _ = await command.ExecuteNonQueryAsync(CancellationToken.None);
        }

        private sealed class SwappableOptionsMonitor : IOptionsMonitor<DlnaOptions>
        {
            public SwappableOptionsMonitor(DlnaOptions value)
            {
                CurrentValue = value;
            }

            public DlnaOptions CurrentValue { get; set; }

            public DlnaOptions Get(string? name)
            {
                return CurrentValue;
            }

            public IDisposable? OnChange(Action<DlnaOptions, string?> listener)
            {
                return null;
            }
        }
    }
}
