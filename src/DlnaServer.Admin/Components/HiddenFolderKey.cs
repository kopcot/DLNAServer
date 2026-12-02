namespace DlnaServer.Admin.Components
{
    /// <summary>
    /// The hidden-folder list as one comparable string, joined again only when the list it was built from
    /// is replaced.
    /// </summary>
    /// <remarks>
    /// <see cref="Core.Diagnostics.ITemporaryFolderVisibility.HiddenFromListings"/> hands out the same list
    /// instance until the settings or the show-hidden window change it, so a page that asks on every tick
    /// compares one reference instead of joining the list each time. The count is the same cheap guard
    /// against a list grown in place that <c>TemporaryFolderVisibility</c> keeps. One per page: it is not
    /// thread-safe, and a circuit runs its page's work one piece at a time.
    /// </remarks>
    internal sealed class HiddenFolderKey
    {
        private IReadOnlyList<string>? _source;
        private int _count;
        private string _text = string.Empty;

        internal string For(IReadOnlyList<string> hiddenFolders)
        {
            ArgumentNullException.ThrowIfNull(hiddenFolders);

            if (!ReferenceEquals(hiddenFolders, _source) || hiddenFolders.Count != _count)
            {
                _text = string.Join('\n', hiddenFolders);
                _source = hiddenFolders;
                _count = hiddenFolders.Count;
            }

            return _text;
        }
    }
}
