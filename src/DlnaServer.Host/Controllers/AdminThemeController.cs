using DlnaServer.Admin;
using DlnaServer.Host.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace DlnaServer.Host.Controllers
{
    /// <summary>
    /// Stores the admin theme one browser chose - System, Light or Dark - and sends it back to the page it
    /// came from.
    /// </summary>
    /// <remarks>
    /// The menu's three theme buttons are a plain form, because the admin pages run no script of their own;
    /// the page shell reads the cookie this writes and renders the theme into the first paint (ADR 0057).
    /// <para>
    /// The filters every controller carries apply here too: <c>/admin</c> is answered only on the admin port,
    /// and a cross-site post is refused by <see cref="RejectCrossSiteEndpointFilter"/> before this runs.
    /// </para>
    /// <para>
    /// The return address comes from the form, so it is trusted only as far as <see cref="IsAdminPath"/> goes:
    /// a path on this origin under <c>/admin</c>. Anything else goes back to the Dashboard instead, so the
    /// endpoint cannot be used to bounce a browser to another site.
    /// </para>
    /// </remarks>
    [ApiController]
    [Route("admin/theme")]
    public sealed partial class AdminThemeController : ControllerBase
    {
        private const string AdminRoot = "/admin";

        // A year, so a choice outlives a browser restart; it is a viewing preference, not a credential.
        private static readonly TimeSpan _cookieLifetime = TimeSpan.FromDays(365);

        private readonly ILogger<AdminThemeController> _logger;

        public AdminThemeController(ILogger<AdminThemeController> logger)
        {
            _logger = logger;
        }

        [HttpPost]
        public IActionResult Choose(
            [FromForm] string? theme,
            [FromForm] string? returnUrl)
        {
            switch (theme)
            {
                case AdminTheme.Light or AdminTheme.Dark:
                    // Path /admin, so the cookie never travels to the media port's renderer-facing paths.
                    // HttpOnly and Secure come from the cookie policy in Program.cs.
                    Response.Cookies.Append(AdminTheme.CookieName, theme, new CookieOptions
                    {
                        Path = AdminRoot,
                        SameSite = SameSiteMode.Lax,
                        IsEssential = true,
                        MaxAge = _cookieLifetime,
                    });
                    break;

                case AdminTheme.FollowSystem:
                    Response.Cookies.Delete(AdminTheme.CookieName, new CookieOptions { Path = AdminRoot });
                    break;

                default:
                    LogThemeRefused(LogText.Untrusted(theme));

                    return BadRequest();
            }

            LogThemeChosen(theme);

            var target = returnUrl;

            if (!IsAdminPath(target))
            {
                LogThemeReturnUrlRejected(LogText.Untrusted(returnUrl));
                target = AdminRoot;
            }

            // 303, so the browser follows with a GET and a reload does not post the form again.
            Response.Headers.Location = target;

            return StatusCode(StatusCodes.Status303SeeOther);
        }

        /// <summary>
        /// Whether <paramref name="url"/> is a path on this origin at or below <c>/admin</c>, in a form that can
        /// go into a <c>Location</c> header as it is.
        /// </summary>
        /// <remarks>
        /// Starting with <c>/admin</c> already rules out <c>//host</c> and <c>/\host</c>, which a browser
        /// reads as another site; the segment boundary rules out <c>/administrator</c>. Only printable ASCII
        /// without a backslash, a <c>..</c> or a <c>%</c> is let through, so nothing reaches the header that a
        /// browser could resolve elsewhere: a browser decodes <c>%2e%2e</c> into a dot segment, so an escape is
        /// refused rather than decoded and checked.
        /// </remarks>
        internal static bool IsAdminPath([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? url)
        {
            if (url is null
                || !url.StartsWith(AdminRoot, StringComparison.Ordinal)
                || url.Contains("..", StringComparison.Ordinal))
            {
                return false;
            }

            if (url.Length > AdminRoot.Length && url[AdminRoot.Length] is not ('/' or '?' or '#'))
            {
                return false;
            }

            foreach (var character in url)
            {
                if (character is < '!' or > '~' or '\\' or '%')
                {
                    return false;
                }
            }

            return true;
        }
    }
}
