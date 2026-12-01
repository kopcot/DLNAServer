using System.Globalization;
using System.Text;

namespace DlnaServer.Host.Upnp.Discovery
{
    /// <summary>
    /// The two headers an <c>M-SEARCH ssdp:discover</c> carries that decide its reply.
    /// </summary>
    /// <param name="SearchTarget"><c>ST</c>, trimmed; <see langword="null"/> when the search names none.</param>
    /// <param name="MaxWaitSeconds"><c>MX</c> as sent; <see langword="null"/> when absent or not a number.</param>
    internal readonly record struct SsdpSearchRequest(string? SearchTarget, int? MaxWaitSeconds)
    {
        // An MX value longer than this is decoded on the heap; no real searcher sends one.
        private const int MaxStackDecodedValueLength = 64;

        /// <summary>
        /// Reads a raw datagram, or returns <see langword="null"/> when it is not an <c>M-SEARCH</c> for
        /// <c>"ssdp:discover"</c>.
        /// </summary>
        /// <remarks>
        /// Works on the bytes, so a NOTIFY or any other foreign datagram costs nothing to recognise, and reads
        /// <c>ST</c> and <c>MX</c> in one pass over the lines. It reproduces the string parser it replaced: the
        /// method and the <c>MAN</c> value are matched ignoring case, lines split on either <c>CR</c> or
        /// <c>LF</c>, the first line starting with <c>ST:</c> or <c>MX:</c> wins and its value is trimmed.
        /// Folding ASCII case only loses nothing: <see cref="StringComparison.OrdinalIgnoreCase"/> never
        /// matched a non-ASCII letter (<c>U+017F</c>, <c>U+0131</c>, <c>U+212A</c>) to an ASCII one either.
        /// <para>
        /// Splitting on either line ending rather than the platform's is deliberate. The reference split on
        /// <c>Environment.NewLine</c>, which on Linux is a bare newline while SSDP datagrams use CRLF - so
        /// every header value there carried a trailing carriage return.
        /// </para>
        /// </remarks>
        public static SsdpSearchRequest? Parse(ReadOnlySpan<byte> datagram)
        {
            if (!StartsWithIgnoreCase(datagram, "M-SEARCH"u8) || !ContainsIgnoreCase(datagram, "\"ssdp:discover\""u8))
            {
                return null;
            }

            string? searchTarget = null;
            int? maxWaitSeconds = null;
            var hasSearchTarget = false;
            var hasMaxWait = false;
            var rest = datagram;

            while (!rest.IsEmpty && !(hasSearchTarget && hasMaxWait))
            {
                var end = rest.IndexOfAny((byte)'\r', (byte)'\n');
                var line = end < 0
                    ? rest
                    : rest[..end];
                rest = end < 0
                    ? []
                    : rest[(end + 1)..];

                if (!hasSearchTarget && StartsWithIgnoreCase(line, "ST:"u8))
                {
                    searchTarget = Encoding.UTF8.GetString(line[3..]).Trim();
                    hasSearchTarget = true;
                }
                else if (!hasMaxWait && StartsWithIgnoreCase(line, "MX:"u8))
                {
                    maxWaitSeconds = ParseSeconds(line[3..]);
                    hasMaxWait = true;
                }
            }

            return new SsdpSearchRequest(searchTarget, maxWaitSeconds);
        }

        // Decoded and trimmed as a string would be, then parsed with the same style int.TryParse(string)
        // uses, so " 3 ", "+3" and a non-breaking space around the digits all read as they did before.
        private static int? ParseSeconds(ReadOnlySpan<byte> value)
        {
            if (value.Length > MaxStackDecodedValueLength)
            {
                return int.TryParse(Encoding.UTF8.GetString(value).Trim(), CultureInfo.InvariantCulture, out var parsed)
                    ? parsed
                    : null;
            }

            Span<char> chars = stackalloc char[MaxStackDecodedValueLength];
            var length = Encoding.UTF8.GetChars(value, chars);

            return int.TryParse(chars[..length].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds)
                ? seconds
                : null;
        }

        private static bool StartsWithIgnoreCase(ReadOnlySpan<byte> text, ReadOnlySpan<byte> prefix)
        {
            return text.Length >= prefix.Length && Ascii.EqualsIgnoreCase(text[..prefix.Length], prefix);
        }

        // The needle opens with a quote, which has no case, so each candidate starts at a quote.
        private static bool ContainsIgnoreCase(ReadOnlySpan<byte> text, ReadOnlySpan<byte> quotedNeedle)
        {
            var rest = text;

            while (rest.Length >= quotedNeedle.Length)
            {
                var start = rest.IndexOf(quotedNeedle[0]);

                if (start < 0 || rest.Length - start < quotedNeedle.Length)
                {
                    return false;
                }

                if (Ascii.EqualsIgnoreCase(rest.Slice(start, quotedNeedle.Length), quotedNeedle))
                {
                    return true;
                }

                rest = rest[(start + 1)..];
            }

            return false;
        }
    }
}
