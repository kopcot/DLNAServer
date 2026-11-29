using DlnaServer.Core.Configuration;
using DlnaServer.Core.Dlna;
using DlnaServer.Host.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// Covers the write half of <c>config.json</c>, which had no tests at all.
    /// </summary>
    /// <remarks>
    /// It owns the write-temporary-then-move dance that the configuration provider's own file watcher is
    /// racing against, so a defect here is read straight back by the reload it triggers - the same seam
    /// the last-good provider exists to survive.
    /// </remarks>
    [TestFixture]
    internal sealed class SettingsWriterTest
    {
        private const string RejectedModelName = "Rejected by validation";

        private string _root = null!;
        private string _configurationPath = null!;
        private RecordingLoggerProvider _logs = null!;
        private ConfigurationManager? _configuration;
        private ServiceProvider? _services;
        private LastGoodDlnaOptionsMonitor _options = null!;

        [SetUp]
        public void SetUp()
        {
            _root = Directory.CreateTempSubdirectory("dlna-settings-").FullName;
            _configurationPath = Path.Combine(_root, "config.json");
            _logs = new RecordingLoggerProvider();
        }

        [TearDown]
        public void TearDown()
        {
            // Before the folder goes: the configuration holds a file watcher on it.
            _services?.Dispose();
            _configuration?.Dispose();
            _logs.Dispose();
            Directory.Delete(_root, recursive: true);
        }

        private SettingsWriter CreateWriter()
        {
            var configuration = new ConfigurationBuilder().AddInMemoryCollection().Build();

            return CreateWriter(configuration: configuration, configurationFile: configuration.Providers.Single());
        }

        /// <summary>
        /// A writer over <paramref name="configuration"/>, with the options pipeline the server reads through.
        /// </summary>
        /// <param name="configuration">What the options are bound to.</param>
        /// <param name="configurationFile">The provider the writer reloads - the server passes the config.json one.</param>
        private SettingsWriter CreateWriter(IConfigurationRoot configuration, IConfigurationProvider configurationFile)
        {
            var collection = new ServiceCollection();
            _ = collection.AddLogging(b => b.AddProvider(_logs));
            _ = collection
                .AddOptions<DlnaOptions>()
                .Bind(configuration.GetSection(DlnaOptions.SectionName))
                .Validate(static o => o.Server.ModelName != RejectedModelName, "The model name is rejected.");

            _services = collection.BuildServiceProvider();
            _options = new LastGoodDlnaOptionsMonitor(
                _services.GetRequiredService<IOptionsMonitor<DlnaOptions>>(),
                NullLogger<LastGoodDlnaOptionsMonitor>.Instance);

            return new SettingsWriter(
                _configurationPath,
                configurationFile,
                _options,
                TimeProvider.System,
                _services.GetRequiredService<ILogger<SettingsWriter>>());
        }

        /// <summary>
        /// <c>config.json</c> registered the way the server registers it, watcher included.
        /// </summary>
        private ConfigurationManager LoadConfigurationFile()
        {
            File.WriteAllText(_configurationPath, """
                { "Dlna": { "Server": { "Port": 26852 } } }
                """);

            _configuration = new ConfigurationManager();
            DlnaConfigurationFile.Add(_configuration, _configurationPath, static _ => { }, static _ => { });

            return _configuration;
        }

        /// <summary>
        /// A writer over <c>config.json</c> wired as the server wires it, reloading the file's own provider.
        /// </summary>
        private SettingsWriter CreateFileWriter()
        {
            var configuration = LoadConfigurationFile();

            return CreateWriter(
                configuration: configuration,
                configurationFile: ((IConfigurationRoot)configuration).Providers.OfType<LastGoodJsonConfigurationProvider>().Single());
        }

        private static DlnaOptions WithModelName(string modelName)
        {
            var options = new DlnaOptions();
            options.Server.Port = 26852;
            options.Server.ModelName = modelName;

            return options;
        }

        private IEnumerable<RecordingLoggerProvider.Entry> SettingsWriterLog(int eventId)
        {
            return _logs.Entries.Where(e => e.Category == typeof(SettingsWriter).FullName && e.EventId.Id == eventId);
        }

        /// <summary>
        /// The release-blocking defect: a save returned as soon as the file was moved into place, and the options
        /// changed only when the provider's file watcher fired, on a timer after the event.
        /// </summary>
        /// <remarks>
        /// The Settings page said "reloaded straight away" while a page opened next read the previous values - the
        /// UI test caught it as "1.0.0.0" where "UiTest model" was saved. Without the reload this failed 50 times in
        /// 50. The options are read once first, so the value under test has to replace one already cached.
        /// </remarks>
        [Test]
        public async Task SaveAsync_ServesTheSavedValuesAsSoonAsItReturns()
        {
            // Arrange
            var writer = CreateFileWriter();
            _options.CurrentValue.Server.ModelName.Should().Be("1.0.0.0",
                "because the starting value has to be the default, or the assertion below proves nothing");

            // Act
            var isApplied = await writer.SaveAsync(WithModelName("Saved model"), cancellationToken: CancellationToken.None);
            var served = _options.CurrentValue.Server.ModelName;

            // Assert
            served.Should().Be("Saved model",
                "because a page opened right after a save must show what was saved, not the value before it");
            isApplied.Should().BeTrue(
                "because the reload succeeded, so the Settings page may say the settings were applied");
            SettingsWriterLog(eventId: 4).Should().ContainSingle(
                "because a confirmed reload is logged, once per save");
        }

        /// <summary>
        /// Two admin circuits saving at once: whichever wins, the server serves what the file holds.
        /// </summary>
        [Test]
        public async Task SaveAsync_WhenTwoSavesOverlap_ServesWhatTheFileHolds()
        {
            // Arrange
            var writer = CreateFileWriter();
            _ = _options.CurrentValue;

            // Act
            var results = await Task.WhenAll(
                writer.SaveAsync(WithModelName("First"), cancellationToken: CancellationToken.None),
                writer.SaveAsync(WithModelName("Second"), cancellationToken: CancellationToken.None));
            var served = _options.CurrentValue.Server.ModelName;

            // Assert
            var written = new ConfigurationBuilder().AddJsonFile(_configurationPath).Build();

            served.Should().Be(written["Dlna:Server:ModelName"],
                "because each save reloads under the same lock it writes under, so the last reload reads the last file");
            results.Should().AllSatisfy(r => r.Should().BeTrue("because both reloads succeeded"),
                "because neither save may be reported as not applied");
        }

        /// <summary>
        /// A reload that throws - a locked file fails in <c>OpenRead</c>, outside the provider's own handler - must
        /// not turn a saved file into a reported failure, and must be reported as not applied, which it is.
        /// </summary>
        [Test]
        public async Task SaveAsync_WhenTheReloadThrows_StillSavesAndReportsItNotApplied()
        {
            // Arrange
            var writer = CreateWriter(configuration: LoadConfigurationFile(), configurationFile: new ThrowingProvider());
            _ = _options.CurrentValue;

            // Act
            var isApplied = await writer.SaveAsync(WithModelName("Saved model"), cancellationToken: CancellationToken.None);
            var served = _options.CurrentValue.Server.ModelName;

            // Assert
            var written = new ConfigurationBuilder().AddJsonFile(_configurationPath).Build();

            written["Dlna:Server:ModelName"].Should().Be("Saved model",
                "because the file was written before the reload, and a failed reload must not undo or hide that");
            served.Should().Be("1.0.0.0",
                "because nothing was reloaded, so the server really is still on the previous settings");
            isApplied.Should().BeFalse(
                "because the Settings page must not claim the settings were applied when the reload failed");
            SettingsWriterLog(eventId: 5).Should().ContainSingle(
                    e => e.Level == LogLevel.Error && e.Exception is IOException,
                    "because the failure is logged with its cause, for whoever reads the log afterwards");
            SettingsWriterLog(eventId: 4).Should().BeEmpty(
                "because nothing was confirmed");
        }

        /// <summary>
        /// Saved settings that fail validation leave the server on the last good ones, and the save says so.
        /// </summary>
        [Test]
        public async Task SaveAsync_WhenTheSavedSettingsDoNotValidate_ReportsThemNotApplied()
        {
            // Arrange
            var writer = CreateFileWriter();
            _ = _options.CurrentValue;

            // Act
            var isApplied = await writer.SaveAsync(WithModelName(RejectedModelName), cancellationToken: CancellationToken.None);
            var served = _options.CurrentValue.Server.ModelName;

            // Assert
            isApplied.Should().BeFalse(
                "because the server still runs on the last settings that validated, not on the ones saved");
            served.Should().Be("1.0.0.0",
                "because a rejected value must not reach the readers - the last good monitor keeps the previous one");
            SettingsWriterLog(eventId: 6).Should().ContainSingle(
                "because the log has to tie the validation failure to the save that caused it");
        }

        [Test]
        public async Task SaveAsync_KeepsSectionsItDoesNotOwn()
        {
            // Arrange
            await File.WriteAllTextAsync(_configurationPath, """
                {
                  "Serilog": { "MinimumLevel": "Warning" },
                  "Dlna": { "Server": { "Port": 1 } }
                }
                """);

            var writer = CreateWriter();
            var options = new DlnaOptions();
            options.Server.Port = 26852;

            // Act
            await writer.SaveAsync(options, cancellationToken: CancellationToken.None);

            // Assert
            var written = new ConfigurationBuilder().AddJsonFile(_configurationPath).Build();

            written["Serilog:MinimumLevel"].Should().Be("Warning",
                "because a deployment keeps its own settings in this file and an edit made through the "
                + "admin UI must not discard them");
            written["Dlna:Server:Port"].Should().Be("26852",
                "because the section the writer does own has to be replaced by what was saved");
        }

        /// <summary>
        /// The regression behind the parse-options fix: the writer read with stricter JSON rules than
        /// the configuration system it writes for.
        /// </summary>
        /// <remarks>
        /// A comment made <c>JsonNode.Parse</c> throw, which was caught and answered with an empty
        /// object - so saving one setting through the admin UI silently deleted every other section of
        /// a file the server itself reads quite happily.
        /// </remarks>
        [Test]
        public async Task SaveAsync_WhenTheFileCarriesCommentsAndTrailingCommas_KeepsTheOtherSections()
        {
            // Arrange
            await File.WriteAllTextAsync(_configurationPath, """
                {
                  // the operator's own note, written over SSH
                  "Serilog": { "MinimumLevel": "Warning" },
                  "Dlna": { "Server": { "Port": 1 } },
                }
                """);

            var writer = CreateWriter();
            var options = new DlnaOptions();
            options.Server.Port = 26852;

            // Act
            await writer.SaveAsync(options, cancellationToken: CancellationToken.None);

            // Assert
            var written = new ConfigurationBuilder().AddJsonFile(_configurationPath).Build();

            written["Serilog:MinimumLevel"].Should().Be("Warning",
                "because the configuration system accepts comments and a trailing comma, so anything "
                + "that rewrites the file has to accept them too rather than start from an empty object");
            written["Dlna:Server:Port"].Should().Be("26852",
                "because the save still has to happen");
        }

        /// <summary>
        /// The whole round trip a Settings save makes: written by the page, read back by the binder, put in
        /// shape by the defaults - with a type removed staying removed and none of the shipped ones returning.
        /// </summary>
        [Test]
        public async Task SaveAsync_SubtitleTypes_ReadBackAsSavedWithTheirKindsByName()
        {
            // Arrange
            var writer = CreateWriter();
            var options = new DlnaOptions();
            options.Library.SubtitleFileExtensions = new Dictionary<string, DlnaMedia>(StringComparer.OrdinalIgnoreCase)
            {
                [".txt"] = DlnaMedia.Video,
                [".lrc"] = DlnaMedia.Audio,
            };

            // Act
            await writer.SaveAsync(options, cancellationToken: CancellationToken.None);

            // Assert
            var written = new ConfigurationBuilder().AddJsonFile(_configurationPath).Build();
            var reread = new DlnaOptions();
            written.GetSection(DlnaOptions.SectionName).Bind(reread);
            DlnaOptionsDefaults.Apply(reread);

            written["Dlna:Library:SubtitleFileExtensions:.lrc"].Should().Be("Audio",
                "because the file is edited by hand, so a kind is written as its name rather than a number");
            reread.Library.SubtitleFileExtensions.Should().BeEquivalentTo(
                new Dictionary<string, DlnaMedia> { [".txt"] = DlnaMedia.Video, [".lrc"] = DlnaMedia.Audio },
                "because what the Settings page saved is exactly what the server reads back, .srt and the rest not returning");
        }

        [Test]
        public async Task SaveAsync_WhenTheFileDoesNotExist_WritesOne()
        {
            // Arrange
            var writer = CreateWriter();
            var options = new DlnaOptions();
            options.Server.Port = 26852;

            // Act
            await writer.SaveAsync(options, cancellationToken: CancellationToken.None);

            // Assert
            File.Exists(_configurationPath).Should().BeTrue(
                "because a first save on a deployment that has no file yet must produce one");

            var written = new ConfigurationBuilder().AddJsonFile(_configurationPath).Build();

            written["Dlna:Server:Port"].Should().Be("26852",
                "because the file it produced has to be one the configuration system can read back");
        }

        /// <summary>
        /// The temporary file must never be left behind, because the provider watches this directory.
        /// </summary>
        [Test]
        public async Task SaveAsync_LeavesNoTemporaryFileBehind()
        {
            // Arrange
            var writer = CreateWriter();

            // Act
            await writer.SaveAsync(new DlnaOptions(), cancellationToken: CancellationToken.None);

            // Assert
            File.Exists(_configurationPath + ".saving").Should().BeFalse(
                "because the write is published by moving the temporary over the real path, and a "
                + "leftover would be a half-written file sitting next to the one being watched");
        }

        /// <summary>
        /// Concurrent saves are serialised, so the shared temporary path cannot be published half-built.
        /// </summary>
        /// <remarks>
        /// Both circuits of the admin UI reach one singleton, and the read-mutate-write had no lock -
        /// two saves could interleave onto the same <c>.saving</c> file and move a partial one into
        /// place, which the configuration provider is watching for and would read.
        /// </remarks>
        [Test]
        public async Task SaveAsync_WhenTwoSavesOverlap_StillLeavesAReadableFile()
        {
            // Arrange
            var writer = CreateWriter();

            var first = new DlnaOptions();
            first.Server.Port = 26852;

            var second = new DlnaOptions();
            second.Server.Port = 26862;

            // Act
            await Task.WhenAll(
                writer.SaveAsync(first, cancellationToken: CancellationToken.None),
                writer.SaveAsync(second, cancellationToken: CancellationToken.None));

            // Assert
            var written = new ConfigurationBuilder().AddJsonFile(_configurationPath).Build();

            written["Dlna:Server:Port"].Should().BeOneOf(["26852", "26862"],
                "because either save may win, but the file must be one of them in full rather than a "
                + "blend of the two");
        }

        /// <summary>
        /// A provider whose load throws, as the config.json one does when the file is locked.
        /// </summary>
        private sealed class ThrowingProvider : ConfigurationProvider
        {
            public override void Load()
            {
                throw new IOException("The file is locked by another process.");
            }
        }
    }
}
