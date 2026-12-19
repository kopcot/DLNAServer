# 0056. The admin dark theme takes a violet-plum surface palette, and both themes take its shapes

- **Status:** Accepted, amended by [0057](0057-admin-theme-chosen-per-browser-by-cookie.md)
- **Date:** 2026-12-19
- **Amends:** [ADR 0039](0039-admin-colours-and-shape-come-from-the-device-icon.md)

Reporting this decision as a defect is a known false positive - see the [index](README.md).

## Context

The maintainer asked for a new look for the admin pages on 2026-12-19 and set its scope in two sentences: "that restyle should be as used dark more / in the light mode, there should be still colours of actual , but style of that". Read together, and confirmed in the answers that followed:

- **Dark theme:** new surfaces, shapes and type - a deep violet-plum night, gradient cards with a hairline edge and a deep drop shadow, buttons drawn as keys that press, and uppercase spaced labels - but the accent stays **the device icon's sky blue**, not a new accent colour.
- **Light theme:** today's colours from the icons, unchanged, drawn in the same shapes.
- The sidebar layout stays. The font is the system Trebuchet MS stack, with nothing shipped. The body stays 15px. The theme still follows `prefers-color-scheme`.
- No Major version: the Host takes a Minor bump to `2.3.1219`, since `2.2.1219` was already released without this change.

[ADR 0039](0039-admin-colours-and-shape-come-from-the-device-icon.md) said every colour comes from the icons, shapes come from the device icon, and "there are no gradients". This record amends it.

## Decision

**The light theme's colours still come from the icons, under ADR 0039's table and rule.** The one new light value is `--panel-bottom`, `#f7fafb` - slate at 3% over white, inside the icon family - the foot of a card's gradient.

**The dark theme's colours come from the violet-plum surface palette below, with the icon's sky (`#b9e1fa`) and amber (`#fec409`) as its accent and warning.** A new dark colour is taken from this table or is a hue-preserving contrast fix of one of its values, and is added here. `--go`, `--stop`, and the black behind a video and the photo viewer, stay the functional exceptions of ADR 0039.

| Token | Light | Dark | Role |
| --- | --- | --- | --- |
| `--ground` | `#f4f7f8` | `#0d0b16` | Page. Dark also gets `--ground-image`, a radial gradient `#1f1b29` -> `#0d0b16` 45% -> `#08070d` from the top left; light has none |
| `--panel` | `#ffffff` | `#231c36` | Solid surfaces: tooltip, reconnect banner, photo-viewer bar, phone menu |
| `--panel-top`, `--panel-bottom` | `#ffffff`, `#f7fafb` | `#2b2240`, `#1b172b` | A card's and the sidebar's top-to-bottom gradient |
| `--card-edge` | `--line` | `#696080` | A card's and a tile's 1px edge |
| `--line` | `#e1eaed` | `#4a3f61` | Dividers |
| `--edge` | `#638e9c` | `#8a74ad` | A control's boundary, 3:1 |
| `--field` | `--ground` | `#1d182c` | Input ground, and the foot of a button's gradient |
| `--ink` | `#112b35` | `#eee7ff` | Text |
| `--heading` | `--ink` | `--sky` | `h1`, `h2`, the server's name in the sidebar |
| `--muted` | `#52707a` | `#b4aac5` | Secondary text and the labels |
| `--accent` | `#1c6b9c` | `--sky` | Links, hover, focus ring |
| `--primary`, `--on-primary`, `--primary-edge` | `--accent`, `#ffffff`, `--accent` | `--sky` at 16% over `--panel-top` (`#42415e`), `--sky`, `--sky` at 80% | The primary button |
| `--band`, `--band-ink`, `--band-edge` | `--sky`, `--ink`, transparent | a gradient `rgb(80 55 91 / 82%)` -> `rgb(40 29 50 / 90%)`, `--ink`, `--sky` | The current page in the menu |
| `--warn` | `#8f6400` | `--amber` | Warnings |
| `--glow`, `--band-glow` | none | `0 0 10px` and `0 0 7px` of `--sky` at 30% and 45% | The current menu item and a hovered tile, dark only |

**The shapes are shared by both themes:**

