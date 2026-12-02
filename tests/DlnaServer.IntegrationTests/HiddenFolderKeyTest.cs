using DlnaServer.Admin.Components;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// The hidden-folder key is joined once per list, and joined again whenever the list is replaced or
    /// grown - the two ways the hidden folders change.
    /// </summary>
    [TestFixture]
    internal sealed class HiddenFolderKeyTest
    {
        [Test]
        public void For_TheSameListTwice_ReturnsTheSameText()
        {
            // Arrange
            var key = new HiddenFolderKey();
            List<string> hidden = [".@__thumb", "@Recycle"];
            var first = key.For(hiddenFolders: hidden);

            // Act
            var second = key.For(hiddenFolders: hidden);

            // Assert
            second.Should().BeSameAs(first, "because an unchanged list is not joined again on every tick");
            first.Should().Be(".@__thumb\n@Recycle", "because the key is the entries one per line");
        }

        [Test]
        public void For_AReplacedList_JoinsItAgain()
        {
            // Arrange
            var key = new HiddenFolderKey();
            _ = key.For(hiddenFolders: [".@__thumb", "@Recycle"]);

            // Act
            var text = key.For(hiddenFolders: [".@__thumb", "@Recycle", "Private"]);

            // Assert
            text.Should().Be(".@__thumb\n@Recycle\nPrivate",
                "because a settings save or the show-hidden window hands out a new list");
        }

        [Test]
        public void For_AListGrownInPlace_JoinsItAgain()
        {
            // Arrange
            var key = new HiddenFolderKey();
            List<string> hidden = ["@Recycle"];
            _ = key.For(hiddenFolders: hidden);
            hidden.Add("Private");

            // Act
            var text = key.For(hiddenFolders: hidden);

            // Assert
            text.Should().Be("@Recycle\nPrivate", "because the count guards against a list grown after it was handed out");
        }
    }
}
