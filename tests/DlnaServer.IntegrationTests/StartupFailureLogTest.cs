using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// A server that refuses its configuration on a first boot writes the reason into <c>app.log</c> and
    /// <c>error.log</c>, not only onto standard error.
    /// </summary>
    /// <remarks>
    /// Runs the Host as its own process, from the copy of its build output in this project's own, because
    /// <c>Program.Main</c> sets the process-wide working directory and the static Serilog logger. The logs therefore
    /// land in this project's output folder, shared with every earlier run, so each run looks for a value of its own.
    /// The Host stops before it binds a port or says anything over SSDP.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    internal sealed class StartupFailureLogTest
    {
        private static readonly TimeSpan ExitTimeout = TimeSpan.FromSeconds(60);

        private string _root = null!;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "dlna-startup-" + Guid.NewGuid().ToString("N"));
            _ = Directory.CreateDirectory(Path.Combine(_root, "media"));
        }

        [TearDown]
        public void TearDown()
        {
            Directory.Delete(_root, recursive: true);
        }

        [Test]
        public async Task Main_WithAConfigurationRefusedOnAFirstBoot_WritesTheReasonIntoAppLogAndErrorLog()
        {
            // Arrange
            var marker = "refused-" + Guid.NewGuid().ToString("N");
            var startedUtc = DateTime.UtcNow;
            var startInfo = CreateStartInfo(subFolderName: "bad/" + marker);

            // Act
            var (exitCode, standardError) = await RunToExitAsync(startInfo);

            // Assert
            exitCode.Should().NotBe(0,
                "because a refused configuration still stops the process with a failure, exactly as before");
            standardError.Should().Contain(marker,
                "because the runtime still reports the unhandled exception on standard error");
            LinesWrittenSince("app*.log", startedUtc).Should().Contain(
                l => l.Contains(marker, StringComparison.Ordinal),
                "because app.log is where an operator looks first, and it must name the refused setting");
            LinesWrittenSince("error*.log", startedUtc).Should().Contain(
                l => l.Contains("OptionsValidationException", StringComparison.Ordinal),
                "because error.log keeps every failure, and this one carries the exception that stopped the server");
            LinesWrittenSince("error*.log", startedUtc).Should().Contain(
                l => l.Contains(marker, StringComparison.Ordinal),
                "because error.log must say which setting was refused, not only that something failed");
        }

        [Test]
        public async Task Main_WithAPortThatIsNotANumber_WritesTheReasonIntoAppLogAndErrorLogThroughTheFallbackLogger()
        {
            // Arrange
            var marker = "notaport" + Guid.NewGuid().ToString("N");
            var startedUtc = DateTime.UtcNow;
            var startInfo = CreateStartInfo(subFolderName: ".@__thumb");

            // Read before the host's own logging is configured, so only the fallback logger can record it.
            startInfo.Environment["Dlna__Server__Port"] = marker;

            // Act
            var (exitCode, standardError) = await RunToExitAsync(startInfo);

            // Assert
            exitCode.Should().NotBe(0,
                "because a port that does not convert stops the process with a failure");
            standardError.Should().Contain(marker,
                "because the runtime still reports the unhandled exception on standard error");
            LinesWrittenSince("app*.log", startedUtc).Should().Contain(
                l => l.Contains(marker, StringComparison.Ordinal) && l.Contains("Dlna:Server:Port", StringComparison.Ordinal),
                "because a failure before the host's logging exists must still name the setting and its value in app.log");
            LinesWrittenSince("error*.log", startedUtc).Should().Contain(
                l => l.Contains(marker, StringComparison.Ordinal),
                "because error.log keeps every failure, this one included");
        }

        private static async Task<(int ExitCode, string StandardError)> RunToExitAsync(ProcessStartInfo startInfo)
        {
            using var process = new Process { StartInfo = startInfo };
            _ = process.Start();
            var standardError = process.StandardError.ReadToEndAsync();
            _ = process.StandardOutput.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(ExitTimeout);

            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                Assert.Fail($"The Host was still running after {ExitTimeout}, so the bad configuration did not stop it.");
            }

            return (process.ExitCode, await standardError);
        }

        // Only files written since the run started, read shared: an earlier run's file may still be the newest.
        private static List<string> LinesWrittenSince(
            string pattern,
            DateTime startedUtc)
        {
            var folder = Path.Combine(AppContext.BaseDirectory, "logs");
            var lines = new List<string>();

            foreach (var path in Directory.EnumerateFiles(folder, pattern))
            {
                if (File.GetLastWriteTimeUtc(path) < startedUtc.AddSeconds(-2))
                {
                    continue;
                }

                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);

                while (reader.ReadLine() is { } line)
                {
                    lines.Add(line);
                }
            }

            return lines;
        }

        private static (int Media, int Admin) FreePorts()
        {
            var media = new TcpListener(IPAddress.Loopback, 0);
            var admin = new TcpListener(IPAddress.Loopback, 0);

            try
            {
                media.Start();
                admin.Start();

                return (((IPEndPoint)media.LocalEndpoint).Port, ((IPEndPoint)admin.LocalEndpoint).Port);
            }
            finally
            {
                media.Stop();
                admin.Stop();
            }
        }

        private ProcessStartInfo CreateStartInfo(string subFolderName)
        {
            var (mediaPort, adminPort) = FreePorts();
            var startInfo = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            startInfo.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "DlnaServer.Host.dll"));

            // An operator's own Dlna__ settings would reach the child and could make it start, or fail another way.
            foreach (var key in startInfo.Environment.Keys
                .Where(static k => k.Contains("Dlna__", StringComparison.OrdinalIgnoreCase))
                .ToList())
            {
                _ = startInfo.Environment.Remove(key);
            }

            // No config.json, so the Host writes its defaults - a first boot, with no last good value to fall back on.
            startInfo.Environment["DLNA_CONFIG_FILE"] = Path.Combine(_root, "config.json");
            startInfo.Environment["ConnectionStrings__DlnaDatabase"] = $"Data Source={Path.Combine(_root, "dlna.sqlite")}";
            startInfo.Environment["Dlna__Server__Port"] = mediaPort.ToString(System.Globalization.CultureInfo.InvariantCulture);
            startInfo.Environment["Dlna__Server__AdminPort"] = adminPort.ToString(System.Globalization.CultureInfo.InvariantCulture);
            startInfo.Environment["Dlna__Library__SourceFolders__0"] = Path.Combine(_root, "media");
            startInfo.Environment["Dlna__Thumbnails__SubFolderName"] = subFolderName;

            return startInfo;
        }
    }
}
