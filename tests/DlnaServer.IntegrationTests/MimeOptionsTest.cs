using DlnaServer.Admin.Formatting;
using DlnaServer.Core.Dlna;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// The file-type dropdowns draw from a table built once, and it must offer exactly the options the
    /// markup used to build from the enum on every render, in the same order and with the same values.
    /// </summary>
    [TestFixture]
    internal sealed class MimeOptionsTest
    {
        [Test]
        public void Selectable_MatchesTheOptionsTheFileTypeMapUsedToBuild()
        {
            // Arrange
            var expected = Enum.GetValues<DlnaMime>()
                .Where(static m => m != DlnaMime.Undefined)
                .OrderBy(static m => m.ToMimeString(), StringComparer.Ordinal)
                .Select(static m => (m.ToString(), m.ToMimeString()))
                .ToArray();

            // Act
            var options = MimeOptions.Selectable;

            // Assert
            options.Should().Equal(expected,
                "because the value is what @bind parses back into the row's type, and the order is the list "
                + "the operator scans");
        }

        [Test]
        public void Servable_MatchesTheOptionsTheSearchAndTheFileEditorUsedToBuild()
        {
            // Arrange
            var expected = DlnaMimeCatalog.Servable
                .Select(static info => (info.Mime.ToString(), info.Mime.ToMimeString()))
                .ToArray();

            // Act
            var options = MimeOptions.Servable;

            // Assert
            options.Should().Equal(expected,
                "because both dropdowns offered the servable types, in the catalogue's order");
        }

        [Test]
        public void Selectable_NeverOffersUndefined()
        {
            // Act
            var values = MimeOptions.Selectable.Select(static option => option.Value);

            // Assert
            values.Should().NotContain(nameof(DlnaMime.Undefined),
                "because Undefined is the map's separate \"choose a type\" placeholder, not a type to choose");
        }
    }
}
