using System.Net;
using OpenQA.Selenium;
using OpenQA.Selenium.Chromium;

namespace DlnaServer.UiTests
{
    /// <summary>
    /// The menu's System / Light / Dark switch, against the real Host - ADR 0057.
    /// </summary>
    /// <remarks>
    /// Headless Chrome reports a light device, so a dark page here can only come from the switch overriding it.
    /// </remarks>
    [TestFixture]
    internal sealed class ThemeSwitchTest
    {
        private const string ThemeCookie = "dlna.admin.theme";

        // body's computed background: the dark theme's --ground, and the light theme's.
        private const string DarkGround = "rgba(13, 11, 22, 1)";
        private const string LightGround = "rgba(244, 247, 248, 1)";

        private static readonly By _heading = By.TagName("h1");
        private static readonly By _root = By.TagName("html");
        private static readonly By _body = By.TagName("body");

        private static AdminBrowser Browser => UiTestSetup.Browser;

        [TearDown]
        public void TearDown()
        {
            Browser.CaptureAfterTest();

            // The browser is shared by every fixture, which expect the device's own theme, and a light device.
            Browser.Driver.Manage().Cookies.DeleteCookieNamed(ThemeCookie);
            EmulateDevicePrefers(scheme: string.Empty);
            Browser.AssertAfterTest();
        }

        [Test]
        public void ChooseTheme_DarkThenNavigateThenLightThenSystem_EachPaintsItsThemeAndDarkSurvivesNavigation()
        {
            // Arrange
            Browser.Open(path: "/admin");
            var prefersDark = (bool)((IJavaScriptExecutor)Browser.Driver)
                .ExecuteScript("return matchMedia('(prefers-color-scheme: dark)').matches;")!;
            prefersDark.Should().BeFalse("because the test proves the switch overrides a light device");

            // Act
            Choose(theme: "dark");
            var darkGround = Browser.Driver.FindElement(_body).GetCssValue("background-color");
            var darkPressed = Browser.Driver.FindElement(ThemeButton(theme: "dark")).GetDomAttribute("aria-pressed");

            Browser.ActUntil(
                action: () => Browser.Driver.FindElement(By.CssSelector("nav a[href='/admin/settings']")).Click(),
                done: () => Browser.Driver.FindElement(_heading).Text == "Settings",
                because: "following a navigation link opens the page it names");
            var themeAfterNavigation = Browser.Driver.FindElement(_root).GetDomAttribute("data-theme");
            var groundAfterNavigation = Browser.Driver.FindElement(_body).GetCssValue("background-color");

            Choose(theme: "light");
            var lightGround = Browser.Driver.FindElement(_body).GetCssValue("background-color");
            var headingAfterLight = Browser.TextOf(by: _heading);

            Browser.ActUntil(
                action: () => Browser.Driver.FindElement(ThemeButton(theme: "system")).Click(),
                done: () => HasLoadedWithTheme(theme: null),
                because: "choosing System takes the theme off the page");
            var systemGround = Browser.Driver.FindElement(_body).GetCssValue("background-color");
            var systemPressed = Browser.Driver.FindElement(ThemeButton(theme: "system")).GetDomAttribute("aria-pressed");

            // Assert
            darkGround.Should().Be(DarkGround,
                "because choosing Dark paints the dark theme even though the device reports light");
            darkPressed.Should().Be("true",
                "because the chosen theme's button shows as pressed");
            themeAfterNavigation.Should().Be("dark",
                "because the choice is kept by the browser, not by the page it was made on");
            groundAfterNavigation.Should().Be(DarkGround,
                "because every admin page paints in the chosen theme");
            headingAfterLight.Should().Be("Settings",
                "because choosing a theme comes back to the page it was chosen on");
            lightGround.Should().Be(LightGround,
                "because choosing Light paints the light theme");
            systemGround.Should().Be(LightGround,
                "because System follows the device, and this one reports light");
            systemPressed.Should().Be("true",
                "because with no choice stored, System is the one in force");
        }

