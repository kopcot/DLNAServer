# Admin UI components - what exists and where it is used

**Last refreshed: 2026-12-19**, last for history 6zzp: `NavMenu`'s hidden `returnUrl` is now the fallback behind the `Referer`, and *The stylesheet* loses the `.tileactions` rules and `--radius-pill`, which no page used - re-read from the code, no other row moves. Before that, the same day, for the ADR 0057 theme switch: `App.razor` (the `<html data-theme>` attribute and the `color-scheme` meta), `NavMenu` (the theme form), the `AdminTheme` helper, *The stylesheet* (the forced-theme blocks and `.themeswitch`) and a new UI-test row for `ThemeSwitchTest`, re-read from the code; no page and no other component moved. Its review fixes, later that day, added only *The stylesheet*'s clause on the single `prefers-color-scheme` rule. Earlier the same day, for the ADR 0056 restyle, only *The stylesheet* changed - `admin.css` and nothing else under `src/DlnaServer.Admin` or `tests/DlnaServer.UiTests`, so no page, component or UI-test row moves. Before that, the same day, a full re-read of every `Pages/*.razor`, every `Shared/*.razor`, the non-visual helpers, `App.razor`, `Routes.razor`, `wwwroot/admin.css` and the selectors in `tests/DlnaServer.UiTests`, against `4343718` (perf batch B6; no admin or UI-test file has changed since perf B5, `0f10143`). Corrected: the breadcrumbs are a `p.crumbs`, not a `nav`, and Preview draws them too; Photo's one image carries `.photopage` itself; Search files has eight `select`s, not nine; About's *Assemblies* panel, Library's *This folder* panel and Preview's full panel list were missing; `FolderList` and `FileList` root markup now says what wraps the list; `Copyright` added to the non-visual helpers; and the error boundary's text, which `AdminPagesTest` asserts is absent, added to the UI-test hooks. The full re-read before it was 2026-11-28, for the removal breaker's Maintenance panel (section 6zh) and its review fixes (section 6zi); the partial re-reads between the two, for perf B5 (sections 6zzf and 6zzg), the *Compatibility* panel (6zzb) and the Settings save result (6zs), changed no row.

**What the pages look like:** the README's *What it looks like* shows seven of them in both themes, from `docs/screenshots/`.

**Stale check:** on every read, compare the date above with today. More than 14 days old, or older than
the newest commit touching `src/DlnaServer.Admin` (`git log -1 --format=%cs -- src/DlnaServer.Admin`) →
refresh it before relying on it.

**How to apply:** before writing markup on an admin page - a bordered section, a labelled field, a result
message, a table - look here for the shared component that already draws it and use it the way the pages
listed against it do. Every shared component in `Shared/` exists because the same markup had been
hand-written several times and the copies had drifted; adding a fourth copy undoes that. Order: a
component from `Shared/` first, then a native element styled by an existing class in `admin.css`.

**Keep it current:** a change that adds, renames or deletes a page or a shared component, changes a
component's parameters, or changes markup a UI test selects on (see *What the UI tests hold on to*)
updates this file and its date in the same change.

**How to refresh:** re-derive every table from the code, not from the previous version of this file:

- Pages: `@page`, `@rendermode` and `@inherits` at the top of each `Pages/*.razor`, the `PageHeader` title,
  and every `Panel` / `CollapsiblePanel` heading.
- Shared components: each `Shared/*.razor` - its opening `@* ... *@` comment for the description, its
  `[Parameter]` properties, and its first element for the root markup.
- Usage: for each component, the files that contain `<ComponentName` followed by a space, `/` or `>`.
- UI-test hooks: every `By.Id`, `By.CssSelector`, `By.XPath` and `By.TagName` in `tests/DlnaServer.UiTests`.

**Stack:** Blazor Server in a Razor Class Library, one stylesheet (`wwwroot/admin.css`), **no JavaScript of
our own** - `blazor.web.js` is the only script. The router is static; a page that has controls opts in
with `@rendermode InteractiveServer` (see `App.razor` for why the whole router is not interactive).

## Shell

