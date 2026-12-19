using System.Data.Common;
using System.Globalization;
using DlnaServer.Core.Configuration;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;

namespace DlnaServer.Persistence.Interceptors
{
    /// <summary>
    /// Logs database commands that take longer than the configured threshold.
    /// </summary>
    /// <remarks>
    /// The reference's equivalent wrote to a dedicated monthly log and proved its worth: over a month of
    /// production it recorded about 106 slow queries, the slowest at 101 ms, and that single entry
    /// identified the Browse query as the thing to fix. Without it there is no evidence for which query
    /// to optimise.
    /// <para>
    /// Parameter values are deliberately NOT logged. The reference enabled sensitive data logging and
    /// dumped every parameter, which for this server means full filesystem paths in a log file.
    /// </para>
    /// </remarks>
    internal sealed partial class SlowQueryInterceptor : DbCommandInterceptor
    {
        private readonly IOptionsMonitor<DlnaOptions> _options;
        private readonly ILogger<SlowQueryInterceptor> _logger;

        public SlowQueryInterceptor(IOptionsMonitor<DlnaOptions> options, ILogger<SlowQueryInterceptor> logger)
        {
            _options = options;
            _logger = logger;
        }

        public override DbDataReader ReaderExecuted(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result)
        {
            ArgumentNullException.ThrowIfNull(eventData);

            Report(eventData, rowsAffected: null);

            return base.ReaderExecuted(command, eventData, result);
        }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(eventData);

            Report(eventData, rowsAffected: null);

            return base.ReaderExecutedAsync(command, eventData, result, cancellationToken);
        }

        public override int NonQueryExecuted(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result)
        {
            ArgumentNullException.ThrowIfNull(eventData);

            Report(eventData, rowsAffected: CountedRows(eventData, result));

            return base.NonQueryExecuted(command, eventData, result);
        }

        // ExecuteUpdateAsync, ExecuteDeleteAsync and ExecuteSqlRawAsync all finish here, not in
        // ReaderExecutedAsync, so without this override a slow bulk statement was never logged.
        public override ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(eventData);

            Report(eventData, rowsAffected: CountedRows(eventData, result));

            return base.NonQueryExecutedAsync(command, eventData, result, cancellationToken);
        }

        // ReaderExecuted times a query only to its first row. A read whose cost is in its rows - a
        // correlated subquery per row, a large search, a blob - finishes there in microseconds, so the
        // reading half is timed here, against the same threshold, as a line of its own.
        public override InterceptionResult DataReaderDisposing(
            DbCommand command,
            DataReaderDisposingEventData eventData,
            InterceptionResult result)
        {
            ArgumentNullException.ThrowIfNull(eventData);

            var thresholdMilliseconds = _options.CurrentValue.Database.SlowQueryThresholdInMilliseconds;
            var elapsed = eventData.Duration.TotalMilliseconds;

            if (thresholdMilliseconds > 0 && elapsed >= thresholdMilliseconds)
            {
                LogSlowRead(
                    elapsed,
                    thresholdMilliseconds,
                    eventData.ReadCount,
                    Summarise(eventData.Command.CommandText));
            }

            return base.DataReaderDisposing(command, eventData, result);
        }

        // A reader's rows are not known yet when its first row arrives; the read line counts them.
        private void Report(CommandExecutedEventData eventData, int? rowsAffected)
        {
            var thresholdMilliseconds = _options.CurrentValue.Database.SlowQueryThresholdInMilliseconds;

            if (thresholdMilliseconds <= 0)
            {
                return;
            }

            var elapsed = eventData.Duration.TotalMilliseconds;

            if (elapsed < thresholdMilliseconds)
            {
                return;
            }

            var commandText = Summarise(eventData.Command.CommandText);

            if (rowsAffected is { } rows)
            {
                LogSlowNonQuery(elapsed, thresholdMilliseconds, rows, commandText);
            }
            else
            {
                LogSlowQuery(elapsed, thresholdMilliseconds, commandText);
            }
        }

        // Only ExecuteUpdate and ExecuteDelete report their own rows. SQLite hands VACUUM and ANALYZE the previous
        // statement's count and PRAGMA optimize -1, and SaveChanges never gets here: it reads its RETURNING clause.
        private static int? CountedRows(CommandExecutedEventData eventData, int result)
        {
            return eventData.CommandSource is CommandSource.ExecuteUpdate or CommandSource.ExecuteDelete && result >= 0
                ? result
                : null;
        }

        /// <summary>
        /// Collapses the command to a single line so one slow query is one log entry.
        /// </summary>
        private static string Summarise(string commandText)
        {
            // Room for the longest read measured, the file search with every filter at about 6,300 characters, which
            // a 400-character cut ended inside its column list. A SaveChanges INSERT batch can still be cut.
            const int maximumLength = 8_000;

            var singleLine = commandText
                .ReplaceLineEndings(" ")
                .Trim();

            return singleLine.Length <= maximumLength
                ? singleLine
                : string.Concat(singleLine.AsSpan(0, maximumLength), "...");
        }
    }
}
