using DlnaServer.Admin;
using DlnaServer.Host.Controllers;
using DlnaServer.Host.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.Logging;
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
        private const string Origin = "http://nas.local:26853";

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
        [TestCase("/admin/library/search/files?page=2")]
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
        [TestCase("/admin/%2e%2e/manage")]
        [TestCase("/admin/%2E%2E/x")]
        [TestCase("/admin%2F..")]
        [TestCase("/admin/library/search/files?name=holiday%20film")]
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

        [Test]
        public void Choose_RefererIsAnAdminPageOnThisOrigin_SeesOtherToTheRefererRatherThanTheFormsAddress()
        {
            // Arrange
            using var logs = new RecordingLoggerProvider();
            using var factory = LoggerFactory.Create(b => b.AddProvider(logs).SetMinimumLevel(LogLevel.Debug));
            var controller = CreateController(factory.CreateLogger<AdminThemeController>());
            const string currentPage = "/admin/library/search/files?kind=video&page=2";
            controller.Request.Headers.Referer = Origin + currentPage;

            // Act
            _ = controller.Choose(theme: AdminTheme.Dark, returnUrl: "/admin/library/search/files");

            // Assert
            controller.Response.Headers.Location.ToString().Should().Be(currentPage,
                "because the Referer is the page the browser is on now, filters a page wrote after loading included");
            logs.Entries.Should().Contain(static e => e.EventId.Id == 4,
                "because which source decided the return address is logged for debugging");
        }

        [TestCase("http://evil.example/admin/settings")]
        [TestCase("http://nas.local:26852/admin/settings")]
        [TestCase("https://nas.local:26853/admin/settings")]
        [TestCase("http://nas.local:268530/admin/settings")]
        [TestCase("http://nas.local:26853@evil.example/admin/settings")]
        [TestCase("http://nas.local")]
        public void Choose_RefererFromAnotherOrigin_IsIgnoredForTheFormsAddress(string referer)
        {
            // Arrange
            var controller = CreateController();
            controller.Request.Headers.Referer = referer;

            // Act
            _ = controller.Choose(theme: AdminTheme.Dark, returnUrl: ReturnUrl);

            // Assert
            controller.Response.Headers.Location.ToString().Should().Be(ReturnUrl,
                "because only a page on this server's own origin and port may decide where the browser goes");
        }

        [TestCase("[::1]:26853", "http://[::1]:26853/admin/settings?page=2", "/admin/settings?page=2")]
        [TestCase("nas.local:26853", "HTTP://NAS.LOCAL:26853/admin/library", "/admin/library")]
        [TestCase("nas.local:80", "http://nas.local/admin/library", ReturnUrl)]
        [TestCase("nas.local", "http://nas.local:80/admin/library", ReturnUrl)]
        public void Choose_RefererAgainstTheRequestsHost_IsFollowedOnlyWhenTheOriginTextMatches(
            string host,
            string referer,
            string expectedLocation)
        {
            // Arrange
            var controller = CreateController();
            controller.Request.Host = new HostString(host);
            controller.Request.Headers.Referer = referer;

            // Act
            _ = controller.Choose(theme: AdminTheme.Dark, returnUrl: ReturnUrl);

            // Assert
            controller.Response.Headers.Location.ToString().Should().Be(expectedLocation,
                "because an IPv6 host and a scheme or host in capitals are the same origin, while an explicit default "
                + "port on one side only does not match as text and falls back to the form's address");
        }

        [TestCase("/admin/../manage/stop")]
        [TestCase("/admin/%2e%2e/manage")]
        [TestCase("/manage/stop")]
        [TestCase("/administrator")]
        [TestCase("/admin\\..\\manage")]
        [TestCase("/admin/caf\u00e9")]
        [TestCase("/admin/library/search/files?name=holiday%20film")]
        public void Choose_RefererOnThisOriginIsNotAnAdminPage_IsIgnoredForTheFormsAddress(string refererPath)
        {
            // Arrange
            var controller = CreateController();
            controller.Request.Headers.Referer = Origin + refererPath;

            // Act
            _ = controller.Choose(theme: AdminTheme.Dark, returnUrl: ReturnUrl);

            // Assert
            controller.Response.Headers.Location.ToString().Should().Be(ReturnUrl,
                "because the Referer passes the same check as the form's address - and an escaped query, which that "
                + "check refuses, falls back to the address the page was rendered with");
        }

        [Test]
        public void Choose_NoReferer_SeesOtherToTheFormsAddressAndLogsWhy()
        {
            // Arrange
            using var logs = new RecordingLoggerProvider();
            using var factory = LoggerFactory.Create(b => b.AddProvider(logs).SetMinimumLevel(LogLevel.Debug));
            var controller = CreateController(factory.CreateLogger<AdminThemeController>());

            // Act
            _ = controller.Choose(theme: AdminTheme.Dark, returnUrl: ReturnUrl);

            // Assert
            controller.Response.Headers.Location.ToString().Should().Be(ReturnUrl,
                "because a browser or proxy sending no Referer still comes back to the page it was on");
            logs.Entries.Should().Contain(static e => e.EventId.Id == 5,
                "because which source decided the return address is logged for debugging");
        }

        [Test]
        public void Choose_RefererAndFormsAddressBothRefused_SeesOtherToTheDashboardAndLogsBothOnOneLine()
        {
            // Arrange
            using var logs = new RecordingLoggerProvider();
            using var factory = LoggerFactory.Create(b => b.AddProvider(logs));
            var controller = CreateController(factory.CreateLogger<AdminThemeController>());
            controller.Request.Headers.Referer = Origin + "/manage/stop\r\n[WRN] forged line";

            // Act
            _ = controller.Choose(theme: AdminTheme.Dark, returnUrl: "/manage/stop");

            // Assert
            controller.Response.Headers.Location.ToString().Should().Be("/admin",
                "because neither address is an admin page on this server");
            var rejected = logs.Entries.Single(static e => e.EventId.Id == 3);
            rejected.Message.Should().NotContainAny(["\r", "\n"],
                "because a line break in a client's header must not end the log line and start a forged one");
            rejected.Message.Should().Contain(@"/manage/stop\u000D\u000A[WRN] forged line",
                "because the refused Referer is logged next to the refused form address, escaped");
        }

        [Test]
        public void Choose_ReturnUrlWithALineBreak_IsLoggedOnOneLineAndStillRejected()
        {
            // Arrange
            using var logs = new RecordingLoggerProvider();
            using var factory = LoggerFactory.Create(b => b.AddProvider(logs));
            var controller = CreateController(factory.CreateLogger<AdminThemeController>());
            const string returnUrl = "/admin/x\r\n[WRN] forged line";

            // Act
            _ = controller.Choose(theme: AdminTheme.Dark, returnUrl: returnUrl);

            // Assert
            controller.Response.Headers.Location.ToString().Should().Be("/admin",
                "because the check sees the value as it was sent, line break included, and refuses it");
            var rejected = logs.Entries.Single(static e => e.EventId.Id == 3);
            rejected.Message.Should().NotContainAny(["\r", "\n"],
                "because a line break the sender wrote must not end the log line and start a forged one");
            rejected.Message.Should().Contain(@"/admin/x\u000D\u000A[WRN] forged line",
                "because the logged copy keeps the value readable, with the line break written as an escape");
        }

        [Test]
        public void Choose_ReturnUrlLongerThanALoggedValue_IsFollowedWhole()
        {
            // Arrange
            var controller = CreateController();
            var returnUrl = "/admin/settings?page=" + new string('1', LogText.MaximumLength * 2);

            // Act
            _ = controller.Choose(theme: AdminTheme.Dark, returnUrl: returnUrl);

            // Assert
            controller.Response.Headers.Location.ToString().Should().Be(returnUrl,
                "because only the logged copy is cut; the address checked and followed is the one the form sent");
        }

        [Test]
        public void Choose_LongThemeValue_IsLoggedCut()
        {
            // Arrange
            using var logs = new RecordingLoggerProvider();
            using var factory = LoggerFactory.Create(b => b.AddProvider(logs));
            var controller = CreateController(factory.CreateLogger<AdminThemeController>());
            var theme = new string('x', 5_000);

            // Act
            var result = controller.Choose(theme: theme, returnUrl: ReturnUrl);

            // Assert
            StatusOf(result).Should().Be(StatusCodes.Status400BadRequest,
                "because a long value is still not a theme");
            var refused = logs.Entries.Single(static e => e.EventId.Id == 2);
            refused.Message.Should().Contain(new string('x', LogText.MaximumLength) + LogText.TruncatedMarker,
                "because the logged copy keeps the start of the value and says that it was cut");
            refused.Message.Should().NotContain(new string('x', LogText.MaximumLength + 1),
                "because a client must not be able to write an arbitrarily long log line");
        }

        private static AdminThemeController CreateController(ILogger<AdminThemeController>? logger = null)
        {
            return new AdminThemeController(logger ?? NullLogger<AdminThemeController>.Instance)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext
                    {
                        Request =
                        {
                            Scheme = "http",
                            Host = new HostString("nas.local:26853"),
                        },
                    },
                },
            };
        }

        private static int? StatusOf(IActionResult result)
        {
            return (result as IStatusCodeActionResult)?.StatusCode;
        }
    }
}