        [Test]
        public void ChooseTheme_LightOnADarkDevice_PaintsLightAndSystemGoesBackToDark()
        {
            // Arrange
            EmulateDevicePrefers(scheme: "dark");
            Browser.Open(path: "/admin/about");
            var deviceDarkGround = Browser.Driver.FindElement(_body).GetCssValue("background-color");

            // Act
            Choose(theme: "light");
            var lightGround = Browser.Driver.FindElement(_body).GetCssValue("background-color");

            Browser.ActUntil(
                action: () => Browser.Driver.FindElement(ThemeButton(theme: "system")).Click(),
                done: () => HasLoadedWithTheme(theme: null),
                because: "choosing System takes the theme off the page");
            var systemGround = Browser.Driver.FindElement(_body).GetCssValue("background-color");

            // Assert
            deviceDarkGround.Should().Be(DarkGround,
                "because with no choice stored a device that prefers dark gets the dark theme");
            lightGround.Should().Be(LightGround,
                "because choosing Light overrides a device that prefers dark");
            systemGround.Should().Be(DarkGround,
                "because System hands the decision back to the device, which prefers dark");
        }

        [Test]
        public async Task PostTheme_FromThisOrigin_StoresAnHttpOnlyCookieAndSeesOther()
        {
            // Arrange
            using var http = CreateClientWithoutRedirects();
            using var request = ThemeRequest(uri: UiTestSetup.Host.Admin(path: "/admin/theme"), origin: null);

            // Act
            using var response = await http.SendAsync(request);

            // Assert
            response.StatusCode.Should().Be(HttpStatusCode.SeeOther,
                "because the browser follows a 303 with a GET, so a reload does not post the form again");
            response.Headers.Location!.OriginalString.Should().Be("/admin/about",
                "because the browser is sent back to the admin page it chose the theme on");
            string.Join(";", response.Headers.GetValues("Set-Cookie")).Should().Contain("httponly",
                "because the admin pages run no script of their own, so no script may read the cookie");
        }

        [Test]
        public async Task PostTheme_FromAnotherSite_IsRefusedWith403()
        {
            // Arrange
            using var http = CreateClientWithoutRedirects();
            using var request = ThemeRequest(uri: UiTestSetup.Host.Admin(path: "/admin/theme"), origin: "http://evil.example");

            // Act
            using var response = await http.SendAsync(request);

            // Assert
            response.StatusCode.Should().Be(HttpStatusCode.Forbidden,
                "because another site must not be able to change how this server's admin pages look");
            response.Headers.Contains("Set-Cookie").Should().BeFalse(
                "because a refused post stores nothing");
        }

        [Test]
        public async Task PostTheme_OnTheMediaPort_Answers404()
        {
            // Arrange
            using var http = CreateClientWithoutRedirects();
            using var request = ThemeRequest(uri: new Uri(UiTestSetup.Host.MediaUri, "/admin/theme"), origin: null);

            // Act
            using var response = await http.SendAsync(request);

            // Assert
            response.StatusCode.Should().Be(HttpStatusCode.NotFound,
                "because a television on the media port must not learn that an admin interface exists");
        }

        private static By ThemeButton(string theme)
        {
            return By.CssSelector($"nav form[action='/admin/theme'] button[value='{theme}']");
        }

        private static void Choose(string theme)
        {
            Browser.ActUntil(
                action: () => Browser.Driver.FindElement(ThemeButton(theme: theme)).Click(),
                done: () => HasLoadedWithTheme(theme: theme),
                because: $"choosing {theme} puts it on the page's root element");
        }

        // The root element is parsed before the stylesheet has loaded, and a colour read then is the browser's default.
        private static bool HasLoadedWithTheme(string? theme)
        {
            return Browser.Driver.FindElement(_root).GetDomAttribute("data-theme") == theme
                && (string)((IJavaScriptExecutor)Browser.Driver).ExecuteScript("return document.readyState;")! == "complete";
        }

        // An empty scheme hands prefers-color-scheme back to the browser's own answer.
        private static void EmulateDevicePrefers(string scheme)
        {
            _ = ((ChromiumDriver)Browser.Driver).ExecuteCdpCommand(
                "Emulation.setEmulatedMedia",
                new Dictionary<string, object?>
                {
                    ["features"] = new[] { new Dictionary<string, object> { ["name"] = "prefers-color-scheme", ["value"] = scheme } },
                });
        }

        private static HttpClient CreateClientWithoutRedirects()
        {
            return new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        }

        private static HttpRequestMessage ThemeRequest(Uri uri, string? origin)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, uri)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["theme"] = "dark",
                    ["returnUrl"] = "/admin/about",
                }),
            };

            if (origin is not null)
            {
                request.Headers.Add("Origin", origin);
            }

            return request;
        }
    }
}
