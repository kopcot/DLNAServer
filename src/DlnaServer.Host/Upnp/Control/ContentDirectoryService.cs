using DlnaServer.Host.Indexing;
using DlnaServer.Host.Delivery.Prefetch;
using DlnaServer.Core.Delivery;
using System.Diagnostics;
using DlnaServer.Core.Configuration;
using DlnaServer.Core.Contracts;
using DlnaServer.Core.Dlna;
using DlnaServer.Persistence.Repositories;
using DlnaServer.Upnp.Didl;
using DlnaServer.Upnp.Soap.ContentDirectory;
using DlnaServer.Upnp.Ssdp;
using Microsoft.Extensions.Options;

namespace DlnaServer.Host.Upnp.Control
{
    /// <summary>
    /// Implements the ContentDirectory service: how a renderer lists and navigates the library.
    /// </summary>
    /// <remarks>
    /// Reads only. Metadata and thumbnails are produced by the background processing service, never
    /// inside a Browse call - the reference did that inline and its own logs show it costing 23 ms on
    /// average for slow requests, before any ffmpeg work is counted.
    /// </remarks>
    internal sealed partial class ContentDirectoryService : IContentDirectoryService
    {
        private readonly IMediaDirectoryRepository _directories;
        private readonly IMediaFileRepository _files;
        private readonly ISubtitleRepository _subtitles;
        private readonly IHttpContextAccessor _httpContext;
        private readonly IUpnpDeviceRegistry _devices;
        private readonly IMediaCacheBacklog _backlog;
        private readonly IOptionsMonitor<DlnaOptions> _options;
        private readonly ILogger<ContentDirectoryService> _logger;

        // DidlMapper is static, so its lines would otherwise be filed under this service's category. Kept as the
        // factory: the logging source generator allows a single logger field per class.
        private readonly ILoggerFactory _loggerFactory;

        private static readonly IReadOnlyDictionary<Guid, IReadOnlyList<SubtitleFileDto>> _noSubtitles =
            new Dictionary<Guid, IReadOnlyList<SubtitleFileDto>>();

        public ContentDirectoryService(
            IMediaDirectoryRepository directories,
            IMediaFileRepository files,
            ISubtitleRepository subtitles,
            IHttpContextAccessor httpContext,
            IUpnpDeviceRegistry devices,
            IMediaCacheBacklog backlog,
            IOptionsMonitor<DlnaOptions> options,
            ILoggerFactory loggerFactory)
        {
            ArgumentNullException.ThrowIfNull(loggerFactory);

            _directories = directories;
            _files = files;
            _subtitles = subtitles;
            _httpContext = httpContext;
            _devices = devices;
            _backlog = backlog;
            _options = options;
            _logger = loggerFactory.CreateLogger<ContentDirectoryService>();
            _loggerFactory = loggerFactory;
        }

        public async Task<BrowseResponse> Browse(
            string ObjectID,
            string BrowseFlag,
            string Filter,
            int StartingIndex,
            int RequestedCount,
            string SortCriteria)
        {
            var stopwatch = Stopwatch.StartNew();
            var options = BrowseRequest.Parse(
                BrowseFlag,
                Filter,
                StartingIndex,
                RequestedCount,
                SortCriteria,
                _options.CurrentValue.Compatibility.MaxBrowseRequestedCount);

            var endpoint = ResolveEndpoint();

            // The SOAP contract carries no token, but the request does: a renderer that walks away
            // mid-Browse should not leave the counts and both page queries running against SQLite.
            var response = await BrowseAsync(
                ObjectID,
                options,
                endpoint,
                _httpContext.HttpContext?.RequestAborted ?? CancellationToken.None);

            stopwatch.Stop();

            var remoteAddress = _httpContext.HttpContext?.Connection.RemoteIpAddress?.ToString();

            LogBrowseCompleted(
                remoteAddress,
                ObjectID ?? "0",
                BrowseFlag ?? "BrowseDirectChildren",
                StartingIndex,
                RequestedCount,
                response.NumberReturned,
                response.TotalMatches,
                stopwatch.Elapsed.TotalMilliseconds);

            LogBrowseFilter(remoteAddress, Filter ?? "*");

            return response;
        }

