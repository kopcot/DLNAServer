using System.Text.Json;
using System.Text.Json.Nodes;
using DlnaServer.Core.Configuration;
using DlnaServer.Core.Files;

namespace DlnaServer.Host.Configuration
{
    /// <inheritdoc cref="ISettingsWriter"/>
    internal sealed partial class SettingsWriter : ISettingsWriter, IDisposable
    {
        /// <summary>
        /// Appended to the configuration path for the temporary file a save is written to before it is moved into place.
        /// </summary>
        internal const string TemporaryFileSuffix = ".saving";

        /// <remarks>
        /// Read-mutate-write over a single file, from a singleton two admin circuits can reach at once.
        /// Without this, concurrent saves raced on the same <c>.saving</c> temporary and the later
        /// <see cref="File.Move(string, string, bool)"/> could publish a half-written file - which the
        /// configuration provider is watching for and would read.
        /// </remarks>
        private readonly SemaphoreSlim _saveGate = new(1, 1);

        private readonly string _configurationPath;
        private readonly IConfigurationProvider _configurationFile;
        private readonly LastGoodDlnaOptionsMonitor _options;
        private readonly TimeProvider _timeProvider;
        private readonly ILogger<SettingsWriter> _logger;

        public SettingsWriter(
            string configurationPath,
            IConfigurationProvider configurationFile,
            LastGoodDlnaOptionsMonitor options,
            TimeProvider timeProvider,
            ILogger<SettingsWriter> logger)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(configurationPath);
            ArgumentNullException.ThrowIfNull(configurationFile);
            ArgumentNullException.ThrowIfNull(options);

            _configurationPath = configurationPath;
            _configurationFile = configurationFile;
            _options = options;
            _timeProvider = timeProvider;
            _logger = logger;
        }

        public async Task<bool> SaveAsync(DlnaOptions options, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(options);

            await _saveGate.WaitAsync(cancellationToken);

            try
            {
                // Rewrites only the Dlna section, so anything else a deployment keeps in this file survives an
                // edit made through the admin UI.
                var root = await ReadRootAsync(cancellationToken);

                root[DlnaOptions.SectionName] = JsonSerializer.SerializeToNode(options, DlnaConfigurationJson.WriteOptions);

                Backup();

                var json = root.ToJsonString(DlnaConfigurationJson.WriteOptions);

                // Written to a temporary file and moved into place: the configuration provider watches this
                // path, and a partial write would be read as a corrupt file by the very reload it triggers.
                var temporaryPath = _configurationPath + TemporaryFileSuffix;

                await File.WriteAllTextAsync(temporaryPath, json, cancellationToken);
                File.Move(temporaryPath, _configurationPath, overwrite: true);

                LogSaved(_configurationPath);

                return ApplySavedFile();
            }
            finally
            {
                _ = _saveGate.Release();
            }
        }

        public void Dispose()
        {
            _saveGate.Dispose();
        }

        private async Task<JsonObject> ReadRootAsync(CancellationToken cancellationToken)
        {
            if (!File.Exists(_configurationPath))
            {
                return new JsonObject();
            }

            try
            {
                var existing = await File.ReadAllTextAsync(_configurationPath, cancellationToken);

                // Same leniency the configuration system reads it with, so a hand-edited file carrying a
                // comment is preserved rather than silently discarded and rewritten from scratch.
                return JsonNode.Parse(existing, nodeOptions: null, DlnaConfigurationJson.ReadOptions) as JsonObject
                    ?? new JsonObject();
            }
            catch (Exception exception) when (exception is JsonException or IOException)
            {
                // A file that cannot be read is replaced rather than blocking the save. The guard that
                // runs at startup would have moved a corrupt file aside anyway.
                LogUnreadable(_configurationPath, exception.Message);

                return new JsonObject();
            }
        }

        private void Backup()
        {
            try
            {
                if (!File.Exists(_configurationPath))
                {
                    return;
                }

                // BackupFilePath.CreateSaved, not this class's own naming: both kinds of backup now go
                // into one 'backup' folder beside the original, and having two places that decide where
                // is how they end up disagreeing. It keeps the .saved- suffix, which is the distinction
                // that matters - .corrupt- means a file that could not be used, and calling a settings
                // file an operator deliberately replaced 'corrupt' would be a lie to whoever finds it.
                var backupPath = BackupFilePath.CreateSaved(
                    _configurationPath,
                    _timeProvider.GetUtcNow().UtcDateTime);

                File.Copy(_configurationPath, backupPath, overwrite: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A failed backup must not stop the save: the operator asked for a change, and refusing
                // it because the previous file could not be copied would be the more surprising outcome.
                LogBackupFailed(exception.Message);
            }
        }

        /// <summary>
        /// Reloads the configuration from the file just written, and reports whether the options now served
        /// are the ones it holds.
        /// </summary>
        /// <remarks>
        /// The provider's own file watcher reloads too, but on a timer after the event - so a page opened right
        /// after a save read the previous settings, which is what the Settings page's UI test caught. This calls
        /// the <c>config.json</c> provider's public <see cref="IConfigurationProvider.Load"/> - the overridden one
        /// that keeps the last good values on a failed read - and only that provider: its reload token raises the
        /// root's, which evicts the options cache, while <c>appsettings.json</c> and the environment are left alone,
        /// so a fault in either cannot report this save as not applied. The watcher then sees the file holding the
        /// bytes this load read and does not read it again, so a save is read and validated once. Were it to
        /// read again, every <c>OnChange</c> consumer compares values or assigns, so a second notification is harmless.
        /// <para>
        /// A failure here does not fail the save: the file is written and the backup taken, the watcher and the
        /// next start read it again, and reporting "not saved" for a file that was saved would be the lie.
        /// </para>
        /// </remarks>
        private bool ApplySavedFile()
        {
            Exception? failure = null;

            try
            {
                _configurationFile.Load();
            }
            catch (Exception exception)
            {
                // Anything a provider or an OnChange listener throws ends up here - OptionsMonitor rebinds inside
                // the change callback, so a validation failure does too. No narrower filter is complete.
                failure = exception;
            }

            // Read first: IsCurrentValid reports the outcome of the most recent read.
            _ = _options.CurrentValue;

            if (!_options.IsCurrentValid)
            {
                LogReloadServesLastGood(failure);

                return false;
            }

            if (failure is not null)
            {
                LogReloadFailed(failure);

                return false;
            }

            LogReloadConfirmed();

            return true;
        }
    }
}