| Piece | File | What it does |
|---|---|---|
| Document | `App.razor` | `<html data-theme>` - `light` or `dark` when this browser chose one (the `dlna.admin.theme` cookie, read through `AdminTheme`), absent for System - and a `meta[name=color-scheme]` saying the same (`light dark` for System), so the first paint is right; head: `admin.css` linked as `_content/DlnaServer.Admin/admin.css`, favicon from `/admin/favicon.ico`, `blazor.web.js`; `div#components-reconnect-modal`, Blazor's reconnect banner, supplied so the stylesheet draws it (`.reconnect-show` / `.reconnect-failed` / `.reconnect-rejected`) |
| Router | `Routes.razor` | Default layout `MainLayout`; `FocusOnNavigate` focuses the page's `h1`; its `NotFound` renders `PageNotFound`, though a static router never reaches it - unknown addresses are `UnknownAddress`'s |
| Layout | `Shared/MainLayout.razor` | `div.layout` → `nav.sidebar` (brand bar - the device icon `/admin/icon/large.png` and the name, `NavMenu`, `div.sitefoot` copyright) + `main.content` wrapping `@Body` in an `ErrorBoundary` whose error content is a bad `Notice` linking to Settings |
| Phone menu | `Shared/MainLayout.razor` | `details.menubutton` > `summary` in the brand bar - an empty disclosure whose `[open]` shows `.nav` (`.sidebar:has(...)`), so the menu opens and closes without JavaScript and is announced as expanded or collapsed; hidden on a wide screen |
| Navigation | `Shared/NavMenu.razor` | `ul.nav` of `NavLink`s; `li.sub` marks the indented sub-items; *Add files* appears only while uploads are accepted; the last item, `li.themeswitch`, is a plain `form` posting to `/admin/theme` (`AdminThemeController` in the Host) with a hidden `returnUrl` - the current page as rendered, which the controller uses only when the `Referer` is missing or refused - and three `button[name=theme]` *System* / *Light* / *Dark* (`value` `system` / `light` / `dark`), the one in force `aria-pressed="true"` |

## Pages (13, and the catch-all)

Render mode: **I** = `InteractiveServer` (a SignalR circuit), **S** = static server rendering. Base:
**APB** = `AdminPageBase` (cancellation, the database gate and the `Message` shown by `Notice`).

| Route | File | Mode | Base | `h1` (PageHeader title) | Panel headings | Shared components used |
|---|---|---|---|---|---|---|
| `/admin` | `Dashboard` | I | APB | Dashboard | Server; Memory; Recently served files; Library | Notice, PageHeader, Panel, StatGrid, StatTile |
| `/admin/library`, `/admin/library/{DirectoryId}` | `Library` | I | APB | Library (*Folder not found* for an unknown folder, answering 404) | This folder (c, `ProcessingActions`, inside a folder only); Folders (c); Files (c); Recently added (c); an unheaded *Nothing here yet* panel when there are no folders, files or recent files | CheckField, CollapsiblePanel, FileList, FolderList, Notice, PageHeader, PageNotFound, Panel, ProcessingActions, ShowMore |
| `/admin/library/search/folders` | `SearchFolders` | I | APB | Search folders | (SearchPanel) | FolderList, FormField, PageHeader, SearchPanel |
| `/admin/library/search/files`, `/admin/library/search` | `SearchFiles` | I | APB | Search files | (SearchPanel) | FieldPair, FileList, FormField, PageHeader, SearchPanel |
| `/admin/preview/{FileId}`, `/admin/preview/{DirectoryId}/{FileId}` | `Preview` | I | APB | the file's title (*Preview* when the file is gone) | the player (unheaded, `Class="player"`); This file (c, `ProcessingActions`); File (`MediaFileFacts`, holding *Change file type* (c) from `FileTypeEditor`); Video; Audio · N track(s); Subtitles; Subtitle files (`SubtitleEditor`); All metadata · N tag(s) | DataTable, FileTypeEditor, MediaFileFacts, MetaList, MetaRow, Notice, PageHeader, Panel, ProcessingActions, SubtitleEditor |
| `/admin/photo/{FileId}`, `/admin/photo/{DirectoryId}/{FileId}` | `Photo` | S | APB | Photo | - | PageHeader, Panel |
| `/admin/upload` | `Upload` | S | - | Add files | What was uploaded (after an upload, above the form, with a bad Notice when it was refused); Choose the files | DataTable, FormField, Notice, PageHeader, Panel |
| `/admin/cache` | `FileCache` | I | APB | Recently served files | (pinned stats); Files in memory (N) | Notice, PageHeader, Panel, Scroller, StatGrid, StatTile |
| `/admin/settings` | `Settings` | I | - | Settings | Server; Library; Uploads; Previews; File types (c); Subtitle types (c); Recently served files (c); Compatibility (c); Database (c) | CheckField, CollapsiblePanel, ExtensionMapEditor, FormField, Notice, PageHeader, Panel, SubtitleTypeEditor |
| `/admin/settings/temporary` | `TemporarySettings` | I | - | Temporary settings | Show temporarily hidden folders; Show where each value comes from; Television traffic | Notice, PageHeader, Panel |
| `/admin/maintenance` | `Maintenance` | I | APB | Maintenance | Look for changes now; Removals held back; Rebuild details and previews; All metadata read from files; Subscriptions; Rebuild from scratch; Server | ConfirmActionPair, DataTable, MetaList, MetaRow, Notice, PageHeader, Panel, Provenance |
| `/admin/help` | `Help` | S | - | Help | thirteen topic panels, from *What this server is* to *Where things are kept* | PageHeader, Panel |
| `/admin/about` | `About` | S | - | About | This server; What your televisions are told; Assemblies · N loaded; Copyright; Getting started | DataTable, MetaList, MetaRow, PageHeader, Panel |
| `/admin/{*path}` - every other admin address, malformed ids included | `UnknownAddress` | S | - | Not found (404) | - | PageNotFound |

