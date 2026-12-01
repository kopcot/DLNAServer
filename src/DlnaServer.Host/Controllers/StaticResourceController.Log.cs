namespace DlnaServer.Host.Controllers
{
    public sealed partial class StaticResourceController
    {
        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Warning,
            Message = "Static resource '{FileName}' was requested but does not exist")]
        private partial void LogResourceNotFound(string fileName);

        // Debug: the cache holds these for a day, so this is the first request for each, or one with the
        // cache switched off.
        [LoggerMessage(
            EventId = 2,
            Level = LogLevel.Debug,
            Message = "Static resource '{Path}' served from disc; the served-bytes cache did not take it")]
        private partial void LogServedFromDisc(string path);

        [LoggerMessage(
            EventId = 3,
            Level = LogLevel.Warning,
            Message = "Static resource name '{FileName}' refused: it resolves outside the resource folder")]
        private partial void LogResourceNameRefused(string fileName);
    }
}
