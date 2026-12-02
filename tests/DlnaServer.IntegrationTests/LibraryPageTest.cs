using DlnaServer.Admin.Pages;
using DlnaServer.Core.Contracts;
using DlnaServer.Core.Contracts.Processing;
using DlnaServer.Core.Dlna;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// Covers which message the Library page's <em>Recently added</em> refresh is allowed to clear.
    /// </summary>
    [TestFixture]
    internal sealed class LibraryPageTest
    {
        [Test]
        public void WithoutRecentRefreshFailure_ForAnotherActionsMessage_KeepsIt()
        {
            // Arrange
            const string message = "The folder could not be excluded. The server was busy - try again in a moment.";

            // Act
            var remaining = Library.WithoutRecentRefreshFailure(message: message);

            // Assert
            remaining.Should().Be(message,
                "because a refresh tick used to clear whatever was showing, so another action's result "
                + "disappeared within thirty seconds");
        }

        [Test]
        public void WithoutRecentRefreshFailure_ForItsOwnFailure_ClearsIt()
        {
            // Act
            var remaining = Library.WithoutRecentRefreshFailure(
                message: "Recently added could not be refreshed. The server was busy - try again in a moment.");

            // Assert
            remaining.Should().BeNull("because the next tick retries, and a success must not leave the old failure up");
        }

        [Test]
        public void RecentRefreshReason_WhenNothingChangedAndEveryFileIsProcessed_IsNull()
        {
            // Act
            var reason = Library.RecentRefreshReason(
                shownUnder: _key,
                current: _key,
                shown: [CreateFile(isProcessed: true)],
                sinceRead: TimeSpan.FromMinutes(5));

            // Assert
            reason.Should().BeNull("because nothing on the list can have changed, so the thirty-second read is skipped");
        }

        [Test]
        public void RecentRefreshReason_AfterTheLibraryChanged_ReadsAgain()
        {
            // Act
            var reason = Library.RecentRefreshReason(
                shownUnder: _key,
                current: _key with { Generation = 8 },
                shown: [CreateFile(isProcessed: true)],
                sinceRead: TimeSpan.FromSeconds(30));

            // Assert
            reason.Should().NotBeNull("because a new or removed file moves the generation");
        }

        [Test]
        public void RecentRefreshReason_AfterTheHiddenFoldersChanged_ReadsAgain()
        {
            // Act
            var reason = Library.RecentRefreshReason(
                shownUnder: _key,
                current: _key with { HiddenFolders = "@Recycle\nPrivate" },
                shown: [CreateFile(isProcessed: true)],
                sinceRead: TimeSpan.FromSeconds(30));

            // Assert
            reason.Should().NotBeNull("because hiding a folder changes the list without writing to the library");
        }

        [Test]
        public void RecentRefreshReason_AfterTheCountToShowChanged_ReadsAgain()
        {
            // Act
            var reason = Library.RecentRefreshReason(
                shownUnder: _key,
                current: _key with { Count = 50 },
                shown: [CreateFile(isProcessed: true)],
                sinceRead: TimeSpan.FromSeconds(30));

            // Assert
            reason.Should().NotBeNull("because the Settings page changed how many files the list shows");
        }

        [Test]
        public void RecentRefreshReason_WhileAFileWaitsForItsPreview_ReadsAgain()
        {
            // Act
            var reason = Library.RecentRefreshReason(
                shownUnder: _key,
                current: _key,
                shown: [CreateFile(isProcessed: true), CreateFile(isProcessed: false)],
                sinceRead: TimeSpan.FromSeconds(30));

            // Assert
            reason.Should().NotBeNull(
                "because processing does not move the generation, and a new preview must still appear within "
                + "thirty seconds - the reason a plain generation gate was turned down in history 6u");
        }

        [Test]
        public void RecentRefreshReason_ForAFileWhosePreviewIsSuppressed_DoesNotWait()
        {
            // Arrange
            var suppressed = CreateFile(isProcessed: true) with { ThumbnailStamp = null, IsThumbnailSuppressed = true };

            // Act
            var reason = Library.RecentRefreshReason(
                shownUnder: _key,
                current: _key,
                shown: [suppressed],
                sinceRead: TimeSpan.FromSeconds(30));

            // Assert
            reason.Should().BeNull("because a suppressed preview is never coming, so there is nothing to wait for");
        }

        [Test]
        public void RecentRefreshReason_ForARetiredFile_DoesNotWait()
        {
            // Arrange
            var retired = CreateFile(isProcessed: false) with
            {
                MetadataFailureCount = MediaProcessingProgress.MaxFailureCount,
                ThumbnailFailureCount = MediaProcessingProgress.MaxFailureCount,
            };

            // Act
            var reason = Library.RecentRefreshReason(
                shownUnder: _key,
                current: _key,
                shown: [retired],
                sinceRead: TimeSpan.FromSeconds(30));

            // Assert
            reason.Should().BeNull(
                "because processing gives a file up after MaxFailureCount attempts - a missing ffmpeg or an "
                + "unreadable file - and a list showing one was re-read every thirty seconds for nothing");
        }

        [Test]
        public void RecentRefreshReason_WhenOnlyThePreviewIsRetired_StillWaitsForTheDetails()
        {
            // Arrange
            var halfRetired = CreateFile(isProcessed: false) with
            {
                ThumbnailFailureCount = MediaProcessingProgress.MaxFailureCount,
            };

            // Act
            var reason = Library.RecentRefreshReason(
                shownUnder: _key,
                current: _key,
                shown: [halfRetired],
                sinceRead: TimeSpan.FromSeconds(30));

            // Assert
            reason.Should().NotBeNull("because each half is given up on its own, and the details are still coming");
        }

        [Test]
        public void RecentRefreshReason_AfterTheTooltipsWereTurnedOn_ReadsAgain()
        {
            // Act
            var reason = Library.RecentRefreshReason(
                shownUnder: _key,
                current: _key with { Tooltips = true },
                shown: [CreateFile(isProcessed: true)],
                sinceRead: TimeSpan.FromSeconds(30));

            // Assert
            reason.Should().NotBeNull(
                "because the tiles draw their provenance only while the tooltips are on, and the period ends on "
                + "a clock without marking anything");
        }

        [Test]
        public void RecentRefreshReason_AtTheAgeLimit_ReadsAgain()
        {
            // Act
            var reason = Library.RecentRefreshReason(
                shownUnder: _key,
                current: _key,
                shown: [CreateFile(isProcessed: true)],
                sinceRead: Library.RecentFallbackInterval);

            // Assert
            reason.Should().NotBeNull("because a rebuilt preview keeps its stamps, so the list is re-read now and then anyway");
        }

        private static readonly Library.RecentListKey _key = new(Generation: 7, HiddenFolders: "@Recycle", Count: 30, Tooltips: false);

        private static MediaFileDto CreateFile(bool isProcessed)
        {
            var date = new DateTime(2026, 12, 2, 8, 0, 0, DateTimeKind.Utc);

            return new MediaFileDto
            {
                PublicId = Guid.NewGuid(),
                FullPath = "/media/film.mkv",
                FileName = "film.mkv",
                Title = "film",
                Extension = ".mkv",
                Mime = DlnaMime.VideoXMatroska,
                UpnpClass = DlnaItemClass.VideoItem,
                SizeInBytes = 4,
                FileCreatedUtc = date,
                FileModifiedUtc = date,
                CreatedUtc = date,
                IsExcludedFromCache = false,
                HasSubtitleTracks = false,
                HasSubtitleFiles = false,
                ContentStamp = "4:1",
                MetadataStamp = isProcessed ? "4:1" : null,
                ThumbnailStamp = isProcessed ? "4:1" : null,
            };
        }
    }
}
