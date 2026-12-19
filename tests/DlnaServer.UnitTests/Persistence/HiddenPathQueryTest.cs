using DlnaServer.Persistence.Repositories;

namespace DlnaServer.UnitTests.Persistence
{
    /// <summary>
    /// The LIKE pattern each hidden-folder entry becomes.
    /// </summary>
    /// <remarks>
    /// The patterns are pinned as literals, because ADR 0019, and ADR 0055 after it, keep the patterns exactly as they are and a
    /// changed pattern changes what is hidden.
    /// </remarks>
    [TestFixture]
    internal sealed class HiddenPathQueryTest
    {
        [TestCase("Private", "%/Private/%")]
        [TestCase("/Films/Private/", "%/Films/Private/%")]
        [TestCase("Films\\Kids", "%/Films/Kids/%")]
        [TestCase("100%_done", "%/100\\%\\_done/%")]
        [TestCase(".@__thumb", "%/.@\\_\\_thumb/%")]
        public void BuildPattern_ForAnEntry_IsThePatternTheExclusionRuleMatches(string entry, string expected)
        {
            // Act
            var pattern = HiddenPathQuery.BuildPattern(entry);

            // Assert
            pattern.Should().Be(expected,
                "because the entry is matched on whole segments with either separator and its wildcards escaped");
        }

        [TestCase("Private", "Private")]
        [TestCase("/Films/Private/", "Private")]
        [TestCase("Films\\secret.mkv", "secret.mkv")]
        [TestCase("100%_done", "100\\%\\_done")]
        public void BuildNamePattern_ForAnEntry_IsItsLastSegmentEscaped(string entry, string expected)
        {
            // Act
            var pattern = HiddenPathQuery.BuildNamePattern(entry);

            // Assert
            pattern.Should().Be(expected,
                "because only a file named like the entry's last segment can end a match inside its own name");
        }

        [TestCase("")]
        [TestCase("   ")]
        [TestCase("/")]
        public void BuildPattern_ForAnEntryThatExcludesNothing_IsNull(string entry)
        {
            // Act
            var pattern = HiddenPathQuery.BuildPattern(entry);

            // Assert
            pattern.Should().BeNull(
                "because an entry with nothing left after trimming must be skipped, not match every row or none");
        }
    }
}
