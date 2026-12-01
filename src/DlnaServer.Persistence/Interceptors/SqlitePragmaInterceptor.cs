using System.Data.Common;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using DlnaServer.Core.Configuration;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;
using SQLitePCL;

namespace DlnaServer.Persistence.Interceptors
{
    /// <summary>
    /// Applies SQLite pragmas to each newly opened physical connection.
    /// </summary>
    /// <remarks>
    /// Deliberately does no maintenance on connection close. The reference ran <c>VACUUM</c> every 255
    /// closes, inside a transaction - and VACUUM takes an exclusive lock and rewrites the entire file,
    /// stalling any in-flight stream. Maintenance is an explicit, scheduled operation instead.
    /// <para>
    /// EF opens and closes the connection around every command, and the pool hands back the same
    /// <c>sqlite3</c> handle, which keeps every pragma set on it. So the script runs once per handle and
    /// options instance rather than once per query: a handle already seen with the current
    /// <see cref="DatabaseOptions"/> is skipped, and a settings change runs the script again on each
    /// handle's next open. A handle the pool closes - the settle's <c>ClearAllPools</c>, a prune - leaves
    /// the table with it, because the table holds its keys weakly.
    /// </para>
    /// </remarks>
    internal sealed partial class SqlitePragmaInterceptor : DbConnectionInterceptor
    {
        private readonly IOptionsMonitor<DlnaOptions> _options;
        private readonly ILogger<SqlitePragmaInterceptor> _logger;

        // The options instance each handle last ran the script with.
        private readonly ConditionalWeakTable<sqlite3, DatabaseOptions> _applied = new();

        public SqlitePragmaInterceptor(
            IOptionsMonitor<DlnaOptions> options,
            ILogger<SqlitePragmaInterceptor> logger)
        {
            _options = options;
            _logger = logger;
        }

        public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
        {
            ArgumentNullException.ThrowIfNull(connection);

            base.ConnectionOpened(connection, eventData);
            ApplyPragmas(connection);
        }

        public override async Task ConnectionOpenedAsync(
            DbConnection connection,
            ConnectionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(connection);

            await base.ConnectionOpenedAsync(connection, eventData, cancellationToken);

            var database = _options.CurrentValue.Database;
            var handle = (connection as SqliteConnection)?.Handle;

            if (IsAlreadyApplied(handle, database))
            {
                return;
            }

            await using var command = connection.CreateCommand();
            command.CommandText = BuildPragmaScript(database);
            _ = await command.ExecuteNonQueryAsync(cancellationToken);

            Remember(handle, database);
        }

        private void ApplyPragmas(DbConnection connection)
        {
            var database = _options.CurrentValue.Database;
            var handle = (connection as SqliteConnection)?.Handle;

            if (IsAlreadyApplied(handle, database))
            {
                return;
            }

            using var command = connection.CreateCommand();
            command.CommandText = BuildPragmaScript(database);
            _ = command.ExecuteNonQuery();

            Remember(handle, database);
        }

        private bool IsAlreadyApplied(sqlite3? handle, DatabaseOptions database)
        {
            if (handle is null
                || !_applied.TryGetValue(handle, out var appliedWith)
                || !ReferenceEquals(appliedWith, database))
            {
                return false;
            }

            LogScriptSkipped();

            return true;
        }

        // Only after the script succeeded, so a run that threw is tried again on the next open.
        private void Remember(sqlite3? handle, DatabaseOptions database)
        {
            if (handle is null)
            {
                LogNoHandle();
                return;
            }

            var isNewHandle = !_applied.TryGetValue(handle, out _);
            _applied.AddOrUpdate(handle, database);

            LogScriptApplied(isNewHandle);
        }

        private static string BuildPragmaScript(DatabaseOptions database)
        {
            var script = new StringBuilder(256);

            // Write-ahead logging lets a reader and a writer proceed at the same time, which matters
            // because indexing writes while a renderer is browsing.
            _ = script.Append("PRAGMA journal_mode=WAL; ");
            _ = script.Append("PRAGMA synchronous=NORMAL; ");
            _ = script.Append("PRAGMA foreign_keys=ON; ");

            // One writer at a time, six background services and every request thread. Without this a
            // collision surfaces immediately as SQLITE_BUSY, which aborts a whole indexing batch.
            if (database.BusyTimeoutInMilliseconds > 0)
            {
                _ = script.Append(
                    CultureInfo.InvariantCulture,
                    $"PRAGMA busy_timeout={database.BusyTimeoutInMilliseconds}; ");
            }
            else
            {
                _ = script.Append("PRAGMA busy_timeout=0; ");
            }

            if (database.MemoryMapLimitInMegabytes > 0)
            {
                var bytes = (long)database.MemoryMapLimitInMegabytes * 1024 * 1024;
                _ = script.Append(CultureInfo.InvariantCulture, $"PRAGMA mmap_size={bytes}; ");
            }
            else
            {
                // The off branches write SQLite's defaults: the script runs on pooled handles that may still
                // carry the previous setting, and leaving the pragma out would keep it.
                _ = script.Append("PRAGMA mmap_size=0; ");
            }

            // A real else. The reference's equivalent block was preceded by a "//else" comment but was
            // an unconditional statement, so the configured value was always overwritten.
            if (database.CacheSizeInMegabytes > 0)
            {
                var kibibytes = database.CacheSizeInMegabytes * 1024;
                _ = script.Append(CultureInfo.InvariantCulture, $"PRAGMA cache_size=-{kibibytes}; ");
            }
            else
            {
                _ = script.Append("PRAGMA cache_size=-2000; ");
            }

            if (database.UseMemoryTempStore)
            {
                _ = script.Append("PRAGMA temp_store=MEMORY; ");
            }
            else
            {
                _ = script.Append("PRAGMA temp_store=DEFAULT; ");
            }

            _ = script.Append("PRAGMA analysis_limit=800; ");

            return script.ToString();
        }
    }
}
