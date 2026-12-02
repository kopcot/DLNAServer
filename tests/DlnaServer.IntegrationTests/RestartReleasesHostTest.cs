using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DlnaServer.Admin;
using DlnaServer.Core.Delivery;
using DlnaServer.Core.Hosting;
using DlnaServer.Host;
using DlnaServer.Host.Configuration;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging.Abstractions;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// The in-process restart builds a new <see cref="WebApplication"/> per iteration. ASP.NET Core 8's
    /// <c>RazorComponentEndpointDataSource</c> subscribes to the static <c>HotReloadService.ClearCacheEvent</c>
    /// and never unsubscribes, so without <see cref="Program.ReleaseHotReloadSubscription"/> every previous
    /// container - and the served-bytes cache in it - stays reachable for the life of the process.
    /// </summary>
    /// <remarks>
    /// Non-parallelizable because the event is process-wide: another fixture mapping Razor components at the
    /// same moment would have its own subscription cleared. The release has no concurrent caller in the server -
    /// it runs on the restart loop, between one host stopping and the next being built - so no race is tested.
    /// <para>
    /// The second test starts the real Host on two free ports, so for a moment it advertises over SSDP on the
    /// local network, as the UI tests' Host does. It also shares the data-protection key ring in the user's
    /// profile with any other Host this user runs.
    /// </para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    internal sealed class RestartReleasesHostTest
    {
        // Long enough for a stopped host's last callbacks to drain; a leak fails after it, a release well within.
        private static readonly TimeSpan CollectionTimeout = TimeSpan.FromSeconds(10);

        private static readonly TimeSpan DatabaseReadyTimeout = TimeSpan.FromSeconds(30);

        private string _root = null!;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "dlna-restart-" + Guid.NewGuid().ToString("N"));
            _ = Directory.CreateDirectory(Path.Combine(_root, "media"));
        }

        [TearDown]
        public void TearDown()
        {
            Directory.Delete(_root, recursive: true);
        }

        [Test]
        public async Task RegisterHotReloadRelease_WhenTheLifetimeReportsStopped_LetsTheContainerBeCollected()
        {
            // Arrange
            var marker = await BuildAndDisposeRazorApplicationAsync();
            var lifetime = new ApplicationLifetime(NullLogger<ApplicationLifetime>.Instance);
            Program.RegisterHotReloadRelease(
                lifetime: lifetime,
                logger: NullLogger.Instance);
            (await IsCollectedWithinAsync(marker, TimeSpan.FromMilliseconds(200))).Should().BeFalse(
                "because the static hot-reload event holds the disposed container until the release runs, or the "
                + "collection below proves nothing");

            // Act
            lifetime.NotifyStopped();

            // Assert
            (await IsCollectedWithinAsync(marker, CollectionTimeout)).Should().BeTrue(
                "because the previous container must not outlive its restart, and the static hot-reload event is the "
                + "only thing left holding it");
        }

        [Test]
        public async Task BuildApplication_StartedStoppedAndDisposed_LetsItsServedFileCacheBeCollected()
        {
            // Arrange
            var arguments = WriteHostConfiguration();
            var previousLogger = Serilog.Log.Logger;
            var previousDirectory = Environment.CurrentDirectory;
            var previousVariables = OverrideEnvironment();

            // The Host's log sinks write relative to the working directory, as they do beside the binaries.
            Environment.CurrentDirectory = _root;

            WeakReference cache;

            try
            {
                // Act
                cache = await StartStopAndDisposeHostAsync(arguments);
            }
            finally
            {
                Environment.CurrentDirectory = previousDirectory;
                Serilog.Log.Logger = previousLogger;

                foreach (var (name, value) in previousVariables)
                {
                    Environment.SetEnvironmentVariable(name, value);
                }
            }

            // Assert
            (await IsCollectedWithinAsync(cache, CollectionTimeout)).Should().BeTrue(
                "because a stopped host must release itself on its own ApplicationStopped, without anyone calling "
                + "the release by hand, or every restart keeps the previous host and its served-bytes cache");
        }

        /// <summary>
        /// The framework's <c>appsettings</c> sources watched the whole publish folder, so every database write and
        /// log flush there woke a watcher; <c>config.json</c> must keep its own watch.
        /// </summary>
        [Test]
        public async Task BuildApplication_WatchesConfigJsonButNotTheDefaultJsonSources()
        {
            // Arrange
            var arguments = WriteHostConfiguration();
            var previousLogger = Serilog.Log.Logger;
            var previousDirectory = Environment.CurrentDirectory;
            var previousVariables = OverrideEnvironment();
            Environment.CurrentDirectory = _root;

            try
            {
                // Act
                await using var app = Program.BuildApplication(
                    args: arguments,
                    restartSignal: new RestartSignal(),
                    databaseResetSignal: new DatabaseResetSignal());
                var providers = ((IConfigurationRoot)app.Configuration).Providers.ToList();

                // Assert
                providers.OfType<JsonConfigurationProvider>()
                    .Where(static p => p.Source.Path?.StartsWith("appsettings", StringComparison.OrdinalIgnoreCase) == true)
                    .Should().NotBeEmpty("because the framework still reads appsettings.json, or the check below proves nothing")
                    .And.OnlyContain(static p => !p.Source.ReloadOnChange,
                        "because nothing edits appsettings.json at runtime, and its watch covers the busy publish folder");
                providers.OfType<LastGoodJsonConfigurationProvider>().Should().ContainSingle(
                    "because config.json is still read, through the provider that owns its watch");
            }
            finally
            {
                Environment.CurrentDirectory = previousDirectory;
                Serilog.Log.Logger = previousLogger;

                foreach (var (name, value) in previousVariables)
                {
                    Environment.SetEnvironmentVariable(name, value);
                }
            }
        }

        [Test]
        public void WithoutDefaultSourceWatches_WithATrailingSwitchMissingItsValue_StillSwitchesTheWatchesOff()
        {
            // Arrange
            var configuration = new ConfigurationBuilder()
                .AddCommandLine(Program.WithoutDefaultSourceWatches(args: ["--urls"]))
                .Build();

            // Act
            var reload = configuration["hostBuilder:reloadConfigOnChange"];

            // Assert
            reload.Should().Be("false",
                "because the switch goes first and carries its own value, so no later argument can swallow it");
        }

        // Not inlined, so no local of the caller's frame keeps the application reachable.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static async Task<WeakReference> BuildAndDisposeRazorApplicationAsync()
        {
            var builder = WebApplication.CreateBuilder();
            _ = builder.Services.AddSingleton<Marker>();
            _ = builder.Services.AddRazorComponents().AddInteractiveServerComponents();

            var app = builder.Build();
            _ = app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
            var marker = new WeakReference(app.Services.GetRequiredService<Marker>());

            await app.DisposeAsync();

            return marker;
        }

        // Not inlined, for the same reason. Started, stopped and disposed the way one pass of the restart loop is.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static async Task<WeakReference> StartStopAndDisposeHostAsync(string[] arguments)
        {
            var app = Program.BuildApplication(
                args: arguments,
                restartSignal: new RestartSignal(),
                databaseResetSignal: new DatabaseResetSignal());
            var cache = new WeakReference(app.Services.GetRequiredService<IServedFileCache>());

            // Stopped and disposed whatever happens, so a failed start does not leave the host listening and the
            // folder's files open - the tear-down would then fail and hide the real error.
            try
            {
                await app.StartAsync(CancellationToken.None);

                // Stopped once the schema exists, so the stop never races the migration.
                using (var timeout = new CancellationTokenSource(DatabaseReadyTimeout))
                {
                    await app.Services.GetRequiredService<IDatabaseReadySignal>().WaitAsync(timeout.Token);
                }
            }
            finally
            {
                await app.StopAsync(CancellationToken.None);
                await app.DisposeAsync();
            }

            return cache;
        }

        // Environment variables win over config.json and the command line, so the ones the Host reads are pinned
        // to this test's folder, as the UI tests' Host does. Returns the previous values for restoring.
        private (string Name, string? Value)[] OverrideEnvironment()
        {
            (string Name, string? Value)[] overrides =
            [
                ("DLNA_CONFIG_FILE", Path.Combine(_root, "config.json")),
                ("DLNA_INITIAL_SOURCE_FOLDER", null),
                ("ConnectionStrings__DlnaDatabase", $"Data Source={Path.Combine(_root, "dlna.sqlite")};Pooling=False"),
            ];
            var previous = new (string Name, string? Value)[overrides.Length];

            for (var i = 0; i < overrides.Length; i++)
            {
                previous[i] = (overrides[i].Name, Environment.GetEnvironmentVariable(overrides[i].Name));
                Environment.SetEnvironmentVariable(overrides[i].Name, overrides[i].Value);
            }

            return previous;
        }

        private static async Task<bool> IsCollectedWithinAsync(WeakReference target, TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow + timeout;

            while (true)
            {
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
                GC.WaitForPendingFinalizers();

                if (!target.IsAlive)
                {
                    return true;
                }

                if (DateTime.UtcNow >= deadline)
                {
                    return false;
                }

                await Task.Delay(50);
            }
        }

        // A config.json of its own under the content root, and a database beside it, so nothing reaches the
        // repository's or a developer's files.
        private string[] WriteHostConfiguration()
        {
            var (mediaPort, adminPort) = FreePorts();
            var configuration = new
            {
                Dlna = new
                {
                    Server = new { Port = mediaPort, AdminPort = adminPort },
                    Library = new { SourceFolders = new[] { Path.Combine(_root, "media") } },
                },
            };
            File.WriteAllText(Path.Combine(_root, "config.json"), JsonSerializer.Serialize(configuration));

            // The Host's name, so its controllers are discovered as they are when it is the entry assembly, and
            // Production, as deployed. The database is pinned in OverrideEnvironment, with pooling off so no pooled
            // connection keeps the file open past the host.
            return
            [
                "--applicationName", typeof(Program).Assembly.GetName().Name!,
                "--environment", "Production",
                "--contentRoot", _root,
            ];
        }

        // Both listeners are held until both ports are read, so the two differ - the Host refuses equal ports.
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

        // A singleton of the container under test, so its reachability stands for the container's.
        private sealed class Marker
        {
        }
    }
}
