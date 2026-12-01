using System.Threading.Channels;
using DlnaServer.Core.Configuration;
using DlnaServer.Core.Contracts;
using DlnaServer.Core.Delivery;
using DlnaServer.Core.Dlna;
using DlnaServer.Host.Delivery.Prefetch;
using DlnaServer.Host.Upnp.Control;
using Microsoft.Extensions.Logging.Abstractions;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// Covers what Browse queues for a folder's previews, which is the only moment the server knows which
    /// thirty images a television is about to ask for.
    /// </summary>
    /// <remarks>
    /// The identifier on the queued request is load-bearing and fails silently when it is wrong: the drain
    /// looks the stored image up by it, and the media file's identifier matches no thumbnail row, so the
    /// lookup simply returns nothing and the warm falls back to disc - the exact behaviour this pass
    /// exists to stop, with no error anywhere to say so.
    /// </remarks>
    [TestFixture]
    internal sealed class ContentDirectoryPreviewWarmingTest
    {
        private static readonly string _mediaFolder = Path.Combine(Path.GetTempPath(), "Films");

        [Test]
        public void WarmPreviews_QueuesThePreviewUnderItsOwnIdentifierAndNotTheMediaFile()
        {
            // Arrange
            var thumbnailPublicId = Guid.NewGuid();
            var file = CreateFile("Film.mkv", thumbnailPublicId);
            var backlog = new MediaCacheBacklog();

            // Act
            ContentDirectoryService.WarmPreviews(
                files: [file],
                options: new DlnaOptions(),
                backlog: backlog,
                logger: NullLogger.Instance);

            // Assert
            backlog.Reader.TryRead(out var queued).Should().BeTrue(
                "because a file that has a preview is queued so the image is in memory before the "
                + "television asks for it");

            queued.PublicId.Should().Be(thumbnailPublicId,
                "because the drain reads the stored image by the thumbnail's identifier - the media "
                + "file's would match no row and silently send the warm to the platter");
            queued.PublicId.Should().NotBe(file.PublicId,
                "because the two identifiers are different rows, and passing the media file's is the "
                + "regression this test exists for");
            queued.ContentClass.Should().Be(CachedContentClass.Thumbnail,
                "because the retention and the database branch both key off the content class");
            queued.FilePath.Should().Be(Path.Combine(_mediaFolder, ".@__thumb", "Film.mkv.jpg"),
                "because the path is derived rather than read, which is what keeps Browse free of "
                + "database work");
        }

        [Test]
        public void WarmPreviews_ForAFileWithNoPreview_QueuesNothing()
        {
            // Arrange
            var file = CreateFile("Unprocessed.mkv", thumbnailPublicId: null);
            var backlog = new MediaCacheBacklog();

            // Act
            ContentDirectoryService.WarmPreviews(
                files: [file],
                options: new DlnaOptions(),
                backlog: backlog,
                logger: NullLogger.Instance);

            // Assert
            backlog.Reader.TryRead(out _).Should().BeFalse(
                "because there is no image to warm until the processing pass has generated one");
        }

        [Test]
        public void WarmPreviews_WhenTheSwitchIsOff_QueuesNothing()
        {
            // Arrange
            var file = CreateFile("Film.mkv", Guid.NewGuid());
            var backlog = new MediaCacheBacklog();
            var options = new DlnaOptions();
            options.FileCache.WarmPreviewsOnBrowse = false;

            // Act
            ContentDirectoryService.WarmPreviews(
                files: [file],
                options: options,
                backlog: backlog,
                logger: NullLogger.Instance);

            // Assert
            backlog.Reader.TryRead(out _).Should().BeFalse(
                "because the switch exists so a deployment can stop Browse spending disc reads on "
                + "previews before a renderer has asked for them");
        }

        /// <summary>
        /// Once the backlog refuses a preview for want of room, the rest of the page is not even built: every
        /// later preview would meet the same refusal.
        /// </summary>
        [TestCase(MediaCacheEnqueueResult.PreviewSlotsFull)]
        [TestCase(MediaCacheEnqueueResult.BacklogFull)]
        public void WarmPreviews_AfterTheBacklogRefusesForRoom_BuildsNoFurtherRequest(MediaCacheEnqueueResult refusal)
        {
            // Arrange
            var backlog = new ScriptedBacklog(MediaCacheEnqueueResult.Queued, refusal);
            var files = Enumerable.Range(0, 5).Select(static index => CreateFile($"Film {index}.mkv", Guid.NewGuid())).ToArray();
            using var logs = new RecordingLoggerProvider();

            // Act
            ContentDirectoryService.WarmPreviews(
                files: files,
                options: new DlnaOptions(),
                backlog: backlog,
                logger: logs.CreateLogger(categoryName: nameof(ContentDirectoryService)));

            // Assert
            backlog.Requests.Should().HaveCount(2,
                "because the page stops at the refusal rather than building a request per remaining file");
            logs.Entries.Should().ContainSingle(
                entry => entry.Message == $"Preview warming stopped at file 2 of 5: the backlog answered {refusal}",
                "because the line counts files from one, as an operator reads 'file 2 of 5'");
        }

        /// <summary>
        /// A preview already waiting says nothing about the next one, so warming carries on past it.
        /// </summary>
        [Test]
        public void WarmPreviews_AfterAPreviewAlreadyWaiting_CarriesOn()
        {
            // Arrange
            var backlog = new ScriptedBacklog(MediaCacheEnqueueResult.AlreadyWaiting);
            var files = Enumerable.Range(0, 4).Select(static index => CreateFile($"Film {index}.mkv", Guid.NewGuid())).ToArray();

            // Act
            ContentDirectoryService.WarmPreviews(
                files: files,
                options: new DlnaOptions(),
                backlog: backlog,
                logger: NullLogger.Instance);

            // Assert
            backlog.Requests.Should().HaveCount(4,
                "because a duplicate is refused for itself alone, and the next preview may well fit");
        }

        /// <summary>
        /// Through the real backlog: a page of 32 previews fills the 24 preview slots and stops there.
        /// </summary>
        [Test]
        public void WarmPreviews_APageLargerThanThePreviewSlots_QueuesUpToTheSlots()
        {
            // Arrange
            var backlog = new MediaCacheBacklog();
            var files = Enumerable.Range(0, 32).Select(static index => CreateFile($"Film {index}.mkv", Guid.NewGuid())).ToArray();

            // Act
            ContentDirectoryService.WarmPreviews(
                files: files,
                options: new DlnaOptions(),
                backlog: backlog,
                logger: NullLogger.Instance);

            // Assert
            var queued = 0;

            while (backlog.Reader.TryRead(out _))
            {
                queued++;
            }

            queued.Should().Be(24, "because previews may hold 24 of the backlog's slots and no more");
        }

        // Answers each Enqueue with the next scripted result, repeating the last one.
        private sealed class ScriptedBacklog : IMediaCacheBacklog
        {
            private readonly MediaCacheEnqueueResult[] _results;
            private readonly Channel<MediaCacheRequest> _channel = Channel.CreateUnbounded<MediaCacheRequest>();

            public ScriptedBacklog(params MediaCacheEnqueueResult[] results)
            {
                _results = results;
            }

            public List<MediaCacheRequest> Requests { get; } = [];

            public ChannelReader<MediaCacheRequest> Reader => _channel.Reader;

            public bool TryEnqueue(MediaCacheRequest request)
            {
                return Enqueue(request) == MediaCacheEnqueueResult.Queued;
            }

            public MediaCacheEnqueueResult Enqueue(MediaCacheRequest request)
            {
                Requests.Add(request);

                return _results[Math.Min(Requests.Count, _results.Length) - 1];
            }

            public void Release(string filePath)
            {
            }
        }

        private static MediaFileBrowseDto CreateFile(string fileName, Guid? thumbnailPublicId)
        {
            return new MediaFileBrowseDto
            {
                PublicId = Guid.NewGuid(),
                FullPath = Path.Combine(_mediaFolder, fileName),
                FileName = fileName,
                Title = Path.GetFileNameWithoutExtension(fileName),
                Extension = Path.GetExtension(fileName),
                DirectoryPublicId = Guid.NewGuid(),
                Mime = DlnaMime.VideoXMatroska,
                UpnpClass = DlnaItemClass.VideoItem,
                SizeInBytes = 1024,
                FileCreatedUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                HasSubtitleFiles = false,
                ThumbnailPublicId = thumbnailPublicId,
            };
        }
    }
}