        public GetSystemUpdateIdResponse GetSystemUpdateID()
        {
            return new GetSystemUpdateIdResponse { Id = 1 };
        }

        public GetSearchCapabilitiesResponse GetSearchCapabilities()
        {
            return new GetSearchCapabilitiesResponse();
        }

        public GetSortCapabilitiesResponse GetSortCapabilities()
        {
            return new GetSortCapabilitiesResponse();
        }

        public IsAuthorizedResponse IsAuthorized(string DeviceID)
        {
            return new IsAuthorizedResponse();
        }

        public XGetFeatureListResponse X_GetFeatureList()
        {
            return new XGetFeatureListResponse();
        }

        public XSetBookmarkResponse X_SetBookmark(int CategoryType, int RID, string ObjectID, int PosSecond)
        {
            LogBookmarkDiscarded(ObjectID ?? string.Empty, PosSecond);

            return new XSetBookmarkResponse();
        }

        private async Task<BrowseResponse> BrowseAsync(
            string objectId,
            BrowseRequest options,
            string endpoint,
            CancellationToken cancellationToken)
        {
            var isRoot = !Guid.TryParse(objectId, out var publicId);

            if (options.BrowseMetadata)
            {
                return await BrowseMetadataAsync(isRoot, publicId, endpoint, cancellationToken);
            }

            IReadOnlyList<MediaDirectoryDto> pagedContainers;
            IReadOnlyList<MediaFileBrowseDto> pagedFiles;
            uint totalMatches;

            if (isRoot)
            {
                // The root is bounded by construction - one container per configured source folder and at
                // most RecentlyAddedCount files - so it is read whole and paged in memory.
                var roots = await _directories.GetSourceRootsAsync(cancellationToken);

                // The reference surfaces the most recently indexed files directly in the root, so a
                // renderer sees new content without walking the tree. Kept.
                // Recently added files should not be sorted out differently as by by descending by created date-time
                var recentCount = _options.CurrentValue.Library.RecentlyAddedCount;
                var recentlyAdded = recentCount > 0
                    ? await _files.GetBrowseRecentlyAddedAsync(recentCount, cancellationToken)
                    : [];

                var (containers, files) = ComposeRoot(roots, recentlyAdded, options);

                totalMatches = (uint)(containers.Count + files.Count);
                (pagedContainers, pagedFiles) = Paginate(containers, files, options);
            }
            else
            {
                // A folder is unbounded, so its page is cut by the database. Reading the whole folder to
                // return at most MaxBrowseRequestedCount cost a 5,000-file directory 5,000 DTOs per
                // request, sorted twice, with the backing array crossing the large object heap.
                //
                // Containers come first and files continue the same list. The containers' page is read
                // first, from the requested start: a page shorter than asked for tells their count, and
                // only when it cannot is the count run.
                pagedContainers = await _directories.GetChildrenPageAsync(
                    publicId,
                    options.StartingIndex,
                    options.RequestedCount,
                    options.SortByDate,
                    options.SortDescending,
                    cancellationToken);

                var derivedContainerCount = CountFromPage(options.StartingIndex, options.RequestedCount, pagedContainers.Count);
                var containerCount = derivedContainerCount
                    ?? await _directories.CountChildrenAsync(publicId, cancellationToken);

                // The window continues into the files exactly as the in-memory Paginate splits it.
                var fileSkip = Math.Max(options.StartingIndex - containerCount, 0);
                var fileTake = options.RequestedCount - pagedContainers.Count;

                pagedFiles = await _files.GetBrowseByDirectoryPageAsync(
                    publicId,
                    fileSkip,
                    fileTake,
                    options.SortByDate,
                    options.SortDescending,
                    cancellationToken);

                var derivedFileCount = CountFromPage(fileSkip, fileTake, pagedFiles.Count);
                var fileCount = derivedFileCount
                    ?? await _files.CountByDirectoryAsync(publicId, cancellationToken);

                LogFolderCountsResolved(
                    publicId,
                    containerCount,
                    derivedContainerCount is null,
                    fileCount,
                    derivedFileCount is null);

                totalMatches = (uint)(containerCount + fileCount);
            }

            // Every child of a BrowseDirectChildren listing declares the browsed container as its parent,
            // which for the root means "0" even for the recently-added files that live deeper in the tree.
            //
            // The PARSED identifier, not the string the renderer sent. Guid.TryParse trims surrounding
            // whitespace, and \v and \f count as whitespace to it while being illegal in XML 1.0 - so an
            // ObjectID of "\v<a real guid>" parsed happily and then went out verbatim in parentID, where
            // it tore the response during the body write. Every other field goes through ToXmlText; this
            // was the one carrying raw request input, and echoing the canonical form is simpler than
            // escaping it.
            var listingParentId = isRoot ? DidlMapper.RootObjectId : publicId.ToString();

            var subtitles = await LoadSubtitlesAsync(pagedFiles, cancellationToken);

            // One snapshot for the whole page, not a read per item: while configuration is invalid every
            // read logs an error, and one page is one decision about which subtitle types are offered.
            var current = _options.CurrentValue;

            // What the filter leaves out is never built, rather than built and dropped.
            var properties = DidlOptionalProperties.For(options);
            var mappedContainers = new DidlContainer[pagedContainers.Count];
            var items = new DidlItem[pagedFiles.Count];
            var mapperLogger = CreateMapperLogger();

            for (var index = 0; index < mappedContainers.Length; index++)
            {
                mappedContainers[index] = DidlMapper.MapContainer(pagedContainers[index], endpoint, listingParentId, properties);
            }

            for (var index = 0; index < items.Length; index++)
            {
                var file = pagedFiles[index];

                items[index] = DidlMapper.MapItem(
                    file,
                    endpoint,
                    listingParentId,
                    SubtitlesOf(subtitles, file, current),
                    properties,
                    mapperLogger);
            }

            var document = new DidlDocument
            {
                Containers = mappedContainers,
                Items = items,
            };

            WarmPreviews(pagedFiles, current, _backlog, _logger);

            return new BrowseResponse
            {
                Didl = document,
                NumberReturned = (uint)(document.Containers.Length + document.Items.Length),
                TotalMatches = totalMatches,
                UpdateID = 1,
            };
        }