(c) = a `CollapsiblePanel`; the others are `Panel`s. Page files live in `src/DlnaServer.Admin/Pages/`.

**Native elements a page draws itself**, outside any shared component - the places a reskin has to style
directly:

| Page | Elements and classes |
|---|---|
| Library | `p.crumbs`, `a.button`, `.divider` |
| Preview | `p.crumbs`, `a.button`, `video`, `audio`, `img.cover`, `.photo` / `.photozoom` image viewer, `.lightbox.modal[role=dialog]` (`.lightboxbar`, `.lightboxstage`, `.lightboxtitle`, `.zoomlevel`, `.lightboxclose`), `.downloads`, `details.tagdump` / `.tagvalue`, `td.num` |
| Photo | `p.crumbs`, one `img.photopage` |
| SearchFiles | `.searchform`, eight `select`s (`select.multi` for the two language lists), `input[type=date]` and numeric text boxes, `.empty` |
| SearchFolders | `.searchform` |
| Settings | three `textarea`s, `.checks` / `.checkrow` / `.verdict` for the folder checks, `.advanced-heading`, `button.primary`, `.savebar` (Save, Discard and the result, stuck to the foot of the screen; `scroll-padding-bottom` keeps a focused field clear of it, and the message is capped at 30vh) |
| Upload | the one plain `<form method="post" enctype="multipart/form-data">`, `select` (or a hidden `input`) for the source folder, `input#subFolder`, radio buttons, `input#files[type=file]`, `.checks`, `details.tagdump[open]` |
| FileCache | `Virtualize` over the served paths, `button.danger` |
| Maintenance | `.paths` |
| TemporarySettings | two `input[type=number]` minute boxes and the `input#blockHours` hours box, each inside `.actions` |
| About | `details.tagdump` / `.tagvalue` (a native fold, because the page is static) |

## Shared components (`Shared/`, 29)

Files = how many pages and components use it. Required parameters are in **bold**.

