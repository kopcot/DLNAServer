using System.Diagnostics;
using DlnaServer.Host;
using Microsoft.Extensions.Logging;
using Serilog;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// Renders <c>app.log</c> through the server's own sink configuration, <see cref="Program.ConfigureAppLog"/>,
    /// behind an <see cref="Microsoft.Extensions.Logging.ILogger"/>, inside and outside a request's
    /// <see cref="Activity"/>.
    /// </summary>
    [TestFixture]
    internal sealed class AppLogOutputTemplateTest
    {
        private static readonly Action<Microsoft.Extensions.Logging.ILogger, string, Exception?> _logServed =
            LoggerMessage.Define<string>(LogLevel.Information, new EventId(1), "Served {Path}");

        private static readonly Action<Microsoft.Extensions.Logging.ILogger, Exception?> _logScanFinished =
            LoggerMessage.Define(LogLevel.Information, new EventId(2), "Scan finished");

        private string _logFolder = null!;
        private ILoggerFactory _factory = null!;

        [SetUp]
        public void SetUp()
        {
            _logFolder = Path.Combine(Path.GetTempPath(), $"app-log-template-{Guid.NewGuid():N}");
            _factory = CreateLoggerFactory(Path.Combine(_logFolder, "app.log"));
        }

        [TearDown]
        public void TearDown()
        {
            // Disposed first so the sink has released the file; a failed test would otherwise lose its own
            // error to the IOException from deleting a file that is still open.
            _factory.Dispose();
            Directory.Delete(_logFolder, recursive: true);
        }

        [Test]
        public void ALineLoggedInsideAnActivity_CarriesItsTraceId()
        {
            // Arrange
            var logger = _factory.CreateLogger("Probe");
            using var activity = new Activity("request").Start();

            // Act
            _logServed(logger, "/fileserver/1", null);
            _factory.Dispose();

            // Assert
            var content = ReadLog();
            content.Should().Contain($"[Probe] [{activity.TraceId.ToHexString()}] Served /fileserver/1",
                "because the trace id is what pairs a request's app.log lines with each other and with error.log");
        }

        [Test]
        public void ALineLoggedOutsideAnyActivity_RendersEmptyBrackets()
        {
            // Arrange
            var logger = _factory.CreateLogger("Probe");
            Activity.Current = null;

            // Act
            _logScanFinished(logger, null);
            _factory.Dispose();

            // Assert
            var content = ReadLog();
            content.Should().Contain("[Probe] [] Scan finished",
                "because a scan or the file watcher runs outside a request and has no trace id to print");
        }

        /// <remarks>
        /// app.log is buffered (history 6zz, M-73), so this is what keeps a running server's log readable:
        /// a line must reach the file on the flush interval, not only when the logger is disposed.
        /// </remarks>
        [Test]
        public async Task ALine_WhileTheLoggerIsStillOpen_ReachesTheFileWithinTheFlushInterval()
        {
            // Arrange
            var logger = _factory.CreateLogger("Probe");
            var deadline = DateTime.UtcNow + (Program.AppLogFlushInterval * 5);
            var content = string.Empty;
            Activity.Current = null;

            // Act
            _logScanFinished(logger, null);

            while (!content.Contains("Scan finished", StringComparison.Ordinal) && DateTime.UtcNow < deadline)
            {
                await Task.Delay(50);
                content = ReadOpenLog();
            }

            // Assert
            content.Should().Contain("[Probe] [] Scan finished",
                "because a buffered line must still be flushed while the server runs, within the interval");
        }

        // The sink holds the file open while the logger lives, so it is read with sharing allowed.
        private string ReadOpenLog()
        {
            var files = Directory.Exists(_logFolder)
                ? Directory.GetFiles(_logFolder)
                : [];

            if (files.Length == 0)
            {
                return string.Empty;
            }

            using var stream = new FileStream(files[0], FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);

            return reader.ReadToEnd();
        }

        // The sink rolls daily, so the file carries the date in its name, as app20261130.log does.
        private string ReadLog()
        {
            return File.ReadAllText(Directory.GetFiles(_logFolder).Single());
        }

        private static ILoggerFactory CreateLoggerFactory(string path)
        {
            var serilog = Program.ConfigureAppLog(
                    appLog: new LoggerConfiguration(),
                    path: path)
                .CreateLogger();

            return LoggerFactory.Create(builder => builder
                .Configure(static options => options.ActivityTrackingOptions =
                    ActivityTrackingOptions.TraceId
                    | ActivityTrackingOptions.SpanId
                    | ActivityTrackingOptions.ParentId)
                .AddSerilog(serilog, dispose: true));
        }
    }
}
