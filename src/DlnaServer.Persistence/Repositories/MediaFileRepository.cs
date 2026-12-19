using System.Linq.Expressions;
using DlnaServer.Core.Configuration;
using DlnaServer.Core.Diagnostics;
using DlnaServer.Core.Contracts;
using DlnaServer.Core.Dlna;
using DlnaServer.Core.Subtitles;
using DlnaServer.Core.Files;
using DlnaServer.Core.Contracts.Processing;
using DlnaServer.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DlnaServer.Persistence.Repositories
{
    /// <inheritdoc cref="IMediaFileRepository"/>
    internal sealed class MediaFileRepository : IMediaFileRepository
    {
        /// <summary>
        /// Ceiling on a search, however much the caller asks for.
        /// </summary>
        private const int MaxSearchResults = 1_000;

        // Matches MediaFileEntityConfiguration's HasMaxLength(128). SQLite ignores a declared text
        // length, so that declaration bounds nothing at runtime and this constant is what does.
        private const int MaxProfileNameLength = 128;

        // Aliased rather than redeclared: HiddenPathQuery owns the value, and the patterns built
        // there and the ones built here must escape identically.
        private const string LikeEscape = HiddenPathQuery.LikeEscape;

        private readonly DlnaDbContext _dbContext;
        private readonly IOptionsMonitor<DlnaOptions> _options;
        private readonly ITemporaryFolderVisibility _visibility;

        public MediaFileRepository(
            DlnaDbContext dbContext,
            IOptionsMonitor<DlnaOptions> options,
            ITemporaryFolderVisibility visibility)
        {
            _dbContext = dbContext;
            _options = options;
            _visibility = visibility;
        }

        /// <remarks>
        /// Filtered by <see cref="ITemporaryFolderVisibility.HiddenFromDelivery"/>, and by that alone.
        /// <c>ExcludeFolders</c> stays exempt here, so a renderer already streaming a file is not cut off
        /// when a folder is retired; a temporarily hidden folder is the opposite case, where a link kept
        /// from an earlier listing has to stop working or the hiding means nothing.
        /// </remarks>
        public Task<MediaFileDto?> GetByPublicIdAsync(Guid publicId, CancellationToken cancellationToken = default)
        {
            return ProjectFiles(
                    f => f.PublicId == publicId,
                    hiddenFolders: _visibility.HiddenFromDelivery)
                .TagWith(nameof(MediaFileRepository) + "." + nameof(GetByPublicIdAsync))
                .FirstOrDefaultAsync(cancellationToken);
        }

        /// <remarks>
        /// Hidden exactly as <see cref="GetByPublicIdAsync"/> is. Compiled only while nothing is hidden from
        /// delivery: each hidden entry adds its own LIKE term, so a non-empty list changes the query's
        /// shape and runs through LINQ instead - ADR 0052.
        /// </remarks>
        public Task<MediaFileDeliveryDto?> GetDeliveryByPublicIdAsync(
            Guid publicId,
            CancellationToken cancellationToken = default)
        {
            var hiddenFolders = _visibility.HiddenFromDelivery;

            if (hiddenFolders.Count == 0)
            {
                return _deliveryByPublicId(_dbContext, publicId, cancellationToken);
            }

            return FilterFiles(f => f.PublicId == publicId, hiddenFolders)
                .Select(_deliveryProjection)
                .TagWith(nameof(MediaFileRepository) + "." + nameof(GetDeliveryByPublicIdAsync))
                .FirstOrDefaultAsync(cancellationToken);
        }

        /// <remarks>
        /// Hidden exactly as <see cref="GetByPublicIdAsync"/> is, so the answer is whether that read would
        /// find the file.
        /// </remarks>
        public Task<bool> ExistsDeliverableAsync(Guid publicId, CancellationToken cancellationToken = default)
        {
            return FilterFiles(f => f.PublicId == publicId, _visibility.HiddenFromDelivery)
                .TagWith(nameof(MediaFileRepository) + "." + nameof(ExistsDeliverableAsync))
                .AnyAsync(cancellationToken);
        }

        /// <remarks>
        /// Hidden exactly as <see cref="GetByPublicIdAsync"/> is, so a television's <c>BrowseMetadata</c>
        /// and the stream it then asks for agree about whether the file exists.
        /// </remarks>
        public Task<MediaFileBrowseDto?> GetBrowseByPublicIdAsync(
            Guid publicId,
            CancellationToken cancellationToken = default)
        {
            return FilterFiles(f => f.PublicId == publicId, _visibility.HiddenFromDelivery)
                .Select(_browseProjection)
                .TagWith(nameof(MediaFileRepository) + "." + nameof(GetBrowseByPublicIdAsync))
                .FirstOrDefaultAsync(cancellationToken);
        }

        /// <remarks>
        /// Unfiltered, unlike the identifier lookup above: this is the indexer's own read, and hiding a
        /// row from it would have the scan re-insert the file against the unique index on the path.
        /// </remarks>
        public Task<MediaFileDto?> GetByPathAsync(string fullPath, CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(fullPath);

            return ProjectFiles(f => f.FullPath == fullPath)
                .TagWith(nameof(MediaFileRepository) + "." + nameof(GetByPathAsync))
                .FirstOrDefaultAsync(cancellationToken);
        }

        public Task<MediaFileDetailsDto?> GetWithDetailsAsync(
            Guid publicId,
            CancellationToken cancellationToken = default)
        {
            var files = HiddenPathQuery.ExcludeHiddenFiles(
                _dbContext.Files.AsNoTracking(),
                _visibility.HiddenFromDelivery);

            return files

                // Split: AudioStreams and Subtitles are both projected as collections, so a single query
                // multiplies their rows against each other - 5 audio tracks and 4 subtitles build 20 rows
                // instead of 9, each repeating a FullPath declared at 4096 chars. EF warns about it at
                // runtime, which is how this was found in the live log rather than by a test.
                .AsSplitQuery()
                .Where(f => f.PublicId == publicId)
                .Select(static f => new MediaFileDetailsDto
                {
                    File = new MediaFileDto
                    {
                        PublicId = f.PublicId,
                        FullPath = f.FullPath,
                        FileName = f.FileName,
                        Title = f.Title,
                        Extension = f.Extension,
                        DirectoryPublicId = f.Directory != null ? f.Directory.PublicId : null,
                        Mime = f.Mime,
                        DlnaProfileName = f.DlnaProfileName,
                        UpnpClass = f.UpnpClass,
                        SizeInBytes = f.SizeInBytes,
                        Duration = f.Video != null && f.Video.Duration != null
                            ? f.Video.Duration
                            : f.AudioStreams
                                .OrderByDescending(a => a.IsDefault)
                                .ThenBy(a => a.StreamIndex)
                                .Select(a => a.Duration)
                                .FirstOrDefault(),
                        Width = f.Video != null ? f.Video.Width : null,
                        Height = f.Video != null ? f.Video.Height : null,
                        Bitrate = f.Video != null ? f.Video.Bitrate : null,
                        VideoCodec = f.Video != null ? f.Video.Codec : null,

                        // The same track Duration falls back to - flagged default first, then container order -
                        // so every audio attribute in one DIDL response describes one track rather than three.
                        AudioChannels = f.AudioStreams
                            .OrderByDescending(a => a.IsDefault)
                            .ThenBy(a => a.StreamIndex)
                            .Select(a => a.Channels)
                            .FirstOrDefault(),
                        AudioSampleRate = f.AudioStreams
                            .OrderByDescending(a => a.IsDefault)
                            .ThenBy(a => a.StreamIndex)
                            .Select(a => a.SampleRate)
                            .FirstOrDefault(),
                        AudioCodec = f.AudioStreams
                            .OrderByDescending(a => a.IsDefault)
                            .ThenBy(a => a.StreamIndex)
                            .Select(a => a.Codec)
                            .FirstOrDefault(),
                        FileCreatedUtc = f.FileCreatedUtc,
                        FileModifiedUtc = f.FileModifiedUtc,
                        CreatedUtc = f.CreatedUtc,
                        IsExcludedFromCache = f.IsExcludedFromCache,
                        // CA1860 is an in-memory rule: in SQL, Any() is one EXISTS where Count != 0 becomes two COUNT subqueries.
#pragma warning disable CA1860
                        HasSubtitleTracks = f.Subtitles.Any(),
#pragma warning restore CA1860
                        HasSubtitleFiles = f.SubtitleFiles.Any(static s => s.Source != SubtitleSource.Removed),
                        ContentStamp = f.ContentStamp,
                        MetadataStamp = f.MetadataStamp,
                        ThumbnailStamp = f.ThumbnailStamp,
                        IsMetadataSuppressed = f.IsMetadataSuppressed,
                        IsThumbnailSuppressed = f.IsThumbnailSuppressed,
                        IsThumbnailRebuildForced = f.IsThumbnailRebuildForced,
                        MetadataFailureCount = f.MetadataFailureCount,
                        ThumbnailFailureCount = f.ThumbnailFailureCount,
                        ThumbnailPublicId = f.Thumbnail != null ? f.Thumbnail.PublicId : null,
                    },
                    DirectoryFullPath = f.Directory != null ? f.Directory.FullPath : null,
                    AudioStreams = f.AudioStreams
                        .OrderBy(a => a.StreamIndex)
                        .Select(a => new AudioStreamDto
                        {
                            StreamIndex = a.StreamIndex,
                            Title = a.Title,
                            IsDefault = a.IsDefault,
                            Duration = a.Duration,
                            Codec = a.Codec,
                            Bitrate = a.Bitrate,
                            SampleRate = a.SampleRate,
                            Channels = a.Channels,
                            Language = a.Language,
                        })
                        .ToList(),
                    Video = f.Video == null
                        ? null
                        : new VideoStreamDto
                        {
                            Duration = f.Video.Duration,
                            Width = f.Video.Width,
                            Height = f.Video.Height,
                            FrameRate = f.Video.FrameRate,
                            AspectRatio = f.Video.AspectRatio,
                            Bitrate = f.Video.Bitrate,
                            PixelFormat = f.Video.PixelFormat,
                            Rotation = f.Video.Rotation,
                            Codec = f.Video.Codec,
                        },
                    Subtitles = f.Subtitles
                        .OrderBy(s => s.StreamIndex)
                        .Select(s => new SubtitleStreamDto
                        {
                            StreamIndex = s.StreamIndex,
                            Language = s.Language,
                            Codec = s.Codec,
                            ExternalFilePath = s.ExternalFilePath,
                        })
                        .ToList(),
                    Thumbnail = f.Thumbnail == null
                        ? null
                        : new ThumbnailDto
                        {
                            PublicId = f.Thumbnail.PublicId,
                            MediaFilePublicId = f.PublicId,
                            FilePath = f.Thumbnail.FilePath,
                            MediaFileFullPath = f.FullPath,
                            Mime = f.Thumbnail.Mime,
                            Width = f.Thumbnail.Width,
                            Height = f.Thumbnail.Height,
                            SizeInBytes = f.Thumbnail.SizeInBytes,
                            HasStoredContent = f.Thumbnail.Content != null,
                        },
                })
                .TagWith(nameof(MediaFileRepository) + "." + nameof(GetWithDetailsAsync))
                .FirstOrDefaultAsync(cancellationToken);
        }

        public Task<int> CountByDirectoryAsync(
            Guid directoryPublicId,
            CancellationToken cancellationToken = default)
        {
            return ProjectFiles(
                    f => f.Directory != null && f.Directory.PublicId == directoryPublicId,
                    hiddenFolders: _visibility.HiddenFromListings)
                .TagWith(nameof(MediaFileRepository) + "." + nameof(CountByDirectoryAsync))
                .CountAsync(cancellationToken);
        }

        /// <summary>
        /// One page of a directory's files, ordered and sliced by the database.
        /// </summary>
        /// <remarks>
        /// Browse used to read every row in the folder, sort the whole list in memory and then hand back
        /// at most a hundred: a 5,000-file folder cost 5,000 DTOs per request, and the backing array
        /// crossed the large object heap past about ten thousand entries.
        /// <para>
        /// Both sort keys are now covered by a composite index leading on <c>DirectoryId</c>
        /// - <c>(DirectoryId, Title)</c> and <c>(DirectoryId, FileCreatedUtc)</c> - so SQLite satisfies
        /// the filter and the order from one index. This comment used to claim they were indexed when
        /// only <c>Title</c> was, and only on its own: with single-column indexes SQLite can serve the
        /// filter or the order but not both, so it sorted the matched rows in a temp B-tree, and
        /// <c>UseMemoryTempStore</c> is <c>false</c>, which put that B-tree on the platter.
        /// <c>FileCreatedUtc</c> had no index at all - distinct from the indexed <c>CreatedUtc</c>.
        /// </para>
        /// </remarks>
        public async Task<IReadOnlyList<MediaFileDto>> GetByDirectoryPageAsync(
            Guid directoryPublicId,
            int skip,
            int take,
            bool sortByDate,
            bool descending,
            CancellationToken cancellationToken = default)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(skip);

            if (take <= 0)
            {
                return [];
            }

            var query = FilterFiles(
                f => f.Directory != null && f.Directory.PublicId == directoryPublicId,
                hiddenFolders: _visibility.HiddenFromListings);

            return await ProjectFiles(OrderFolderFiles(query, sortByDate, descending)).Skip(skip).Take(take)
                .TagWith(nameof(MediaFileRepository) + "." + nameof(GetByDirectoryPageAsync))
                .ToListAsync(cancellationToken);
        }

        /// <remarks>
        /// The same filter, order and slice as <see cref="GetByDirectoryPageAsync"/>, so the indexes its
        /// remarks describe serve this query too; only the projection differs.
        /// </remarks>
        public async Task<IReadOnlyList<MediaFileBrowseDto>> GetBrowseByDirectoryPageAsync(
            Guid directoryPublicId,
            int skip,
            int take,
            bool sortByDate,
            bool descending,
            CancellationToken cancellationToken = default)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(skip);

            if (take <= 0)
            {
                return [];
            }

            var query = FilterFiles(
                f => f.Directory != null && f.Directory.PublicId == directoryPublicId,
                hiddenFolders: _visibility.HiddenFromListings);

            return await OrderFolderFiles(query, sortByDate, descending).Select(_browseProjection).Skip(skip).Take(take)
                .TagWith(nameof(MediaFileRepository) + "." + nameof(GetBrowseByDirectoryPageAsync))
                .ToListAsync(cancellationToken);
        }

        public async Task<MediaFileNeighboursDto> GetPlayableNeighboursAsync(
            Guid directoryPublicId,
            Guid filePublicId,
            CancellationToken cancellationToken = default)
        {
            // Two columns, not a MediaFileDto. Deliberately NOT composed over ProjectFiles: that
            // projection carries correlated subqueries for duration and the audio stream, and narrowing
            // it afterwards is not guaranteed to remove them from the emitted SQL. Same predicate, same
            // hidden-path filter, and the folder page's own order through OrderFolderFiles - title, then the
            // row key for a tie - so the buttons walk exactly the sequence the listing shows (ADR 0043).
            //
            // `!= null` rather than `is null`: the latter is a compile error inside an expression tree.
            IQueryable<MediaFileEntity> query = _dbContext.Files
                .AsNoTracking()
                .Where(f => f.Directory != null && f.Directory.PublicId == directoryPublicId);

            var siblings = await OrderFolderFiles(ExcludeHidden(query), sortByDate: false, descending: false)
                .Select(static f => new { f.PublicId, f.Mime })
                .TagWith(nameof(MediaFileRepository) + "." + nameof(GetPlayableNeighboursAsync))
                .ToListAsync(cancellationToken);

            // Playable filtered here rather than in SQL: DlnaMime maps to a media kind through
            // DlnaMimeCatalog, a dictionary lookup no expression tree can translate. Emitting the
            // equivalent IN list would pin a hundred enum members into the query and drift the moment
            // the catalog gains a format.
            var playable = siblings
                .Where(static s => s.Mime.ToMedia() is DlnaMedia.Video or DlnaMedia.Audio or DlnaMedia.Image)
                .ToList();

            var index = playable.FindIndex(s => s.PublicId == filePublicId);

            return new MediaFileNeighboursDto
            {
                Index = index,
                Count = playable.Count,
                PreviousPublicId = index > 0
                    ? playable[index - 1].PublicId
                    : null,
                NextPublicId = index >= 0 && index < playable.Count - 1
                    ? playable[index + 1].PublicId
                    : null,
            };
        }

        public async Task<IReadOnlyList<MediaFileDto>> GetRecentlyAddedAsync(
            int count,
            CancellationToken cancellationToken = default)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(count);

            return await ProjectFiles(predicate: null, hiddenFolders: _visibility.HiddenFromListings)
                .OrderByDescending(static f => f.CreatedUtc)
                .Take(count)
                .TagWith(nameof(MediaFileRepository) + "." + nameof(GetRecentlyAddedAsync))
                .ToListAsync(cancellationToken);
        }

        public async Task<IReadOnlyList<MediaFileBrowseDto>> GetBrowseRecentlyAddedAsync(
            int count,
            CancellationToken cancellationToken = default)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(count);

            // Ordered before projecting: the indexing date it sorts on is not a column Browse reads.
            return await FilterFiles(predicate: null, _visibility.HiddenFromListings)
                .OrderByDescending(static f => f.CreatedUtc)
                .Select(_browseProjection)
                .Take(count)
                .TagWith(nameof(MediaFileRepository) + "." + nameof(GetBrowseRecentlyAddedAsync))
                .ToListAsync(cancellationToken);
        }

        public async Task<IReadOnlyList<MediaFileDto>> GetPendingProcessingAsync(
            int maxCount,
            int maxFailureCount,
            IReadOnlyCollection<Guid>? excludedPublicIds = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCount);

            // The suppression flags are what make "clear" different from "recreate": a cleared file has
            // nothing to serve and must stay that way until asked for, so it is excluded here rather than
            // picked up on the next pass.
            // Hidden files are excluded unconditionally: retiring a folder through ExcludeFolders is meant
            // to stop work on it, so there is no caller that wants ffprobe and thumbnails run over content
            // no renderer will ever be shown.
            // ExcludeFolders alone, deliberately, and the one place the two kinds of hiding differ in this
            // direction: a temporarily hidden folder stays current, so it must still get its metadata and
            // its thumbnails - otherwise revealing it would show a wall of blank tiles until a later pass.
            // The predicate is the filter of the partial index IX_Files_PendingProcessing, word for word as EF
            // emits it, the cap as a literal so the match is textual, because SQLite uses a partial index only
            // when a WHERE term matches its filter. See ADR 0051 and PendingClaimIndexTest.
            var pending = ProjectFiles(
                f =>
                    (!f.IsMetadataSuppressed
                        && f.MetadataStamp != f.ContentStamp
                        && f.MetadataFailureCount < EF.Constant(maxFailureCount))
                    || (!f.IsThumbnailSuppressed
                        && f.ThumbnailStamp != f.ContentStamp
                        && f.ThumbnailFailureCount < EF.Constant(maxFailureCount)),
                hiddenFolders: HiddenPathQuery.AsEntries(_options.CurrentValue.Library.ExcludeFolders));

            // Only while the row still carries a failure. Recreating, letting a file back in and a change
            // of content all reset the counts, and none of those should wait out a retry delay.
            if (excludedPublicIds is { Count: > 0 })
            {
                pending = pending.Where(f =>
                    !excludedPublicIds.Contains(f.PublicId)
                    || (f.MetadataFailureCount == 0 && f.ThumbnailFailureCount == 0));
            }

            return await pending
                .OrderBy(static f => f.CreatedUtc)
                .Take(maxCount)
                .TagWith(nameof(MediaFileRepository) + "." + nameof(GetPendingProcessingAsync))
                .ToListAsync(cancellationToken);
        }

        public async Task<IReadOnlySet<string>> GetExistingPathsAsync(
            IReadOnlyCollection<string> fullPaths,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(fullPaths);

            if (fullPaths.Count == 0)
            {
                return new HashSet<string>(StringComparer.Ordinal);
            }

            var found = await _dbContext.Files
                .AsNoTracking()
                .Where(f => fullPaths.Contains(f.FullPath))
                .Select(static f => f.FullPath)
                .TagWith(nameof(MediaFileRepository) + "." + nameof(GetExistingPathsAsync))
                .ToListAsync(cancellationToken);

            return new HashSet<string>(found, StringComparer.Ordinal);
        }

        public async Task<IReadOnlyList<IndexedFileDto>> GetIndexedPageAsync(
            string? afterFullPath,
            int take,
            CancellationToken cancellationToken = default)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(take);

            var query = _dbContext.Files.AsNoTracking();

            if (afterFullPath is not null)
            {
                query = query.Where(f => string.Compare(f.FullPath, afterFullPath) > 0);
            }

            return await query
                .OrderBy(static f => f.FullPath)
                .Take(take)
                .Select(static f => new IndexedFileDto
                {
                    PublicId = f.PublicId,
                    FullPath = f.FullPath,
                    ContentStamp = f.ContentStamp,
                })
                .TagWith(nameof(MediaFileRepository) + "." + nameof(GetIndexedPageAsync))
                .ToListAsync(cancellationToken);
        }

        public async Task<IReadOnlyList<IndexedFileDto>> FindByContentStampsAsync(
            IReadOnlyCollection<string> contentStamps,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(contentStamps);

            if (contentStamps.Count == 0)
            {
                return [];
            }

            return await _dbContext.Files
                .AsNoTracking()
                .Where(f => contentStamps.Contains(f.ContentStamp))
                .Select(static f => new IndexedFileDto
                {
                    PublicId = f.PublicId,
                    FullPath = f.FullPath,
                    ContentStamp = f.ContentStamp,
                })
                .TagWith(nameof(MediaFileRepository) + "." + nameof(FindByContentStampsAsync))
                .ToListAsync(cancellationToken);
        }

        public async Task<(bool Moved, string? AbandonedThumbnailPath)> MoveOrRenameAsync(
            Guid publicId,
            Guid supersededPublicId,
            CancellationToken cancellationToken = default)
        {
            try
            {
                var kept = await _dbContext.Files
                    .Include(static f => f.Thumbnail)
                    .TagWith(nameof(MediaFileRepository) + "." + nameof(MoveOrRenameAsync))
                    .FirstOrDefaultAsync(f => f.PublicId == publicId, cancellationToken);

                var superseded = await _dbContext.Files
                    .TagWith(nameof(MediaFileRepository) + "." + nameof(MoveOrRenameAsync))
                    .FirstOrDefaultAsync(f => f.PublicId == supersededPublicId, cancellationToken);

                if (kept is null || superseded is null || kept.Id == superseded.Id)
                {
                    return (false, null);
                }

                // Every location field is taken from the row the scan just inserted rather than recomputed
                // here: that row was built by the scanner from the file as it now is, so the directory link
                // and the name are already resolved and cannot disagree with what the rest of the pass saw.
                var fullPath = superseded.FullPath;
                var fileName = superseded.FileName;
                var title = superseded.Title;
                var extension = superseded.Extension;
                var directoryId = superseded.DirectoryId;
                var fileCreatedUtc = superseded.FileCreatedUtc;
                var fileModifiedUtc = superseded.FileModifiedUtc;
                var sizeInBytes = superseded.SizeInBytes;
                var contentStamp = superseded.ContentStamp;

                // Saved in two steps on purpose. FullPath is uniquely indexed, so moving the kept row onto a
                // path the superseded row still occupies depends on EF choosing to emit the delete first -
                // which it does not guarantee. Freeing the path in its own round trip makes the order ours.
                // Deliberately untransacted: a failure between the two leaves the file simply un-indexed, and
                // the next pass inserts it and pairs it again, so the window costs a scan rather than a row.
                _ = _dbContext.Files.Remove(superseded);

                _ = await _dbContext.SaveChangesAsync(cancellationToken);

                kept.FullPath = fullPath;
                kept.FileName = fileName;
                kept.Title = title;
                kept.Extension = extension;
                kept.DirectoryId = directoryId;
                kept.FileCreatedUtc = fileCreatedUtc;
                kept.FileModifiedUtc = fileModifiedUtc;
                kept.SizeInBytes = sizeInBytes;
                kept.ContentStamp = contentStamp;

                // The preview lives beside the media, so its path is derived from the old folder and is wrong
                // the moment the file moves. Dropped and re-made rather than moved on disc, which is what the
                // reference does: one regenerated preview is cheaper than a file operation that can half-fail
                // and leave the row pointing at neither copy.
                var abandonedThumbnailPath = kept.Thumbnail?.FilePath;

                if (kept.Thumbnail is not null)
                {
                    _ = _dbContext.Thumbnails.Remove(kept.Thumbnail);

                    kept.Thumbnail = null;
                    kept.ThumbnailStamp = null;
                    kept.ThumbnailFailureCount = 0;
                }

                _ = await _dbContext.SaveChangesAsync(cancellationToken);

                return (true, abandonedThumbnailPath);
            }
            finally
            {
                // The scan holds one context for the whole pass, so rows left tracked here would be re-walked
                // by every later save - see InsertAsync. A failed save is forgotten too, or it is re-submitted.
                _dbContext.ForgetTrackedEntities();
            }
        }

        public async Task<int> UpdateContentAsync(
            IReadOnlyCollection<MediaFileContentUpdateDto> updates,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(updates);

            if (updates.Count == 0)
            {
                return 0;
            }

            var byPublicId = updates.ToDictionary(static u => u.PublicId);
            var publicIds = byPublicId.Keys.ToArray();

            var entities = await _dbContext.Files
                .Where(f => publicIds.Contains(f.PublicId))
                .TagWith(nameof(MediaFileRepository) + "." + nameof(UpdateContentAsync))
                .ToListAsync(cancellationToken);

            foreach (var entity in entities)
            {
                var update = byPublicId[entity.PublicId];

                entity.SizeInBytes = update.SizeInBytes;
                entity.FileModifiedUtc = update.FileModifiedUtc;
                entity.ContentStamp = update.ContentStamp;

                // Clearing the stamps is what puts the file back in the processing queue.
                entity.MetadataStamp = null;
                entity.ThumbnailStamp = null;
                entity.MetadataFailureCount = 0;
                entity.ThumbnailFailureCount = 0;

                // The content changed, so a previous failure to cache it says nothing about the new
                // bytes - a file that was too large may now be small enough. Left set, this flag was
                // permanent: it was written in one place and cleared nowhere, so one failed read
                // condemned the path forever. The reference clears its own equivalent both ways.
                entity.IsExcludedFromCache = false;
            }

            try
            {
                _ = await _dbContext.SaveChangesAsync(cancellationToken);
            }
            finally
            {
                // Same reason as MoveOrRenameAsync: the scan's context would otherwise keep every
                // updated row and re-walk them all on each later save.
                _dbContext.ForgetTrackedEntities();
            }

            return entities.Count;
        }

        public async Task<bool> UpdateDlnaMappingAsync(
            Guid publicId,
            DlnaMime mime,
            string? dlnaProfileName,
            CancellationToken cancellationToken = default)
        {
            // Gated here rather than only in the editor, because the editor's dropdown is client-side.
            // `Enum.TryParse` accepts a numeric string, so a bound enum can arrive undefined - the same
            // hole LibraryIndexer.BuildScanOptions already guards, and its comment there names the admin
            // editor as the validation that was assumed and was not enough.
            if (!Enum.IsDefined(mime) || !mime.IsServable() || !IsValidProfileName(dlnaProfileName))
            {
                return false;
            }

            // AsNoTracking, and this is load-bearing rather than tidiness. A Blazor circuit holds ONE DI
            // scope for its whole life, so this context's identity map accumulates across every click -
            // and a tracked read for an already-tracked row returns the cached copy, not the row. The
            // comparison below reads a VALUE, and the ExecuteUpdate siblings (ResetCacheExclusionAsync,
            // RecordProcessingFailureAsync) bypass the tracker entirely, so a cached copy can disagree
            // with the database with nothing to signal it.
            var current = await _dbContext.Files
                .AsNoTracking()
                .Where(f => f.PublicId == publicId)
                .Select(static f => new { f.Mime })
                .TagWith(nameof(MediaFileRepository) + "." + nameof(UpdateDlnaMappingAsync))
                .FirstOrDefaultAsync(cancellationToken);

            if (current is null)
            {
                return false;
            }

            // Blank resolves to the catalogue's own profile for the type, which is what the insert path
            // stores. Storing null instead would put two files identical on the wire into two different
            // states, and the admin facts row renders the column directly.
            var profileName = string.IsNullOrWhiteSpace(dlnaProfileName)
                ? mime.ToMainProfileName()
                : dlnaProfileName.Trim();

            // Derived, not chosen - the same rule LibraryIndexer applies at insert. A picture retyped as
            // video that kept imageItem would claim one thing in its class and another in its type.
            var upnpClass = mime.ToDefaultItemClass();

            _ = await _dbContext.Files
                .Where(f => f.PublicId == publicId)
                .TagWith(nameof(MediaFileRepository) + "." + nameof(UpdateDlnaMappingAsync))
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(f => f.Mime, _ => mime)
                        .SetProperty(f => f.DlnaProfileName, _ => profileName)
                        .SetProperty(f => f.UpnpClass, _ => upnpClass),
                    cancellationToken);

            if (current.Mime.ToMedia() != mime.ToMedia())
            {
                // Its own statement rather than more setters above, because it must not run when only the
                // profile or the container changed. Both the metadata probe and the thumbnail generator
                // dispatch on the media KIND, so on a kind change everything already stored was produced
                // by the pipeline for the old one - a video retyped to a picture otherwise keeps
                // advertising a duration and a video codec on an imageItem. Clearing the stamps is what
                // re-queues it; SaveMetadataAsync replaces the stream rows wholesale, so nothing is
                // deleted here.
                _ = await _dbContext.Files
                    .Where(f => f.PublicId == publicId)
                    .TagWith(nameof(MediaFileRepository) + "." + nameof(UpdateDlnaMappingAsync))
                    .ExecuteUpdateAsync(
                        setters => setters
                            .SetProperty(static f => f.MetadataStamp, static _ => null)
                            .SetProperty(static f => f.ThumbnailStamp, static _ => null)
                            .SetProperty(static f => f.MetadataFailureCount, static _ => 0)
                            .SetProperty(static f => f.ThumbnailFailureCount, static _ => 0)
                            .SetProperty(static f => f.IsMetadataSuppressed, static _ => false)
                            .SetProperty(static f => f.IsThumbnailSuppressed, static _ => false)
                            .SetProperty(static f => f.IsThumbnailRebuildForced, static _ => true),
                        cancellationToken);
            }

            return true;
        }

        /// <remarks>
        /// A DLNA.ORG_PN token, which is letters, digits and underscores. The column declares
        /// <c>HasMaxLength(128)</c> but SQLite ignores a declared text length and EF Core validates none,
        /// so this is the only thing bounding what reaches
        /// <c>DLNA.ORG_PN={profile};DLNA.ORG_OP=...</c> - where a <c>;</c> would append fields of its own.
        /// </remarks>
        private static bool IsValidProfileName(string? dlnaProfileName)
        {
            if (string.IsNullOrWhiteSpace(dlnaProfileName))
            {
                return true;
            }

            var trimmed = dlnaProfileName.AsSpan().Trim();

            if (trimmed.Length > MaxProfileNameLength)
            {
                return false;
            }

            foreach (var character in trimmed)
            {
                if (!char.IsAsciiLetterOrDigit(character) && character != '_')
                {
                    return false;
                }
            }

            return true;
        }

        public async Task SaveMetadataAsync(
            Guid publicId,
            MediaMetadataResult metadata,
            string extractedFromContentStamp,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(metadata);
            ArgumentException.ThrowIfNullOrWhiteSpace(extractedFromContentStamp);

            // Split: AudioStreams and Subtitles are both collections, so a single query multiplies their
            // rows against each other and repeats a FullPath declared at 4096 chars in every one.
            var entity = await _dbContext.Files
                .AsSplitQuery()
                .Include(static f => f.AudioStreams)
                .Include(static f => f.Video)
                .Include(static f => f.Subtitles)
                .TagWith(nameof(MediaFileRepository) + "." + nameof(SaveMetadataAsync))
                .FirstOrDefaultAsync(f => f.PublicId == publicId, cancellationToken);

            if (entity is null)
            {
                return;
            }

            ApplyAudioStreams(entity, metadata.AudioStreams);
            ApplyVideo(entity, metadata.Video);
            ApplySubtitles(entity, metadata.Subtitles);

            await ApplyTagsAsync(entity.Id, metadata.Tags, cancellationToken);

            // Stamping with the current content stamp is what removes the file from the pending query -
            // so it is only correct when the content has not moved on since the extraction ran. If the
            // file changed mid-probe, ReconcileFilesAsync has already advanced ContentStamp, and stamping
            // it here would mark the row current while holding metadata read from the previous bytes.
            // The pending predicate would then never fire again and the stale metadata would be permanent.
            if (string.Equals(entity.ContentStamp, extractedFromContentStamp, StringComparison.Ordinal))
            {
                entity.MetadataStamp = entity.ContentStamp;
                entity.MetadataFailureCount = 0;
            }

            _ = await _dbContext.SaveChangesAsync(cancellationToken);
        }

        /// <remarks>
        /// Replaced wholesale rather than merged. A tag that has been removed from the file has to
        /// disappear from the row too, and there is no stable identity to match a tag on - the name is
        /// not unique once a container repeats one per track. The set is small enough that rewriting it
        /// is cheaper than working out what changed.
        /// <para>
        /// Loaded and written through the tag table directly, because the relationship is declared from
        /// that side alone and <c>MediaFileEntity</c> deliberately carries no navigation to it.
        /// </para>
        /// </remarks>
        private async Task ApplyTagsAsync(
            int mediaFileId,
            IReadOnlyList<MediaFileTagDto> tags,
            CancellationToken cancellationToken)
        {
            var existing = await _dbContext.MediaFileTags
                .Where(t => t.MediaFileId == mediaFileId)
                .TagWith(nameof(MediaFileRepository) + "." + nameof(ApplyTagsAsync))
                .ToListAsync(cancellationToken);

            if (existing.Count == 0 && tags.Count == 0)
            {
                return;
            }

            _dbContext.MediaFileTags.RemoveRange(existing);

            for (var index = 0; index < tags.Count; index++)
            {
                var tag = tags[index];

                _ = _dbContext.MediaFileTags.Add(new MediaFileTagEntity
                {
                    MediaFileId = mediaFileId,
                    StreamIndex = tag.StreamIndex,
                    Name = tag.Name,
                    Value = tag.Value,
                });
            }
        }

        public async Task<IReadOnlyList<MediaFileTagDto>> GetTagsAsync(
            Guid publicId,
            CancellationToken cancellationToken = default)
        {
            // Joined explicitly because the tag table carries no navigation back to the file - the
            // relationship is declared from the tag side alone so that adding it altered nothing that
            // already existed. Insertion order is the container's own order, which is the order worth
            // showing.
            var query =
                from tag in _dbContext.MediaFileTags.AsNoTracking()
                join file in _dbContext.Files on tag.MediaFileId equals file.Id
                where file.PublicId == publicId
                orderby tag.Id
                select new MediaFileTagDto
                {
                    StreamIndex = tag.StreamIndex,
                    Name = tag.Name,
                    Value = tag.Value,
                };

            return await query
                .TagWith(nameof(MediaFileRepository) + "." + nameof(GetTagsAsync))
                .ToListAsync(cancellationToken);
        }

        public Task<ThumbnailDto?> GetThumbnailByPublicIdAsync(
            Guid thumbnailPublicId,
            CancellationToken cancellationToken = default)
        {
            return HiddenPathQuery
                .ExcludeHiddenThumbnails(_dbContext.Thumbnails.AsNoTracking(), _visibility.HiddenFromDelivery)
                .Where(t => t.PublicId == thumbnailPublicId)
                .Select(static t => new ThumbnailDto
                {
                    PublicId = t.PublicId,
                    MediaFilePublicId = t.MediaFile != null ? t.MediaFile.PublicId : Guid.Empty,
                    FilePath = t.FilePath,
                    MediaFileFullPath = t.MediaFile != null ? t.MediaFile.FullPath : null,
                    Mime = t.Mime,
                    Width = t.Width,
                    Height = t.Height,
                    SizeInBytes = t.SizeInBytes,
                    HasStoredContent = t.Content != null,
                })
                .TagWith(nameof(MediaFileRepository) + "." + nameof(GetThumbnailByPublicIdAsync))
                .FirstOrDefaultAsync(cancellationToken);
        }

        public Task<byte[]?> GetThumbnailContentAsync(
            Guid thumbnailPublicId,
            CancellationToken cancellationToken = default)
        {
            return _dbContext.Thumbnails
                .AsNoTracking()
                .Where(t => t.PublicId == thumbnailPublicId && t.Content != null)
                .Select(static t => t.Content!.Data)
                .TagWith(nameof(MediaFileRepository) + "." + nameof(GetThumbnailContentAsync))
                .FirstOrDefaultAsync(cancellationToken);
        }

        public async Task SaveThumbnailAsync(
            Guid publicId,
            GeneratedThumbnail thumbnail,
            string extractedFromContentStamp,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(thumbnail);
            ArgumentException.ThrowIfNullOrWhiteSpace(extractedFromContentStamp);

            // The blob is deliberately NOT included. Removing the thumbnail cascades into its content
            // row in the database, so loading roughly 40 KB per save to delete a row we already know the
            // key of was pure waste - about 800 MB of reads across a 20,000-file re-thumbnail.
            var entity = await _dbContext.Files
                .Include(static f => f.Thumbnail)
                .TagWith(nameof(MediaFileRepository) + "." + nameof(SaveThumbnailAsync))
                .FirstOrDefaultAsync(f => f.PublicId == publicId, cancellationToken);

            if (entity is null)
            {
                return;
            }

            if (entity.Thumbnail is not null)
            {
                _dbContext.Thumbnails.Remove(entity.Thumbnail);
            }

            entity.Thumbnail = new ThumbnailEntity
            {
                FilePath = thumbnail.FilePath,
                Mime = thumbnail.Mime,
                Width = thumbnail.Width,
                Height = thumbnail.Height,
                SizeInBytes = thumbnail.SizeInBytes,
                Content = thumbnail.Content is null
                    ? null
                    : new ThumbnailContentEntity { Data = thumbnail.Content },
            };

            // Conditional for the same reason as SaveMetadataAsync: a file that changed while its
            // thumbnail was being generated must stay pending rather than be marked current for content
            // the image does not depict.
            if (string.Equals(entity.ContentStamp, extractedFromContentStamp, StringComparison.Ordinal))
            {
                entity.ThumbnailStamp = entity.ContentStamp;
                entity.ThumbnailFailureCount = 0;

                // The rebuild asked for has happened, so adoption is allowed again. Cleared alongside
                // the stamp rather than unconditionally: a file that changed mid-generation stays
                // pending, and it must stay forced too or the next pass would adopt the image that was
                // just superseded.
                entity.IsThumbnailRebuildForced = false;
            }

            _ = await _dbContext.SaveChangesAsync(cancellationToken);
        }

        public async Task MarkThumbnailNotApplicableAsync(
            Guid publicId,
            string claimedContentStamp,
            CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(claimedContentStamp);

            // One UPDATE instead of a tracked load and a save: once per audio file on a first fill. Only while
            // the row still holds the stamp that was claimed - the same guard as SaveThumbnailAsync.
            _ = await _dbContext.Files
                .Where(f => f.PublicId == publicId && f.ContentStamp == claimedContentStamp)
                .TagWith(nameof(MediaFileRepository) + "." + nameof(MarkThumbnailNotApplicableAsync))
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(static f => f.ThumbnailStamp, claimedContentStamp),
                    cancellationToken);
        }

        public async Task RecordProcessingFailureAsync(
            Guid publicId,
            bool metadataFailed,
            bool thumbnailFailed,
            CancellationToken cancellationToken = default)
        {
            // Incremented server-side rather than read-modify-written. There is no concurrency token on
            // MediaFileEntity, and an operator clicking "Recreate" between the worker claiming a file and
            // this write used to be silently reverted: the reset set the count to 0, this wrote the stale
            // base + 1, and the file crossed MaxFailureCount and was never returned again while the UI
            // said it had been queued.
            if (!metadataFailed && !thumbnailFailed)
            {
                return;
            }

            // One statement for both halves: a half that did not fail adds 0, which leaves its count as it was.
            var metadataIncrement = metadataFailed ? 1 : 0;
            var thumbnailIncrement = thumbnailFailed ? 1 : 0;

            _ = await _dbContext.Files
                .Where(f => f.PublicId == publicId)
                .TagWith(nameof(MediaFileRepository) + "." + nameof(RecordProcessingFailureAsync))
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(f => f.MetadataFailureCount, f => f.MetadataFailureCount + metadataIncrement)
                        .SetProperty(f => f.ThumbnailFailureCount, f => f.ThumbnailFailureCount + thumbnailIncrement),
                    cancellationToken);
        }

        public async Task MarkExcludedFromCacheAsync(
            Guid publicId,
            CancellationToken cancellationToken = default)
        {
            // One UPDATE instead of a tracked load and a save; a row already barred matches nothing.
            _ = await _dbContext.Files
                .Where(f => f.PublicId == publicId && !f.IsExcludedFromCache)
                .TagWith(nameof(MediaFileRepository) + "." + nameof(MarkExcludedFromCacheAsync))
                .ExecuteUpdateAsync(
                    static setters => setters.SetProperty(static f => f.IsExcludedFromCache, static _ => true),
                    cancellationToken);
        }

        public async Task<int> ResetCacheExclusionAsync(
            MediaFileScope scope,
            CancellationToken cancellationToken = default)
        {
            var files = await ResolveScopeAsync(scope, cancellationToken);

            if (files is null)
            {
                return 0;
            }

            // Narrowed to the barred rows, so the count the operator is shown is what was let back in
            // rather than how many files the scope happened to cover.
            return await files
                .Where(static f => f.IsExcludedFromCache)
                .TagWith(nameof(MediaFileRepository) + "." + nameof(ResetCacheExclusionAsync))
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(static f => f.IsExcludedFromCache, static _ => false),
                    cancellationToken);
        }

        /// <remarks>
        /// Replaced wholesale rather than merged, the way <see cref="ApplySubtitles"/> is: a re-probe can
        /// return a different number of tracks, and matching them up by index would keep a stale row when
        /// the count shrinks.
        /// </remarks>
        private static void ApplyAudioStreams(MediaFileEntity entity, IReadOnlyList<AudioStreamDto> audioStreams)
        {
            entity.AudioStreams.Clear();

            foreach (var audio in audioStreams)
            {
                entity.AudioStreams.Add(new AudioStreamEntity
                {
                    StreamIndex = audio.StreamIndex,
                    Title = audio.Title,
                    IsDefault = audio.IsDefault,
                    Duration = audio.Duration,
                    Codec = audio.Codec,
                    Bitrate = audio.Bitrate,
                    SampleRate = audio.SampleRate,
                    Channels = audio.Channels,
                    Language = audio.Language,
                });
            }
        }

        private static void ApplyVideo(MediaFileEntity entity, VideoStreamDto? video)
        {
            if (video is null)
            {
                entity.Video = null;
                return;
            }

            entity.Video ??= new VideoStreamEntity();
            entity.Video.Duration = video.Duration;
            entity.Video.Width = video.Width;
            entity.Video.Height = video.Height;
            entity.Video.FrameRate = video.FrameRate;
            entity.Video.AspectRatio = video.AspectRatio;
            entity.Video.Bitrate = video.Bitrate;
            entity.Video.PixelFormat = video.PixelFormat;
            entity.Video.Rotation = video.Rotation;
            entity.Video.Codec = video.Codec;
        }

        /// <summary>
        /// Replaces the tracks wholesale: a re-probe is the authority on what the container holds.
        /// </summary>
        private static void ApplySubtitles(MediaFileEntity entity, IReadOnlyList<SubtitleStreamDto> subtitles)
        {
            entity.Subtitles.Clear();

            foreach (var subtitle in subtitles)
            {
                entity.Subtitles.Add(new SubtitleStreamEntity
                {
                    StreamIndex = subtitle.StreamIndex,
                    Language = subtitle.Language,
                    Codec = subtitle.Codec,
                    ExternalFilePath = subtitle.ExternalFilePath,
                });
            }
        }

        public async Task<MediaLanguagesDto> GetLanguagesAsync(CancellationToken cancellationToken = default)
        {
            // Reached through Files rather than off the stream tables directly, so ExcludeHidden applies.
            // Querying AudioStreams/SubtitleStreams straight was a fourth, undocumented exception to the
            // one-library rule: a hidden folder's languages still populated the search page's dropdowns,
            // which both tells the operator what is in there and offers a filter that then matches
            // nothing visible. SQLite joins a file per track, so hiding is judged per folder (ADR 0055).
            var visible = ExcludeHiddenByDirectory(_dbContext.Files.AsNoTracking());

            var audio = await visible
                .SelectMany(static f => f.AudioStreams)
                .Where(static a => a.Language != null)
                .Select(static a => a.Language!)
                .Distinct()
                .OrderBy(static language => language)
                .TagWith(nameof(MediaFileRepository) + "." + nameof(GetLanguagesAsync))
                .ToListAsync(cancellationToken);

            // Linked subtitle files too, so every language the search can match is one it offers.
            var subtitle = await visible
                .SelectMany(static f => f.Subtitles)
                .Where(static s => s.Language != null)
                .Select(static s => s.Language!)
                .Union(visible
                    .SelectMany(static f => f.SubtitleFiles)
                    .Where(static s => s.Language != null && s.Source != SubtitleSource.Removed)
                    .Select(static s => s.Language!))
                .OrderBy(static language => language)
                .TagWith(nameof(MediaFileRepository) + "." + nameof(GetLanguagesAsync))
                .ToListAsync(cancellationToken);

            return new MediaLanguagesDto
            {
                Audio = audio,
                Subtitle = subtitle,
            };
        }

        public Task<int> CountAsync(CancellationToken cancellationToken = default)
        {
            return _dbContext.Files
                .TagWith(nameof(MediaFileRepository) + "." + nameof(CountAsync))
                .CountAsync(cancellationToken);
        }

        public async Task<LibraryCountsDto> CountByKindAsync(CancellationToken cancellationToken = default)
        {
            // Grouped on the stored MIME, which is what SQL can see; the kind each one maps to is a
            // dictionary lookup in DlnaMimeCatalog and cannot be translated. Every file is read, so hiding is
            // judged per folder (ADR 0055); the subtitle count below starts from the links and keeps the path test.
            var byMime = await ExcludeHiddenByDirectory(_dbContext.Files.AsNoTracking())
                .GroupBy(static f => f.Mime)
                .Select(static g => new { Mime = g.Key, Count = g.Count() })
                .TagWith(nameof(MediaFileRepository) + "." + nameof(CountByKindAsync))
                .ToListAsync(cancellationToken);

            var video = 0;
            var audio = 0;
            var image = 0;
            var other = 0;

            foreach (var row in byMime)
            {
                switch (row.Mime.ToMedia())
                {
                    case DlnaMedia.Video:
                        video += row.Count;
                        break;
                    case DlnaMedia.Audio:
                        audio += row.Count;
                        break;
                    case DlnaMedia.Image:
                        image += row.Count;
                        break;
                    default:
                        other += row.Count;
                        break;
                }
            }

            // Reached through the visible files, as GetLanguagesAsync does, so a hidden folder's links stay hidden.
            var subtitles = await ExcludeHidden(_dbContext.Files.AsNoTracking())
                .SelectMany(static f => f.SubtitleFiles)
                .TagWith(nameof(MediaFileRepository) + "." + nameof(CountByKindAsync))
                .CountAsync(static s => s.Source != SubtitleSource.Removed, cancellationToken);

            return new LibraryCountsDto
            {
                Total = video + audio + image + other,
                Video = video,
                Audio = audio,
                Image = image,
                Other = other,
                Subtitles = subtitles,
            };
        }

        /// <remarks>
        /// A half-open range rather than a <c>LIKE 'path%'</c> prefix, so SQLite can seek the unique
        /// index on <c>FullPath</c> instead of scanning it: the successor character is the separator plus
        /// one, which bounds the subtree exactly and leaves a sibling such as <c>Media2</c> outside it.
        /// The separator is read from the stored path rather than from this host, because the rows carry
        /// the separator of whichever machine indexed them.
        /// </remarks>
        public Task<bool> AnyUnderPathAsync(string folderPath, CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(folderPath);

            var (lower, upper) = SubtreeRange.Of(folderPath);

            return _dbContext.Files
                .AsNoTracking()
                .TagWith(nameof(MediaFileRepository) + "." + nameof(AnyUnderPathAsync))
                .AnyAsync(
                    f => string.Compare(f.FullPath, lower) > 0 && string.Compare(f.FullPath, upper) < 0,
                    cancellationToken);
        }

        public async Task<IReadOnlyList<MediaFileDto>> AddRangeAsync(
            IReadOnlyCollection<MediaFileCreateDto> files,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(files);

            if (files.Count == 0)
            {
                return [];
            }

            var storedIds = await InsertAsync(files, cancellationToken);

            return await ProjectFiles(f => storedIds.Contains(f.PublicId))
                .TagWith(nameof(MediaFileRepository) + "." + nameof(AddRangeAsync))
                .ToListAsync(cancellationToken);
        }

        public async Task<int> AddRangeReturningCountAsync(
            IReadOnlyCollection<MediaFileCreateDto> files,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(files);

            if (files.Count == 0)
            {
                return 0;
            }

            var storedIds = await InsertAsync(files, cancellationToken);

            return storedIds.Length;
        }

        /// <remarks>
        /// The insert both public entry points share. The split exists because the indexer - the only
        /// production caller - used the DTO-returning overload and then read nothing but
        /// <c>Count</c> off it, so a cold index issued 51 extra queries returning 25,504 fully-projected
        /// DTOs, each with three LEFT JOINs and an ordered correlated subquery, purely to be counted:
        /// ~15 MB of managed allocation against a 60 MB target.
        /// </remarks>
        private async Task<Guid[]> InsertAsync(
            IReadOnlyCollection<MediaFileCreateDto> files,
            CancellationToken cancellationToken)
        {
            var directoryKeys = await ResolveDirectoryKeysAsync(files, cancellationToken);
            var entities = new List<MediaFileEntity>(files.Count);

            foreach (var file in files)
            {
                int? directoryId = null;

                if (file.DirectoryPublicId is Guid directoryPublicId)
                {
                    if (!directoryKeys.TryGetValue(directoryPublicId, out var resolvedId))
                    {
                        throw new InvalidOperationException(
                            $"Parent directory '{directoryPublicId}' is not indexed, so '{file.FullPath}' cannot be added.");
                    }

                    directoryId = resolvedId;
                }

                entities.Add(new MediaFileEntity
                {
                    FullPath = file.FullPath,
                    FileName = file.FileName,
                    Title = file.Title,
                    Extension = file.Extension,
                    DirectoryId = directoryId,
                    Mime = file.Mime,
                    DlnaProfileName = file.DlnaProfileName,
                    UpnpClass = file.UpnpClass,
                    SizeInBytes = file.SizeInBytes,
                    FileCreatedUtc = file.FileCreatedUtc,
                    FileModifiedUtc = file.FileModifiedUtc,

                    // Left at default unless the caller supplied one, because DlnaDbContext.StampTimestamps
                    // fills a default CreatedUtc with the current time - that "only if unset" is the seam
                    // this rides on, so do not make it unconditional there.
                    CreatedUtc = file.IndexedUtc ?? default,
                    ContentStamp = file.ContentStamp,
                });
            }

            await _dbContext.Files.AddRangeAsync(entities, cancellationToken);

            try
            {
                _ = await _dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                // The scope lives for the whole pass, so a failed save whose entities stay tracked is
                // re-submitted by every later batch and fails again: one duplicate path ended the pass
                // rather than the batch. Clearing here keeps the failure local, and the throw still
                // reaches the caller.
                _dbContext.ForgetTrackedEntities();
                throw;
            }

            var storedIds = entities.Select(static e => e.PublicId).ToArray();

            // A scan runs every batch through one scope, so without this the tracker keeps every entity
            // inserted so far and DlnaDbContext.StampTimestamps walks all of them on the next save:
            // batch k pays O(500k), which is quadratic over a library and holds the whole of it resident
            // against a 60 MB managed-heap target. Safe here because any re-read by a caller is
            // AsNoTracking and every other read projects into a DTO.
            _dbContext.ForgetTrackedEntities();

            return storedIds;
        }

        public async Task<(int Removed, IReadOnlyList<string> AbandonedThumbnailPaths)> RemoveByPublicIdsAsync(
            IReadOnlyCollection<Guid> publicIds,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(publicIds);

            if (publicIds.Count == 0)
            {
                return (0, []);
            }

            // Read before the delete, because the cascade takes the thumbnail rows with the files and
            // the image paths are only recoverable while they are still there. One projection of one
            // column over the same set the delete matches, not a second pass over the library.
            var abandoned = await _dbContext.Thumbnails
                .AsNoTracking()
                .Where(t => t.MediaFile != null && publicIds.Contains(t.MediaFile.PublicId))
                .Select(static t => t.FilePath)
                .TagWith(nameof(MediaFileRepository) + "." + nameof(RemoveByPublicIdsAsync))
                .ToListAsync(cancellationToken);

            // Metadata, subtitles and the thumbnail follow by cascade, configured on the relationships.
            var removed = await _dbContext.Files
                .Where(f => publicIds.Contains(f.PublicId))
                .TagWith(nameof(MediaFileRepository) + "." + nameof(RemoveByPublicIdsAsync))
                .ExecuteDeleteAsync(cancellationToken);

            return (removed, abandoned);
        }

        private async Task<Dictionary<Guid, int>> ResolveDirectoryKeysAsync(
            IReadOnlyCollection<MediaFileCreateDto> files,
            CancellationToken cancellationToken)
        {
            var wanted = files
                .Select(static f => f.DirectoryPublicId)
                .OfType<Guid>()
                .ToHashSet();

            if (wanted.Count == 0)
            {
                return [];
            }

            // One lookup for the whole batch rather than a query per file.
            return await _dbContext.Directories
                .AsNoTracking()
                .Where(d => wanted.Contains(d.PublicId))
                .TagWith(nameof(MediaFileRepository) + "." + nameof(ResolveDirectoryKeysAsync))
                .ToDictionaryAsync(static d => d.PublicId, static d => d.Id, cancellationToken);
        }

        /// <summary>
        /// Drops rows whose path lies under a configured excluded folder, in SQL.
        /// </summary>
        /// <remarks>
        /// <c>ExcludeFolders</c> hides content that is already indexed as well as skipping new imports, so
        /// an operator can retire a folder from the library without deleting its rows and without a
        /// rescan. The rows stay in the database - this only decides what a renderer is shown.
        /// <para>
        /// <b>Applied to every listing, the admin UI included</b>, so an operator and a television are
        /// never shown different libraries. It must still never reach the indexer's own reads:
        /// <see cref="GetExistingPathsAsync"/> and <see cref="GetIndexedPageAsync"/> decide what to
        /// insert and what to delete, so hiding an already-indexed row from them would make the next scan
        /// re-insert the same path and violate the unique index on <c>FullPath</c> - and would strand a
        /// hidden file's row after its file was deleted from disc. Lookup by identifier or by path is
        /// unfiltered too, so a renderer mid-stream is not cut off and a hidden file's page still opens
        /// from a link.
        /// </para>
        /// <para>
        /// <b>Matched on whole path-segment boundaries</b>, and an entry may be a folder name or a
        /// partial path - <c>@Recycle</c> or <c>Films/Private</c>. This is the same rule as
        /// <see cref="Core.Files.PathExclusion.IsExcluded"/>, which the scanner uses, so the two halves
        /// of the setting now agree; keep them in step.
        /// </para>
        /// <para>
        /// It used to be a raw substring of the whole path, which is what the reference does. <b>A
        /// customer reported the consequence:</b> an entry of <c>path1</c> also hid <c>path1L</c> and
        /// <c>path10</c>, and the operator had no way to see that far more was hidden than they had
        /// named. It was also asymmetric with scanning, so such a folder was imported and then hidden.
        /// Segment alignment is expressed here by wrapping both sides in a separator - <c>/a/b/</c>
        /// contains <c>/b/</c> but not <c>/bL/</c> - and the path's separators are normalised so one
        /// <c>config.json</c> works on the NAS and on a Windows development machine.
        /// </para>
        /// </remarks>
        private IQueryable<MediaFileEntity> ExcludeHidden(IQueryable<MediaFileEntity> query)
        {
            return HiddenPathQuery.ExcludeHiddenFiles(query, _visibility.HiddenFromListings);
        }

        // The same files as ExcludeHidden, each folder's path tested once instead of each file's.
        private IQueryable<MediaFileEntity> ExcludeHiddenByDirectory(IQueryable<MediaFileEntity> query)
        {
            return HiddenPathQuery.ExcludeHiddenFilesByDirectory(query, _dbContext.Directories, _visibility.HiddenFromListings);
        }

        /// <summary>
        /// The read projection for the listing DTO, and the one every listing that returns
        /// <see cref="MediaFileDto"/> goes through.
        /// <para>
        /// It is <b>not</b> the only copy. Two more exist: the nested one inside
        /// <see cref="GetWithDetailsAsync"/> and the one in <see cref="SearchAsync"/> - so a new column
        /// on <see cref="MediaFileDto"/> has to be added in three places, and the compiler says so,
        /// because the DTO's properties are <c>required</c> or checked by an architecture test.
        /// </para>
        /// <para>
        /// <b>Only one of the two genuinely cannot be shared, and this doc used to claim both could not.</b>
        /// An expression expander is needed to <i>nest</i> one lambda inside another, which is true of
        /// <see cref="GetWithDetailsAsync"/>'s inner projection alone. <see cref="SearchAsync"/>'s copy is
        /// an ordinary top-level <c>Select</c> and could take an overload of this method - it orders and
        /// takes before projecting, so composing afterwards preserves the operator order and the emitted
        /// SQL. Not collapsed here because it touches committed code for no behaviour change; recorded so
        /// the next reader does not re-derive a constraint that does not exist.
        /// </para>
        /// <para>
        /// A fourth, narrower copy, <see cref="_browseProjection"/>, serves Browse; a column a DIDL-Lite
        /// item starts carrying has to be added there as well. The compiler says so only for a
        /// <c>required</c> member of <see cref="MediaFileBrowseDto"/>: an optional one left unset there is
        /// caught by the repository tests that compare the two records, not by the build - ADR 0043.
        /// </para>
        /// </summary>
        private IQueryable<MediaFileDto> ProjectFiles(
            Expression<Func<MediaFileEntity, bool>>? predicate = null,
            IReadOnlyList<string>? hiddenFolders = null)
        {
            return ProjectFiles(FilterFiles(predicate, hiddenFolders));
        }

        // The same projection over rows already filtered, for a read that orders by a column the record
        // does not carry - the row key a page breaks ties on - before it projects.
        private static IQueryable<MediaFileDto> ProjectFiles(IQueryable<MediaFileEntity> files)
        {
            return files.Select(static f => new MediaFileDto
            {
                PublicId = f.PublicId,
                FullPath = f.FullPath,
                FileName = f.FileName,
                Title = f.Title,
                Extension = f.Extension,
                DirectoryPublicId = f.Directory != null ? f.Directory.PublicId : null,
                Mime = f.Mime,
                DlnaProfileName = f.DlnaProfileName,
                UpnpClass = f.UpnpClass,
                SizeInBytes = f.SizeInBytes,
                Duration = f.Video != null && f.Video.Duration != null
                    ? f.Video.Duration
                    : f.AudioStreams
                        .OrderByDescending(a => a.IsDefault)
                        .ThenBy(a => a.StreamIndex)
                        .Select(a => a.Duration)
                        .FirstOrDefault(),
                Width = f.Video != null ? f.Video.Width : null,
                Height = f.Video != null ? f.Video.Height : null,
                Bitrate = f.Video != null ? f.Video.Bitrate : null,
                VideoCodec = f.Video != null ? f.Video.Codec : null,

                // The same track Duration falls back to - flagged default first, then container order -
                // so every audio attribute in one DIDL response describes one track rather than three.
                AudioChannels = f.AudioStreams
                    .OrderByDescending(a => a.IsDefault)
                    .ThenBy(a => a.StreamIndex)
                    .Select(a => a.Channels)
                    .FirstOrDefault(),
                AudioSampleRate = f.AudioStreams
                    .OrderByDescending(a => a.IsDefault)
                    .ThenBy(a => a.StreamIndex)
                    .Select(a => a.SampleRate)
                    .FirstOrDefault(),
                AudioCodec = f.AudioStreams
                    .OrderByDescending(a => a.IsDefault)
                    .ThenBy(a => a.StreamIndex)
                    .Select(a => a.Codec)
                    .FirstOrDefault(),
                FileCreatedUtc = f.FileCreatedUtc,
                FileModifiedUtc = f.FileModifiedUtc,
                CreatedUtc = f.CreatedUtc,
                IsExcludedFromCache = f.IsExcludedFromCache,
                // CA1860 is an in-memory rule: in SQL, Any() is one EXISTS where Count != 0 becomes two COUNT subqueries.
#pragma warning disable CA1860
                HasSubtitleTracks = f.Subtitles.Any(),
#pragma warning restore CA1860
                HasSubtitleFiles = f.SubtitleFiles.Any(static s => s.Source != SubtitleSource.Removed),
                ContentStamp = f.ContentStamp,
                MetadataStamp = f.MetadataStamp,
                ThumbnailStamp = f.ThumbnailStamp,
                IsMetadataSuppressed = f.IsMetadataSuppressed,
                IsThumbnailSuppressed = f.IsThumbnailSuppressed,
                IsThumbnailRebuildForced = f.IsThumbnailRebuildForced,
                MetadataFailureCount = f.MetadataFailureCount,
                ThumbnailFailureCount = f.ThumbnailFailureCount,
                ThumbnailPublicId = f.Thumbnail != null ? f.Thumbnail.PublicId : null,
            });
        }

        /// <summary>
        /// The files a listing reads, before any projection: optionally narrowed by
        /// <paramref name="predicate"/>, with the files under <paramref name="hiddenFolders"/> left out.
        /// </summary>
        /// <remarks>
        /// Shared by <see cref="ProjectFiles(Expression{Func{MediaFileEntity, bool}}, IReadOnlyList{string})"/> and
        /// the Browse reads so the two shapes cannot disagree about which rows exist.
        /// </remarks>
        private IQueryable<MediaFileEntity> FilterFiles(
            Expression<Func<MediaFileEntity, bool>>? predicate,
            IReadOnlyList<string>? hiddenFolders)
        {
            IQueryable<MediaFileEntity> query = _dbContext.Files.AsNoTracking();

            if (predicate is not null)
            {
                query = query.Where(predicate);
            }

            if (hiddenFolders is { Count: > 0 })
            {
                query = HiddenPathQuery.ExcludeHiddenFiles(query, hiddenFolders);
            }

            return query;
        }

        /// <remarks>
        /// Ties are broken by the row key, in the sort's own direction. Two files in one folder can share a
        /// title - <c>Film.mkv</c> and <c>Film.mp4</c> - or a date, and SQL leaves the order of tied rows to the
        /// plan, so two pages cut either side of them need not agree. SQLite already returns them in rowid
        /// order, which is this key - it ends every entry of both composite indexes, so the index still serves
        /// the whole order and nothing on the wire moves; the tiebreak makes that a guarantee - ADR 0043.
        /// </remarks>
        private static IQueryable<MediaFileEntity> OrderFolderFiles(
            IQueryable<MediaFileEntity> files,
            bool sortByDate,
            bool descending)
        {
            return (sortByDate, descending) switch
            {
                (true, false) => files.OrderBy(static f => f.FileCreatedUtc).ThenBy(static f => f.Id),
                (true, true) => files.OrderByDescending(static f => f.FileCreatedUtc).ThenByDescending(static f => f.Id),
                (false, false) => files.OrderBy(static f => f.Title).ThenBy(static f => f.Id),
                (false, true) => files.OrderByDescending(static f => f.Title).ThenByDescending(static f => f.Id),
            };
        }

        /// <summary>
        /// The read projection for <see cref="MediaFileDeliveryDto"/>, a fifth hand-kept copy: the eight
        /// columns a media request reads, and none of the joins or subqueries the full record needs.
        /// </summary>
        /// <remarks>
        /// <c>MediaFileRepositoryTest</c> pins every member against the full record's, by name and type and
        /// by value; ADR 0052 is why the copy exists.
        /// </remarks>
        private static readonly Expression<Func<MediaFileEntity, MediaFileDeliveryDto>> _deliveryProjection =
            static f => new MediaFileDeliveryDto
            {
                PublicId = f.PublicId,
                FullPath = f.FullPath,
                Mime = f.Mime,
                DlnaProfileName = f.DlnaProfileName,
                Extension = f.Extension,
                SizeInBytes = f.SizeInBytes,
                IsExcludedFromCache = f.IsExcludedFromCache,
                HasSubtitleFiles = f.SubtitleFiles.Any(static s => s.Source != SubtitleSource.Removed),
            };

        // Declared after _deliveryProjection, which it reads while the type initialiser runs.
        private static readonly Func<DlnaDbContext, Guid, CancellationToken, Task<MediaFileDeliveryDto?>> _deliveryByPublicId =
            EF.CompileAsyncQuery((DlnaDbContext context, Guid publicId, CancellationToken _) => context.Files
                .AsNoTracking()
                .Where(f => f.PublicId == publicId)
                .Select(_deliveryProjection)
                .TagWith(nameof(MediaFileRepository) + "." + nameof(GetDeliveryByPublicIdAsync))
                .FirstOrDefault());

        /// <summary>
        /// The read projection for <see cref="MediaFileBrowseDto"/>, the fourth hand-kept copy of the file
        /// projection: every column of <see cref="ProjectFiles(IQueryable{MediaFileEntity})"/> that a DIDL-Lite
        /// item is built from, and nothing else.
        /// </summary>
        /// <remarks>
        /// The four audio subqueries are copied rather than shared, as in the other three copies - see
        /// ADR 0042. <c>MediaFileRepositoryTest.ListingProjections_DescribeTheDefaultAudioTrack</c> pins
        /// that this copy picks the same track, and a projection-agreement test pins every other column
        /// against the full record. Why the copy exists, and what not to report about it, is ADR 0043.
        /// </remarks>
        private static readonly Expression<Func<MediaFileEntity, MediaFileBrowseDto>> _browseProjection =
            static f => new MediaFileBrowseDto
            {
                PublicId = f.PublicId,
                FullPath = f.FullPath,
                FileName = f.FileName,
                Title = f.Title,
                Extension = f.Extension,
                DirectoryPublicId = f.Directory != null ? f.Directory.PublicId : null,
                Mime = f.Mime,
                DlnaProfileName = f.DlnaProfileName,
                UpnpClass = f.UpnpClass,
                SizeInBytes = f.SizeInBytes,
                Duration = f.Video != null && f.Video.Duration != null
                    ? f.Video.Duration
                    : f.AudioStreams
                        .OrderByDescending(a => a.IsDefault)
                        .ThenBy(a => a.StreamIndex)
                        .Select(a => a.Duration)
                        .FirstOrDefault(),
                Width = f.Video != null ? f.Video.Width : null,
                Height = f.Video != null ? f.Video.Height : null,
                Bitrate = f.Video != null ? f.Video.Bitrate : null,
                VideoCodec = f.Video != null ? f.Video.Codec : null,
                AudioChannels = f.AudioStreams
                    .OrderByDescending(a => a.IsDefault)
                    .ThenBy(a => a.StreamIndex)
                    .Select(a => a.Channels)
                    .FirstOrDefault(),
                AudioSampleRate = f.AudioStreams
                    .OrderByDescending(a => a.IsDefault)
                    .ThenBy(a => a.StreamIndex)
                    .Select(a => a.SampleRate)
                    .FirstOrDefault(),
                AudioCodec = f.AudioStreams
                    .OrderByDescending(a => a.IsDefault)
                    .ThenBy(a => a.StreamIndex)
                    .Select(a => a.Codec)
                    .FirstOrDefault(),
                FileCreatedUtc = f.FileCreatedUtc,
                HasSubtitleFiles = f.SubtitleFiles.Any(static s => s.Source != SubtitleSource.Removed),
                ThumbnailPublicId = f.Thumbnail != null ? f.Thumbnail.PublicId : null,
            };

        public Task<int> ClearAllMetadataAsync(CancellationToken cancellationToken = default)
        {
            // ExecuteUpdateAsync, not a load-and-save loop: this touches every row in the library and
            // the change tracker has nothing useful to add. Tracked entities in this context are stale
            // afterwards, which is safe because the caller is a management endpoint that holds none.
            // Suppression is lifted too: this is the "produce everything again" action, so a file an
            // operator had cleared individually would otherwise stay absent and look like a failure.
            return _dbContext.Files
                .Where(static f => f.MetadataStamp != null || f.MetadataFailureCount != 0 || f.IsMetadataSuppressed)
                .TagWith(nameof(MediaFileRepository) + "." + nameof(ClearAllMetadataAsync))
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(static f => f.MetadataStamp, static _ => null)
                        .SetProperty(static f => f.MetadataFailureCount, static _ => 0)
                        .SetProperty(static f => f.IsMetadataSuppressed, static _ => false),
                    cancellationToken);
        }

        public Task<int> PurgeAllTagsAsync(CancellationToken cancellationToken = default)
        {
            // Only the tag rows. Nothing on the file is touched, so no file is re-probed: this is the
            // action for reclaiming the space after the option is turned off, not for rebuilding.
            return _dbContext.MediaFileTags
                .TagWith(nameof(MediaFileRepository) + "." + nameof(PurgeAllTagsAsync))
                .ExecuteDeleteAsync(cancellationToken);
        }

        public async Task<int> RecreateAllTagsAsync(CancellationToken cancellationToken = default)
        {
            // Rows first, for the same reason as thumbnails: a page load between the two statements
            // would otherwise show the old tags while the file was already marked for re-reading.
            // One transaction: a crash between the two would leave the rows gone and the stamp current,
            // and nothing would ever re-queue the file to read them again.
            await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);

            _ = await _dbContext.MediaFileTags
                .TagWith(nameof(MediaFileRepository) + "." + nameof(RecreateAllTagsAsync))
                .ExecuteDeleteAsync(cancellationToken);

            // Tags can only be read by probing the file, and the probe that reads them is the metadata
            // pass - so recreating tags IS recreating metadata. Clearing the stamp is what re-queues
            // every file for it; suppression is lifted for the same reason ClearAllMetadataAsync lifts
            // it, since a file an operator had cleared individually would otherwise stay tagless and
            // look like a failure.
            _ = await ClearAllMetadataAsync(cancellationToken);

            // Counted afterwards rather than taken from the update, which counts only the rows it changed:
            // a file already waiting to be read - just after a previous rebuild - was left out, and the page
            // reported "0 file(s)". Excluded folders are left out the way the processing queue leaves them.
            var awaiting = _dbContext.Files.Where(static f => f.MetadataStamp == null);
            var excludeFolders = _options.CurrentValue.Library.ExcludeFolders;

            if (excludeFolders is { Count: > 0 })
            {
                awaiting = HiddenPathQuery.ExcludeHiddenFiles(awaiting, HiddenPathQuery.AsEntries(excludeFolders));
            }

            var awaitingRead = await awaiting
                .TagWith(nameof(MediaFileRepository) + "." + nameof(RecreateAllTagsAsync))
                .CountAsync(cancellationToken);

            await transaction.CommitAsync(cancellationToken);

            return awaitingRead;
        }

        public async Task<int> ClearAllThumbnailsAsync(CancellationToken cancellationToken = default)
        {
            // Rows first: the file's stamp must not be cleared while a thumbnail row still exists, or a
            // browse between the two statements would serve the old image as though it were current.
            // One transaction, for the reason RecreateAllTagsAsync gives.
            await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);

            _ = await _dbContext.Thumbnails
                .TagWith(nameof(MediaFileRepository) + "." + nameof(ClearAllThumbnailsAsync))
                .ExecuteDeleteAsync(cancellationToken);

            var cleared = await _dbContext.Files
                .Where(static f => f.ThumbnailStamp != null || f.ThumbnailFailureCount != 0 || f.IsThumbnailSuppressed)
                .TagWith(nameof(MediaFileRepository) + "." + nameof(ClearAllThumbnailsAsync))
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(static f => f.ThumbnailStamp, static _ => null)
                        .SetProperty(static f => f.ThumbnailFailureCount, static _ => 0)
                        .SetProperty(static f => f.IsThumbnailSuppressed, static _ => false)

                        // Without this the image already beside the media is adopted straight back, so
                        // this endpoint reported success and produced nothing.
                        .SetProperty(static f => f.IsThumbnailRebuildForced, static _ => true),
                    cancellationToken);

            await transaction.CommitAsync(cancellationToken);

            return cleared;
        }

        /// <remarks>
        /// Both metadata entry points funnel through one private, mirroring how the thumbnail pair
        /// already delegates - the two used to be identical bar the suppression flag.
        /// </remarks>
        private async Task<int> SetMetadataStateAsync(
            MediaFileScope scope,
            bool isSuppressed,
            CancellationToken cancellationToken)
        {
            var files = await ResolveScopeAsync(scope, cancellationToken);

            if (files is null)
            {
                return 0;
            }

            return await RequeueMetadataAsync(files, isSuppressed, cancellationToken);
        }

        private static Task<int> RequeueMetadataAsync(
            IQueryable<MediaFileEntity> files,
            bool isSuppressed,
            CancellationToken cancellationToken)
        {
            return files
                .TagWith(nameof(MediaFileRepository) + "." + nameof(RequeueMetadataAsync))
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(static f => f.MetadataStamp, static _ => null)
                        .SetProperty(static f => f.MetadataFailureCount, static _ => 0)
                        .SetProperty(f => f.IsMetadataSuppressed, _ => isSuppressed),
                    cancellationToken);
        }

        public Task<int> ClearMetadataAsync(
            MediaFileScope scope,
            CancellationToken cancellationToken = default)
        {
            return SetMetadataStateAsync(scope, isSuppressed: true, cancellationToken);
        }

        public Task<int> RecreateMetadataAsync(
            MediaFileScope scope,
            CancellationToken cancellationToken = default)
        {
            return SetMetadataStateAsync(scope, isSuppressed: false, cancellationToken);
        }

        public async Task<int> ClearThumbnailsAsync(
            MediaFileScope scope,
            CancellationToken cancellationToken = default)
        {
            return await ClearThumbnailsAsync(scope, isSuppressed: true, cancellationToken);
        }

        public async Task<int> RecreateThumbnailsAsync(
            MediaFileScope scope,
            CancellationToken cancellationToken = default)
        {
            return await ClearThumbnailsAsync(scope, isSuppressed: false, cancellationToken);
        }

        public async Task<bool> ResetProcessingAsync(Guid publicId, CancellationToken cancellationToken = default)
        {
            var entity = await _dbContext.Files
                .Include(static f => f.Thumbnail)
                .TagWith(nameof(MediaFileRepository) + "." + nameof(ResetProcessingAsync))
                .FirstOrDefaultAsync(f => f.PublicId == publicId, cancellationToken);

            if (entity is null)
            {
                return false;
            }

            if (entity.Thumbnail is not null)
            {
                _ = _dbContext.Thumbnails.Remove(entity.Thumbnail);
            }

            entity.MetadataStamp = null;
            entity.ThumbnailStamp = null;
            entity.MetadataFailureCount = 0;
            entity.ThumbnailFailureCount = 0;

            // Lifted, as the three sibling recreate methods do. Without this, /manage/recreateFilesInfo
            // on a cleared file answered Reset = true while the pending query kept excluding the row:
            // success reported, nothing ever produced.
            entity.IsMetadataSuppressed = false;
            entity.IsThumbnailSuppressed = false;

            // A full reset means produce everything again, which for a thumbnail means generate rather
            // than adopt what is already on disc.
            entity.IsThumbnailRebuildForced = true;

            _ = await _dbContext.SaveChangesAsync(cancellationToken);

            return true;
        }

        public async Task<IReadOnlyList<ThumbnailDto>> GetThumbnailPageAsync(
            string? afterFullPath,
            int take,
            CancellationToken cancellationToken = default)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(take);

            var query = _dbContext.Files.AsNoTracking().Where(static f => f.Thumbnail != null);

            // Written the same way as the two sibling page reads, which used string.Compare where this
            // used CompareTo and is not null where this used IsNullOrEmpty. Same answer either way - an
            // empty cursor sorts below every path - but three keyset readers spelled three ways is how
            // one of them ends up drifting.
            if (afterFullPath is not null)
            {
                query = query.Where(f => string.Compare(f.FullPath, afterFullPath) > 0);
            }

            return await query
                .OrderBy(static f => f.FullPath)
                .Take(take)
                .Select(static f => new ThumbnailDto
                {
                    PublicId = f.Thumbnail!.PublicId,
                    MediaFilePublicId = f.PublicId,
                    FilePath = f.Thumbnail.FilePath,
                    MediaFileFullPath = f.FullPath,
                    Mime = f.Thumbnail.Mime,
                    Width = f.Thumbnail.Width,
                    Height = f.Thumbnail.Height,
                    SizeInBytes = f.Thumbnail.SizeInBytes,
                    HasStoredContent = f.Thumbnail.Content != null,
                })
                .TagWith(nameof(MediaFileRepository) + "." + nameof(GetThumbnailPageAsync))
                .ToListAsync(cancellationToken);
        }

        public async Task<IReadOnlyList<MediaFileDto>> SearchAsync(
            MediaFileSearchRequest request,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);

            // A search with a narrow term reads every file, so hiding is judged per folder (ADR 0055).
            var query = ExcludeHiddenByDirectory(_dbContext.Files.AsNoTracking());

            if (!string.IsNullOrWhiteSpace(request.NameContains))
            {
                // LIKE rather than Contains: SQLite folds case for LIKE, which is what makes the search
                // capital-irrelevant. The term is escaped first so a name containing % or _ is searched
                // for literally instead of behaving as a wildcard.
                var pattern = $"%{HiddenPathQuery.EscapeLikeTerm(request.NameContains.Trim())}%";

                query = query.Where(f => EF.Functions.Like(f.FileName, pattern, LikeEscape));
            }

            if (request.Mime is { } mime)
            {
                query = query.Where(f => f.Mime == mime);
            }
            else if (request.Media is { } media)
            {
                // Media kind is derived from the MIME rather than stored, so it cannot be compared in
                // SQL - the matching MIME values are resolved first and the query filters on those.
                var mimes = DlnaMimeCatalog.All
                    .Where(info => info.Mime.ToMedia() == media)
                    .Select(static info => info.Mime)
                    .ToArray();

                query = query.Where(f => mimes.Contains(f.Mime));
            }

            if (request.ModifiedFromUtc is { } from)
            {
                query = query.Where(f => f.FileModifiedUtc >= from);
            }

            if (request.ModifiedToUtc is { } to)
            {
                query = query.Where(f => f.FileModifiedUtc <= to);
            }

            if (request.MinSizeInBytes is { } minSize)
            {
                query = query.Where(f => f.SizeInBytes >= minSize);
            }

            if (request.MaxSizeInBytes is { } maxSize)
            {
                query = query.Where(f => f.SizeInBytes <= maxSize);
            }

            if (request.MinWidth is { } minWidth)
            {
                // != null rather than "is not null": a null check written as a pattern is a compile error
                // inside an expression tree.
                query = query.Where(f => f.Video != null && f.Video.Width >= minWidth);
            }

            if (request.MinHeight is { } minHeight)
            {
                query = query.Where(f => f.Video != null && f.Video.Height >= minHeight);
            }

            if (!string.IsNullOrWhiteSpace(request.CodecContains))
            {
                var codec = $"%{HiddenPathQuery.EscapeLikeTerm(request.CodecContains.Trim())}%";

                query = query.Where(f =>
                    (f.Video != null && f.Video.Codec != null && EF.Functions.Like(f.Video.Codec, codec, LikeEscape))
                    || f.AudioStreams.Any(a => a.Codec != null && EF.Functions.Like(a.Codec, codec, LikeEscape)));
            }

            if (request.AudioLanguages.Count > 0)
            {
                // Any of the selected languages, not all of them: a film is wanted if it carries one of
                // the chosen dubs.
                var languages = request.AudioLanguages;

                query = query.Where(f => f.AudioStreams.Any(a => a.Language != null && languages.Contains(a.Language)));
            }

            if (request.SubtitleLanguages.Count > 0)
            {
                var languages = request.SubtitleLanguages;

                // A linked file's language counts as much as a track's: the operator may have set it by hand.
                query = query.Where(f => f.Subtitles.Any(s => s.Language != null && languages.Contains(s.Language))
                    || f.SubtitleFiles.Any(s => s.Language != null
                        && s.Source != SubtitleSource.Removed
                        && languages.Contains(s.Language)));
            }

            if (request.HasMetadata is { } hasMetadata)
            {
                // The stamp, not the extracted rows: a file whose every attempt failed carries no stamp
                // and is still genuinely missing its details.
                query = hasMetadata
                    ? query.Where(static f => f.MetadataStamp != null)
                    : query.Where(static f => f.MetadataStamp == null);
            }

            if (request.HasThumbnail is { } hasThumbnail)
            {
                // MarkThumbnailNotApplicableAsync stamps without producing an image, so audio counts as
                // done here rather than as missing a preview.
                query = hasThumbnail
                    ? query.Where(static f => f.ThumbnailStamp != null)
                    : query.Where(static f => f.ThumbnailStamp == null);
            }

            if (request.IsKeptInMemory is { } isKeptInMemory)
            {
                // The one place the filter's direction is inverted against the column - see the remarks
                // on MediaFileSearchRequest.IsKeptInMemory.
                query = isKeptInMemory
                    ? query.Where(static f => !f.IsExcludedFromCache)
                    : query.Where(static f => f.IsExcludedFromCache);
            }

            if (request.HasSubtitles is { } hasSubtitles)
            {
                query = hasSubtitles switch
                {
                    SubtitlePresence.Yes => query.Where(static f => f.Subtitles.Count != 0
                        || f.SubtitleFiles.Any(static s => s.Source != SubtitleSource.Removed)),
                    SubtitlePresence.Embedded => query.Where(static f => f.Subtitles.Count != 0),
                    SubtitlePresence.Linked => query.Where(static f => f.SubtitleFiles.Any(static s => s.Source != SubtitleSource.Removed)),
                    SubtitlePresence.No => query.Where(static f => f.Subtitles.Count == 0
                        && !f.SubtitleFiles.Any(static s => s.Source != SubtitleSource.Removed)),
                    _ => throw new ArgumentOutOfRangeException(nameof(request), hasSubtitles, null),
                };
            }

            return await query
                .OrderBy(static f => f.FullPath)
                .Take(Math.Clamp(request.Take, 1, MaxSearchResults))
                .Select(static f => new MediaFileDto
                {
                    PublicId = f.PublicId,
                    FullPath = f.FullPath,
                    FileName = f.FileName,
                    Title = f.Title,
                    Extension = f.Extension,
                    DirectoryPublicId = f.Directory != null ? f.Directory.PublicId : null,
                    Mime = f.Mime,
                    DlnaProfileName = f.DlnaProfileName,
                    UpnpClass = f.UpnpClass,
                    SizeInBytes = f.SizeInBytes,
                    Duration = f.Video != null && f.Video.Duration != null
                        ? f.Video.Duration
                        : f.AudioStreams
                            .OrderByDescending(a => a.IsDefault)
                            .ThenBy(a => a.StreamIndex)
                            .Select(a => a.Duration)
                            .FirstOrDefault(),
                    Width = f.Video != null ? f.Video.Width : null,
                    Height = f.Video != null ? f.Video.Height : null,
                    Bitrate = f.Video != null ? f.Video.Bitrate : null,
                    VideoCodec = f.Video != null ? f.Video.Codec : null,

                    // The same track Duration falls back to - flagged default first, then container order -
                    // so every audio attribute in one DIDL response describes one track rather than three.
                    AudioChannels = f.AudioStreams
                    .OrderByDescending(a => a.IsDefault)
                    .ThenBy(a => a.StreamIndex)
                    .Select(a => a.Channels)
                    .FirstOrDefault(),
                    AudioSampleRate = f.AudioStreams
                    .OrderByDescending(a => a.IsDefault)
                    .ThenBy(a => a.StreamIndex)
                    .Select(a => a.SampleRate)
                    .FirstOrDefault(),
                    AudioCodec = f.AudioStreams
                    .OrderByDescending(a => a.IsDefault)
                    .ThenBy(a => a.StreamIndex)
                    .Select(a => a.Codec)
                    .FirstOrDefault(),
                    FileCreatedUtc = f.FileCreatedUtc,
                    FileModifiedUtc = f.FileModifiedUtc,
                    CreatedUtc = f.CreatedUtc,
                    IsExcludedFromCache = f.IsExcludedFromCache,
                    // CA1860 is an in-memory rule: in SQL, Any() is one EXISTS where Count != 0 becomes two COUNT subqueries.
#pragma warning disable CA1860
                    HasSubtitleTracks = f.Subtitles.Any(),
#pragma warning restore CA1860
                    HasSubtitleFiles = f.SubtitleFiles.Any(static s => s.Source != SubtitleSource.Removed),
                    ContentStamp = f.ContentStamp,
                    MetadataStamp = f.MetadataStamp,
                    ThumbnailStamp = f.ThumbnailStamp,
                    IsMetadataSuppressed = f.IsMetadataSuppressed,
                    IsThumbnailSuppressed = f.IsThumbnailSuppressed,
                    IsThumbnailRebuildForced = f.IsThumbnailRebuildForced,
                    MetadataFailureCount = f.MetadataFailureCount,
                    ThumbnailFailureCount = f.ThumbnailFailureCount,
                    ThumbnailPublicId = f.Thumbnail != null ? f.Thumbnail.PublicId : null,
                })
                .TagWith(nameof(MediaFileRepository) + "." + nameof(SearchAsync))
                .ToListAsync(cancellationToken);
        }

        /// <remarks>
        /// Both thumbnail operations differ only in the flag they leave behind, and the row delete has to
        /// happen before the stamp is cleared either way - a thumbnail row surviving a null stamp would be
        /// served as current while a replacement was generated.
        /// </remarks>
        private async Task<int> ClearThumbnailsAsync(
            MediaFileScope scope,
            bool isSuppressed,
            CancellationToken cancellationToken)
        {
            var files = await ResolveScopeAsync(scope, cancellationToken);

            if (files is null)
            {
                return 0;
            }

            // Server-side: materialising every file key and sending it back as a parameter turned a
            // delete SQLite can express on its own into 20,000 integers on the wire. files is already an
            // IQueryable over the scope, so it composes directly.
            // One transaction, for the reason RecreateAllTagsAsync gives.
            await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);

            _ = await _dbContext.Thumbnails
                .Where(t => files.Select(static f => f.Id).Contains(t.MediaFileId))
                .TagWith(nameof(MediaFileRepository) + "." + nameof(ClearThumbnailsAsync))
                .ExecuteDeleteAsync(cancellationToken);

            var cleared = await files
                .TagWith(nameof(MediaFileRepository) + "." + nameof(ClearThumbnailsAsync))
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(static f => f.ThumbnailStamp, static _ => null)
                        .SetProperty(static f => f.ThumbnailFailureCount, static _ => 0)
                        .SetProperty(f => f.IsThumbnailSuppressed, _ => isSuppressed)

                        // Only a recreate forces generation. Suppressing wants no thumbnail at all, so
                        // marking it would leave the flag standing for whenever it is un-suppressed.
                        .SetProperty(f => f.IsThumbnailRebuildForced, _ => !isSuppressed),
                    cancellationToken);

            await transaction.CommitAsync(cancellationToken);

            return cleared;
        }

        public async Task<int> ClearTagsAsync(
            MediaFileScope scope,
            CancellationToken cancellationToken = default)
        {
            var files = await ResolveScopeAsync(scope, cancellationToken);

            if (files is null)
            {
                return 0;
            }

            // Composed against the scope query rather than materialising its keys, for the reason
            // ClearThumbnailsAsync gives. Nothing on the file is touched, so nothing is re-read: these
            // stay gone until the details are rebuilt, which is what Clear means everywhere else here.
            return await _dbContext.MediaFileTags
                .Where(t => files.Select(static f => f.Id).Contains(t.MediaFileId))
                .TagWith(nameof(MediaFileRepository) + "." + nameof(ClearTagsAsync))
                .ExecuteDeleteAsync(cancellationToken);
        }

        public async Task<int> RecreateTagsAsync(
            MediaFileScope scope,
            CancellationToken cancellationToken = default)
        {
            var files = await ResolveScopeAsync(scope, cancellationToken);

            if (files is null)
            {
                return 0;
            }

            // Rows first, so a page load between the two statements cannot show the old tags against a
            // file already marked for re-reading.
            // One transaction, for the reason RecreateAllTagsAsync gives.
            await using var transaction = await _dbContext.Database.BeginTransactionAsync(cancellationToken);

            _ = await _dbContext.MediaFileTags
                .Where(t => files.Select(static f => f.Id).Contains(t.MediaFileId))
                .TagWith(nameof(MediaFileRepository) + "." + nameof(RecreateTagsAsync))
                .ExecuteDeleteAsync(cancellationToken);

            // Tags come only from probing the file, and the probe that reads them is the metadata pass -
            // so this necessarily rebuilds the typed details too, exactly as RecreateMetadataAsync does.
            var requeued = await RequeueMetadataAsync(files, isSuppressed: false, cancellationToken);

            await transaction.CommitAsync(cancellationToken);

            return requeued;
        }

        /// <summary>
        /// The files a scope selects, or null when it names something that is not indexed.
        /// </summary>
        /// <remarks>
        /// A recursive directory scope is matched by path prefix rather than by walking parents, because
        /// SQLite has no recursive query available through LINQ and a walk would cost one round trip per
        /// level. The separator is this machine's: the stored paths were produced by this process's own
        /// filesystem walk.
        /// </remarks>
        private async Task<IQueryable<MediaFileEntity>?> ResolveScopeAsync(
            MediaFileScope scope,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(scope);

            if (scope.FilePublicId is { } filePublicId)
            {
                return _dbContext.Files.Where(f => f.PublicId == filePublicId);
            }

            if (scope.DirectoryPublicId is not { } directoryPublicId)
            {
                return null;
            }

            if (!scope.IncludeSubdirectories)
            {
                return _dbContext.Files
                    .Where(f => f.Directory != null && f.Directory.PublicId == directoryPublicId);
            }

            var directoryPath = await _dbContext.Directories
                .AsNoTracking()
                .Where(d => d.PublicId == directoryPublicId)
                .Select(static d => d.FullPath)
                .TagWith(nameof(MediaFileRepository) + "." + nameof(ResolveScopeAsync))
                .FirstOrDefaultAsync(cancellationToken);

            if (directoryPath is null)
            {
                return null;
            }

            // A half-open range rather than a LIKE 'path%' prefix, which is the same fix AnyUnderPathAsync
            // and MediaDirectoryRepository.ExcludeWithoutVisibleMedia already carry, and this was the last
            // site still doing it the old way. SQLite rewrites a prefix LIKE into an index seek only when
            // the column's collation agrees with LIKE's case folding - Directories.FullPath is BINARY by
            // design and no case_sensitive_like pragma is set, so it could not, and every recursive
            // "include every subfolder" action from the Library page scanned the table instead of seeking
            // the unique index on it.
            var (subtreeStart, subtreeEnd) = SubtreeRange.Of(directoryPath);

            return _dbContext.Files.Where(f =>
                f.Directory != null
                && (f.Directory.PublicId == directoryPublicId
                    || (string.Compare(f.Directory.FullPath, subtreeStart) >= 0
                        && string.Compare(f.Directory.FullPath, subtreeEnd) < 0)));
        }

    }
}
