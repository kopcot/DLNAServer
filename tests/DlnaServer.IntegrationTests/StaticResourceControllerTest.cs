using DlnaServer.Core.Configuration;
using DlnaServer.Host.Controllers;
using DlnaServer.Host.Delivery.Caching;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// Device icons and SCPD documents come out of the served-bytes cache, which is asked before the disc.
    /// </summary>
    [TestFixture]
    internal sealed class StaticResourceControllerTest
    {
        private const string IconName = "small.png";

        private string _root = null!;
        private string _iconPath = null!;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), $"static-{Guid.NewGuid():N}");
            var icons = Path.Combine(_root, "Resources", "images", "icons");
            Directory.CreateDirectory(icons);
            _iconPath = Path.Combine(icons, IconName);
            File.WriteAllBytes(_iconPath, [1, 2, 3, 4]);
        }

        [TearDown]
        public void TearDown()
        {
            Directory.Delete(_root, recursive: true);
        }

        /// <remarks>
        /// Proves the cache is asked first: once held, the icon is served without the disc being consulted,
        /// so deleting the file in between changes nothing.
        /// </remarks>
        [Test]
        public async Task GetIcon_OnceHeld_IsServedWithoutLookingAtTheDisc()
        {
            // Arrange
            using var cache = CreateCache(isEnabled: true);
            var controller = CreateController(cache);
            _ = await controller.GetIcon(fileName: IconName, cancellationToken: CancellationToken.None);
            File.Delete(_iconPath);

            // Act
            var result = await controller.GetIcon(fileName: IconName, cancellationToken: CancellationToken.None);

            // Assert
            result.Should().BeOfType<FileStreamResult>(
                "because an icon already in memory is served from memory, with no stat in front of it");
        }

        [Test]
        public async Task GetIcon_ForAFileThatDoesNotExist_IsNotFound()
        {
            // Arrange
            using var cache = CreateCache(isEnabled: true);
            var controller = CreateController(cache);

            // Act
            var result = await controller.GetIcon(fileName: "missing.png", cancellationToken: CancellationToken.None);

            // Assert
            result.Should().BeOfType<NotFoundResult>("because there is no such icon to serve");
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task GetIcon_ForANameThatLeavesTheFolder_IsNotFound(bool isEnabled)
        {
            // Arrange
            File.WriteAllBytes(Path.Combine(_root, "Resources", "images", "secret.txt"), [9]);
            using var cache = CreateCache(isEnabled);
            var controller = CreateController(cache);

            // Act
            var result = await controller.GetIcon(fileName: "..", cancellationToken: CancellationToken.None);

            // Assert
            result.Should().BeOfType<NotFoundResult>(
                "because a name is reduced to a file name inside the icon folder, never a path out of it");
        }

        /// <remarks>
        /// A refused name is not also reported as a missing file: an operator reading the log sees one
        /// Warning that says what happened, not a second one claiming the resource does not exist.
        /// </remarks>
        [TestCase(true)]
        [TestCase(false)]
        public async Task ANameThatLeavesTheFolder_LogsOnlyTheRefusal(bool asksForAnIcon)
        {
            // Arrange
            using var logs = new RecordingLoggerProvider();
            using var factory = LoggerFactory.Create(b => b.AddProvider(logs));
            using var cache = CreateCache(isEnabled: true);
            var controller = CreateController(cache, factory.CreateLogger<StaticResourceController>());

            // Act
            _ = asksForAnIcon
                ? await controller.GetIcon(fileName: "..", cancellationToken: CancellationToken.None)
                : await controller.GetServiceDescription(fileName: "..", cancellationToken: CancellationToken.None);

            // Assert
            logs.Entries.Select(static e => e.EventId.Id).Should().Equal([3],
                "because a refused name logs the refusal once, and not a false 'does not exist' beside it");
        }

        [Test]
        public async Task GetIcon_ForABlankName_LogsThatItDoesNotExist()
        {
            // Arrange
            using var logs = new RecordingLoggerProvider();
            using var factory = LoggerFactory.Create(b => b.AddProvider(logs));
            using var cache = CreateCache(isEnabled: true);
            var controller = CreateController(cache, factory.CreateLogger<StaticResourceController>());

            // Act
            _ = await controller.GetIcon(fileName: " ", cancellationToken: CancellationToken.None);

            // Assert
            logs.Entries.Select(static e => e.EventId.Id).Should().Equal([1],
                "because a blank name is not a refusal, and still leaves its one not-found line");
        }

        [Test]
        public async Task GetIcon_ForANameWithALineBreak_LogsItOnOneLine()
        {
            // Arrange
            using var logs = new RecordingLoggerProvider();
            using var factory = LoggerFactory.Create(b => b.AddProvider(logs));
            using var cache = CreateCache(isEnabled: true);
            var controller = CreateController(cache, factory.CreateLogger<StaticResourceController>());

            // Act
            var result = await controller.GetIcon(
                fileName: "missing\r\n[WRN] forged.png",
                cancellationToken: CancellationToken.None);

            // Assert
            result.Should().BeOfType<NotFoundResult>(
                "because no icon carries that name");
            logs.Entries.Should().ContainSingle(
                    "because a missing icon leaves its one not-found line")
                .Which.Message.Should().Contain(@"missing\u000D\u000A[WRN] forged.png",
                    "because a decoded %0D%0A in the route must not end the log line and start a forged one");
        }

        [Test]
        public async Task GetIcon_WithCachingOff_StreamsTheFileFromDisc()
        {
            // Arrange
            using var cache = CreateCache(isEnabled: false);
            var controller = CreateController(cache);

            // Act
            var result = await controller.GetIcon(fileName: IconName, cancellationToken: CancellationToken.None);

            // Assert
            result.Should().BeOfType<PhysicalFileResult>(
                    "because with caching off nothing is held in memory to serve")
                .Which.FileName.Should().Be(Path.GetFullPath(_iconPath),
                    "because with nothing held, the file on disc is what answers");
        }

        [Test]
        public async Task GetIcon_WithCachingOffForAFileThatDoesNotExist_IsNotFound()
        {
            // Arrange
            using var cache = CreateCache(isEnabled: false);
            var controller = CreateController(cache);

            // Act
            var result = await controller.GetIcon(fileName: "missing.png", cancellationToken: CancellationToken.None);

            // Assert
            result.Should().BeOfType<NotFoundResult>(
                "because the disc is still checked when the cache cannot say, rather than streaming nothing");
        }

        private static ServedFileCache CreateCache(bool isEnabled)
        {
            var options = new DlnaOptions();
            options.FileCache.Enabled = isEnabled;

            return new ServedFileCache(
                new StaticOptionsMonitor<DlnaOptions>(options),
                TimeProvider.System,
                NullLogger<ServedFileCache>.Instance);
        }

        private StaticResourceController CreateController(
            ServedFileCache cache,
            ILogger<StaticResourceController>? logger = null)
        {
            return new StaticResourceController(
                new FixedEnvironment(_root),
                cache,
                logger ?? NullLogger<StaticResourceController>.Instance);
        }

        private sealed class FixedEnvironment : IWebHostEnvironment
        {
            public FixedEnvironment(string contentRoot)
            {
                ContentRootPath = contentRoot;
                WebRootPath = contentRoot;
            }

            public string WebRootPath { get; set; }

            public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();

            public string ApplicationName { get; set; } = nameof(StaticResourceControllerTest);

            public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();

            public string ContentRootPath { get; set; }

            public string EnvironmentName { get; set; } = "Production";
        }
    }
}
