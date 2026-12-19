namespace DlnaServer.Host.Controllers
{
    public sealed partial class AdminThemeController
    {
        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Information,
            Message = "Admin theme set to '{Theme}' for this browser")]
        private partial void LogThemeChosen(string theme);

        [LoggerMessage(
            EventId = 2,
            Level = LogLevel.Warning,
            Message = "Admin theme '{Theme}' refused with 400: only system, light and dark are themes")]
        private partial void LogThemeRefused(string? theme);

        [LoggerMessage(
            EventId = 3,
            Level = LogLevel.Warning,
            Message = "Admin theme return address '{ReturnUrl}' and Referer '{Referer}' are neither an admin page on this "
                + "server; sent to the Dashboard instead")]
        private partial void LogThemeReturnUrlRejected(string? returnUrl, string referer);

        [LoggerMessage(
            EventId = 4,
            Level = LogLevel.Debug,
            Message = "Admin theme returns to '{ReturnUrl}', the page in the Referer header")]
        private partial void LogThemeReturnToReferer(string returnUrl);

        [LoggerMessage(
            EventId = 5,
            Level = LogLevel.Debug,
            Message = "Admin theme returns to '{ReturnUrl}', the form's return address: the Referer '{Referer}' is not an "
                + "admin page on this server, or was not sent")]
        private partial void LogThemeReturnToFormField(string returnUrl, string referer);
    }
}
