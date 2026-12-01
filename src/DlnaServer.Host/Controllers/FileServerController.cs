using CommunityToolkit.HighPerformance;
using DlnaServer.Core.Configuration;
using DlnaServer.Core.Contracts;
using DlnaServer.Core.Diagnostics;
using DlnaServer.Core.Dlna;
using DlnaServer.Core.Subtitles;
using DlnaServer.Host.Delivery;
using DlnaServer.Host.Upnp.Control;
using DlnaServer.Persistence.Repositories;
using DlnaServer.Upnp.Constants;
using DlnaServer.Upnp.Ssdp;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using DlnaServer.Core.Delivery;

namespace DlnaServer.Host.Controllers
{
    /// <summary>
    /// Serves media files and their thumbnails. These are the URLs a DIDL-Lite item points at, so this
    /// is where a renderer actually fetches what it plays.
    /// </summary>
    /// <remarks>
    /// Responses stream from the disc or from the served-bytes cache, and always with range support -
    /// a renderer seeks by asking for a byte range, and a server that ignores <c>Range</c> forces it to
    /// re-download from the start.
    /// <para>
    /// No response compression is registered for this application (ADR 0048); the reference registers it
    /// globally.
    /// </para>
    /// </remarks>
    [ApiController]
    [Route("fileserver")]
    public sealed partial class FileServerController : ControllerBase
    {
        /// <summary>
        /// Labels for the log line naming where a response came from.
        /// </summary>
        private const string SourceCache = "cache";
        private const string SourceDisc = "disc";
        private const string SourceDatabase = "database";

        /// <summary>
        /// <b>getCaptionInfo.sec</b><br />
        /// Sent by a Samsung television on a media request to ask for the video's subtitle.
        /// </summary>
        private const string CaptionInfoRequestHeader = "getCaptionInfo.sec";

        /// <summary>
        /// <b>CaptionInfo.sec</b><br />
        /// The subtitle's URL, on the media response, for a television that asked with
        /// <see cref="CaptionInfoRequestHeader"/>.
        /// </summary>
        private const string CaptionInfoResponseHeader = "CaptionInfo.sec";

        private readonly IMediaFileRepository _files;
        private readonly ISubtitleRepository _subtitles;
        private readonly ITemporaryFolderVisibility _visibility;
        private readonly IUpnpDeviceRegistry _devices;
        private readonly IServedFileCache _cache;
        private readonly IMediaContentResolver _content;
        private readonly IOptionsMonitor<DlnaOptions> _options;
        private readonly ILogger<FileServerController> _logger;

        public FileServerController(
            IMediaFileRepository files,
            ISubtitleRepository subtitles,
            ITemporaryFolderVisibility visibility,
            IUpnpDeviceRegistry devices,
            IServedFileCache cache,
            IMediaContentResolver content,
            IOptionsMonitor<DlnaOptions> options,
            ILogger<FileServerController> logger)
        {
            _files = files;
            _subtitles = subtitles;
            _visibility = visibility;
            _devices = devices;
            _cache = cache;
            _content = content;
            _options = options;
            _logger = logger;
        }

