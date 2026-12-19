using DlnaServer.Host;
using DlnaServer.Persistence;
using Microsoft.Extensions.Logging;
using Serilog;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// Renders <c>slowQuery.log</c> through the server's own sink configuration,
    /// <see cref="Program.ConfigureSlowQueryLog"/>, behind an <see cref="Microsoft.Extensions.Logging.ILogger"/>.
    /// </summary>
    [TestFixture]
    internal sealed class SlowQueryLogTemplateTest
    {
        private const string Version = "2.3.1219+abc1234";

        private static readonly Action<Microsoft.Extensions.Logging.ILogger, string, Exception?> _logSlow =
            LoggerMessage.Define<string>(LogLevel.Warning, new EventId(1), "Slow database command: {CommandText}");

        private string _logFolder = null!;

        [SetUp]
        public void SetUp()
        {
            _logFolder = Path.Combine(Path.GetTempPath(), $"slow-query-log-template-{Guid.NewGuid():N}");
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_logFolder))
            {
                Directory.Delete(_logFolder, recursive: true);
            }
        }

        [Test]
        public void EveryLine_FromEveryHostStart_CarriesTheBuild()
        {
            // Arrange
            var path = Path.Combine(_logFolder, "slowQuery.log");

            // Act
            LogOneHostStart(path, "-- A.First SELECT 1", "-- A.Second SELECT 2");
            LogOneHostStart(path, "-- B.Third SELECT 3");

            // Assert
            var lines = Directory.GetFiles(_logFolder).SelectMany(File.ReadAllLines).ToList();
            lines.Should().HaveCount(3,
                "because three slow commands were logged across two host starts, and nothing else reaches this file");
            lines.Should().OnlyContain(static line => line.Contains($"] [{Version}] Slow database command: -- ", StringComparison.Ordinal),
                "because each entry must name its build itself, whatever file it lands in and however many starts came first");
        }

        [Test]
        public void ALineOfAnotherCategory_IsNotWritten()
        {
            // Arrange
            var path = Path.Combine(_logFolder, "slowQuery.log");

            // Act
            using (var factory = CreateLoggerFactory(path))
            {
                _logSlow(factory.CreateLogger("Probe"), "-- Probe SELECT 1", null);
            }

            // Assert
            Directory.Exists(_logFolder).Should().BeFalse(
                "because only the slow-query category belongs in slowQuery.log, so no file is even created");
        }

        // One host's logger, disposed at the end as a stopping host disposes it.
        private static void LogOneHostStart(string path, params string[] commandTexts)
        {
            using var factory = CreateLoggerFactory(path);
            var logger = factory.CreateLogger(PersistenceServiceCollectionExtensions.SlowQueryLogCategory);

            foreach (var commandText in commandTexts)
            {
                _logSlow(logger, commandText, null);
            }
        }

        private static ILoggerFactory CreateLoggerFactory(string path)
        {
            var serilog = Program.ConfigureSlowQueryLog(
                    slowQueryLog: new LoggerConfiguration(),
                    path: path,
                    version: Version)
                .CreateLogger();

            return LoggerFactory.Create(builder => builder.AddSerilog(serilog, dispose: true));
        }
    }
}