        /// <summary>
        /// Describes one object rather than listing children.
        /// </summary>
        /// <remarks>
        /// The reference ignored <c>BrowseFlag</c> entirely and returned a child listing here, which
        /// breaks per-item metadata refresh and resume prompts on renderers that rely on it.
        /// </remarks>
        private async Task<BrowseResponse> BrowseMetadataAsync(
            bool isRoot,
            Guid publicId,
            string endpoint,
            CancellationToken cancellationToken)
        {
            var document = new DidlDocument();

            if (isRoot)
            {
                document.Containers =
                [
                    new DidlContainer
                    {
                        ObjectId = DidlMapper.RootObjectId,
                        ParentId = "-1",
                        Class = DlnaItemClass.Container.ToUpnpClass(),
                        Title = _options.CurrentValue.Server.FriendlyName,
                        Searchable = "1",
                    },
                ];
            }
            else if (await _directories.GetByPublicIdAsync(publicId, cancellationToken) is { } directory)
            {
                // Describing the object itself, so it declares the container it really belongs to.
                document.Containers =
                    [DidlMapper.MapContainer(directory, endpoint, DidlMapper.ParentIdOf(directory), DidlOptionalProperties.All)];
            }
            else if (await _files.GetBrowseByPublicIdAsync(publicId, cancellationToken) is { } file)
            {
                var subtitles = await LoadSubtitlesAsync([file], cancellationToken);

                document.Items =
                [
                    DidlMapper.MapItem(
                        file,
                        endpoint,
                        DidlMapper.ParentIdOf(file),
                        SubtitlesOf(subtitles, file, _options.CurrentValue),
                        DidlOptionalProperties.All,
                        CreateMapperLogger()),
                ];
            }

            var count = (uint)(document.Containers.Length + document.Items.Length);

            return new BrowseResponse
            {
                Didl = document,
                NumberReturned = count,
                TotalMatches = count,
                UpdateID = 1,
            };
        }