        /// <summary>
        /// Streams one media file.
        /// </summary>
        /// <remarks>
        /// A file not yet in the cache is served from the disc and queued to be read behind this
        /// response - never waited for. The first request touches the platter either way, so blocking on
        /// the cache would add latency and save nothing. Every later request is served from memory, which
        /// is the point: the NAS drives are audible, and a file already sent should not wake one again.
        /// <para>
        /// HEAD has its own action below. MVC does not route HEAD to a GET action on its own - the
        /// reference answers those probes with 405 - but sharing this one made a probe queue a
        /// whole-file read; see <see cref="HeadFile"/>.
        /// </para>
        /// </remarks>
        [HttpGet("file/{id:guid}")]
        public async Task<IActionResult> GetFile([FromRoute] Guid id, CancellationToken cancellationToken)
        {
            var file = await _files.GetDeliveryByPublicIdAsync(id, cancellationToken);

            if (file is null)
            {
                LogFileNotIndexed(id, HttpContext.Connection.RemoteIpAddress?.ToString());
                return NotFound();
            }

            ApplyDlnaHeaders(file);

            await AddCaptionInfoAsync(file, cancellationToken);

            ScriptableContentHeaders.Apply(Response, file.Mime);

            var contentType = file.Mime.ToMimeString();

            // Shared with the admin UI's /admin/media, so a film behaves the same whichever door it came
            // through: served from memory when held, and queued to be read into memory when not.
            var source = _content.Resolve(file);

            if (source.IsCached)
            {
                LogServed(file.FullPath, SourceCache);

                // AsStream over the cached memory: there is no File(ReadOnlyMemory<byte>) overload, and
                // the alternative - ToArray - would copy the whole payload on every range request.
                return File(source.Content.AsStream(), contentType, enableRangeProcessing: true);
            }

            // After the cache, not before it, which is what IServedFileCache.Evict promises: deletion is
            // deliberately not a reason to evict, so a television mid-stream is not cut off because the
            // file went away. Checking first turned a still-cached, still-streamable film into a 404 on
            // the one port a television uses. /admin/media had the order right all along.
            if (!System.IO.File.Exists(file.FullPath))
            {
                // Indexed but gone from disc. Reconciliation will remove it on the next scan.
                LogFileMissing(file.FullPath);
                return NotFound();
            }

            LogServed(file.FullPath, SourceDisc);
            return PhysicalFile(file.FullPath, contentType, enableRangeProcessing: true);
        }

        /// <summary>
        /// Answers a renderer's probe for a media file's size and type, without reading it.
        /// </summary>
        /// <remarks>
        /// Separate from <see cref="GetFile"/> deliberately. Sharing that action meant a HEAD probe ran
        /// its whole body, including the queue that reads the file into the byte cache - so probing a
        /// film the renderer then chose not to play still pulled up to <c>MaxFileSizeInMegabytes</c> into
        /// memory. This never touches the backlog, and reads the cache only to answer for a file that has
        /// been deleted from disc while its bytes are still held.
        /// <para>
        /// <see cref="ControllerBase.PhysicalFile(string, string, bool)"/> is still the return: for a
        /// HEAD request MVC writes the headers - <c>Content-Length</c>, <c>Content-Type</c> and
        /// <c>Accept-Ranges</c> - and suppresses the body, so the length comes from the directory entry
        /// rather than from reading anything.
        /// </para>
        /// </remarks>
        [HttpHead("file/{id:guid}")]
        public async Task<IActionResult> HeadFile([FromRoute] Guid id, CancellationToken cancellationToken)
        {
            var file = await _files.GetDeliveryByPublicIdAsync(id, cancellationToken);

            if (file is null)
            {
                LogFileNotIndexed(id, HttpContext.Connection.RemoteIpAddress?.ToString());
                return NotFound();
            }

            var cached = ReadOnlyMemory<byte>.Empty;
            var isOnDisc = System.IO.File.Exists(file.FullPath);

            // A file deleted from disc but still held in memory is one this server can still serve, which
            // is what IServedFileCache.Evict promises: deletion is deliberately not a reason to evict, so
            // a television mid-stream is not cut off. Answering 404 here while GetFile answers 200 from
            // the cache would stop playback at the probe - most renderers HEAD before they GET.
            // TryGet is a read: it queues nothing and never touches the backlog, which is the cost this
            // action exists to avoid.
            if (!isOnDisc && !_cache.TryGet(file.FullPath, out cached))
            {
                LogFileMissing(file.FullPath);
                return NotFound();
            }

            ApplyDlnaHeaders(file);

            await AddCaptionInfoAsync(file, cancellationToken);

            ScriptableContentHeaders.Apply(Response, file.Mime);

            LogProbed(file.FullPath);

            var contentType = file.Mime.ToMimeString();

            // PhysicalFile takes the length from the directory entry, which a deleted file no longer has -
            // so the cached payload has to answer for its own Content-Length.
            return isOnDisc
                ? PhysicalFile(file.FullPath, contentType, enableRangeProcessing: true)
                : File(cached.AsStream(), contentType, enableRangeProcessing: true);
        }

