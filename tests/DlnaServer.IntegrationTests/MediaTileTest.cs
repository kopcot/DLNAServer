using DlnaServer.Admin.Shared;
using DlnaServer.Core.Contracts;
using DlnaServer.Core.Dlna;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// A tile redraws only when what it shows changed, so a search box no longer redraws every tile in the
    /// grid on every keystroke - and never skips a draw that would have looked different.
    /// </summary>
    [TestFixture]
    internal sealed class MediaTileTest
    {
        private const string Href = "/admin/preview/00000000-0000-0000-0000-000000000001";

        private static readonly DateTime _date = new(2026, 12, 2, 8, 0, 0, DateTimeKind.Utc);

        [Test]
        public void IsUnchanged_BeforeTheFirstDraw_IsFalse()
        {
            // Act
            var isUnchanged = MediaTile.IsUnchanged(
                renderedFile: null,
                renderedHref: null,
                renderedTooltips: false,
                file: CreateFile(),
                href: Href,
                tooltips: false);

            // Assert
            isUnchanged.Should().BeFalse("because a tile that has never drawn has to draw");
        }

        [Test]
        public void IsUnchanged_ForAnEqualRecordReadAgain_IsTrue()
        {
            // Act
            var isUnchanged = MediaTile.IsUnchanged(
                renderedFile: CreateFile(),
                renderedHref: Href,
                renderedTooltips: true,
                file: CreateFile(),
                href: new string(Href.AsSpan()),
                tooltips: true);

            // Assert
            isUnchanged.Should().BeTrue(
                "because a listing read again hands over new but equal records and a link built afresh, "
                + "and neither changes what the tile draws");
        }

        [Test]
        public void IsUnchanged_WhenTheFileGainedAPreview_IsFalse()
        {
            // Act
            var isUnchanged = MediaTile.IsUnchanged(
                renderedFile: CreateFile(),
                renderedHref: Href,
                renderedTooltips: false,
                file: CreateFile() with { ThumbnailPublicId = Guid.NewGuid() },
                href: Href,
                tooltips: false);

            // Assert
            isUnchanged.Should().BeFalse("because the tile has to swap its placeholder for the new preview");
        }

        [Test]
        public void IsUnchanged_WhenTheLinkChanged_IsFalse()
        {
            // Act
            var isUnchanged = MediaTile.IsUnchanged(
                renderedFile: CreateFile(),
                renderedHref: Href,
                renderedTooltips: false,
                file: CreateFile(),
                href: Href + "?from=folder",
                tooltips: false);

            // Assert
            isUnchanged.Should().BeFalse("because a tile reached from another folder has to lead back there");
        }

        [Test]
        public void IsUnchanged_WhenTheTooltipsWereSwitched_IsFalse()
        {
            // Act
            var isUnchanged = MediaTile.IsUnchanged(
                renderedFile: CreateFile(),
                renderedHref: Href,
                renderedTooltips: false,
                file: CreateFile(),
                href: Href,
                tooltips: true);

            // Assert
            isUnchanged.Should().BeFalse(
                "because the facts inside the tile draw their provenance only while the tooltips are on");
        }

        private static MediaFileDto CreateFile()
        {
            return new MediaFileDto
            {
                PublicId = new Guid("00000000-0000-0000-0000-000000000001"),
                FullPath = "/media/film.mkv",
                FileName = "film.mkv",
                Title = "film",
                Extension = ".mkv",
                Mime = DlnaMime.VideoXMatroska,
                UpnpClass = DlnaItemClass.VideoItem,
                SizeInBytes = 4,
                FileCreatedUtc = _date,
                FileModifiedUtc = _date,
                CreatedUtc = _date,
                IsExcludedFromCache = false,
                HasSubtitleTracks = false,
                HasSubtitleFiles = false,
                ContentStamp = "4:1",
            };
        }
    }
}
