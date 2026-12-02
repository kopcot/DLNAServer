using DlnaServer.Media.Processing;
using Xabe.FFmpeg;

namespace DlnaServer.UnitTests.Media
{
    /// <summary>
    /// Covers the probe a visit's preview reuses from its metadata half. A wrong hit would make a preview
    /// from a stale description of a file that changed in between.
    /// </summary>
    [TestFixture]
    internal sealed class ProbeMemoTest
    {
        private static readonly DateTime _writtenUtc = new(2026, 12, 1, 22, 0, 0, DateTimeKind.Utc);

        [Test]
        public void TryTake_ForTheSameFileUnchanged_ReturnsTheProbeOnce()
        {
            // Arrange
            var memo = new ProbeMemo(capacity: 4);
            var info = new FakeMediaInfo();
            memo.Remember(path: "/media/film.mkv", sizeInBytes: 100, lastWriteUtc: _writtenUtc, info: info);

            // Act
            var first = memo.TryTake(path: "/media/film.mkv", sizeInBytes: 100, lastWriteUtc: _writtenUtc, out var taken);
            var second = memo.TryTake(path: "/media/film.mkv", sizeInBytes: 100, lastWriteUtc: _writtenUtc, out _);

            // Assert
            first.Should().BeTrue("because the preview half asks about the file the metadata half just probed");
            taken.Should().BeSameAs(info, "because the remembered probe is handed over, not re-run");
            second.Should().BeFalse("because each probe is handed out once, so a later rebuild probes afresh");
        }

        [Test]
        public void TryTake_WhenTheFileChangedSinceTheProbe_Misses()
        {
            // Arrange
            var memo = new ProbeMemo(capacity: 4);
            memo.Remember(path: "/media/film.mkv", sizeInBytes: 100, lastWriteUtc: _writtenUtc, info: new FakeMediaInfo());

            // Act
            var resized = memo.TryTake(path: "/media/film.mkv", sizeInBytes: 101, lastWriteUtc: _writtenUtc, out _);
            var rewritten = memo.TryTake(
                path: "/media/film.mkv",
                sizeInBytes: 100,
                lastWriteUtc: _writtenUtc.AddSeconds(1),
                out _);

            // Assert
            resized.Should().BeFalse("because a file of another size is not the file that was probed");
            rewritten.Should().BeFalse("because a file written again since is not the file that was probed");
        }

        [Test]
        public void Remember_PastTheCapacity_ForgetsTheOldestProbe()
        {
            // Arrange
            var memo = new ProbeMemo(capacity: 2);

            // Act
            memo.Remember(path: "/media/a.mkv", sizeInBytes: 1, lastWriteUtc: _writtenUtc, info: new FakeMediaInfo());
            memo.Remember(path: "/media/b.mkv", sizeInBytes: 1, lastWriteUtc: _writtenUtc, info: new FakeMediaInfo());
            memo.Remember(path: "/media/c.mkv", sizeInBytes: 1, lastWriteUtc: _writtenUtc, info: new FakeMediaInfo());

            // Assert
            memo.TryTake(path: "/media/a.mkv", sizeInBytes: 1, lastWriteUtc: _writtenUtc, out _).Should().BeFalse(
                "because a probe the preview half never asked for must not stay for the life of the process");
            memo.TryTake(path: "/media/c.mkv", sizeInBytes: 1, lastWriteUtc: _writtenUtc, out _).Should().BeTrue(
                "because the newest probes are the ones a visit in progress is about to ask for");
        }

        private sealed class FakeMediaInfo : IMediaInfo
        {
            public IEnumerable<IStream> Streams => [];

            public string Path => "/media/film.mkv";

            public TimeSpan Duration => TimeSpan.Zero;

            public DateTime? CreationTime => null;

            public long Size => 0;

            public IEnumerable<IVideoStream> VideoStreams => [];

            public IEnumerable<IAudioStream> AudioStreams => [];

            public IEnumerable<ISubtitleStream> SubtitleStreams => [];
        }
    }
}
