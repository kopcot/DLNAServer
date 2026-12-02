using Microsoft.Extensions.Logging;

// CA1716 objects to the namespace, which the Razor compiler chose for this component's other half - a
// partial has to match it. The generated half is exempt only because the analyzer skips generated code.
#pragma warning disable CA1716
namespace DlnaServer.Admin.Shared
#pragma warning restore CA1716
{
    public partial class SubtitleEditor
    {
        /// <summary>
        /// Debug: a subtitle check came back after the page had stepped to another file, so its verdict was
        /// not shown there; an Add still links the path to the file it was checked for.
        /// </summary>
        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Debug,
            Message = "Subtitle check for file {CheckedFileId} came back while file {ShownFileId} was shown; "
                + "verdict (usable: {IsUsable}) not shown against it")]
        private static partial void LogVerdictForAnotherFile(ILogger logger, Guid checkedFileId, Guid shownFileId, bool isUsable);
    }
}
