using DlnaServer.Core.Configuration;
using DlnaServer.Host.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// Covers the two halves of registering <c>config.json</c>, both of which were wrong at once and
    /// produced a server that started cleanly on the wrong port serving the wrong folder.
    /// </summary>
    /// <remarks>
    /// The values asserted here are the ones whose absence was visible in the deployment log: the port,
    /// which fell back to the reference implementation's 26851 and collided with it, and the source
    /// folders, whose absence triggered the serve-my-own-folder fallback.
    /// </remarks>
    [TestFixture]
    internal sealed class DlnaConfigurationFileTest
    {
        private const string LastGoodFile = """
            { "Dlna": { "Server": { "Port": 26852 }, "Library": { "SourceFolders": [ "/share/Media" ] } } }
            """;

        /// <summary>
        /// How long a test waits for the file watcher. A bound, not a pause: every wait ends on the
        /// configuration's reload token as soon as the condition holds.
        /// </summary>
        private static readonly TimeSpan _watcherTimeout = TimeSpan.FromSeconds(15);

        private static readonly TimeSpan _logTick = TimeSpan.FromMilliseconds(50);

        private string _root = null!;
        private string _configurationPath = null!;
        private ConfigurationManager? _watched;

        [SetUp]
        public void SetUp()
        {
            _root = Directory.CreateTempSubdirectory("dlna-config-").FullName;
            _configurationPath = Path.Combine(_root, "config.json");
        }

        [TearDown]
        public void TearDown()
        {
            // Before the folder goes: the configuration holds a file watcher on it.
            _watched?.Dispose();
            Directory.Delete(_root, recursive: true);
        }

        /// <summary>
        /// <c>config.json</c> registered the way the server registers it, file watcher included, and
        /// disposed by the teardown.
        /// </summary>
        private ConfigurationManager AddWatched(Action<Exception> onReloadFailure, Action<string> onValuesRetained)
        {
            File.WriteAllText(_configurationPath, LastGoodFile);

            _watched = new ConfigurationManager();
            DlnaConfigurationFile.Add(_watched, _configurationPath, onReloadFailure, onValuesRetained);

            return _watched;
        }

        /// <summary>
        /// Waits until <paramref name="condition"/> holds, re-checking every time the configuration
        /// raises its reload token, and gives up after <see cref="_watcherTimeout"/>.
        /// </summary>
        /// <remarks>
        /// Also re-checks on a short tick, because a log line is written after the token it follows - a
        /// watcher read logs its outcome once the load has returned - and no later reload may come to wake
        /// the wait. Without the tick a log condition ran to the bound and passed only on the final check.
        /// </remarks>
        /// <returns>Whether the condition held before the bound ran out.</returns>
        private static async Task<bool> WaitForReloadAsync(IConfiguration configuration, Func<bool> condition)
        {
            var deadline = Task.Delay(_watcherTimeout);

            while (!condition())
            {
                var reloaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

                using (configuration.GetReloadToken().RegisterChangeCallback(
                    static state => ((TaskCompletionSource)state!).TrySetResult(),
                    reloaded))
                {
                    // Re-checked once registered, or a reload landing between the check above and the
                    // registration would be missed and the wait would run to the bound.
                    if (condition())
                    {
                        return true;
                    }

                    if (await Task.WhenAny(reloaded.Task, Task.Delay(_logTick), deadline) == deadline)
                    {
                        return condition();
                    }
                }
            }

            return true;
        }

        /// <summary>
        /// The regression. The path handed in is absolute, and the
        /// <c>Action&lt;JsonConfigurationSource&gt;</c> overload does not resolve a file provider for it
        /// the way the <c>(path, optional, reloadOnChange)</c> overload does - so without an explicit
        /// <c>ResolveFileProvider()</c> the file is silently not found and every value falls back to its
        /// code default.
        /// </summary>
        [Test]
        public void Add_WithAnAbsolutePath_ActuallyReadsTheFile()
        {
            // Arrange
            File.WriteAllText(_configurationPath, """
                { "Dlna": { "Server": { "Port": 26852, "AdminPort": 26853 } } }
                """);

            var configuration = new ConfigurationManager();

            // Act
            DlnaConfigurationFile.Add(configuration, _configurationPath, static _ => { }, static _ => { });

            // Assert
            configuration["Dlna:Server:Port"].Should().Be("26852",
                "because an absolute path must resolve - falling back to the code default put the "
                + "server on 26851, which is the reference implementation's port, and the two collided");
            configuration["Dlna:Server:AdminPort"].Should().Be("26853",
                "because the whole file has to load, not just its first value");
        }

        [Test]
        public void Add_WithAnAbsolutePath_BindsOntoTheOptionsTree()
        {
            // Arrange - the shape the server actually reads, including the list that drives the library.
            File.WriteAllText(_configurationPath, """
                {
                  "Dlna": {
                    "Server": { "Port": 26852, "AdminPort": 26853 },
                    "Library": { "SourceFolders": [ "/share/Media" ] },
                    "FileCache": { "MaxTotalSizeInMegabytes": 512 }
                  }
                }
                """);

            var configuration = new ConfigurationManager();
            DlnaConfigurationFile.Add(configuration, _configurationPath, static _ => { }, static _ => { });

            // Act
            var options = configuration.GetSection(DlnaOptions.SectionName).Get<DlnaOptions>()
                ?? new DlnaOptions();

            // Assert
            options.Server.Port.Should().Be(26852, "because the port comes from the file, not the default");
            options.Library.SourceFolders.Should().Contain("/share/Media",
                "because an empty SourceFolders list is what made the server fall back to serving its "
                + "own publish folder");

            // 512, deliberately not the code default. This asserted 256 while claiming the default was
            // 1024 - true when it was written, and the default is 256 now, so the assertion had quietly
            // stopped proving the value came from the file at all.
            options.FileCache.MaxTotalSizeInMegabytes.Should().Be(512,
                "because a cache budget has to come from the file, and asserting the code default would "
                + "pass just as well with the file unread");
        }

        /// <summary>
        /// The half that hid the other one. Ignoring every load failure meant a file that could not be
        /// read at startup produced no error at all - the server simply came up on code defaults.
        /// </summary>
        [Test]
        public void Add_WhenTheFileIsMissingAtStartup_Throws()
        {
            // Arrange - nothing written, so the file does not exist.
            var configuration = new ConfigurationManager();
            var reloadFailures = 0;

            // Act
            var act = () => DlnaConfigurationFile.Add(
                configuration,
                _configurationPath,
                _ => reloadFailures++,
                static _ => { });

            // Assert
            _ = act.Should().Throw<FileNotFoundException>(
                "because a configuration file that cannot be read at startup is not survivable - "
                + "swallowing it started the server on the wrong port against the wrong library");
            reloadFailures.Should().Be(0,
                "because an initial failure is not a reload failure and must not be reported as one");
        }

        [Test]
        public void Add_WhenTheFileIsUnparseableAtStartup_Throws()
        {
            // Arrange
            File.WriteAllText(_configurationPath, "{ this is not json");

            var configuration = new ConfigurationManager();

            // Act
            var act = () => DlnaConfigurationFile.Add(
                configuration,
                _configurationPath,
                static _ => { },
                static _ => { });

            // Assert
            _ = act.Should().Throw<InvalidDataException>(
                "because ConfigurationFileGuard has already replaced an unreadable file by this point, "
                + "so a parse failure here means something is wrong that defaults would only mask");
        }

        /// <summary>
        /// The defect that cost the index. A failed re-read used to leave the provider empty, because
        /// <c>context.Ignore</c> suppresses the rethrow and nothing else.
        /// </summary>
        /// <remarks>
        /// What made it expensive was not the wrong values but what they caused: with the section blank,
        /// <c>DlnaOptionsDefaults</c> falls <c>SourceFolders</c> back to the application folder,
        /// validation passes, and the next scan reconciles every indexed directory out of existence.
        /// </remarks>
        [Test]
        public void Add_WhenAReloadCannotParseTheFile_KeepsTheValuesFromTheLastGoodRead()
        {
            // Arrange
            File.WriteAllText(_configurationPath, """
                { "Dlna": { "Server": { "Port": 26852 }, "Library": { "SourceFolders": [ "/share/Media" ] } } }
                """);

            var configuration = new ConfigurationManager();
            var retained = 0;

            DlnaConfigurationFile.Add(
                configuration,
                _configurationPath,
                static _ => { },
                _ => retained++);

            // Act - the documented NAS workflow, editing config.json over SSH and getting it wrong.
            File.WriteAllText(_configurationPath, "{ this is not json");
            ((IConfigurationRoot)configuration).Reload();

            // Assert
            configuration["Dlna:Server:Port"].Should().Be("26852",
                "because a failed re-read must leave the running configuration alone - it used to blank "
                + "every Dlna key while the log said the opposite");
            configuration["Dlna:Library:SourceFolders:0"].Should().Be("/share/Media",
                "because losing the source folders is what let the watcher move onto the publish folder "
                + "and the next scan cascade-delete the whole index");
            retained.Should().Be(1,
                "because the operator has to be told the file was not applied, and told once per failure");
        }

        /// <summary>
        /// The silent variant, and the more dangerous one: a missing file on reload raises no exception
        /// at all, so the load-exception handler never runs and nothing is reported.
        /// </summary>
        /// <remarks>
        /// Reachable by an ordinary editor save rather than only by a deletion - vim's default
        /// <c>backupcopy=auto</c> writes a temporary file and renames it over the target, which the
        /// watcher sees as a delete followed by a create.
        /// </remarks>
        [Test]
        public void Add_WhenAReloadFindsTheFileMissing_KeepsTheValuesAndSaysSo()
        {
            // Arrange
            File.WriteAllText(_configurationPath, """
                { "Dlna": { "Server": { "Port": 26852 }, "Library": { "SourceFolders": [ "/share/Media" ] } } }
                """);

            var configuration = new ConfigurationManager();
            var reloadFailures = 0;
            var retained = 0;

            DlnaConfigurationFile.Add(
                configuration,
                _configurationPath,
                _ => reloadFailures++,
                _ => retained++);

            // Act
            File.Delete(_configurationPath);
            ((IConfigurationRoot)configuration).Reload();

            // Assert
            configuration["Dlna:Server:Port"].Should().Be("26852",
                "because a file that has momentarily gone is not an instruction to forget every setting");
            configuration["Dlna:Library:SourceFolders:0"].Should().Be("/share/Media",
                "because this is the variant an ordinary editor save reaches, so it must be as safe as "
                + "the unparseable one");
            // Deliberately NOT asserting that nothing was reported. IConfigurationRoot.Reload() drives
            // Load(reload: false), which treats a missing non-optional file as an error - and since the
            // provider owns its watch, so does the file watcher; the base class's watcher drove
            // Load(reload: true), which treated it as optional and reported nothing at all. The provider
            // decides from the file's own existence rather than from whether an exception arrived.
            _ = reloadFailures;

            retained.Should().Be(1,
                "because the values were kept, and the one thing the old behaviour never did on this "
                + "path was say anything at all");
        }

        /// <summary>
        /// The gap the tests above could not see: they drive <c>IConfigurationRoot.Reload()</c>, which
        /// calls the overridden <c>Load()</c>, while a hand edit is noticed by the file watcher - and the
        /// base class's watcher called its own private <c>Load(reload: true)</c>, past the override.
        /// </summary>
        /// <remarks>
        /// Measured before the fix: the edit below left <c>Dlna:Server:Port</c> null and never raised the
        /// values-retained callback. Nothing here calls <c>Reload()</c>; every wait ends on the watcher.
        /// </remarks>
        [Test]
        public async Task Add_WhenTheWatcherSeesAnUnparseableEdit_KeepsTheValuesFromTheLastGoodRead()
        {
            // Arrange
            var reloads = 0;
            var retained = new List<string>();
            IConfiguration configuration = AddWatched(static _ => { }, reason => { lock (retained) { retained.Add(reason); } });
            using var counting = configuration.GetReloadToken().RegisterChangeCallback(
                _ => Interlocked.Increment(ref reloads),
                state: null);

            // Act - the documented NAS workflow, editing config.json over SSH and getting it wrong.
            File.WriteAllText(_configurationPath, "{ this is not json");
            var noticed = await WaitForReloadAsync(configuration, () => Volatile.Read(ref reloads) > 0);

            // Assert
            noticed.Should().BeTrue(
                "because the file watcher has to notice the edit, or this test proves nothing about it");
            configuration["Dlna:Server:Port"].Should().Be("26852",
                "because a failed re-read must leave the running configuration alone - the watcher's own "
                + "load blanked every Dlna key, the 2026-09-08 Blocker the provider was written for");
            configuration["Dlna:Library:SourceFolders:0"].Should().Be("/share/Media",
                "because losing the source folders is what lets the next scan reconcile the index away");
            (await WaitForReloadAsync(configuration, () => { lock (retained) { return retained.Count > 0; } }))
                .Should().BeTrue(
                    "because the values-retained path is what tells the operator the edit was not applied, "
                    + "and the watcher's load never reached it");
            lock (retained)
            {
                // Not ContainSingle: one write can raise two change events, and each is a re-read the
                // provider answers in the same way.
                retained.Should().AllSatisfy(reason => reason.Should().Contain("parsed",
                    "because the operator is told why the file was not applied"));
            }
        }

        /// <summary>
        /// The silent variant through the watcher: a deleted file was "optional on reload" to the base
        /// class, so it blanked every key without raising anything.
        /// </summary>
        [Test]
        public async Task Add_WhenTheWatcherSeesTheFileDeleted_KeepsTheValuesAndSaysWhy()
        {
            // Arrange
            var reloads = 0;
            var retained = new List<string>();
            IConfiguration configuration = AddWatched(static _ => { }, reason => { lock (retained) { retained.Add(reason); } });
            using var counting = configuration.GetReloadToken().RegisterChangeCallback(
                _ => Interlocked.Increment(ref reloads),
                state: null);

            // Act
            File.Delete(_configurationPath);
            var noticed = await WaitForReloadAsync(configuration, () => Volatile.Read(ref reloads) > 0);

            // Assert
            noticed.Should().BeTrue(
                "because the file watcher has to notice the deletion, or this test proves nothing about it");
            configuration["Dlna:Server:Port"].Should().Be("26852",
                "because a file that has momentarily gone is not an instruction to forget every setting");
            configuration["Dlna:Library:SourceFolders:0"].Should().Be("/share/Media",
                "because this is the variant an ordinary editor save reaches, so it must be as safe as "
                + "the unparseable one");
            (await WaitForReloadAsync(configuration, () => { lock (retained) { return retained.Count > 0; } }))
                .Should().BeTrue(
                    "because the values were kept, and the watcher's load never said anything on this path");
            lock (retained)
            {
                retained.Should().AllSatisfy(reason => reason.Should().Contain("missing",
                    "because a deleted file is not a parse failure, and saying so sends the operator to "
                    + "the wrong fix"));
            }
        }

        /// <summary>
        /// The two watches together read every edit twice, and the base class's read blanks every key whenever
        /// it lands last - which a test waiting for the first reload does not see, so the source refuses it.
        /// </summary>
        [Test]
        public void Build_WithReloadOnChangeOn_Throws()
        {
            // Arrange
            File.WriteAllText(_configurationPath, LastGoodFile);
            var configuration = new ConfigurationManager();

            // Act
            var act = () => configuration.Add<LastGoodJsonConfigurationSource>(source =>
            {
                source.Path = _configurationPath;
                source.ReloadOnChange = true;
                source.ResolveFileProvider();
            });

            // Assert
            _ = act.Should().Throw<InvalidOperationException>(
                "because the base class's watch bypasses the last-good override, and with it on a broken edit "
                + "blanks every setting again");
        }

        /// <summary>
        /// The save the Settings page makes, and many editors too: a temporary file moved over the target.
        /// The provider's own watch has to notice it the way the base class's did.
        /// </summary>
        [Test]
        public async Task Add_WhenTheWatcherSeesAFileMovedIntoPlace_AppliesItAndSaysSo()
        {
            // Arrange
            using var logs = new RecordingLoggerProvider();
            IConfiguration configuration = AddWatched(static _ => { }, static _ => { });
            var provider = ((IConfigurationRoot)configuration).Providers.OfType<LastGoodJsonConfigurationProvider>().Single();
            provider.Logger = logs.CreateLogger(typeof(LastGoodJsonConfigurationProvider).FullName!);
            var temporary = _configurationPath + ".tmp";
            File.WriteAllText(temporary, """
                { "Dlna": { "Server": { "Port": 26860 }, "Library": { "SourceFolders": [ "/share/Other" ] } } }
                """);

            // Act
            File.Move(temporary, _configurationPath, overwrite: true);
            var applied = await WaitForReloadAsync(configuration, () => configuration["Dlna:Server:Port"] == "26860");

            // Assert
            applied.Should().BeTrue(
                "because a rename into place is how the Settings page saves, and the watch must still see it");
            configuration["Dlna:Library:SourceFolders:0"].Should().Be("/share/Other",
                "because the whole file is taken, not just its first value");
            (await WaitForReloadAsync(configuration, () => logs.Entries.Any(e => e.EventId.Id == 2)))
                .Should().BeTrue(
                    "because an applied edit is logged, so a later reader of the log can tell it was taken");
            logs.Entries.Should().Contain(e => e.EventId.Id == 1,
                "because the re-read itself is logged before its outcome");
        }

        /// <summary>
        /// A file that parses but does not validate is applied by the provider and refused by the options
        /// monitor. Through the watcher the refusal surfaces as an exception out of the load, which must
        /// neither escape the callback nor stop the next edit being read.
        /// </summary>
        [Test]
        public async Task Add_WhenTheWatcherSeesAnInvalidEdit_ServesTheLastGoodOptionsAndReadsTheNextEdit()
        {
            // Arrange
            using var logs = new RecordingLoggerProvider();
            var configuration = AddWatched(static _ => { }, static _ => { });
            var provider = ((IConfigurationRoot)configuration).Providers.OfType<LastGoodJsonConfigurationProvider>().Single();
            provider.Logger = logs.CreateLogger(typeof(LastGoodJsonConfigurationProvider).FullName!);

            var collection = new ServiceCollection();
            _ = collection
                .AddOptions<DlnaOptions>()
                .Bind(configuration.GetSection(DlnaOptions.SectionName))
                .Validate(static o => o.Server.Port != 1, "Port 1 is rejected.");
            using var services = collection.BuildServiceProvider();
            var options = new LastGoodDlnaOptionsMonitor(
                services.GetRequiredService<IOptionsMonitor<DlnaOptions>>(),
                NullLogger<LastGoodDlnaOptionsMonitor>.Instance);
            options.CurrentValue.Server.Port.Should().Be(26852,
                "because the starting value has to come from the file, or the assertions below prove nothing");

            // Act
            File.WriteAllText(_configurationPath, """
                { "Dlna": { "Server": { "Port": 1 } } }
                """);
            var rejected = await WaitForReloadAsync(configuration, () => logs.Entries.Any(e => e.EventId.Id == 3));

            // Assert
            rejected.Should().BeTrue(
                "because the watcher has to read the edit and record that its values were rejected");
            options.CurrentValue.Server.Port.Should().Be(26852,
                "because values that do not validate are not served - the last ones that did are");
            options.IsCurrentValid.Should().BeFalse(
                "because the server is running on settings the file no longer holds, and must say so");

            File.WriteAllText(_configurationPath, """
                { "Dlna": { "Server": { "Port": 26870 } } }
                """);
            // Waits on the served value rather than the key: the key changes before the reload token evicts the
            // options cache, so reading it first would race the eviction.
            (await WaitForReloadAsync(configuration, () => options.CurrentValue.Server.Port == 26870))
                .Should().BeTrue(
                    "because a rejected edit must not stop the watch - the next valid save has to be read and served");
            options.IsCurrentValid.Should().BeTrue(
                "because the served settings match the file again");
        }

        /// <summary>
        /// An operator who empties the file is asking for defaults, so this is not a lost read.
        /// </summary>
        [Test]
        public void Add_WhenAReloadFindsAnEmptyObject_TakesItRatherThanKeepingTheOldValues()
        {
            // Arrange
            File.WriteAllText(_configurationPath, """
                { "Dlna": { "Server": { "Port": 26852 } } }
                """);

            var configuration = new ConfigurationManager();
            var retained = 0;

            DlnaConfigurationFile.Add(
                configuration,
                _configurationPath,
                static _ => { },
                _ => retained++);

            // Act
            File.WriteAllText(_configurationPath, "{}");
            ((IConfigurationRoot)configuration).Reload();

            // Assert
            configuration["Dlna:Server:Port"].Should().BeNull(
                "because {} parses, so it is a deliberate edit rather than a failure - keeping the old "
                + "values here would make the file impossible to clear");
            retained.Should().Be(0,
                "because nothing was retained, and reporting otherwise would train the operator to "
                + "ignore the message");
        }
    }
}
