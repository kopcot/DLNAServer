namespace DlnaServer.Host
{
    public static partial class Program
    {
        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Information,
            Message = "Starting ZEN DLNA Server {Version} on {Runtime}")]
        private static partial void LogStarting(ILogger logger, string version, string runtime);

        [LoggerMessage(
            EventId = 2,
            Level = LogLevel.Information,
            Message = "Released {HandlerCount} hot-reload subscription(s) holding the stopped host, so its memory "
                + "can be reclaimed")]
        private static partial void LogHotReloadSubscriptionReleased(ILogger logger, int handlerCount);

        // Not a warning: an empty event is what the framework no longer subscribing looks like.
        [LoggerMessage(
            EventId = 3,
            Level = LogLevel.Information,
            Message = "No hot-reload subscription was holding the stopped host; nothing to release")]
        private static partial void LogHotReloadSubscriptionEmpty(ILogger logger);

        [LoggerMessage(
            EventId = 4,
            Level = LogLevel.Warning,
            Message = "Could not find {TypeName}.{FieldName} in ASP.NET Core Components {AssemblyInformationalVersion}, so the "
                + "stopped host is not released and each restart keeps the previous one in memory. Stopping and "
                + "starting the process frees it")]
        private static partial void LogHotReloadSubscriptionNotFound(
            ILogger logger,
            string typeName,
            string fieldName,
            string assemblyInformationalVersion);

        // EventIds 5 and 6 are retired, not free: they wrote a once-per-start header into slowQuery.log, which
        // now carries the build on every line through ConfigureSlowQueryLog.
    }
}
