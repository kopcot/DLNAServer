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