| Token or rule | Value |
| --- | --- |
| Font | `"Trebuchet MS", "Lucida Grande", "Lucida Sans Unicode", "Lucida Sans", Arial, sans-serif`, 15px with a unitless line height of 1.5 - the line box stays 22.5px, which the `Virtualize` row heights depend on |
| `--radius`, `--radius-control`, `--radius-pill` | 14px (12px for a card on a phone), 10px, 999px |
| Card | the `--panel-top` -> `--panel-bottom` gradient, `--card-edge`, `--shadow` |
| Button | weight 700, a `--panel-top` -> `--field` gradient, `--keycap`: a lit top edge, a darker lip and a cast shadow; the file input's own button (`::file-selector-button`) takes the same three, without a press. `:active` moves it down 1px onto `--keycap-pressed`. Disabled, the collapse toggles, the photo button and the tile actions carry no keycap; the tile actions are pills |
| Labels | `.stat .label`, `th` and `dl.meta dt`: 12px, weight 700, `letter-spacing: .08em` (`.04em` on a phone for `dt`, whose long labels already wrap there), uppercase, `--muted`. **Never on `h1`, a button, a notice or running text** - Selenium's `.Text` returns the rendered, uppercased text, and the UI tests read `h1` and the Upload page's `main` |
| Headings | `h1` 26px, `h2` 18px, weight 700, `--heading` |
| Sidebar | the card gradient with a right `--card-edge`; the server's name uppercase with `letter-spacing: .06em`, kept by the maintainer's decision (no UI test reads it); the current item `--band` with a `--band-edge` border and the glows |
| `--shadow` | light: unchanged, navy-tinted; dark: `0 12px 34px rgb(0 0 0 / 60%)` with a faint inner top light |
| Motion | the press and the shadow move in 100ms `cubic-bezier(.2, .75, .25, 1)`, only under `prefers-reduced-motion: no-preference`; under `reduce` the press is still a 1px step, just not animated |

**Where the style only works on dark, light keeps ADR 0039's look:** no glows (a coloured blur on white reads as a smudge), the soft navy shadow rather than the deep black one, the keycap's lip in navy at 14%, a flat page rather than the radial gradient, and `--ink` headings - sky on white fails contrast.

**Every dark value is a token in the one `@media (prefers-color-scheme: dark)` block**, together with `color-scheme: dark`, so a later explicit theme switch can repeat the block under another selector rather than touching rules.

## Contrast, WCAG 2.2

WCAG 2.x relative luminance on the token values. AA: 4.5:1 for text, 3:1 for a control's boundary and the focus ring. A gradient is checked at both ends; a translucent value is blended over what it sits on first.

| Pair | Light | Dark |
| --- | --- | --- |
| Text on the page ground | 13.73 | 16.26 |
| Text on a card, top / bottom | 14.78 / 14.09 | 12.46 / 14.54 |
| Text on a field | 13.73 | 14.36 |
| Heading on a card top / on the ground | (text) 14.78 / 13.73 | 10.82 / 14.13 |
| Secondary text and labels on a card top / bottom | 5.31 / 5.06 | 6.76 / - |
| Secondary text on the ground / on a field | 4.93 / 4.93 | 8.82 / 7.79 |
| Link on a card top / bottom | 5.78 / 5.51 | 10.82 / 12.64 |
| Link on the ground / on a field | 5.37 / 5.37 | 14.13 / 12.48 |
| Primary button text, at rest / on hover (`brightness(.9)`) | 5.78 / 5.44 | 7.08 / 6.32 |
| Current menu item text on its band (dark: band top / bottom) | 10.71 | 9.41 / 13.35 |
| Warning text on a card top / bottom / on the ground | 5.26 / 5.02 / 4.89 | 9.33 / - / 12.18 |
| Success notice on its 8% tint | 5.17 | 9.69 |
| Failure notice, and a danger button on hover, on the warning's 8% tint | 4.75 | 8.66 |
| White on `--go` / `--stop`, at rest / on hover | 5.37 / 6.54, 5.05 / 6.10 | the same |
| **Control boundary `--edge`** on a card top / bottom / the ground / a field | 3.57 / 3.41 / 3.32 / 3.32 | 3.69 / - / 4.81 / 4.25 |
| **Focus ring** (`--accent`) on a card top / the ground / a field / the menu band | 5.78 / 5.37 / 5.37 / - | 10.82 / 14.13 / 12.48 / 8.18 |
| Band edge (`--sky`) against the panel | - | 11.79 |
| Card edge `#696080` against the ground (decorative, no requirement) | - | 3.33 |

The first `--edge` candidate, `#5f4a7f`, reached only 2.00:1 on a card, so `--edge` is that hue lightened to `#8a74ad`.

## Consequences

- ADR 0039's dark column, its dark contrast column, its shapes paragraph (12px / 8px, flat, "no gradients") and its consequence that the dark theme is where the icon's sky and amber appear unchanged on a near-black ground are replaced by this record. Its light colour table, the icon measurements and its rule for a new light colour stand.
- The icons are untouched and stay byte-identical, so televisions see nothing new. The light-blue device icon sits on plum in the dark sidebar; accepted.
- A colour picked because it looks right, without coming from the icons (light) or the table above (dark), is a defect against this record.
- No markup changed and no UI test changed: the tests select by tag, id, link address and text ([ADR 0038](0038-admin-ui-tests-drive-the-real-host.md)), and the uppercase labels are kept off every element a test reads with `.Text`.
- The `Virtualize` row heights were measured after the change and are unchanged: 41.5 (Library folder), 59.5 (folder search), 33 (FileCache served paths).