        /// <summary>
        /// Serves one subtitle or lyrics file linked to a media file.
        /// </summary>
        /// <remarks>
        /// The extension in the route is there for televisions that judge a subtitle URL by its ending and
        /// is not read. The stored path is checked against <see cref="SubtitlePath"/> again before anything
        /// is served, because it came from what an operator typed; and the media file is looked up the way
        /// its own request would be, so a subtitle is never reachable while its film is not.
        /// </remarks>
        [HttpGet("subtitle/{id:guid}.{extension:alpha}")]
        [HttpHead("subtitle/{id:guid}.{extension:alpha}")]
        public async Task<IActionResult> GetSubtitle([FromRoute] Guid id, CancellationToken cancellationToken)
        {
            var subtitle = _options.CurrentValue.Compatibility.SendSubtitles
                ? await _subtitles.GetByPublicIdAsync(id, cancellationToken)
                : null;

            if (subtitle is null
                || !await _files.ExistsDeliverableAsync(subtitle.MediaFilePublicId, cancellationToken)
                || !SubtitlePath.TryLocate(
                    Path.GetDirectoryName(subtitle.MediaFileFullPath) ?? string.Empty,
                    subtitle.RelativePath,
                    _visibility.HiddenFromDelivery,
                    _options.CurrentValue.Library.SubtitleFileExtensions,
                    out _,
                    out var fullPath,
                    out _))
            {
                return NotFound();
            }

            var contentType = SubtitleContentType.For(fullPath, out var mime);

            // Served inline, so a type that can carry script is confined like any other media response. The
            // validator already refuses to link one; this holds if that ever changes.
            ScriptableContentHeaders.Apply(Response, mime);

            LogServed(fullPath, SourceDisc);

            return PhysicalFile(fullPath, contentType, enableRangeProcessing: true);
        }

        /// <summary>
        /// Returns one generated thumbnail.
        /// </summary>
        /// <remarks>
        /// Sources in order: the served-bytes cache, then the database copy when one was stored, then the
        /// file in the thumbnail cache directory. Preferring the database over the file reproduces the
        /// reference, and it is why <c>Thumbnails.StoreInDatabase</c> is worth setting - the row is
        /// reachable through SQLite's own page cache while the file is a separate seek.
        /// <para>
        /// <c>Cache-Control</c> is <c>private</c> rather than <c>public</c>, so the response-caching
        /// middleware does not keep a second copy of a payload this server already holds in the
        /// served-bytes cache. The renderer still caches it for the hour.
        /// </para>
        /// </remarks>
        [HttpGet("thumbnail/{id:guid}")]
        [ResponseCache(Duration = 3600, Location = ResponseCacheLocation.Client)]
        public async Task<IActionResult> GetThumbnail([FromRoute] Guid id, CancellationToken cancellationToken)
        {
            var thumbnail = await _files.GetThumbnailByPublicIdAsync(id, cancellationToken);

            if (thumbnail is null)
            {
                LogThumbnailNotIndexed(id, HttpContext.Connection.RemoteIpAddress?.ToString());
                return NotFound();
            }

            ApplyDlnaHeaders(thumbnail);

            var contentType = thumbnail.Mime.ToMimeString();

            // Shared with the admin UI's /admin/media, so the two ports cannot drift apart again.
            var (source, content) = await _content.ResolveThumbnailAsync(thumbnail, _files, cancellationToken);

            switch (source)
            {
                case ThumbnailSource.None:
                    LogThumbnailMissing(thumbnail.FilePath);
                    return NotFound();

                case ThumbnailSource.Disc:
                    LogServedThumbnail(thumbnail.FilePath, SourceDisc);
                    return PhysicalFile(thumbnail.FilePath, contentType, enableRangeProcessing: true);

                default:
                    LogServedThumbnail(
                        thumbnail.FilePath,
                        source == ThumbnailSource.Database
                            ? SourceDatabase
                            : SourceCache);

                    // A memory stream over the payload, whichever source filled it, so the serving shape
                    // does not depend on that - and no copy of the bytes is made.
                    return File(content.AsStream(), contentType, enableRangeProcessing: true);
            }
        }

