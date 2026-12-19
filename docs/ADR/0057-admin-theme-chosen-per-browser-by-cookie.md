# 0057. Each browser can force the admin theme Light or Dark, kept in a cookie

- **Status:** Accepted
- **Date:** 2026-12-19
- **Amends:** [ADR 0056](0056-admin-dark-theme-and-shapes-follow-a-plum-keycap-style.md) - the theme no longer follows `prefers-color-scheme` alone, and the dark tokens are held in two blocks rather than one

Reporting this decision as a defect is a known false positive - see the [index](README.md).

## Context

The maintainer asked for "dark-mode for admin pages" on 2026-12-02 and approved the plan on 2026-12-19. The pages already had a dark theme, but only the device's own light or dark setting chose it: a computer set to light could not show the pages dark, and a phone set to dark could not show them light. The request was a switch.

The admin pages run no JavaScript of their own, and the cookie policy forces every cookie `HttpOnly` because of that. So the choice has to be stored where the server sees it on the first request, and the page has to come out of the server already in the chosen theme.

## Decision

**Three choices - System, Light and Dark - as the last item of the menu, on every admin page, in the desktop sidebar and the phone menu alike.** System is the default and is no cookie at all, so a browser that never touches the switch behaves exactly as before.

**The choice is per browser, kept in the `dlna.admin.theme` cookie** (`light` or `dark`), not in `config.json`: a theme belongs to the screen and the room it is in, and one phone in daylight must not turn the computer's pages light. The cookie is `Path=/admin`, `SameSite=Lax` - so a link into the admin pages from elsewhere still paints in the chosen theme - `Max-Age` one year, and `HttpOnly` and `Secure`-on-TLS from the policy in `Program.cs`. It is a viewing preference, not a credential.

**A plain form posts the choice to `AdminThemeController` at `POST /admin/theme`**, which sets or deletes the cookie and answers `303 See Other` back to the page it came from - post, redirect, get, so a reload does not post again. A GET that changed the theme was rejected: it would pass `RejectCrossSiteEndpointFilter`, which lets every GET through, and the house rule is that a request changing state is a POST. The controller carries the filters every controller does: `/admin` only on the admin port (404 on the media port), and a cross-site post refused with 403. A value other than `system`, `light` or `dark` is refused with 400 and stores nothing.

**The return address is the page the browser is on when the button is pressed: the `Referer` header's path and query when it names this origin, else the form's hidden field, which holds the page as the server rendered the menu.** The `Referer` follows an interactive page that changes its own address after the menu was rendered, which the hidden field would not; `Referrer-Policy: same-origin`, which the app sends, lets a browser send it on a same-origin post, and a browser that sends none leaves the hidden field. The origin is compared as text against the request's scheme and `Host`, not parsed, so nothing is resolved or escaped before the check. **Either address is checked, not trusted.** Only a path at or under `/admin` on this origin, printable ASCII without a backslash, a `..` or a `%`, is followed; anything else - `//host`, `/\host`, an absolute URL, `/administrator`, `/manage/...`, `/admin/%2e%2e/manage` - goes back to the Dashboard. A `%` is refused outright rather than decoded and checked, because a browser turns `%2e%2e` into a dot segment; so a `Referer` with an escape in it - a query value holding a space, say - is refused too and the hidden field is used, and an address that needed a `%` in both would come back to the Dashboard. The endpoint therefore cannot bounce a browser to another site.

**`App.razor` reads the cookie and renders `<html data-theme="light|dark">`, with a matching `<meta name="color-scheme">`**, so the first paint is already right and nothing flashes. An unknown cookie value is ignored, logged at Debug, and System applies.

**The dark tokens are held twice in `admin.css`**: under `@media (prefers-color-scheme: dark)` as `:root:not([data-theme=light])`, and as `:root[data-theme=dark]`. CSS has no selector for "the device prefers dark, or this browser chose dark", and `light-dark()` would have made every colour depend on a 2024 browser feature. `AdminCssDarkThemeTest` fails the build when the two blocks differ, and when `prefers-color-scheme` appears in `admin.css` more than once - a second dark rule under it would not yield to a chosen Light. `:root[data-theme=light]` sets `color-scheme: light`, so the scrollbars and pickers follow a forced Light on a dark device too.

**The switch adds no colour.** Its buttons are the ordinary keycaps, and the one in force wears the current menu item's band (`--band`, `--band-ink`, `--band-edge`) with the pressed keycap - pairs whose contrast ADR 0039 and ADR 0056 already record (10.71:1 for `--band-ink` on the light band).

**Logging:** `AdminThemeController` logs `ThemeChosen` (Information), `ThemeRefused` (Warning, the 400) and `ThemeReturnUrlRejected` (Warning, sent to the Dashboard instead, naming the field and the `Referer`), and which address won at Debug - `ThemeReturnToReferer` and `ThemeReturnToFormField`; `App` logs `ThemeCookieIgnored` at Debug. A theme, return address or `Referer` is logged through `LogText.Untrusted` - cut at 200 characters and with every control character escaped - so a line break in the form cannot forge a log line; the check itself sees the value as it was sent. The cross-site 403 stays the filter's and is not logged, as for every controller.

## Consequences

- Choosing a theme is a full page load. On an interactive page that ends its circuit, like any other form post would; nothing on the page is lost but unsaved edits, which the operator is leaving anyway.
- The return address is the page as the browser shows it, through the `Referer`. Without one - a browser told not to send it - or with one carrying a `%`, it is the page as the server last rendered the menu, and an interactive page that changed its own address since comes back to the address it was opened on.
- A browser that clears its cookies goes back to System. That is the intended default, not a lost setting.
- Not to report: the dark block's duplication (it is tested), the cookie not being `Secure` on plain HTTP (the admin UI ships on HTTP; the policy makes it `Secure` behind TLS), and `SameSite=Lax` rather than `Strict` (a theme is not worth hiding from a top-level navigation).
