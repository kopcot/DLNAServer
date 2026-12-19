using System.Diagnostics.CodeAnalysis;
using DlnaServer.Host.Uploads;

namespace DlnaServer.Host.Diagnostics
{
    /// <summary>
    /// Makes a value a client sent safe to put on a log line: one line, and a bounded length.
    /// </summary>
    /// <remarks>
    /// The log sinks write a value as it is, so a <c>%0D%0A</c> in a form field or a route value would end
    /// the line and let the sender forge the next one. Only the logged copy goes through this; the value the
    /// request is checked against stays as it came.
    /// </remarks>
    internal static class LogText
    {
        /// <summary>
        /// The most characters of a value that are logged before it is cut.
        /// </summary>
        internal const int MaximumLength = 200;

        /// <summary>
        /// Appended to a value that was cut, so a reader knows the log does not hold all of it.
        /// </summary>
        internal const string TruncatedMarker = "...(truncated)";

        /// <summary>
        /// The value cut to <see cref="MaximumLength"/> characters, with every character that could end
        /// or disguise the line written as a <c>\uXXXX</c> escape.
        /// </summary>
        [return: NotNullIfNotNull(nameof(value))]
        internal static string? Untrusted(string? value)
        {
            if (value is null)
            {
                return null;
            }

            if (value.Length > MaximumLength)
            {
                // Never split a surrogate pair, or the line ends in half a character.
                var length = char.IsHighSurrogate(value[MaximumLength - 1])
                    ? MaximumLength - 1
                    : MaximumLength;
                value = string.Concat(value.AsSpan(0, length), TruncatedMarker);
            }

            return UploadSecurityLog.Escape(value);
        }
    }
}
