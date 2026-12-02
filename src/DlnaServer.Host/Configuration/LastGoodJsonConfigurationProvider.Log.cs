namespace DlnaServer.Host.Configuration
{
    internal sealed partial class LastGoodJsonConfigurationProvider
    {
        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Information,
            Message = "'{ConfigurationPath}' changed on disc; reading it again")]
        private static partial void LogReadingAfterChange(ILogger logger, string? configurationPath);

        [LoggerMessage(
            EventId = 2,
            Level = LogLevel.Information,
            Message = "'{ConfigurationPath}' was read again after the change and its values are applied")]
        private static partial void LogAppliedAfterChange(ILogger logger, string? configurationPath);

        /// <remarks>
        /// Warning, not Error: for a validation failure the error naming the rejected values is logged by the
        /// options monitor on the next read. The exception is attached because any change listener can throw
        /// it, and one that is not a validation failure would otherwise leave nothing to debug from.
        /// </remarks>
        [LoggerMessage(
            EventId = 3,
            Level = LogLevel.Warning,
            Message = "'{ConfigurationPath}' was read again after the change, but applying its values failed; "
                + "the server keeps the last settings that were valid")]
        private static partial void LogRejectedAfterChange(ILogger logger, string? configurationPath, Exception exception);

        [LoggerMessage(
            EventId = 4,
            Level = LogLevel.Error,
            Message = "'{ConfigurationPath}' changed on disc but could not be read; the server keeps the "
                + "settings it last read. Fix the file or its permissions and save it again")]
        private static partial void LogReadFailedAfterChange(ILogger logger, string? configurationPath, Exception exception);

        // Debug: the common case after every Settings save, which has already loaded the file and logged that.
        [LoggerMessage(
            EventId = 5,
            Level = LogLevel.Debug,
            Message = "'{ConfigurationPath}' changed on disc but holds what was last read; not reading it again")]
        private static partial void LogUnchangedAfterChange(ILogger logger, string? configurationPath);
    }
}
