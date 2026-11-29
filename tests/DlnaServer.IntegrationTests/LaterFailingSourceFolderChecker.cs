using DlnaServer.Core.Configuration;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// Reports every folder usable for the first <c>answeredChecks</c> calls and throws after that.
    /// </summary>
    /// <remarks>
    /// Stands in for a failure part-way through a pass, at a point the test can choose. Same seam as
    /// <see cref="LaterUnusableSourceFolderChecker"/>, which reports the folder unusable instead.
    /// </remarks>
    internal sealed class LaterFailingSourceFolderChecker : ISourceFolderChecker
    {
        private readonly int _answeredChecks;
        private int _checks;

        public LaterFailingSourceFolderChecker(int answeredChecks)
        {
            _answeredChecks = answeredChecks;
        }

        public IReadOnlyList<SourceFolderCheck> Check(IReadOnlyCollection<string> paths)
        {
            ArgumentNullException.ThrowIfNull(paths);

            if (++_checks > _answeredChecks)
            {
                throw new IOException("The source folder check failed.");
            }

            return [.. paths.Select(path => new SourceFolderCheck { Path = path })];
        }
    }
}
