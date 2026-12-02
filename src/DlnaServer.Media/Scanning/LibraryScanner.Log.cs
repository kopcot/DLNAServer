namespace DlnaServer.Media.Scanning
{
    internal sealed partial class LibraryScanner
    {
        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Warning,
            Message = "Source folder '{SourceFolder}' does not exist and was skipped")]
        private partial void LogSourceFolderMissing(string sourceFolder);

        [LoggerMessage(
            EventId = 2,
            Level = LogLevel.Debug,
            Message = "Skipped unreadable file '{Path}' ({Reason})")]
        private partial void LogFileUnreadable(string path, string reason);

        [LoggerMessage(
            EventId = 3,
            Level = LogLevel.Trace,
            Message = "Did not enter '{Path}': it is excluded by Library.ExcludeFolders")]
        private partial void LogExcludedFolderSkipped(string path);
    }
}
