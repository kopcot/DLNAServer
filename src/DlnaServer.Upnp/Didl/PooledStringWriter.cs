using System.Buffers;
using System.Text;
using System.Xml;

namespace DlnaServer.Upnp.Didl
{
    /// <summary>
    /// A <see cref="TextWriter"/> standing in for <see cref="StringWriter"/>, whose characters live in one array
    /// rented from <see cref="ArrayPool{T}.Shared"/>, returned when the writer is disposed.
    /// </summary>
    /// <remarks>
    /// A serialised Browse page with linked subtitles passes 42,500 characters, and both a
    /// <see cref="StringWriter"/>'s <c>ToString()</c> and a buffer sized up front then allocate on the large object
    /// heap per page. A rented array is allocated once and reused, whatever its size. The writer grows by renting
    /// twice the size and returning the old array, so at most one array is held.
    /// </remarks>
    internal sealed class PooledStringWriter : TextWriter
    {
        /// <summary>
        /// The smallest array rented: 4,096 characters, 8 KB, under the large object heap threshold.
        /// </summary>
        internal const int MinimumCapacity = 4_096;

        // StringWriter's own value, so the writer reports what the one it replaced did. XmlWriter's escaping does not
        // depend on it: DidlSerializerTest's non-ASCII document came out identical with UTF-8 and with ASCII here.
        private static readonly Encoding _encoding = new UnicodeEncoding(bigEndian: false, byteOrderMark: false);

        private char[]? _buffer;
        private int _length;

        /// <param name="capacity">
        /// How many characters the caller expects to write; less than <see cref="MinimumCapacity"/> rents that.
        /// </param>
        public PooledStringWriter(int capacity = MinimumCapacity)
        {
            _buffer = ArrayPool<char>.Shared.Rent(Math.Max(capacity, MinimumCapacity));
        }

        public override Encoding Encoding => _encoding;

        /// <summary>
        /// How many characters have been written.
        /// </summary>
        public int Length => _length;

        /// <summary>
        /// The characters written so far. Valid until the next write or <see cref="TextWriter.Dispose()"/>.
        /// </summary>
        public ReadOnlySpan<char> WrittenSpan => Buffer.AsSpan(0, _length);

        /// <summary>
        /// How many characters fit before the buffer has to grow.
        /// </summary>
        public int Capacity => Buffer.Length;

        private char[] Buffer => _buffer ?? throw new ObjectDisposedException(nameof(PooledStringWriter));

        public override void Write(char value)
        {
            Reserve(1)[0] = value;
            _length++;
        }

        public override void Write(char[] buffer, int index, int count)
        {
            Write(buffer.AsSpan(index, count));
        }

        public override void Write(ReadOnlySpan<char> buffer)
        {
            buffer.CopyTo(Reserve(buffer.Length));
            _length += buffer.Length;
        }

        public override void Write(string? value)
        {
            Write(value.AsSpan());
        }

        /// <summary>
        /// Writes the characters as the text content of the element <paramref name="writer"/> has open, escaped
        /// exactly as <see cref="XmlWriter.WriteString(string)"/> would escape the same string.
        /// </summary>
        public void WriteTo(XmlWriter writer)
        {
            writer.WriteChars(Buffer, 0, _length);
        }

        protected override void Dispose(bool disposing)
        {
            if (_buffer is { } buffer)
            {
                _buffer = null;
                ArrayPool<char>.Shared.Return(buffer);
            }

            base.Dispose(disposing);
        }

        private Span<char> Reserve(int count)
        {
            var buffer = Buffer;

            if (buffer.Length - _length < count)
            {
                var grown = ArrayPool<char>.Shared.Rent(Math.Max(buffer.Length * 2, _length + count));
                buffer.AsSpan(0, _length).CopyTo(grown);
                _buffer = grown;
                ArrayPool<char>.Shared.Return(buffer);
                buffer = grown;
            }

            return buffer.AsSpan(_length, count);
        }
    }
}
