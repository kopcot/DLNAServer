using DlnaServer.Core.Files;
using DlnaServer.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace DlnaServer.Persistence.Repositories
{
    /// <summary>
    /// The SQL half of <see cref="PathExclusion"/> - one home for the exclusion predicate and the LIKE
    /// escaping it depends on.
    /// </summary>
    /// <remarks>
    /// This predicate existed in <b>three</b> places, each carrying a comment telling the next reader to
    /// keep them in step: once over <see cref="MediaFileEntity"/> in <c>MediaFileRepository</c>, and
    /// twice in <c>MediaDirectoryRepository</c> - over <see cref="MediaDirectoryEntity"/> and again over
    /// <see cref="MediaFileEntity"/>, byte-identical to the first. They stopped being in step, which
    /// reopened a customer-reported bug: see <see cref="PathExclusion.Canonicalise"/> for the mechanism.
    /// Three hand-synced copies is how a rule stops being one rule.
    /// <para>
    /// The stated reason for the duplication - that "an expression tree cannot be handed across" - was
    /// <b>wrong</b>. Both repositories compile into this same assembly, and composing
    /// <see cref="Queryable.Where{TSource}(IQueryable{TSource}, System.Linq.Expressions.Expression{Func{TSource, bool}})"/>
    /// from a shared method is ordinary LINQ. An expander is needed only to <i>nest</i> one lambda inside
    /// another, which is true of <c>GetWithDetailsAsync</c>'s projection and of nothing here.
    /// </para>
    /// <para>
    /// The two file-entity copies collapse into <see cref="ExcludeHiddenFiles"/>. The directory arm stays
    /// separate rather than becoming generic over an interface: EF Core translates member access through
    /// the CLR member declared on the entity, and an interface member reached through a generic
    /// constraint is not reliably translated - a collapse that might throw "could not be translated" on
    /// the browse path is not an improvement. Both arms share the pattern building and the escaping,
    /// which is where the divergence actually happened.
    /// </para>
    /// </remarks>
    internal static class HiddenPathQuery
    {
        /// <summary>
        /// The character that escapes a literal <c>%</c> or <c>_</c> inside a LIKE pattern.
        /// </summary>
        /// <remarks>
        /// A backslash, and the patterns are built over paths normalised to <c>/</c> precisely so no
        /// literal backslash can reach the pattern and be read as an escape sequence.
        /// </remarks>
        internal const string LikeEscape = "\\";

        private const string PosixSeparator = "/";

        // A name holding a literal backslash; EF Core 9 cannot translate string.Contains(char) for SQLite.
        private const string NameWithBackslashPattern = "%" + LikeEscape + LikeEscape + "%";

        /// <summary>
        /// Drops every file that is, or lies under, one of the configured excluded folders.
        /// </summary>
        internal static IQueryable<MediaFileEntity> ExcludeHiddenFiles(
            IQueryable<MediaFileEntity> query,
            IReadOnlyList<string> excludedEntries)
        {
            ArgumentNullException.ThrowIfNull(query);
            ArgumentNullException.ThrowIfNull(excludedEntries);

            for (var index = 0; index < excludedEntries.Count; index++)
            {
                if (BuildPattern(excludedEntries[index]) is not { } pattern)
                {
                    continue;
                }

                // Wrapping both sides in a separator is what makes the match segment-aligned in a single
                // LIKE: '/a/b/' contains '/b/' but not '/bL/'. The stored path is normalised at the same
                // time, because it carries the separator of whichever host indexed it.
                //
                // Written out rather than calling a helper: EF Core would have to translate the call, and
                // a private method has no SQL translation - it either throws or falls back to evaluating
                // the whole predicate on the client, which would pull every row.
                query = query.Where(f => !EF.Functions.Like(
                    PosixSeparator + f.FullPath.Replace("\\", PosixSeparator) + PosixSeparator,
                    pattern,
                    LikeEscape));
            }

            return query;
        }

        /// <summary>
        /// Drops exactly the files <see cref="ExcludeHiddenFiles"/> drops, testing each folder's path once
        /// rather than each file's.
        /// </summary>
        /// <remarks>
        /// A file's path is its folder's path, a separator and its name, so a match lies either inside the
        /// folder's path - judged once per folder, through a subquery SQLite reads once - or ends on a segment of
        /// the name. The second needs the name to equal the entry's last segment, or to hold a backslash, which
        /// the path test turns into a separator; only those files get the full path test, and so does a file
        /// with no folder. Relies on the indexer storing a file under its own folder with its own name. For the
        /// scan-wide reads, where the per-file path test was the cost (ADR 0055).
        /// </remarks>
        internal static IQueryable<MediaFileEntity> ExcludeHiddenFilesByDirectory(
            IQueryable<MediaFileEntity> query,
            IQueryable<MediaDirectoryEntity> directories,
            IReadOnlyList<string> excludedEntries)
        {
            ArgumentNullException.ThrowIfNull(query);
            ArgumentNullException.ThrowIfNull(directories);
            ArgumentNullException.ThrowIfNull(excludedEntries);

            for (var index = 0; index < excludedEntries.Count; index++)
            {
                if (BuildPattern(excludedEntries[index]) is not { } pattern)
                {
                    continue;
                }

                var namePattern = BuildNamePattern(excludedEntries[index]);

                // Written out rather than calling a helper, for the reason ExcludeHiddenFiles gives. A NOT IN, not
                // an IN of the visible folders: SQLite answers that one with an index seek per folder.
                var hiddenDirectoryIds = directories
                    .Where(d => EF.Functions.Like(
                        PosixSeparator + d.FullPath.Replace("\\", PosixSeparator) + PosixSeparator,
                        pattern,
                        LikeEscape))
                    .Select(static d => d.Id);

                // The match inside the folder's path, judged once per folder.
                query = query.Where(f => !(f.DirectoryId != null && hiddenDirectoryIds.Contains(f.DirectoryId.Value)));

                // The match ending on the name: only a file whose name could hold it gets the full path test.
                query = query.Where(f => !((f.DirectoryId == null
                        || EF.Functions.Like(f.FileName, namePattern, LikeEscape)
                        || EF.Functions.Like(f.FileName, NameWithBackslashPattern, LikeEscape))
                    && EF.Functions.Like(
                        PosixSeparator + f.FullPath.Replace("\\", PosixSeparator) + PosixSeparator,
                        pattern,
                        LikeEscape)));
            }

            return query;
        }

        /// <summary>
        /// Drops every folder that is, or lies under, one of the configured excluded folders.
        /// </summary>
        /// <remarks>
        /// A folder's own name is part of its path, so the same pattern hides both an excluded folder and
        /// everything beneath it.
        /// </remarks>
        internal static IQueryable<MediaDirectoryEntity> ExcludeHiddenDirectories(
            IQueryable<MediaDirectoryEntity> query,
            IReadOnlyList<string> excludedEntries)
        {
            ArgumentNullException.ThrowIfNull(query);
            ArgumentNullException.ThrowIfNull(excludedEntries);

            for (var index = 0; index < excludedEntries.Count; index++)
            {
                if (BuildPattern(excludedEntries[index]) is not { } pattern)
                {
                    continue;
                }

                // Same shape as the file arm above, and written out for the same reason.
                query = query.Where(d => !EF.Functions.Like(
                    PosixSeparator + d.FullPath.Replace("\\", PosixSeparator) + PosixSeparator,
                    pattern,
                    LikeEscape));
            }

            return query;
        }

        /// <summary>
        /// Drops every preview whose media file is, or lies under, one of the given folders.
        /// </summary>
        /// <remarks>
        /// Keyed off the media file's path rather than the preview's own, because a preview lives in a
        /// sub-folder of the media it belongs to and that sub-folder is itself excluded from scanning -
        /// so matching on <see cref="ThumbnailEntity.FilePath"/> would test the wrong path against the
        /// wrong rule. Used only by delivery, where a preview of hidden content would otherwise be the
        /// one thing about it still reachable.
        /// </remarks>
        internal static IQueryable<ThumbnailEntity> ExcludeHiddenThumbnails(
            IQueryable<ThumbnailEntity> query,
            IReadOnlyList<string> excludedEntries)
        {
            ArgumentNullException.ThrowIfNull(query);
            ArgumentNullException.ThrowIfNull(excludedEntries);

            for (var index = 0; index < excludedEntries.Count; index++)
            {
                if (BuildPattern(excludedEntries[index]) is not { } pattern)
                {
                    continue;
                }

                // Same shape as the two arms above, and written out for the same reason. A preview with
                // no media file left is kept: reconciliation owns that row, and hiding must never be what
                // decides an orphan's fate.
                query = query.Where(t => t.MediaFile == null || !EF.Functions.Like(
                    PosixSeparator + t.MediaFile.FullPath.Replace("\\", PosixSeparator) + PosixSeparator,
                    pattern,
                    LikeEscape));
            }

            return query;
        }

        /// <summary>
        /// Makes a caller's term safe to put inside a LIKE pattern.
        /// </summary>
        /// <remarks>
        /// Without this, a term containing <c>%</c> matches everything and one containing <c>_</c>
        /// matches any single character - so a term with a literal underscore, which filenames are full
        /// of, would quietly return the wrong rows rather than fail. The escape character is escaped
        /// first, or escaping <c>%</c> and <c>_</c> would double-escape the ones it introduced.
        /// </remarks>
        internal static string EscapeLikeTerm(string term)
        {
            ArgumentNullException.ThrowIfNull(term);

            return term
                .Replace(LikeEscape, LikeEscape + LikeEscape, StringComparison.Ordinal)
                .Replace("%", LikeEscape + "%", StringComparison.Ordinal)
                .Replace("_", LikeEscape + "_", StringComparison.Ordinal);
        }

        /// <summary>
        /// The configured list as the entries the predicates take.
        /// </summary>
        /// <remarks>
        /// <c>LibraryOptions</c> declares its lists as <see cref="IList{T}"/>, which does not convert to
        /// <see cref="IReadOnlyList{T}"/>; the bound value is a <see cref="List{T}"/>, so this is the
        /// instance itself and copies only for some other implementation.
        /// </remarks>
        internal static IReadOnlyList<string> AsEntries(IList<string> configured)
        {
            ArgumentNullException.ThrowIfNull(configured);

            return configured as IReadOnlyList<string> ?? [.. configured];
        }

        /// <remarks>
        /// Null for an entry that excludes nothing, so a caller skips it rather than emitting a pattern
        /// that would match every row or none.
        /// </remarks>
        internal static string? BuildPattern(string entry)
        {
            if (string.IsNullOrWhiteSpace(entry))
            {
                return null;
            }

            // The one canonical form, shared with the in-memory matcher. Building the pattern from the
            // raw entry is what M1 was: a configured "/path1/" became %//path1//%, which needs a doubled
            // separator no stored path holds, so the entry silently hid nothing at all.
            var canonical = PathExclusion.Canonicalise(entry);

            return canonical.Length == 0
                ? null
                : $"%{PosixSeparator}{EscapeLikeTerm(canonical)}{PosixSeparator}%";
        }

        /// <remarks>
        /// Matches a file name equal to the entry's last segment, with the same case folding as the path test.
        /// Called only for an entry <see cref="BuildPattern"/> builds a pattern for.
        /// </remarks>
        internal static string BuildNamePattern(string entry)
        {
            var canonical = PathExclusion.Canonicalise(entry);

            return EscapeLikeTerm(canonical[(canonical.LastIndexOf('/') + 1)..]);
        }
    }
}
