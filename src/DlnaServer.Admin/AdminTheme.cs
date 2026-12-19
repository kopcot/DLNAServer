namespace DlnaServer.Admin
{
    /// <summary>
    /// The cookie by which one browser forces the admin pages light or dark, read by the page shell and
    /// written by the Host's theme endpoint - ADR 0057.
    /// </summary>
    /// <remarks>
    /// No cookie means the device's own setting decides, through <c>prefers-color-scheme</c>, which is what
    /// the <see cref="FollowSystem"/> button asks for: it removes the cookie rather than storing a third value.
    /// </remarks>
    public static class AdminTheme
    {
        public const string CookieName = "dlna.admin.theme";

        public const string FollowSystem = "system";

        public const string Light = "light";

        public const string Dark = "dark";

        /// <summary>
        /// The theme a cookie value forces, or <see langword="null"/> when it forces none - absent, or a value
        /// this server never writes.
        /// </summary>
        public static string? Forced(string? cookieValue)
        {
            return cookieValue is Light or Dark
                ? cookieValue
                : null;
        }
    }
}
