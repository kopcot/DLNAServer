using System.Globalization;

namespace DlnaServer.Core.Files
{
    /// <summary>
    /// Identifies a file's content cheaply, so a changed file can be detected without reading it.
    /// </summary>
    /// <remarks>
    /// Size plus last-write time. Not a hash: hashing 20,000 media files on every scan would cost far more
    /// than it is worth, and the pair catches every realistic edit. The reference had no equivalent, so a
    /// replaced file kept its original metadata and thumbnail indefinitely.
    /// </remarks>
    public static class ContentStamp
    {
        // A long's 20 characters with its sign, the colon, and the 19 digits of DateTime.MaxValue.Ticks.
        private const int MaxLength = 41;

        /// <summary>
        /// Builds the stamp stored against a file and compared on later scans.
        /// </summary>
        public static string From(long sizeInBytes, DateTime lastWriteUtc)
        {
            Span<char> buffer = stackalloc char[MaxLength];
            var written = Format(buffer, sizeInBytes, lastWriteUtc);

            return new string(buffer[..written]);
        }

        /// <summary>
        /// Whether <paramref name="stored"/> is the stamp <see cref="From"/> would build for these values.
        /// </summary>
        /// <remarks>
        /// Formats into the stack and compares, so the unchanged file - nearly every file on nearly every
        /// pass - allocates nothing. The format is <see cref="From"/>'s own, so the two cannot drift.
        /// </remarks>
        public static bool Matches(string? stored, long sizeInBytes, DateTime lastWriteUtc)
        {
            Span<char> buffer = stackalloc char[MaxLength];
            var written = Format(buffer, sizeInBytes, lastWriteUtc);

            return buffer[..written].SequenceEqual(stored);
        }

        private static int Format(Span<char> destination, long sizeInBytes, DateTime lastWriteUtc)
        {
            // MaxLength holds the longest value either part can produce, so this cannot run out of room.
            _ = destination.TryWrite(
                CultureInfo.InvariantCulture,
                $"{sizeInBytes}:{lastWriteUtc.Ticks}",
                out var written);

            return written;
        }
    }
}
