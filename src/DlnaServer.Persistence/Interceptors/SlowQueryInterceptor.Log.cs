namespace DlnaServer.Persistence.Interceptors
{
    internal sealed partial class SlowQueryInterceptor
    {
        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Warning,
            Message = "Slow database command: {ElapsedMilliseconds:F1} ms (threshold {ThresholdMilliseconds} ms): {CommandText}")]
        private partial void LogSlowQuery(double elapsedMilliseconds, int thresholdMilliseconds, string commandText);

        /// <summary>
        /// Warning, like EventId 1 and into the same slow-query log: a reader stayed open past the threshold
        /// after its first row. The time runs from the first row to the dispose, so it excludes what EventId 1
        /// reports and includes whatever the caller did between rows.
        /// </summary>
        [LoggerMessage(
            EventId = 2,
            Level = LogLevel.Warning,
            Message = "Slow database read: {ElapsedMilliseconds:F1} ms reading, {ReadCount} read call(s) after the command ran "
                + "(threshold {ThresholdMilliseconds} ms): {CommandText}")]
        private partial void LogSlowRead(
            double elapsedMilliseconds,
            int thresholdMilliseconds,
            int readCount,
            string commandText);
    }
}