| Tag | Description | Parameters | Root markup | Files | Used by |
|---|---|---|---|---|---|
| `<Panel>` | Bordered section with an optional `h2` heading | Heading, HeadingContent, Class (`pinned`, `player`), ChildContent | `div.panel` > `h2` | 15 | About, Dashboard, FileCache, Help, Library, Maintenance, Photo, Preview, Settings, TemporarySettings, Upload, FileList, MediaFileFacts, PageNotFound, SubtitleEditor |
| `<PageHeader>` | Page title and standfirst; its `h1` is the navigation focus target | **Title**, ChildContent | `h1` + `p.lede` | 14 | every page, PageNotFound |
| `<Notice>` | One-line result message; renders nothing when empty. An action's result goes directly under the buttons that caused it, in their panel; only a failure while the page loads goes at the top | IsBad, Message, ChildContent | `div.notice.ok` / `div.notice.bad` | 12 | Dashboard, FileCache, Library, Maintenance, Preview, Settings, TemporarySettings, Upload, FileTypeEditor, MainLayout, ProcessingActions, SubtitleEditor |
| `<DataTable>` | Table with a header row; caller supplies the `th` cells and the `tr` rows | **Columns**, ChildContent | `table` > `thead` + `tbody` | 7 | About, Maintenance, Preview, Upload, ExtensionMapEditor, SubtitleEditor, SubtitleTypeEditor |
| `<FormField>` | One labelled control in fixed order: label, control, error, hint, restart note | **Label**, For, ChildContent, Error, Hint, Restart | `div.field` > `label` … `.error` | 6 | SearchFiles, SearchFolders, Settings, Upload, FileTypeEditor, SubtitleEditor |
| `<CollapsiblePanel>` | Panel whose body folds away behind a heading button | **Heading**, ChildContent, Footer, Summary, Pinned, StartCollapsed | `div.panel.collapsible[.pinned][.is-collapsed]` > `h2` > `button.collapse-toggle[aria-expanded]` (`.chevron`, `.collapse-summary`) | 5 | Library, Settings, FileTypeEditor, ProcessingActions, SearchPanel |
| `<Provenance>` | Says where a value came from, on hover; inert unless the Temporary-settings period runs | Source, ChildContent | `span.tech[tabindex=0][data-tech]` | 5 | Maintenance, MediaFileFacts, MetaRow, ShowMore, StatTile |
| `<MetaList>` | Definition list of label-and-value facts | ChildContent | `dl.meta` | 4 | About, Maintenance, Preview, MediaFileFacts |
| `<MetaRow>` | One `dt`/`dd` pair inside a MetaList | **Label**, Source, ChildContent | `dt` + `dd` | 4 | About, Maintenance, Preview, MediaFileFacts |
| `<Scroller>` | Box that scrolls its own content instead of the page | ChildContent | `div.scroller[tabindex=-1]` | 3 | FileCache, FileList, FolderList |
| `<CheckField>` | Checkbox with its own text, no heading above it | **Label**, Value, ValueChanged, Hint, Restart, Disabled | `div.field` > `label` > `input[type=checkbox]` | 2 | Library, Settings |
| `<FieldNotes>` | The hint and restart notes under a control | Hint, Restart | `div.hint`, `.restart` | 2 | CheckField, FormField |
| `<FileList>` | Grid of thumbnail cards, optionally scrolling | **Files**, DirectoryId, Scrolling, EmptyMessage | `div.tiles` of `MediaTile`, in a `Scroller` when Scrolling; with no files, EmptyMessage in a `Panel` (nothing when it is unset) | 2 | Library, SearchFiles |
| `<FolderList>` | Virtualized scrolling list of folder links | **Folders**, ShowPath, EmptyMessage | `Scroller` > `ul.folders` of `Virtualize`d rows, a `div.muted.paths` under each name when ShowPath | 2 | Library, SearchFolders |
| `<MediaFileFacts>` | The facts about one media file - kind, size, duration, streams | **File**, Compact, Heading, Actions | `div.muted.facts` / a Panel | 2 | Preview, MediaTile |
| `<ProcessingActions>` | Bulk discard/restore actions over one file or a folder tree, shut by default | **Scope**, Heading, ChildContent, OnCompleted | CollapsiblePanel > `.actions` | 2 | Library, Preview |
| `<SearchPanel>` | Pinned collapsible filter box with Search, Reset and the result count | **Filters**, Summary, HasSearched, IsRunning, ResultCount, Limit, OnSearch, OnReset | CollapsiblePanel > `.actions` > `button.primary` | 2 | SearchFiles, SearchFolders |
| `<StatGrid>` | Grid laying out a row of StatTiles | ChildContent | `div.grid` | 2 | Dashboard, FileCache |
| `<StatTile>` | One labelled figure; `IsOverTarget` colours it as a warning | **Label**, Source, IsOverTarget, ChildContent | `div.stat` > `.label` + `.value` | 2 | Dashboard, FileCache |
| `<ConfirmActionPair>` | One or two irreversible actions, each armed by a first click and confirmed or cancelled by a second; without a SecondLabel it is a single confirmable button | **FirstLabel**, **FirstConfirmLabel**, OnFirst, SecondLabel, SecondConfirmLabel (required with SecondLabel - rendering throws without it), OnSecond, Disabled, OnArmed | `div.actions` > `button.go` / `button.stop` | 1 | Maintenance |
| `<ExtensionMapEditor>` | The file-type map, one editable row per extension | **Rows** | DataTable rows, `.checkrow`, `button.stop` | 1 | Settings |
| `<FieldPair>` | A from/to pair of filters kept on one grid row | ChildContent | `div.fieldpair` | 1 | SearchFiles |
| `<FileTypeEditor>` | Corrects one file's MIME type and compatibility profile | **File**, OnCompleted | CollapsiblePanel, `button.primary` | 1 | Preview |
| `<MediaTile>` | Thumbnail card for one media file | **File**, **Href** | `a.tile` (`.kindbadge`, `.kindicon`, `.subbadge`, `.noimg`, `.caption`) | 1 | FileList |
| `<NavMenu>` | The sidebar navigation, ending in the theme switch | - | `ul.nav` | 1 | MainLayout |
| `<PageNotFound>` | An address that leads nowhere, inside the layout; sets 404 while prerendering and logs it | Title (default *Not found*), **ChildContent** | PageHeader + Panel | 3 | Library, UnknownAddress, Routes |
| `<ShowMore>` | "Showing N of M" and the button fetching the next page; nothing once all are shown | Shown, Total, **Noun**, Source, Disabled, OnMore | `p.muted` + button | 1 | Library |
| `<SubtitleEditor>` | The subtitle and lyrics files linked to one media file, and how to change them | **File**, OnCompleted | Panel, `.checks` / `.checkrow`, `.verdict`, `.missing` | 1 | Preview |
| `<SubtitleTypeEditor>` | The subtitle types, one editable row per extension | **Rows** | DataTable rows, `.checkrow`, `button.stop` | 1 | Settings |

