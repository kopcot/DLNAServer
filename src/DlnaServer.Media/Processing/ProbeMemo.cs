using Xabe.FFmpeg;

namespace DlnaServer.Media.Processing
{
    /// <summary>
    /// The last few ffprobe results, so the thumbnail half of a visit reuses the probe its metadata half ran.
    /// </summary>
    /// <remarks>
    /// A visit extracts metadata and then makes the preview, and both need the same probe - the preview
    /// only to pick the stream and the capture time. Keyed on the path and on the file's size and write time
    /// at the moment of the probe, and each entry is handed out once, so a file that changed in between,
    /// or a later rebuild, probes afresh. Bounded: an entry the thumbnail half never asks for - nothing to
    /// make, or the preview not wanted - falls out once newer probes push it past the capacity.
    /// </remarks>
    internal sealed class ProbeMemo
    {
        private readonly Entry?[] _entries;
        private readonly object _gate = new();
        private int _next;

        public ProbeMemo(int capacity)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);

            _entries = new Entry?[capacity];
        }

        public void Remember(
            string path,
            long sizeInBytes,
            DateTime lastWriteUtc,
            IMediaInfo info)
        {
            var entry = new Entry(path, sizeInBytes, lastWriteUtc, info);

            lock (_gate)
            {
                _entries[_next] = entry;
                _next = (_next + 1) % _entries.Length;
            }
        }

        public bool TryTake(
            string path,
            long sizeInBytes,
            DateTime lastWriteUtc,
            out IMediaInfo info)
        {
            lock (_gate)
            {
                for (var index = 0; index < _entries.Length; index++)
                {
                    if (_entries[index] is { } entry
                        && string.Equals(entry.Path, path, StringComparison.Ordinal)
                        && entry.SizeInBytes == sizeInBytes
                        && entry.LastWriteUtc == lastWriteUtc)
                    {
                        _entries[index] = null;
                        info = entry.Info;
                        return true;
                    }
                }
            }

            info = null!;
            return false;
        }

        private sealed record Entry(string Path, long SizeInBytes, DateTime LastWriteUtc, IMediaInfo Info);
    }
}
