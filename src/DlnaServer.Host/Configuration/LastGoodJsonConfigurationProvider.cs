using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Primitives;

namespace DlnaServer.Host.Configuration
{
    /// <summary>
    /// Reads <c>config.json</c>, and answers a failed re-read with the values from the last good one.
    /// </summary>
    /// <remarks>
    /// See <see cref="LastGoodJsonConfigurationSource"/> for why this exists at all. The restore has to
    /// happen here rather than in the load-exception handler: by the time that handler runs, the base
    /// class has already replaced <c>Data</c>, so the previous values are only reachable to something
    /// holding a reference from before <c>base.Load()</c>.
    /// <para>
    /// The provider watches the file itself, and the source's <c>ReloadOnChange</c> stays off. The base
    /// class's watcher calls its private <c>Load(reload: true)</c>, which this override never sees, so
    /// with it on, a hand edit that broke the file still blanked every key - measured on 2026-11-29,
    /// while every test passed because each one called <c>IConfigurationRoot.Reload()</c>.
    /// </para>
    /// </remarks>
    internal sealed partial class LastGoodJsonConfigurationProvider : JsonConfigurationProvider
    {
        private readonly object _loadGate = new();
        private readonly IDisposable? _changeWatch;

        public LastGoodJsonConfigurationProvider(LastGoodJsonConfigurationSource source)
            : base(source)
        {
            // The token the base class watches when ReloadOnChange is on, so a write in place, a delete
            // and a rename over the file are all noticed exactly as before.
            if (source.FileProvider is { } fileProvider)
            {
                _changeWatch = ChangeToken.OnChange(() => fileProvider.Watch(source.Path!), OnFileChanged);
            }
        }

        /// <summary>
        /// Where a re-read caused by a change to the file is reported.
        /// </summary>
        /// <remarks>
        /// Settable because the provider is built while the configuration is being assembled, before any
        /// logging exists; <c>Program</c> sets it once the host is built. A change in between is still
        /// applied, only not logged here.
        /// </remarks>
        public ILogger Logger { get; set; } = NullLogger.Instance;

        private new LastGoodJsonConfigurationSource Source => (LastGoodJsonConfigurationSource)base.Source;

        public override void Load()
        {
            // Serialised because the file watcher and a Settings save can both re-read at once, and they
            // share LoadFailed on the source: one clearing it while the other has just set it decides the
            // wrong way. No OnReload listener takes the save lock, so holding this under it cannot invert.
            lock (_loadGate)
            {
                // Captured before the base class runs. base.Load() is Load(reload: false), which on a parse
                // failure or a missing file leaves Data as it was - that, and not the restore below, is what
                // keeps the values now. A parsed file is assigned as a NEW dictionary rather than written into
                // this one, so the reference still holds what was last read successfully; the restore stays as
                // defence in depth should the base class ever replace Data on a failure.
                var previous = Data;

                Source.LoadFailed = false;

                base.Load();

                var reason = FindLostDataReason();

                if (reason is null || previous.Count == 0)
                {
                    return;
                }

                Data = previous;

                Source.OnValuesRetained?.Invoke(reason);

                // Raised a second time, on purpose. Were the base class to raise it while Data was empty,
                // every consumer would just have rebound onto code defaults and would hold that until the
                // file changed again. With Data untouched, as it is today, this only makes the options
                // cache re-read the same values. Nothing in this application subscribes to
                // IOptionsMonitor.OnChange, so the only observer is the options cache.
                OnReload();
            }
        }

        protected override void Dispose(bool disposing)
        {
            _changeWatch?.Dispose();

            base.Dispose(disposing);
        }

        /// <summary>
        /// Re-reads the file through <see cref="Load"/> after it changed, as the base class's own watcher
        /// would, but without going around the override.
        /// </summary>
        /// <remarks>
        /// Nothing may escape: this runs on a file-watcher callback, where an exception is either lost or,
        /// with the polling watcher, thrown on a timer thread. Either way the change token is registered
        /// again, so the next edit is still read.
        /// </remarks>
        private void OnFileChanged()
        {
            var before = Data;

            try
            {
                // The base class's debounce: an editor's save is several events, and the first one can arrive
                // while the file is still being written.
                Thread.Sleep(Source.ReloadDelay);

                LogReadingAfterChange(Logger, Source.Path);

                Load();
            }
            catch (AggregateException exception)
            {
                // Thrown by a change listener, not by the file: OptionsMonitor rebinds inside OnReload, so
                // values that fail validation or binding come back out of Load. When the file was applied,
                // LastGoodDlnaOptionsMonitor serves the last options that validated and logs the failures on
                // the next read. When it was not - it did not parse while the served options were already
                // invalid - the load-exception handler has already reported why, so nothing is added.
                if (!ReferenceEquals(Data, before))
                {
                    LogRejectedAfterChange(Logger, Source.Path, exception);
                }

                return;
            }
            catch (Exception exception)
            {
                // Opening the file is outside the base class's error handling, so a sharing violation or a
                // permission change lands here. Data was not touched, so the last good values stand.
                LogReadFailedAfterChange(Logger, Source.Path, exception);

                return;
            }

            // A retained read puts the previous dictionary back and has already said why, through
            // OnValuesRetained; only a new one means the edit was taken.
            if (!ReferenceEquals(Data, before))
            {
                LogAppliedAfterChange(Logger, Source.Path);
            }
        }

        /// <summary>
        /// Why this load produced nothing usable, or null when it read the file normally.
        /// </summary>
        /// <remarks>
        /// A file that genuinely contains <c>{}</c> is NOT a lost load - it parses, and an operator who
        /// empties the file is asking for defaults. That is the whole reason this asks two specific
        /// questions instead of testing whether <c>Data</c> came back empty.
        /// </remarks>
        private string? FindLostDataReason()
        {
            // Asked first, because a missing file sets LoadFailed too: base.Load() is Load(reload: false),
            // which reports a missing non-optional file as a load exception. The base class's own watcher
            // called Load(reload: true), which treats it as optional and raises nothing at all - the
            // silent variant, and the more dangerous one. An ordinary editor save reaches it, not just a
            // deletion: vim's default backupcopy=auto writes a temporary file and renames it over the
            // target, which the watcher sees as a delete followed by a create.
            var file = Source.FileProvider?.GetFileInfo(Source.Path!);

            if (file is null || !file.Exists)
            {
                return "it was missing when the change was noticed, which an ordinary editor save can cause";
            }

            return Source.LoadFailed
                ? "it could not be parsed"
                : null;
        }
    }
}
