namespace DlnaServer.Host.Configuration
{
    internal sealed partial class SettingsWriter
    {
        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Information,
            Message = "Settings saved to '{ConfigurationPath}'; reloading it now")]
        private partial void LogSaved(string configurationPath);

        [LoggerMessage(
            EventId = 2,
            Level = LogLevel.Warning,
            Message = "'{ConfigurationPath}' could not be read before saving ({Reason}); it is replaced")]
        private partial void LogUnreadable(string configurationPath, string reason);

        [LoggerMessage(
            EventId = 3,
            Level = LogLevel.Warning,
            Message = "The settings backup could not be written ({Reason}); the save continues")]
        private partial void LogBackupFailed(string reason);

        [LoggerMessage(
            EventId = 4,
            Level = LogLevel.Information,
            Message = "The saved settings were reloaded and are the ones the server now uses")]
        private partial void LogReloadConfirmed();

        /// <remarks>
        /// Error, not Warning: the file holds the new settings and the running server does not, which the
        /// operator has to act on. The file watcher reads it again on its own, so this can clear itself.
        /// </remarks>
        [LoggerMessage(
            EventId = 5,
            Level = LogLevel.Error,
            Message = "The settings were saved, but reloading them failed, so the server is still using the previous "
                + "settings until the file is read again")]
        private partial void LogReloadFailed(Exception exception);

        /// <remarks>
        /// The failures themselves are logged by <see cref="LastGoodDlnaOptionsMonitor"/>; this line ties them
        /// to the save that caused them. The exception is the one the reload threw, when it threw one.
        /// </remarks>
        [LoggerMessage(
            EventId = 6,
            Level = LogLevel.Error,
            Message = "The settings were saved and reloaded, but they did not pass validation, so the server is still "
                + "using the last settings that did")]
        private partial void LogReloadServesLastGood(Exception? exception);
    }
}
