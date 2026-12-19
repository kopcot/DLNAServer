using System.Diagnostics;
using DlnaServer.Host;
using DlnaServer.Persistence;
using Microsoft.Extensions.Logging;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// The line every host start writes into <c>slowQuery.log</c>, so its entries can be attributed to a build.
    /// </summary>
    [TestFixture]
    internal sealed class SlowQueryLogHeaderTest
    {
        [Test]
        public void WriteSlowQueryLogHeader_WithAThreshold_NamesTheBuildTheProcessStartAndTheThreshold()
        {
            // Arrange
            using var provider = new RecordingLoggerProvider();
            using var factory = LoggerFactory.Create(builder => builder.AddProvider(provider));
            using var process = Process.GetCurrentProcess();
            var processStarted = process.StartTime
                .ToUniversalTime()
                .ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);

            // Act
            Program.WriteSlowQueryLogHeader(
                loggerFactory: factory,
                version: "2.2.1219+abc1234",
                thresholdMilliseconds: 50);

            // Assert
            var entry = provider.Entries.Should().ContainSingle(
                "because one host start writes one header").Subject;
            entry.Category.Should().Be(PersistenceServiceCollectionExtensions.SlowQueryLogCategory,
                "because the host routes exactly this category into slowQuery.log and keeps it out of app.log");
            entry.Message.Should().Be(
                $"ZEN DLNA Server 2.2.1219+abc1234 started, process started {processStarted} UTC; "
                + "database commands taking 50 ms or longer are logged below",
                "because the line must name the build, when its process started and what the entries below it mean");
        }

        [Test]
        public void WriteSlowQueryLogHeader_WithTheLogSwitchedOff_SaysNothingBelowIsLogged()
        {
            // Arrange
            using var provider = new RecordingLoggerProvider();
            using var factory = LoggerFactory.Create(builder => builder.AddProvider(provider));

            // Act
            Program.WriteSlowQueryLogHeader(
                loggerFactory: factory,
                version: "2.2.1219",
                thresholdMilliseconds: 0);

            // Assert
            var entry = provider.Entries.Should().ContainSingle(
                "because one host start writes one header").Subject;
            entry.EventId.Id.Should().Be(6,
                "because a switched-off log is its own outcome, not the threshold line with a zero in it");
            entry.Message.Should().EndWith("slow database commands are not logged, Database.SlowQueryThresholdInMilliseconds is 0",
                "because a header claiming that commands are logged below would be untrue with the threshold at 0");
        }
    }
}
