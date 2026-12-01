namespace DlnaServer.Host.Diagnostics
{
    internal sealed partial class TemporaryFolderVisibility
    {
        /// <summary>
        /// The hidden-folder lists were composed again, because the options in force hand out different
        /// lists - at startup, and after each configuration reload that validated.
        /// </summary>
        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Debug,
            Message = "Hidden-folder lists composed: {ExcludedCount} excluded, {TemporaryCount} temporarily hidden")]
        private partial void LogHiddenListsComposed(int excludedCount, int temporaryCount);
    }
}