`MainLayout` is the layout (see *Shell*) and is used by nothing else.

## Non-visual building blocks

| Type | File | What it gives a page |
|---|---|---|
| `AdminPageBase` | `Components/AdminPageBase.cs` | Circuit-lifetime cancellation, the one-call-at-a-time database gate, and `Message` for `Notice`; a database failure becomes a bad message instead of reaching the error boundary |
| `LibraryCountsCache` | `Components/LibraryCountsCache.cs` | The Dashboard's library counts, shared by every open Dashboard and kept until the library changes; one recount at a time |
| `HiddenFolderKey` | `Components/HiddenFolderKey.cs` | The hidden-folder list as one comparable string, joined again only when the list is replaced - what the Dashboard and *Recently added* compare per tick |
| `MimeOptions` | `Formatting/MimeOptions.cs` | The file-type dropdowns' value/label pairs, built once - the Settings file-type map, *Exact file type* on Search files, and the file-type editor |
| `IAdminUrls` / `AdminUrls` | `Routing/` | Every admin link a page builds - library folder, preview, photo, the media file, its subtitles, a thumbnail |
| `IMediaFormatter` / `MediaFormatter` | `Formatting/` | Sizes, durations, bitrates, numbers, times, dates and the media kind as the pages print them |
| `BrowserPlayback` | `Playback/BrowserPlayback.cs` | Whether a browser can be expected to present a file, judged by its container - decides the Preview page's player |
| `AdminTheme` | `AdminTheme.cs` | The theme cookie's name and its three values, and which theme a cookie value forces - read by `App.razor` and `NavMenu`, written by the Host's `AdminThemeController` |
| `Copyright` | `Copyright.cs` | The copyright line, in one place - the sidebar foot in `MainLayout` and the *Copyright* panel on About |
| `ExtensionMap`, `SubtitleTypeMap` (+ row types) | `Configuration/` | The editable rows behind the two map editors on Settings |