        /// <summary>
        /// The root listing: the source folders in the order the renderer asked for, followed by the
        /// recently added files in the order the database returned them.
        /// </summary>
        /// <remarks>
        /// Internal rather than private so it can be tested directly, exactly as <see cref="Paginate"/>
        /// is. Only the containers are sorted, and <see cref="Sort"/> takes no file list so that it cannot
        /// be otherwise: sorting the recently added files by title throws the indexing order away, which
        /// is a customer-reported defect. It used to take one, and the ordering then rested on the sort
        /// running while that list was still empty - one reordered statement from the defect returning,
        /// with nothing about it failing to compile.
        /// <para>
        /// Recently added therefore stays in the order <c>GetBrowseRecentlyAddedAsync</c> produced - newest
        /// indexed first - whatever <c>SortCriteria</c> asks for. That is deliberate: the list means
        /// nothing in any other order.
        /// </para>
        /// </remarks>
        internal static (List<MediaDirectoryDto> Containers, List<MediaFileBrowseDto> Files) ComposeRoot(
            IReadOnlyList<MediaDirectoryDto> roots,
            IReadOnlyList<MediaFileBrowseDto> recentlyAdded,
            BrowseRequest options)
        {
            var containers = new List<MediaDirectoryDto>(roots);

            Sort(containers, options);

            return (containers, new List<MediaFileBrowseDto>(recentlyAdded));
        }

