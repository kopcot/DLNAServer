using DlnaServer.Core.Configuration;
using DlnaServer.Core.Diagnostics;
using Microsoft.Extensions.Options;

namespace DlnaServer.Host.Diagnostics
{
    /// <inheritdoc cref="ITemporaryFolderVisibility"/>
    internal sealed partial class TemporaryFolderVisibility : ITemporaryFolderVisibility
    {
        private static readonly string[] _nothing = [];

        private readonly IOptionsMonitor<DlnaOptions> _options;
        private readonly TimeProvider _timeProvider;
        private readonly ILogger<TemporaryFolderVisibility> _logger;

        /// <summary>
        /// The window, as a single reference so a reader never sees an expiry that has already been
        /// replaced.
        /// </summary>
        private volatile OpenWindow? _window;

        // The lists composed from the last options read, as one reference so a reader never pairs one
        // value's excluded folders with another's temporary ones.
        private volatile HiddenLists? _lists;

        public TemporaryFolderVisibility(
            IOptionsMonitor<DlnaOptions> options,
            TimeProvider timeProvider,
            ILogger<TemporaryFolderVisibility> logger)
        {
            _options = options;
            _timeProvider = timeProvider;
            _logger = logger;
        }

        public bool IsVisible => Current() is not null;

        public DateTimeOffset? VisibleUntilUtc => Current()?.UntilUtc;

        public IReadOnlyList<string> HiddenFromListings
        {
            get
            {
                var lists = Lists();

                // With no temporarily hidden folders Combined is Excluded itself, the list the options
                // object already holds - so an ordinary library allocates nothing here, ever.
                return IsVisible
                    ? lists.Excluded
                    : lists.Combined;
            }
        }

        public IReadOnlyList<string> HiddenFromDelivery =>
            IsVisible
                ? _nothing
                : Lists().Temporary;

        public void ShowFor(TimeSpan duration)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(duration.Ticks);

            _window = new OpenWindow(_timeProvider.GetUtcNow().Add(duration));
        }

        public void Hide()
        {
            _window = null;
        }

        /// <summary>
        /// The window if it is still open, clearing it once it has lapsed.
        /// </summary>
        private OpenWindow? Current()
        {
            var window = _window;

            if (window is null)
            {
                return null;
            }

            if (_timeProvider.GetUtcNow() < window.UntilUtc)
            {
                return window;
            }

            // Lapsed. Cleared here rather than by a timer, so nothing has to be scheduled or disposed -
            // the folders simply stop being visible the next time anything asks.
            _window = null;

            return null;
        }

        /// <summary>
        /// The lists for the options <c>CurrentValue</c> returns now, rebuilt only when it returns
        /// different ones.
        /// </summary>
        /// <remarks>
        /// Keyed on the two configured list instances rather than on the options object: the configured
        /// lists are treated as immutable once published, and a reload replaces them, which the references
        /// catch. The counts are a cheap guard against a list grown in place after publication, which
        /// nothing in the server does and only the test pinning the guard does; an element edited in place
        /// without changing the count is not seen.
        /// Following <c>CurrentValue</c> rather than <c>OnChange</c> is what keeps this on the options that
        /// validated; see the interface.
        /// </remarks>
        private HiddenLists Lists()
        {
            var library = _options.CurrentValue.Library;
            var excluded = library.ExcludeFolders;
            var temporary = library.TemporarilyHiddenFolders;
            var lists = _lists;

            if (lists is not null && lists.IsFor(excluded, temporary))
            {
                return lists;
            }

            lists = new HiddenLists(excluded, temporary);
            _lists = lists;

            LogHiddenListsComposed(lists.Excluded.Count, lists.Temporary.Count);

            return lists;
        }

        private sealed record OpenWindow(DateTimeOffset UntilUtc);

        private sealed class HiddenLists
        {
            private readonly IList<string> _excludedSource;
            private readonly int _excludedCount;
            private readonly IList<string> _temporarySource;
            private readonly int _temporaryCount;

            public HiddenLists(IList<string> excluded, IList<string> temporary)
            {
                _excludedSource = excluded;
                _excludedCount = excluded.Count;
                _temporarySource = temporary;
                _temporaryCount = temporary.Count;

                // The bound lists are List<string> at runtime, so these are the instances themselves; the
                // copy is only for an IList<string> that is not also an IReadOnlyList<string>.
                Excluded = excluded as IReadOnlyList<string> ?? [.. excluded];
                Temporary = temporary as IReadOnlyList<string> ?? [.. temporary];
                Combined = Temporary.Count == 0
                    ? Excluded
                    : [.. Excluded, .. Temporary];
            }

            public IReadOnlyList<string> Excluded { get; }

            public IReadOnlyList<string> Temporary { get; }

            public IReadOnlyList<string> Combined { get; }

            public bool IsFor(IList<string> excluded, IList<string> temporary)
            {
                return ReferenceEquals(excluded, _excludedSource)
                    && excluded.Count == _excludedCount
                    && ReferenceEquals(temporary, _temporarySource)
                    && temporary.Count == _temporaryCount;
            }
        }
    }
}