## What the UI tests hold on to

`tests/DlnaServer.UiTests` drives these pages in headless Chrome against the real Host. It selects on text
and structure, never on a styling class, so a reskin is free to change classes - but **these must survive**:

| Hook | Where | Test |
|---|---|---|
| The page's first `h1` carries the title in the *Pages* table | every menu page, and Preview (the file's title) | `AdminPagesTest`, `LibraryPagesTest` |
| `link[rel='stylesheet']` resolves on the admin port | `App.razor` | `AdminPagesTest` |
| Every menu route has a displayed `nav a[href=…]`, and the *Search folders* one opens that page; no `/admin/upload` while uploads are off | `NavMenu` | `AdminPagesTest` |
| Links inside `main` keep their `href` prefix (`/admin/library/`, `/admin/preview/`, `/admin/photo/`) and the folder or file name as their text, and are displayed | `FolderList`, `MediaTile`, Preview | `LibraryPagesTest`, `SearchPagesTest` |
| Folder link text is the folder name as its own text node (`normalize-space(text())`) | `FolderList` | `SearchPagesTest` |
| `a` with the text *Back to folder* and *Download* | Preview | `LibraryPagesTest` |
| `input#name`, `button` *Search* and *Reset* inside `main` | SearchFiles, SearchFolders (`SearchPanel`) | `SearchPagesTest` |
| `input#modelName` and `button` *Save*, then a result containing *Saved.* - shown only when the saved settings were reloaded and are in use; a save the server could not apply says *Saved to the settings file, but* in a bad `Notice` | Settings | `SettingsPagesTest` |
| `dt` *Model* followed by its `dd` | About (`MetaRow`) | `SettingsPagesTest` |
| A panel's `h2` is a direct child of the panel, so `//h2[…]/..` reaches its buttons | `Panel` | `MaintenancePageTest`, `SettingsPagesTest` |
| *Server* panel: *Restart server* → *Confirm restart* / *Cancel*, and *Stop server* still offered beside it | Maintenance (`ConfirmActionPair`) | `MaintenancePageTest` |
| *Removals held back* panel: *Allow the next scan to remove them* → *Confirm*, then a notice containing *may remove past the limit, once*, and the panel's only `button` | Maintenance (`ConfirmActionPair`, `Notice`) | `MaintenancePageTest` |
| *Show temporarily hidden folders* panel: *Show now* / *Hide now* | TemporarySettings | `SettingsPagesTest` |
| *Television traffic* panel: *Block* → *Unblock now*, and a `p` starting *Blocked until* while blocked | TemporarySettings | `SettingsPagesTest` |
| "Uploading is switched off" in `main` and no `input[type='file']` while uploads are off | Upload | `UploadPageTest` |
| The page source does not contain *Something went wrong on this page* - the error boundary's text; reworded, that check passes vacuously | `MainLayout` (`ErrorBoundary`) | `AdminPagesTest` |
| `nav form[action='/admin/theme'] button[value=system|light|dark]`, `html[data-theme]` and `body`'s computed background (`#0d0b16` dark, `#f4f7f8` light); `button[aria-pressed]` | `NavMenu`, `App.razor`, `admin.css` | `ThemeSwitchTest` |
| No error in the browser console; an interactive page logs `blazor.web.js`'s *WebSocket connected* once its circuit attaches | every page; `App.razor` loads `blazor.web.js` | every fixture's tear-down; `AdminPagesTest`, `LibraryPagesTest` and the Settings save in `SettingsPagesTest` wait for the circuit |

## The stylesheet

