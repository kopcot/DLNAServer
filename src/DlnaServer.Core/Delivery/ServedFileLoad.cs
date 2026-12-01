namespace DlnaServer.Core.Delivery
{
    /// <summary>
    /// What <see cref="IServedFileCache.LoadAsync"/> found: the bytes, or why there are none.
    /// </summary>
    /// <remarks>
    /// <see cref="IsMissing"/> is set only when the cache itself looked and found no file, so a caller can
    /// answer "not found" without asking the filesystem a second time. Every other empty answer - caching
    /// off, too large, zero-length, unreadable - says nothing about whether the file exists, and the caller
    /// checks for itself as before.
    /// </remarks>
    /// <param name="Content">The payload, or empty when it was not cached.</param>
    /// <param name="IsMissing">True when the cache found no file at the path.</param>
    public readonly record struct ServedFileLoad(ReadOnlyMemory<byte> Content, bool IsMissing)
    {
        /// <summary>
        /// Nothing cached, and nothing known about the file.
        /// </summary>
        public static ServedFileLoad NotCached => default;

        /// <summary>
        /// Nothing cached, because there is no file at the path.
        /// </summary>
        public static ServedFileLoad Missing => new(ReadOnlyMemory<byte>.Empty, IsMissing: true);

        /// <summary>
        /// The payload; usually also held in the cache.
        /// </summary>
        public static ServedFileLoad Loaded(ReadOnlyMemory<byte> content)
        {
            return new ServedFileLoad(content, IsMissing: false);
        }
    }
}
