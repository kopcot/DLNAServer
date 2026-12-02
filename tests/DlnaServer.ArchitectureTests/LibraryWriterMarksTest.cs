using System.Reflection;
using DlnaServer.Persistence;
using DlnaServer.Persistence.Repositories;

namespace DlnaServer.ArchitectureTests
{
    /// <summary>
    /// Every write that changes what the Dashboard counts is made from a place that marks the library
    /// changed - the condition the counts' day-long age limit rests on.
    /// </summary>
    /// <remarks>
    /// The Dashboard re-reads its counts only when <c>ILibraryChangeSignal</c> moves or the hidden folders
    /// change; <c>LibraryCountsCache.MaxAge</c> is a day. A writer that forgot to mark would therefore show
    /// stale figures for up to a day. Two rules close that: every repository write is classified here as
    /// changing a count or not, so a new one fails until someone decides, and every source file that calls a
    /// count-changing write also calls <c>MarkChanged()</c>. The second rule is per file, a tripwire rather
    /// than a proof - a file that marks on one path and writes on another still passes.
    /// </remarks>
    [TestFixture]
    internal sealed class LibraryWriterMarksTest
    {
        // Reads, by the naming the repositories keep to.
        private static readonly string[] _readPrefixes = ["Get", "Count", "Search", "Exists", "Find", "Any"];

        // Writes that change a Dashboard figure: files by kind (hidden folders left out), linked subtitles,
        // folders. A move counts, because it can carry a file into or out of a hidden folder.
        private static readonly HashSet<string> _countChanging = new(StringComparer.Ordinal)
        {
            "IMediaFileRepository.AddRangeAsync",
            "IMediaFileRepository.AddRangeReturningCountAsync",
            "IMediaFileRepository.MoveOrRenameAsync",
            "IMediaFileRepository.RemoveByPublicIdsAsync",
            "IMediaFileRepository.UpdateDlnaMappingAsync",
            "IMediaDirectoryRepository.AddRangeAsync",
            "IMediaDirectoryRepository.RemoveByPublicIdsAsync",
            "ISubtitleRepository.AddManualAsync",
            "ISubtitleRepository.RemoveAsync",
            "ISubtitleRepository.SyncAutomaticAsync",
            "IIndexMaintenance.ClearIndexAsync",
        };

        // Writes that leave every Dashboard figure as it was: processing state, tags, cache flags, the folder
        // tree's shape and a link's language.
        private static readonly HashSet<string> _countNeutral = new(StringComparer.Ordinal)
        {
            "IMediaFileRepository.UpdateContentAsync",
            "IMediaFileRepository.SaveMetadataAsync",
            "IMediaFileRepository.SaveThumbnailAsync",
            "IMediaFileRepository.MarkThumbnailNotApplicableAsync",
            "IMediaFileRepository.RecordProcessingFailureAsync",
            "IMediaFileRepository.MarkExcludedFromCacheAsync",
            "IMediaFileRepository.ResetCacheExclusionAsync",
            "IMediaFileRepository.ClearTagsAsync",
            "IMediaFileRepository.RecreateTagsAsync",
            "IMediaFileRepository.PurgeAllTagsAsync",
            "IMediaFileRepository.RecreateAllTagsAsync",
            "IMediaFileRepository.ClearAllMetadataAsync",
            "IMediaFileRepository.ClearAllThumbnailsAsync",
            "IMediaFileRepository.ResetProcessingAsync",
            "IMediaFileRepository.ClearMetadataAsync",
            "IMediaFileRepository.RecreateMetadataAsync",
            "IMediaFileRepository.ClearThumbnailsAsync",
            "IMediaFileRepository.RecreateThumbnailsAsync",
            "IMediaDirectoryRepository.SetHierarchyAsync",
            "ISubtitleRepository.SetLanguageAsync",
            "IIndexMaintenance.OptimizeAsync",
            "IIndexMaintenance.ReleaseMemoryAsync",
        };

        // The writers known today, so a scan that silently found no source at all cannot pass.
        private static readonly string[] _knownMarkers =
        [
            "LibraryIndexer.cs",
            "Maintenance.razor",
            "FileTypeEditor.razor",
            "SubtitleEditor.razor",
        ];

        private static readonly Type[] _libraryWriters =
        [
            typeof(IMediaFileRepository),
            typeof(IMediaDirectoryRepository),
            typeof(ISubtitleRepository),
            typeof(IIndexMaintenance),
        ];

        [Test]
        public void EveryLibraryWrite_IsClassifiedAsChangingACountOrNot()
        {
            // Arrange
            var writes = _libraryWriters
                .SelectMany(static type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                    .Where(static method => !Array.Exists(
                        _readPrefixes,
                        prefix => method.Name.StartsWith(prefix, StringComparison.Ordinal)))
                    .Select(method => $"{type.Name}.{method.Name}"))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            // Act
            var unclassified = writes
                .Where(static write => !_countChanging.Contains(write) && !_countNeutral.Contains(write))
                .ToList();
            var stale = _countChanging.Concat(_countNeutral)
                .Where(listed => !writes.Contains(listed, StringComparer.Ordinal))
                .ToList();

            // Assert
            unclassified.Should().BeEmpty(
                "because a new write must be put in one of the two lists here, and one that changes a "
                + "Dashboard figure must mark the library changed wherever it is called");
            stale.Should().BeEmpty("because a write that no longer exists should not stay listed");
        }

        [Test]
        public void EverySourceFileMakingACountChangingWrite_MarksTheLibraryChanged()
        {
            // Arrange
            var methodNames = _countChanging
                .Select(static write => write[(write.IndexOf('.', StringComparison.Ordinal) + 1)..])
                .ToHashSet(StringComparer.Ordinal);
            var sources = Directory.EnumerateFiles(SourceRoot(), "*.*", SearchOption.AllDirectories)
                .Where(static path => path.EndsWith(".cs", StringComparison.Ordinal)
                    || path.EndsWith(".razor", StringComparison.Ordinal))
                .Where(static path => !IsBuildOutputOrPersistence(path))
                .ToList();

            // Act
            var writers = sources
                .Where(path => CallsAnyOf(File.ReadAllText(path), methodNames))
                .ToList();
            var unmarked = writers
                .Where(static path => !File.ReadAllText(path).Contains("MarkChanged()", StringComparison.Ordinal))
                .Select(static path => Path.GetFileName(path))
                .ToList();

            // Assert
            writers.Select(static path => Path.GetFileName(path)).Should().Contain(_knownMarkers,
                "because these are today's count-changing writers - a scan that misses them read the wrong folder");
            unmarked.Should().BeEmpty(
                "because the Dashboard keeps its counts for up to a day unless the library is marked changed");
        }

        private static bool CallsAnyOf(string source, HashSet<string> methodNames)
        {
            foreach (var name in methodNames)
            {
                if (source.Contains("." + name + "(", StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        // Persistence implements the writes rather than calling them, and bin/obj hold generated copies.
        private static bool IsBuildOutputOrPersistence(string path)
        {
            var separators = new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar };
            var segments = path.Split(separators);

            return segments.Contains("bin", StringComparer.Ordinal)
                || segments.Contains("obj", StringComparer.Ordinal)
                || segments.Contains("DlnaServer.Persistence", StringComparer.Ordinal);
        }

        private static string SourceRoot()
        {
            var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);

            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "DlnaServer.sln")))
            {
                directory = directory.Parent;
            }

            directory.Should().NotBeNull("because the tests run from inside the repository, below DlnaServer.sln");

            return Path.Combine(directory!.FullName, "src");
        }
    }
}
