using DlnaServer.Core.Configuration;
using DlnaServer.Host.Indexing;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// Covers the one rule the processing worker and Browse share for where a preview image lives.
    /// </summary>
    [TestFixture]
    internal sealed class ThumbnailPathTest
    {
        private static readonly Guid _publicId = Guid.Parse("0a1b2c3d-4e5f-6071-8293-a4b5c6d7e8f9");

        [Test]
        public void Resolve_WithAThumbnailFolder_NamesTheImageBesideTheMediaAfterItsFileName()
        {
            // Arrange
            var options = new DlnaOptions();
            var fullPath = Path.Combine("media", "Films", "Film.mkv");

            // Act
            var actual = ThumbnailPath.Resolve(
                publicId: _publicId,
                fullPath: fullPath,
                fileName: "Film.mkv",
                options: options,
                extension: ThumbnailPath.DefaultExtension);

            // Assert
            actual.Should().Be(Path.Combine("media", "Films", ".@__thumb", "Film.mkv.jpg"),
                "because the preview sits in the thumbnail folder beside the media, named after the media file");
        }

        /// <remarks>
        /// Unreachable from a running server, which refuses a blank <c>SubFolderName</c> (ADR 0004), but the
        /// one branch that reads the identifier rather than the path.
        /// </remarks>
        [Test]
        public void Resolve_WithoutAThumbnailFolder_FansTheImageOutUnderTheCentralCacheByIdentifier()
        {
            // Arrange
            var options = new DlnaOptions();
            options.Thumbnails.SubFolderName = string.Empty;
            options.Thumbnails.CacheDirectory = Path.Combine("cache", "thumbnails");

            // Act
            var actual = ThumbnailPath.Resolve(
                publicId: _publicId,
                fullPath: Path.Combine("media", "Films", "Film.mkv"),
                fileName: "Film.mkv",
                options: options,
                extension: ThumbnailPath.DefaultExtension);

            // Assert
            actual.Should().Be(
                Path.Combine("cache", "thumbnails", "0a", "1b", "0a1b2c3d4e5f60718293a4b5c6d7e8f9.jpg"),
                "because the central cache names the image by the file's identifier, two levels deep");
        }
    }
}
