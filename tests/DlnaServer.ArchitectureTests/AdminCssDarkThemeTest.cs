namespace DlnaServer.ArchitectureTests
{
    /// <summary>
    /// The dark theme's tokens are held twice in admin.css - for a device that prefers dark, and for a browser
    /// that chose Dark from the menu - and the two copies say exactly the same thing (ADR 0057).
    /// </summary>
    /// <remarks>
    /// CSS cannot select one block by "the device prefers dark, or this browser chose dark", so the block is
    /// repeated; a colour changed in one copy only would make forced Dark and device dark differ unseen.
    /// </remarks>
    [TestFixture]
    internal sealed class AdminCssDarkThemeTest
    {
        private const string DeviceDarkSelector = ":root:not([data-theme=light]) {";
        private const string ChosenDarkSelector = ":root[data-theme=dark] {";

        [Test]
        public void DarkTokenBlocks_DeviceDarkAndChosenDark_DeclareTheSame()
        {
            // Arrange
            var css = File.ReadAllText(StylesheetPath());

            // Act
            var deviceDark = Declarations(css, DeviceDarkSelector);
            var chosenDark = Declarations(css, ChosenDarkSelector);

            // Assert
            deviceDark.Should().Contain("--ground: #0d0b16;",
                "because the device-dark block is the dark theme, and this test must be reading it");
            chosenDark.Should().Equal(deviceDark,
                "because choosing Dark from the menu must look exactly like a device that prefers dark");
        }

        /// <remarks>
        /// Any further rule under <c>prefers-color-scheme: dark</c> would have to remember to step aside for
        /// a chosen Light, and nothing would catch one that did not: the device's dark would leak into the
        /// Light the browser chose. A dark-only difference belongs in a token, held in both dark blocks.
        /// </remarks>
        [Test]
        public void PrefersColorScheme_AppearsOnlyAroundTheDeviceDarkBlock()
        {
            // Arrange
            var css = File.ReadAllText(StylesheetPath());

            // Act
            var count = css.Split("prefers-color-scheme").Length - 1;

            // Assert
            count.Should().Be(1,
                "because the only media query on the device's setting is the one around the device-dark token "
                + "block, which yields to a chosen Light; a second one would show dark on a browser that chose Light");
        }

        private static List<string> Declarations(string css, string selector)
        {
            var start = css.IndexOf(selector, StringComparison.Ordinal);
            start.Should().BeGreaterThanOrEqualTo(0, $"because admin.css holds the block '{selector}'");
            start += selector.Length;
            var end = css.IndexOf('}', start);

            return css[start..end]
                .Split('\n')
                .Select(static l => l.Trim())
                .Where(static l => l.Length > 0)
                .ToList();
        }

        private static string StylesheetPath()
        {
            var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);

            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "DlnaServer.sln")))
            {
                directory = directory.Parent;
            }

            directory.Should().NotBeNull("because the tests run from inside the repository, below DlnaServer.sln");

            return Path.Combine(directory!.FullName, "src", "DlnaServer.Admin", "wwwroot", "admin.css");
        }
    }
}