        private static void Sort(List<MediaDirectoryDto> containers, BrowseRequest options)
        {
            if (options.SortByDate)
            {
                containers.Sort(static (a, b) => a.CreatedUtc.CompareTo(b.CreatedUtc));
            }
            else
            {
                containers.Sort(static (a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
            }

            if (options.SortDescending)
            {
                containers.Reverse();
            }
        }

        /// <summary>
        /// Slices containers and items as one logical list, containers first.
        /// </summary>
        /// <remarks>
        /// Internal rather than private so it can be tested directly. It is pure, it is the one place an
        /// out-of-range page index is handled, and reaching it through <c>BrowseAsync</c> would need the
        /// whole service stood up - which is why the off-by-one that threw out of every Browse on a
        /// fresh deployment had no test to catch it.
        /// </remarks>
        internal static (List<MediaDirectoryDto> Containers, List<MediaFileBrowseDto> Files) Paginate(
            List<MediaDirectoryDto> containers,
            List<MediaFileBrowseDto> files,
            BrowseRequest options)
        {
            var containerStart = Math.Min(options.StartingIndex, containers.Count);
            var containerCount = Math.Min(options.RequestedCount, containers.Count - containerStart);
            var pagedContainers = containers.GetRange(containerStart, containerCount);

            var remaining = options.RequestedCount - containerCount;

            if (remaining <= 0)
            {
                return (pagedContainers, []);
            }

            // Clamped at BOTH ends. List.GetRange refuses index > Count even when count is 0 - its
            // precondition is `Count - index < count` - so clamping only the count is not enough: a
            // renderer paging past the end threw ArgumentException out of Browse, mid-response. A fresh
            // deployment reaches it immediately, because RecentlyAddedCount of 0 leaves files empty.
            var fileStart = Math.Clamp(options.StartingIndex - containers.Count, 0, files.Count);
            var fileCount = Math.Min(remaining, files.Count - fileStart);

            return (pagedContainers, files.GetRange(fileStart, fileCount));
        }

        /// <summary>
        /// Queues the previews of the objects just returned, so they are in memory before the television
        /// asks for them.
        /// </summary>
        /// <remarks>
        /// A renderer that opens a folder issues one thumbnail request per tile within milliseconds of
        /// parsing the reply, and each one that misses the cache is a separate read. Browse is the only
        /// moment the server knows which thirty are about to be wanted, and the backlog and its drain
        /// service already existed - they were simply never fed from here, only from a media file being
        /// served, which is far too late to help the folder it lives in.
        /// <para>
        /// The path is derived rather than read. That keeps this to no database work at all on the Browse
        /// path, and a derivation that is ever wrong costs nothing: the drain finds no file, logs a
        /// deferral, and the ordinary request serves it from wherever it really is.
        /// </para>
        /// <para>
        /// Enqueueing is non-blocking and bounded - the channel drops the request when it is full, and
        /// the backlog refuses a path already queued - so a television paging quickly through a large
        /// folder cannot build a queue behind itself.
        /// </para>
        /// <para>
        /// <see cref="FileCacheOptions.WarmPreviewsOnBrowse"/> turns the whole pass off, for a deployment
        /// that would rather not spend disc reads on previews before they are asked for.
        /// </para>
        /// </remarks>
        internal static void WarmPreviews(
            IReadOnlyList<MediaFileBrowseDto> files,
            DlnaOptions options,
            IMediaCacheBacklog backlog,
            ILogger logger)
        {
            if (!options.FileCache.WarmPreviewsOnBrowse)
            {
                return;
            }

            for (var index = 0; index < files.Count; index++)
            {
                var file = files[index];

                if (file.ThumbnailPublicId is not { } thumbnailPublicId)
                {
                    continue;
                }

                // The preview's own identifier, not the media file's: the drain reads the image the
                // database holds by it, and only falls back to the file beside the media.
                var result = backlog.Enqueue(new MediaCacheRequest(
                    thumbnailPublicId,
                    ThumbnailPath.Resolve(
                        file.PublicId,
                        fullPath: file.FullPath,
                        fileName: file.FileName,
                        options,
                        ThumbnailPath.DefaultExtension),
                    CachedContentClass.Thumbnail));

                // A full backlog refuses every later preview too, so building their requests is waste; a
                // preview already waiting says nothing about the next one.
                if (result is MediaCacheEnqueueResult.PreviewSlotsFull or MediaCacheEnqueueResult.BacklogFull)
                {
                    LogPreviewWarmingStopped(logger, result, index + 1, files.Count);
                    return;
                }
            }
        }

        /// <summary>
        /// A folder's count of containers or of files, when its page says what it is.
        /// </summary>
        /// <remarks>
        /// A page shorter than asked for ends the list, so the count is where it started plus what it holds -
        /// unless it is empty past the start, which says only that the list ends somewhere before. Then, and
        /// when nothing was asked for or the page came back full, the count has to be run.
        /// </remarks>
        /// <returns>The count, or null when only running it can tell.</returns>
        internal static int? CountFromPage(int skip, int take, int returned)
        {
            return returned < take && (skip == 0 || returned > 0)
                ? skip + returned
                : null;
        }

        /// <summary>
        /// The linked subtitles of every file on a page, in one query - and no query at all when no file on
        /// the page has any, or subtitles are switched off.
        /// </summary>
        private async Task<IReadOnlyDictionary<Guid, IReadOnlyList<SubtitleFileDto>>> LoadSubtitlesAsync(
            IReadOnlyList<MediaFileBrowseDto> files,
            CancellationToken cancellationToken)
        {
            if (!_options.CurrentValue.Compatibility.SendSubtitles)
            {
                return _noSubtitles;
            }

            var withSubtitles = files
                .Where(static f => f.HasSubtitleFiles)
                .Select(static f => f.PublicId)
                .ToArray();

            return withSubtitles.Length == 0
                ? _noSubtitles
                : await _subtitles.GetForFilesAsync(withSubtitles, cancellationToken);
        }

        private static IReadOnlyList<SubtitleFileDto> SubtitlesOf(
            IReadOnlyDictionary<Guid, IReadOnlyList<SubtitleFileDto>> subtitles,
            MediaFileBrowseDto file,
            DlnaOptions options)
        {
            return subtitles.TryGetValue(file.PublicId, out var found)
                ? DidlMapper.Offerable(found, options.Library.SubtitleFileExtensions)
                : [];
        }

        /// <summary>
        /// The endpoint that resource URLs are built against - see <see cref="DidlMapper.ResolveEndpoint"/>.
        /// </summary>
        private string ResolveEndpoint()
        {
            return DidlMapper.ResolveEndpoint(
                _devices,
                _httpContext.HttpContext?.Connection,
                _options.CurrentValue.Server.Port);
        }

        private ILogger CreateMapperLogger()
        {
            return _loggerFactory.CreateLogger(typeof(DidlMapper));
        }
    }
}