        /// <summary>
        /// Answers a probe for a thumbnail's size and type.
        /// </summary>
        /// <remarks>
        /// The recorded size is authoritative and is what <see cref="DlnaServer.Core.Contracts.ThumbnailDto.SizeInBytes"/> holds,
        /// so neither the database copy nor the file has to be read to answer. Split from
        /// <see cref="GetThumbnail"/> for the same reason as <see cref="HeadFile"/>.
        /// </remarks>
        [HttpHead("thumbnail/{id:guid}")]
        [ResponseCache(Duration = 3600, Location = ResponseCacheLocation.Client)]
        public async Task<IActionResult> HeadThumbnail([FromRoute] Guid id, CancellationToken cancellationToken)
        {
            var thumbnail = await _files.GetThumbnailByPublicIdAsync(id, cancellationToken);

            if (thumbnail is null)
            {
                LogThumbnailNotIndexed(id, HttpContext.Connection.RemoteIpAddress?.ToString());
                return NotFound();
            }

            ApplyDlnaHeaders(thumbnail);

            Response.ContentType = thumbnail.Mime.ToMimeString();
            Response.ContentLength = thumbnail.SizeInBytes;

            LogProbed(thumbnail.FilePath);

            return new EmptyResult();
        }

        /// <summary>
        /// One line per response, at a level that keeps a whole film from filling the log.
        /// </summary>
        /// <remarks>
        /// A renderer issues one request per byte range, so a single playback produces many of these. Both
        /// are at Information - see the note on the declarations for what that costs and why it was chosen.
        /// </remarks>
        private void LogServed(string filePath, string source)
        {
            if (Request.Headers.Range.Count > 0)
            {
                LogServingRange(filePath, source, Request.Headers.Range.ToString());
                return;
            }

            LogServingTransfer(filePath, source);
        }

        /// <remarks>
        /// The same fan-out for previews, kept separate only so they can stay at Debug while the media
        /// lines are at Information.
        /// </remarks>
        private void LogServedThumbnail(string filePath, string source)
        {
            if (Request.Headers.Range.Count > 0)
            {
                LogServingThumbnailRange(filePath, source, Request.Headers.Range.ToString());
                return;
            }

            LogServingThumbnailTransfer(filePath, source);
        }

        // Only when asked: a Samsung television sends the request header, and nothing else needs the query.
        private async Task AddCaptionInfoAsync(MediaFileDeliveryDto file, CancellationToken cancellationToken)
        {
            if (!file.HasSubtitleFiles
                || !Request.Headers.ContainsKey(CaptionInfoRequestHeader)
                || !_options.CurrentValue.Compatibility.SendSubtitles)
            {
                return;
            }

            var subtitles = await _subtitles.GetForFilesAsync([file.PublicId], cancellationToken);

            if (subtitles.TryGetValue(file.PublicId, out var linked)
                && DidlMapper.PreferredCaption(DidlMapper.Offerable(linked, _options.CurrentValue.Library.SubtitleFileExtensions)) is { } chosen)
            {
                var endpoint = DidlMapper.ResolveEndpoint(_devices, HttpContext.Connection, _options.CurrentValue.Server.Port);

                Response.Headers[CaptionInfoResponseHeader] = DidlMapper.SubtitleUrl(endpoint, chosen);
            }
        }

        // One method per resource kind, shared by its GET and HEAD: a probe and the transfer after it must
        // advertise identical contentFeatures, which two hand-kept copies could not promise.
        private void ApplyDlnaHeaders(MediaFileDeliveryDto file)
        {
            if (!_options.CurrentValue.Compatibility.SendDlnaResponseHeaders)
            {
                return;
            }

            var protocolInfo = DlnaProtocolInfo.GetResource(file.Mime, file.DlnaProfileName, file.Extension, out var wasCached);

            if (!wasCached)
            {
                LogContentFeaturesNotCached(file.Mime, file.DlnaProfileName, file.Extension, DlnaProtocolInfo.MaxUncataloguedResources);
            }

            DlnaResponseHeaders.Apply(Request, Response, file.Mime.ToMedia(), protocolInfo.ContentFeatures);
        }

        private void ApplyDlnaHeaders(ThumbnailDto thumbnail)
        {
            if (_options.CurrentValue.Compatibility.SendDlnaResponseHeaders)
            {
                DlnaResponseHeaders.Apply(
                    Request,
                    Response,
                    DlnaMedia.Image,
                    DlnaProtocolInfo.ContentFeaturesForThumbnail(
                        thumbnail.Mime,
                        DlnaProtocolInfo.ThumbnailProfileName));
            }
        }
    }
}
