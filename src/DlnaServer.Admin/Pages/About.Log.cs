using Microsoft.Extensions.Logging;

namespace DlnaServer.Admin.Pages
{
    public partial class About
    {
        /// <summary>
        /// Debug: the assembly table was built again, because more assemblies are loaded than last time.
        /// </summary>
        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Debug,
            Message = "About page assembly table rebuilt: {LoadedCount} loaded, {RowCount} listed")]
        private static partial void LogAssembliesRead(ILogger logger, int loadedCount, int rowCount);
    }
}
