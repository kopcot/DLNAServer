using DlnaServer.Admin;
using DlnaServer.Host.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;

namespace DlnaServer.IntegrationTests
{
    /// <summary>
    /// Covers what the theme endpoint stores for a browser and where it sends the browser afterwards - ADR 0057.
    /// </summary>
    /// <remarks>
    /// HttpOnly, Secure and the cross-site refusal come from the pipeline, not the controller, so the UI tests
    /// check those against the real Host.
    /// </remarks>
    [TestFixture]
    internal sealed class AdminThemeControllerTest
    {
        private const string ReturnUrl = "/admin/settings";

        [TestCase(AdminTheme.Dark)]
        [TestCase(AdminTheme.Light)]
        public void Choose_LightOrDark_StoresTheThemeForAYearUnderAdminAndSeesOtherToTheReturnUrl(string theme)
        {
            // Arrange
            var controller = CreateController();

            // Act
            var result = controller.Choose(theme: theme, returnUrl: ReturnUrl);

            // Assert
            StatusOf(result).Should().Be(StatusCodes.Status303SeeOther,
                "because a 303 makes the browser follow with a GET, so a reload does not post the form again");
            controller.Response.Headers.Location.ToString().Should().Be(ReturnUrl,
                "because choosing a theme comes back to the page it was chosen on");
            var cookie = controller.Response.Headers.SetCookie.ToString();
            cookie.Should().StartWith($"{AdminTheme.CookieName}={theme};",
                "because the cookie carries the chosen theme under the name the page shell reads");
            cookie.Should().Contain("path=/admin",
                "because only the admin pages read the theme, so it never travels with a renderer's requests");
            cookie.Should().Contain("samesite=lax",
                "because a link into the admin pages from elsewhere must still paint in the chosen theme");
            cookie.Should().Contain("max-age=31536000",
                "because a choice is kept for a year rather than lost when the browser closes");
        }

        [Test]
        public void Choose_System_ExpiresTheCookieUnderAdmin()
        {
            // Arrange
            var controller = CreateController();

            // Act
            var result = controller.Choose(theme: AdminTheme.FollowSystem, returnUrl: ReturnUrl);

            // Assert
            StatusOf(result).Should().Be(StatusCodes.Status303SeeOther,
                "because System is a valid choice and comes back to the page like the others");
            var cookie = controller.Response.Headers.SetCookie.ToString();
            cookie.Should().StartWith($"{AdminTheme.CookieName}=;",
                "because System is no cookie at all, so the device's own setting decides again");
            cookie.Should().Contain("expires=Thu, 01 Jan 1970",
                "because a cookie is removed by sending it already expired");
            cookie.Should().Contain("path=/admin",
                "because a cookie is only removed by the same path it was stored under");
        }

        [TestCase("sepia")]
        [TestCase("DARK")]
        [TestCase("")]
        [TestCase(null)]
        public void Choose_NotATheme_IsRefusedWith400AndStoresNothing(string? theme)
        {
            // Arrange
            var controller = CreateController();

            // Act
            var result = controller.Choose(theme: theme, returnUrl: ReturnUrl);

            // Assert
            StatusOf(result).Should().Be(StatusCodes.Status400BadRequest,
                "because only the three values the buttons send are themes");
            controller.Response.Headers.SetCookie.Should().BeEmpty(
                "because a refused value must not be stored for the page shell to read");
            controller.Response.Headers.Location.Should().BeEmpty(
                "because a refused post is not sent anywhere");
        }

        [TestCase("/admin")]
        [TestCase("/admin/library/3f2504e0-4f89-11d3-9a0c-0305e82c3301")]
        [TestCase("/admin/library/search/files?name=holiday%20film&page=2")]
        [TestCase("/admin?x=1")]
        [TestCase("/admin#top")]
        public void Choose_ReturnUrlIsAnAdminPage_SeesOtherToIt(string returnUrl)
        {
            // Arrange
            var controller = CreateController();

            // Act
            _ = controller.Choose(theme: AdminTheme.Dark, returnUrl: returnUrl);

            // Assert
            controller.Response.Headers.Location.ToString().Should().Be(returnUrl,
                "because an admin page on this server is exactly where the theme was chosen from");
        }

        [TestCase("//evil.example/admin")]
        [TestCase("/\\evil.example/admin")]
        [TestCase("http://evil.example/admin")]
        [TestCase("https://evil.example")]
        [TestCase("javascript:alert(1)")]
        [TestCase("/administrator")]
        [TestCase("/admin.evil.example")]
        [TestCase("/admin\\..\\manage")]
        [TestCase("/admin/../manage/stop")]
        [TestCase("/manage/stop")]
        [TestCase("admin/settings")]
        [TestCase("/admin/settings\r\nSet-Cookie: x=y")]
        [TestCase("/admin/caf\u00e9")]
        [TestCase("")]
        [TestCase(null)]
        public void Choose_ReturnUrlIsNotAnAdminPage_SeesOtherToTheDashboardAndStillStoresTheTheme(string? returnUrl)
        {
            // Arrange
            var controller = CreateController();

            // Act
            var result = controller.Choose(theme: AdminTheme.Dark, returnUrl: returnUrl);

            // Assert
            StatusOf(result).Should().Be(StatusCodes.Status303SeeOther,
                "because the theme was valid; only the return address was not");
            controller.Response.Headers.Location.ToString().Should().Be("/admin",
                "because a return address off this server's admin pages could bounce the browser to another site");
            controller.Response.Headers.SetCookie.ToString().Should().StartWith($"{AdminTheme.CookieName}={AdminTheme.Dark};",
                "because a doctored return address does not make the theme itself wrong");
        }

        private static AdminThemeController CreateController()
        {
            return new AdminThemeController(NullLogger<AdminThemeController>.Instance)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext(),
                },
            };
        }

        private static int? StatusOf(IActionResult result)
        {
            return (result as IStatusCodeActionResult)?.StatusCode;
        }
    }
}
