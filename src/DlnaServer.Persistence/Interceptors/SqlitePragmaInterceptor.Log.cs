namespace DlnaServer.Persistence.Interceptors
{
    internal sealed partial class SqlitePragmaInterceptor
    {
        /// <summary>
        /// Debug: the pragma script ran on a handle - a new one, or one seen before with older settings.
        /// Once per physical connection and settings change, so a handful per hour.
        /// </summary>
        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Debug,
            Message = "SQLite pragmas applied to a connection handle (new handle: {IsNewHandle})")]
        private partial void LogScriptApplied(bool isNewHandle);

        /// <summary>
        /// Trace: a pooled handle already carries the current settings, so its open runs no script. On
        /// every query, which is why it is Trace.
        /// </summary>
        [LoggerMessage(
            EventId = 2,
            Level = LogLevel.Trace,
            Message = "SQLite pragmas already applied to this connection handle; skipped")]
        private partial void LogScriptSkipped();

        /// <summary>
        /// Warning: the connection was not a <c>SqliteConnection</c> with a handle, so the script cannot be
        /// remembered and runs on every open - the cost this class exists to avoid, and not expected.
        /// </summary>
        [LoggerMessage(
            EventId = 3,
            Level = LogLevel.Warning,
            Message = "SQLite pragmas applied to a connection with no SQLite handle; they will run again on every open")]
        private partial void LogNoHandle();
    }
}