`wwwroot/admin.css` is the only stylesheet. Every colour is a token on `:root` and every dark value is redefined in a dark block held twice ([ADR 0057](ADR/0057-admin-theme-chosen-per-browser-by-cookie.md)) - under `@media (prefers-color-scheme: dark)` as `:root:not([data-theme=light])`, and as `:root[data-theme=dark]` for a browser that chose Dark - which `AdminCssDarkThemeTest` keeps identical, as it keeps `prefers-color-scheme` to that one media query; `:root[data-theme=light]` only sets `color-scheme: light`. `.themeswitch` draws the menu's three theme buttons as small keycaps, the chosen one in the current menu item's `--band` / `--band-ink` / `--band-edge` with `--keycap-pressed`, so it adds no colour. The light colours come from the server's own icons ([ADR 0039](ADR/0039-admin-colours-and-shape-come-from-the-device-icon.md)), the dark theme's violet-plum surfaces and every shape from [ADR 0056](ADR/0056-admin-dark-theme-and-shapes-follow-a-plum-keycap-style.md), which also holds both themes' contrast table. Colour tokens: `--sky`, `--amber`, `--navy` (the icons' own colours), `--ink`, `--heading` (`h1`, `h2`, the server's name), `--muted`, `--line` (dividers), `--edge` (control borders, 3:1), `--panel` (solid surfaces), `--panel-top` / `--panel-bottom` (the card and sidebar gradient), `--card-edge`, `--field` (input ground), `--ground` / `--ground-image` (the page; the image is a radial gradient in dark, `none` in light), `--accent`, `--primary` / `--on-primary` / `--primary-edge` (the primary button), `--band` / `--band-ink` / `--band-edge` (the current menu item), `--warn`, `--go`, `--stop`, and the dark-only `--glow` / `--band-glow`. Shape tokens: `--font` (the system Trebuchet MS stack, 15px/1.5), `--radius` (cards and tiles, 14px; 12px for a card on a phone), `--radius-control` (buttons, inputs, menu items, 10px), `--shadow` (the card shadow), `--keycap` / `--keycap-pressed` (every button: a lit edge and a lip, sinking 1px on `:active`; disabled buttons, `.collapse-toggle` and `.photozoom` carry none). `.stat .label`, `th` and `dl.meta dt` are the uppercase spaced labels (`.08em`, `.04em` for `dt` on a phone), and the server's name at the top of the sidebar (`.brand`) is uppercase and spaced too, by the maintainer's decision - never `h1`, a button or running text, because the UI tests read `h1` and the Upload page's `main` with `.Text`. A new light colour comes from the icons, a new dark one from ADR 0056's table. `:focus-visible` draws one accent outline everywhere, and the hover colour transitions and the press are animated only under `prefers-reduced-motion: no-preference` - under `reduce` the colours change at once and the press is still a 1px step, just not animated. The file input's own button (`::file-selector-button`) is drawn as a button too: weight 700, the button gradient and `--keycap`, with no press. `button.danger` is outlined in `--warn` at rest and tinted on hover; the three filled buttons (`primary`, `go`, `stop`) darken by `filter: brightness(.9)` on hover. A provenance tooltip (`.tech::after`) is anchored under its value with CSS anchor positioning and flips - or, on a phone, spans the screen under the value - to stay on screen; without anchor positioning it is a bar at the foot of the screen. On a phone a `.tagdump` table stacks each row's cells. **A modal overlay carries `.modal`**: while one is on the page, `.layout:has(.modal)` hides everything else (`visibility`, which the overlay turns back on for itself), so Tab and a screen reader stay inside the overlay - no JavaScript, nothing for the page to undo. The photo viewer uses it; a new modal adds the class, and must not need the page visible behind it.

Breakpoints: `max-width: 760px` is the phone layout (sidebar becomes a top bar, `.sitefoot` hidden, menu behind `details.menubutton`), `min-width: 761px` the wide one, and `max-width: 1200px` narrows the statistics grids. `Virtualize` positions rows by a fixed `ItemSize`, so the row heights `FolderList` and FileCache pass must match what the stylesheet draws - `.folders a` (padding, border, the body's 15px/1.5) and `th, td` padding with `.paths` decide them; measured after the 2.0 restyle at 41.5 (Library folder) and 59.5 (folder search), and again unchanged after the ADR 0056 restyle, whose font change keeps the 15px body and its unitless 1.5 line height. FileCache's served-paths row is 33 at every width, because `.scroller table.paths td` pins its padding and line height against the phone layout's narrower `th, td`.
