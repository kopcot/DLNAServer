using Microsoft.Extensions.Logging;

namespace DlnaServer.Admin
{
    public partial class App
    {
        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Debug,
            Message = "Admin theme cookie '{Value}' is not a theme this server writes; the device's own setting decides")]
        private static partial void LogThemeCookieIgnored(ILogger logger, string value);
    }
}
