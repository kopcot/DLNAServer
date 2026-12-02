using DlnaServer.Core.Files;

namespace DlnaServer.UnitTests.Files
{
    /// <summary>
    /// Covers the stamp a changed file is detected by. Every row in an existing database carries one, so
    /// its text must never change, and the allocation-free comparison must agree with it exactly.
    /// </summary>
    [TestFixture]
    internal sealed class ContentStampTest
    {
        private static readonly object[] _values =
        [
            new object[] { 0L, DateTime.MinValue },
            new object[] { 1L, new DateTime(2026, 12, 1, 22, 8, 0, DateTimeKind.Utc) },
            new object[] { 4_294_967_296L, new DateTime(2012, 3, 4, 5, 6, 7, 891, DateTimeKind.Utc) },
            new object[] { long.MaxValue, DateTime.MaxValue },
            new object[] { long.MinValue, DateTime.MaxValue },
        ];

        [Test]
        public void From_WritesSizeAColonAndTheTicks()
        {
            // Arrange
            var lastWriteUtc = new DateTime(2026, 12, 1, 22, 8, 0, DateTimeKind.Utc);

            // Act
            var stamp = ContentStamp.From(sizeInBytes: 2_048, lastWriteUtc: lastWriteUtc);

            // Assert
            stamp.Should().Be($"2048:{lastWriteUtc.Ticks}",
                "because every stamp already stored was written in this form, and any other would mark every "
                + "file changed on the next pass");
        }

        [TestCaseSource(nameof(_values))]
        public void Matches_ForTheStampFromBuilds_IsTrue(long sizeInBytes, DateTime lastWriteUtc)
        {
            // Arrange
            var stored = ContentStamp.From(sizeInBytes: sizeInBytes, lastWriteUtc: lastWriteUtc);

            // Act
            var matches = ContentStamp.Matches(stored: stored, sizeInBytes: sizeInBytes, lastWriteUtc: lastWriteUtc);

            // Assert
            matches.Should().BeTrue("because an unchanged file must not be reported as changed, at any extreme");
        }

        [TestCaseSource(nameof(_values))]
        public void Matches_WhenTheSizeOrTheTimeDiffers_IsFalse(long sizeInBytes, DateTime lastWriteUtc)
        {
            // Arrange
            var stored = ContentStamp.From(sizeInBytes: sizeInBytes, lastWriteUtc: lastWriteUtc);
            var otherSize = sizeInBytes == long.MaxValue ? sizeInBytes - 1 : sizeInBytes + 1;
            var otherTime = lastWriteUtc == DateTime.MaxValue ? lastWriteUtc.AddTicks(-1) : lastWriteUtc.AddTicks(1);

            // Act
            var sizeMatches = ContentStamp.Matches(stored: stored, sizeInBytes: otherSize, lastWriteUtc: lastWriteUtc);
            var timeMatches = ContentStamp.Matches(stored: stored, sizeInBytes: sizeInBytes, lastWriteUtc: otherTime);

            // Assert
            sizeMatches.Should().BeFalse("because a file whose size changed has changed");
            timeMatches.Should().BeFalse("because a file rewritten at the same size has changed too");
        }

        [Test]
        public void Matches_ForAStampThatIsOnlyAPrefix_IsFalse()
        {
            // Arrange
            var lastWriteUtc = new DateTime(2026, 12, 1, 22, 8, 0, DateTimeKind.Utc);
            var stored = ContentStamp.From(sizeInBytes: 2_048, lastWriteUtc: lastWriteUtc);

            // Act
            var matches = ContentStamp.Matches(
                stored: stored[..^1],
                sizeInBytes: 2_048,
                lastWriteUtc: lastWriteUtc);

            // Assert
            matches.Should().BeFalse("because the comparison is of the whole stamp, not of a leading part of it");
        }

        [Test]
        public void Matches_ForNoStoredStamp_IsFalse()
        {
            // Act
            var matches = ContentStamp.Matches(stored: null, sizeInBytes: 0, lastWriteUtc: DateTime.MinValue);

            // Assert
            matches.Should().BeFalse("because a row with no stamp has never been compared, so it is changed");
        }
    }
}
