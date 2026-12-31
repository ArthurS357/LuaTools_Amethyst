namespace LuaToolsGui.Resources;

/// <summary>One released version and what changed in it.</summary>
/// <param name="Version">Bare version, e.g. "1.5.4": matches <c>AppVersion.Current</c> for this build.</param>
/// <param name="Released">Release date, ISO-formatted for display.</param>
/// <param name="Summary">One line on the theme of the release.</param>
/// <param name="Highlights">The handful of changes worth surfacing in-app.</param>
public sealed record ChangelogEntry(
    string Version, string Released, string Summary, IReadOnlyList<string> Highlights);

/// <summary>
/// The in-app changelog shown on the About page.
///
/// <para>
/// Compiled in rather than read from <c>docs/CHANGELOG.md</c> or fetched at runtime. The markdown file is
/// the full engineering record and is not guaranteed to ship next to the binary; the network is not
/// available to a user who is offline, behind a proxy, or simply checking what they just installed. A
/// static list has neither failure mode: there is nothing to parse, nothing to download, and nothing
/// that can render as an error where a version history should be.
/// </para>
///
/// <para>
/// Deliberately a SUMMARY: a few lines per release, newest first. The exhaustive per-change record stays
/// in docs/CHANGELOG.md, which this must not try to replace.
/// </para>
/// </summary>
public static class Changelog
{
    /// <summary>Newest first. Keep in step with docs/CHANGELOG.md and the csproj &lt;Version&gt;.</summary>
    public static IReadOnlyList<ChangelogEntry> Entries { get; } =
    [
        new("1.11.4", "2026-12-30",
            "Maintenance release for Steam 11.36.18.21: the engine pin moves to AmethystTool v1.8.6, clearing the AppInfo cache handles Steam's new folder layout, and dates no longer follow the interface language.",
            [
                "Engine v1.8.6 (from v1.8.4): lua games no longer fail with \"Invalid content configuration\" on Steam 11.36.18.21. Update it on the Extensions page; updating the app does not replace an installed AmethystTool.",
                "Also in the engine, from v1.8.5: Debug logs no longer record keys, tokens or tickets, a fetched pattern file is written through a temporary file, and a .lua is closed before its script runs.",
                "Clear content cache (AppInfo): Steam's new appcache\\appinfo folder is moved to appcache\\luatools-backup, as the older appinfo.vdf still is. The newest backup of each kind is kept.",
                "Launch options: on the new cache format the editor says it is not supported and writes nothing, instead of failing silently.",
                "Dates in backup names, log lines and the daily download count no longer follow the interface language (Thai wrote year 2569; Danish, Finnish and Indonesian wrote times with '.', which hid those lines from the Activity Center). Older dotted lines are read again.",
                "No new network request, settings.json untouched.",
            ]),
        new("1.11.3", "2026-12-22",
            "Maintenance release: updating the engine keeps the amethysttool.toml settings you changed, a live lua held open is retried, and the log masks more of what the engine writes.",
            [
                "Engine update: [compatibility] denuvo_aliases, [shadow] record and auto_migrate, [log] level, [manifest] url, failover and url_template, [remote] url_template and [lua] paths are kept when you changed them. [donate], [stats], timeouts, [cache] and [http] still come from the new release.",
                "If your amethysttool.toml still has url = \"opensteamtool\" (from before engine v1.3.0), it is now kept too. That server stopped serving manifests for games the account does not own: change it to \"wudrm\" or \"steamrun\" by hand.",
                "amethysttool.toml editing: quoted table and key names are recognised, a value spread over several lines is replaced whole and [[section]] is refused, so the app does not write a repeated table that the engine rejects.",
                "Live lua held open: switching a build or saving in the editor retries for up to 370 ms. If it is still held, the old file stays whole and the error is logged.",
                "Logs also mask spdlog hex dumps (with offset), decimal tokens, \\xAA byte runs, CD keys, the LegacyKey line and amethysttool:// URIs; manifest file names, SHA-256, GUIDs and IDs stay readable.",
                "No new network request, settings.json untouched.",
            ]),
        new("1.11.2", "2026-12-22",
            "Maintenance release: re-applying a Denuvo fix no longer loses the originals, files in use are left intact instead of half written, and screen readers now hear the name of each list row.",
            [
                "Denuvo fixes: applying a fix again keeps the record and backups of the earlier apply, so Revert still restores the original game files. If you re-applied a fix on 1.11.1 or earlier, run Verify integrity of game files in Steam.",
                "Files in use: Denuvo fixes, the live lua, opensteamtool.toml and the Millennium plugin config are written through a temporary file with no in-place fallback. A file held by another program is left as it was and logged.",
                "Steamless swaps the unpacked exe in with a single rename, so a held file no longer leaves a game without its exe, and every failed exe is logged.",
                "Screen readers: rows in Manage, Depots, Fixes, Downloads, save backups, launch options, launch overrides and DLC depots are announced by their own text instead of an internal type name.",
                "Steam store bridge: one 10 second limit covers connecting, sending and receiving, and accented text in a long reply is no longer garbled.",
                "Stability: a page that fails to load logs the error instead of closing the app, also when the stplug-in folder disappears while it is being read.",
                "Logs keep depot manifest file names readable; keys and tokens stay masked.",
                "Installer: the app icon and the name \"LuaTools Amethyst\" are back on Setup and Update, which 1.11.1 shipped without.",
                "No new network request, settings.json untouched.",
            ]),
        new("1.11.1", "2026-12-17",
            "Hotfix: pins the AmethystTool v1.8.4 engine, which fixes Steam stopping at startup with \"Failed to load steamui.dll\" on Steam 11.34.72.15.",
            [
                "Engine: AmethystTool v1.8.4 is now the pinned engine (SHA-256 DBE24BE7...AF4A3204). Its dwmapi.dll proxy forwarded every export to itself, so the new steamui.dll of Steam 11.34.72.15 could not load; it now forwards to the system library.",
                "Update the engine on the Extensions page: updating the app does not replace an installed AmethystTool.",
                "Nothing else changes: no new feature, no new network request, settings.json untouched.",
            ]),
        new("1.11.0", "2026-12-09",
            "Public release: everything since 1.10.5 (the 1.10.6 to 1.10.8 internal builds): the AmethystTool v1.8.3 engine, one Games hub, an offline vault browser, batch save backups, an Activity Center, a Depots comparator, engine tools and a Ctrl+P command palette.",
            [
                "Last big feature release: from here on LuaTools Amethyst is in maintenance and gets only bug, security and Steam compatibility fixes.",
                "Vault: a fourth Games tab lists every package in your offline manifest vault, with search, filters (archived, complete, lua only) and one-click reinstall that asks before replacing a lua that is already installed.",
                "Saves: back up the saves of every installed game at once from Manage or Settings, see when a game's saves were last backed up, and turn on Snapshot before changes to back up saves and keep the current lua before a Fix or a Depots preset switch.",
                "Activity Center: a title bar button opens a timeline of recent backups, installs, removals, health scans and errors with a category filter, and exports a sanitized diagnostic .txt that stays on your computer.",
                "Depots: Compare shows what a preset or your vault copy adds, removes or changes against the active lua, and Esc closes it before leaving the game.",
                "Mode: choose the engine log level (info, debug or trace), written only to [log] level in amethysttool.toml, and check every installed lua against the v1.8.3 sandbox offline.",
                "Ctrl+P opens a command palette for pages, quick actions and installed games (Manage or Depots), driven by the arrows, Enter and Esc.",
                "Final checks: a game whose saves fail no longer stops the batch, the Activity Center files per-game failures under Errors, the Vault tab reads the vault when Ctrl+P opens it, and an engine log level the selector does not offer is shown as the file has it.",
                "No new network request.",
            ]),
        new("1.10.8", "2026-12-09",
            "Internal build: unifies Add, Manage and Downloads into one Games hub with segmented tabs.",
            [
                "Games page: Add, Manage and Downloads now share one Games entry on the sidebar with three segmented tabs at the top, in that order, keeping your active search, filters, page and download queue intact when switching between them.",
                "Downloads tab badge: shows the live count of queued and active downloads right on the Downloads tab button.",
                "Hide header: a button at the top right of Games and Extensions hides the title, subtitle and tabs down to one line that names the open tab, giving that height to the list below. One click brings it back, and each page remembers your choice.",
                "Manage: search, filters, Launch overrides and Refresh share one row, and a game installed or removed while the library is being read shows up without pressing Refresh.",
                "Shortcuts and deep links preserved: sidebar shortcuts move to Ctrl+1..6 (Ctrl+, stays Settings), Ctrl+K focuses search in the active Games sub-panel (or jumps to Add), F5 / Ctrl+R refreshes Downloads and Manage, Ctrl+V still pastes files on Add, and Esc closes overlays and the Manage detail flyout first.",
                "All internal redirects (Home quick actions, queued Downloads links, Builds Manage button, Manage Update, and luatools:// links) open Games directly on the matching tab.",
                "No new network request.",
            ]),
        new("1.10.7", "2026-12-09",
            "Internal build: a functional hardening pass. Two installs can no longer collide, and Home, Manage and the Start with Windows switch now match what really happened.",
            [
                "Add page: when two downloads replace games that are already installed, the confirmation opens one at a time, each under its own game's name. Before, the second took over the first one's dialog and left it waiting forever.",
                "Cancelling one of those downloads closes only its own dialog, and a download cancelled while it waits for its turn is declined.",
                "Plugin: installing, switching the source and uninstalling now run one at a time. If another of them is still running you get a notice instead of two of them writing the same Steam files, and the automatic update simply tries again on the next Steam start.",
                "The log no longer fills with \"CEF bridge: drain pass failed\" while a store tab reloads.",
                "Removing a game from the store page, or with Remove game on Depots, now refreshes Home and Manage by itself.",
                "Start with Windows: if Windows refuses the change, the switch goes back and a notice says why, instead of staying on with nothing registered. A saved \"on\" whose entry went missing is registered again when the app starts.",
                "AmethystTool v1.8.3 is the pinned engine: it installs only when the archive matches the compiled-in SHA-256 9D50836A...6B368BB467. Update the engine on the Extensions page.",
                "The manifest screen follows the v1.8.3 lua sandbox: a lua that names collectgarbage, xpcall, __gc or __close is refused, and an addappid key that is not 64 hex digits (which the engine drops) is written to the log.",
                "No new network request.",
            ]),
        new("1.10.6", "2026-12-08",
            "Internal build: the manifest backup now tells you when it saves a game, and catches up on backups it missed.",
            [
                "A short notice confirms when the backup of a newly installed or changed game is saved. An unchanged game stays silent, and a failure still warns you.",
                "When the app starts it runs one background backup pass over your installed games, after first-run setup and the startup Steam check. It speaks only if something new or changed was saved.",
                "If the backup drive is offline, the app waits for it and catches up when it comes back. At startup this is only written to the log.",
                "Because of the catch-up pass, a lua you edited or switched in Builds is saved to the vault the next time the app starts, as pressing Back up already did.",
                "Every full backup now writes its totals to the log.",
                "Verify no longer reports Steamworks Common Redistributables (228980) as an installed game without a backup, and the App IDs of games that really are missing are written to the log.",
                "No new network request.",
            ]),
        new("1.10.5", "2026-12-07",
            "Public release: everything since 1.10.0 (the 1.10.1 to 1.10.3 internal builds): the AmethystTool v1.8.1 engine, a redesigned Add page and Settings, an offline health scan, and a security, performance and accessibility pass.",
            [
                "AmethystTool v1.8.1 is pinned to its SHA-256 79B47DE9...2A368ADB. Update the engine on the Extensions page. Its lua sandbox has no os, io, package, debug, require, load, dofile or loadfile, and only your own manifest.lua gets http_get, http_post and the fetch_manifest_code callbacks.",
                "The manifest screen refuses any lua that names those four engine functions or reaches for os, io, package, debug, load or loadstring, also when a comment, an escaped line break or a split call tries to hide it.",
                "Add page redesign: a top sellers spotlight, ‹ › pagers, a search box that shows the detected mode (App ID, Steam link or game name), and badges for games already installed or in your offline vault.",
                "Settings redesign: Hubcap and Discord cards on General, option cards for DNS fallback and manifest backup mode, separate Steam and Saves cards, and one row per action in Backup & Maintenance.",
                "FastFetch is off unless you turn it on: first-run setup no longer enables it, and a luatools://install link downloads that one game without changing your setting. If an earlier version already turned it on, it stays on until you switch it off in Settings.",
                "Offline health scan: checks Steam's binaries, the AmethystTool files and recent engine logs on startup and on demand, with nothing sent anywhere.",
                "Security: loopback-only plugin bridge, a size limit and JSON checks on the local API, stricter mirror and zip handling, bounded luatools:// App IDs, better masking in logs, and no plain text Hubcap key left in settings.json.bak.",
                "Faster and steadier: Restart Steam no longer freezes the window, hidden spinners stop animating, and fewer files are hashed in Builds.",
                "Accessibility and layout: keyboard and screen reader support for game tiles and dialogs, 4.5:1 text contrast in all four palettes, narrow windows that wrap instead of clipping, uniform cards in Manage and Depots, and a tidier Depots game header.",
                "Steam no longer keeps the app's install folder open, a failed update check says so, and the interface text drops long dashes in every language.",
                "No new network request.",
            ]),
        new("1.10.3", "2026-12-07",
            "Internal build: closes the last gaps of the security, performance and accessibility audit, and cleans up the punctuation of the interface and release notes in every language.",
            [
                "Narrow windows: the Manage toolbar, the depot header, the Add sources, the download rows and the backup list now move their buttons under the text or tighten their columns instead of clipping.",
                "Game covers follow the rounded corners of their cards, and Manage shows the same loading and empty states as the other pages.",
                "Ctrl+K on a game's build page focuses the depot search, F5 or Ctrl+R on Extensions checks for updates, and the remaining unnamed inputs now have a name for screen readers.",
                "A luatools:// link is only accepted with an App ID between 1 and 4294967295.",
                "Logs also mask your user folder when it is written with forward or doubled slashes, plus the local API token and decryption keys; Explorer and the restart helper start from their full Windows path.",
                "When the local API has to repair its URL reservation, an old reservation open to Everyone is removed before the one for your account is created.",
                "The manifest screen recognises the addtoken and seteticketurl directives.",
                "Less work in the background: build badges only read a game's lua when it has saved builds, the health scan only hashes files it has something to compare with, and Clear filters refreshes the list once.",
                "No new network request.",
            ]),
        new("1.10.2", "2026-12-06",
            "Internal build: adds an offline local health scan (AmethystTool × Steam), redesigns the General, Install & Network and Backup & Maintenance settings, keeps FastFetch off unless you turn it on, and closes a pre-release security, performance and accessibility audit.",
            [
                "Local health scan (100% offline): checks steam.exe and steamclient64.dll against your saved local baseline in health-baseline.json, verifies AmethystTool v1.8.1 payload and tools/ binaries (version_pin.exe, pattern_migrate.exe), and scans recent engine logs for hook, signature or Lua sandbox failures.",
                "Runs in the background on startup (opening the completion pop-up automatically when Steam updates or a failure is found, or always when enabled in Maintenance) and on demand via Check health now in Settings → Backup & Maintenance.",
                "Hubcap card: a status pill (Active, Expiring soon, Expired or No key configured), the days left, the exact expiry date and today's quota (used / limit) with its bar, above Refresh, Replace key and Clear. A replacement key is checked before it is saved, and the old one keeps working until then.",
                "Account card: your Discord avatar with an accent ring and a session dot, your name and e-mail, a Discord · Connected badge and Sign out; as a guest, one Sign in with Discord button and the /login code box.",
                "Language shows the active code (PT-BR, EN...) as a badge and each option with its native name and code; Start with Windows and Minimize to tray get their own icon rows.",
                "FastFetch is off by default and says so. A luatools://install link no longer turns it on for good: it downloads that one game and leaves your setting as it was. The first-run \"Apply recommended settings\" installs AmethystTool and no longer turns FastFetch on.",
                "Install & Network: DNS fallback (Cloudflare DoH) as three option cards, Steam and Saves in separate cards (the Steam path shows whether it was detected from the registry or set by you), and each custom save folder as a row with its AppID, the trimmed path (full path on hover) and Remove.",
                "Backup & Maintenance: the manifest backup mode as option cards with the active mode in the header, the vault folder and the custom source with their trimmed path and an Open button, and every action (back up, verify integrity, export index, import folder, Clear Content Cache (AppInfo), backup cleanup) on one row: icon, text, buttons on the right, which drop under the text in a narrow window.",
                "Security hardening: the local API's URL reservation runs the System32 netsh for your own account SID; the plugin bridge only connects to a loopback DevTools socket on port 8080; the local API refuses a body over 64 KB (413) and malformed JSON (400); a GitHub 404 is final instead of being retried on a mirror, and a digest served by a mirror never vouches for a mirror's download; zips with alternate data streams, symlinks or oversized entries are refused; the Hubcap key no longer stays in plain text in settings.json.bak.",
                "The manifest screen also catches a call split by an escaped line break or \\z inside a string, and os, io, package, debug or load used anywhere in the file.",
                "Snappier: Restart Steam runs off the UI thread (one at a time), hidden progress rings stop animating, and the Steam app list loads once under a lock.",
                "Accessibility: Manage tiles are real buttons (Tab, Enter, Narrator) with Select and Remove shown on keyboard focus; dialogs and flyouts keep Tab inside and give focus back when they close; Esc closes every dialog; text keeps 4.5:1 contrast on its card, hover included, in all four palettes; long titles, banners and translations wrap; the pager and Results per page no longer overlap in a narrow window.",
                "No new network request.",
            ]),
        new("1.10.1", "2026-12-06",
            "Internal build: pairs with the AmethystTool v1.8.1 engine, pinned to its SHA-256, brings two fixes from upstream (Steam no longer holds the app folder open, and a failed update check says so) and redesigns the Add page.",
            [
                "AmethystTool v1.8.1 installs only when the archive matches the compiled-in SHA-256 79B47DE9...2A368ADB, whatever digest the release metadata claims; digests supplied by a mirror outside the pin are still refused before download, and the tools folder is still replaced as a whole.",
                "AmethystTool v1.8.1 runs lua in a sandbox without os, io, package, debug, require, load, dofile or loadfile. The lua this app generates uses only addappid and setManifestid, and a test now keeps it that way.",
                "AmethystTool v1.8.1 gives http_get, http_post and the fetch_manifest_code callbacks only to your own manifest.lua in stplug-in. The app never lists, backs up, replaces or removes that file, and an engine update leaves it as it was.",
                "The manifest screen now also refuses any lua that calls http_get, http_post, fetch_manifest_code or fetch_manifest_code_ex (only manifest.lua may use them) or reaches into os, io, package, debug, load or loadstring, on install, backup and restore. Comments no longer count, and a comment or string marker can no longer hide a call.",
                "The app never writes [cloud] or [[inject]] into amethysttool.toml (v1.8.1 ships [cloud] disabled and no [[inject]]); it edits only the Denuvo Mode and [shadow] switches. Clear Content Cache (AppInfo) stays in Settings as the emergency fallback.",
                "Steam and every link or folder the app opens start from their own folder instead of the app's, so Steam no longer keeps the install folder open and an update or uninstall can replace it.",
                "Check for updates on the About page reports a failure when no update source could be reached, instead of saying you are on the latest version.",
                "Add page: a spotlight of the top sellers, ‹ › pagers that scroll the strips smoothly, and cards, results and the game card that show whether a game is already installed or in your offline vault, read from your own disk.",
                "Add search: the × and the detected mode (App ID, Steam link or game name) sit inside the box, each result copies its App ID in one click and opens its store page in Steam, and a search with no match offers the drop zone again.",
                "Offline packages show their cover from the local cache and say whether the package is complete (lua + manifests) or lua only; Install keeps clear of the scrollbar.",
                "No new network request.",
            ]),
        new("1.10.0", "2026-12-04",
            "Public release: everything from the 1.9.1 to 1.9.5 internal builds (offline packages, keyboard-first navigation, AmethystTool v1.7.0) plus a final polish of the title bar, the Add page and the manifest backup settings.",
            [
                "Offline packages: export manifest-index.json from your manifest backup, add a read-only custom source folder, import a folder of packages in batch, and install from either on the Add page with one click, verified by SHA-256 before anything is written. Generate local package and Generate missing build them from Steam's own files.",
                "Keyboard first: Ctrl+1..8 and Ctrl+, to move around, Ctrl+K to search, F5 / Ctrl+R to refresh, Ctrl+V to paste .zip, .lua or .manifest files into Add, Esc to close or clear, and an F1 guide that now lists Ctrl+V too.",
                "Manage, Depots and Fixes sort, clear their search with one click and show a filtered / total counter; game details gain Copy App ID, Open game folder and a tidy tools section. Appearance shows palette swatches with WCAG AA on-accent text, and Fixes has a Make your fix guide.",
                "AmethystTool v1.7.0 is pinned to its SHA-256 (mirror-supplied digests are refused), and engine upgrades keep the [shadow] switches and the tools folder whole.",
                "Polish: the title bar's keyboard button lines up with the window buttons and no longer touches Minimize, maximized or not; the Add search gets a clear button and hides the drop zone while results are shown, with the Ctrl+V hint as a single badge inside it; the featured strips keep the focus ring visible; manifest backup actions wrap under their description in narrow windows.",
                "No new network request.",
            ]),
        new("1.9.5", "2026-12-04",
            "Internal build: exchange manifest backups between vaults and install them with no network at all, from your own backup or a read-only custom source folder. Hubcap keeps working as before.",
            [
                "Export index writes manifest-index.json at the root of the manifest backup: app, name, complete or lua-only, depot count, zip name, size and SHA-256 of every backup that verifies. Once exported, it is automatically kept in sync when backups are written, promoted or imported (never created unsolicited, and never holding a depot key, addtoken or any lua text).",
                "A custom source is a read-only folder (another vault, or loose <appid>.zip files) set in Settings. The Add search lists its packages and your local backup by name or App ID, with an origin badge and a one-click Install that works even when Hubcap is unreachable.",
                "Nothing from a custom source is installed unless the copy matches the SHA-256 in manifest-index.json or metadata.json and passes the same screen as a dropped zip; the source folder is never written.",
                "Import folder brings packages into the vault after the same checks: new games are imported, lua-only backups are completed with manifests, backups that already hold manifests are kept, and bad zips are refused, with the four totals shown inline.",
                "Verify also lists the installed games that have no backup, and Generate missing packages them from Steam's own files. No new network request.",
            ]),
        new("1.9.4", "2026-12-04",
            "Internal build: paste downloaded packages into Add with Ctrl+V, and turn a game Steam already has installed into a local package in your manifest backup. Hubcap keeps working as before.",
            [
                "Add accepts Ctrl+V with .zip, .lua or .manifest files copied in Explorer, through the same install flow as drag and drop; a text-only clipboard still pastes into the search box, and nothing is taken while a dialog or confirmation is open.",
                "Packages shared on Discord that wrap their files in one folder and add a readme install as they are; a dropped or pasted zip that carries an .exe, .dll or .bat, a symlink entry or a path outside its folder is refused whole.",
                "Manage gains Generate local package: it reads only Steam's own appmanifest, depotcache and config.vdf, and writes the lua plus manifests into the manifest backup as a verified zip with metadata.json, or nothing at all when a depot is missing its manifest or decryption key. A depot key config.vdf lacks is taken from the game's installed stplug-in lua.",
                "A lua-only backup (no manifests yet) is completed with the manifests, keeping every DLC and key its lua unlocked; a backup that already holds manifests is never replaced.",
                "The quick actions in a game's detail are full-width buttons, so longer labels such as \"Abrir página da loja\" are no longer cut.",
                "Depot keys never appear in the log or in any message. No new network request.",
            ]),
        new("1.9.3", "2026-12-02",
            "Internal build: pairs with the AmethystTool v1.7.0 engine, pinned to its SHA-256, and makes engine upgrades keep your switches and its tools folder whole.",
            [
                "AmethystTool v1.7.0 installs only when the archive matches the compiled-in SHA-256 D6BCE991...7ADAA8B, whatever digest the release metadata claims and whether the tag reads v1.7.0 or 1.7.0; later releases require a valid digest served directly by GitHub (mirror-supplied digests outside the pin are refused before download).",
                "The [shadow] record and auto_migrate switches survive an engine upgrade or reinstall, edited in place without touching the rest of amethysttool.toml.",
                "The tools folder (version_pin.exe, pattern_migrate.exe) is extracted from the verified archive only, refusing symbolic links and paths outside it, and replaced as a whole on upgrade: a CLI still running keeps the previous set intact instead of a half-deleted mix.",
                "Clear Content Cache (AppInfo) stays in Settings and now has a screen-reader name. No new network request.",
            ]),
        new("1.9.2", "2026-12-02",
            "Internal build: sort, clear and a filter counter in Fixes, Copy App ID and Open game folder quick actions in Manage and Depots, F5 / Ctrl+R to refresh the current page, and an F1 keyboard shortcuts guide.",
            [
                "Fixes sorts by installed first, name (A-Z or Z-A) or App ID with a stable App ID tie-break, gains a clear-search button, and shows a filtered / total counter while a search or filter is active.",
                "Manage and Depots gain Copy App ID (one click, with an inline confirmation) and Open game folder, which only ever opens an existing folder inside steamapps\\common in Explorer and is disabled with a tooltip when the game is not on disk.",
                "F5 or Ctrl+R refreshes Home, Downloads, Manage, Depots and Fixes when that page can refresh, and never while a confirmation or guide is open.",
                "F1 or the keyboard button in the title bar opens a Keyboard shortcuts guide; Esc, F1, a click outside it or Close returns focus to where it was. No new network request.",
            ]),
        new("1.9.1", "2026-12-02",
            "Internal build: palette swatches in Appearance with readable on-accent text everywhere, Ctrl+1..8 and Ctrl+, navigation, sort and search clearing in Manage and Depots, and a Make your fix guide in Fixes.",
            [
                "Appearance shows each palette as a clickable swatch card that applies and saves in one click; the on-accent text of all four palettes is now dark (7.4:1 or better) and the Installed badge sits on a deeper green that keeps white text readable over any cover art.",
                "Ctrl+1 to Ctrl+8 open the sidebar pages in order and Ctrl+, opens Settings; Esc clears a focused, filled search box once every overlay is closed. All shortcuts stay off while a confirmation or guide is open.",
                "Manage and Depots sort by name (A-Z or Z-A), App ID or recently added with a stable tie-break, gain a clear-search button, and show a filtered / total counter while a search or filter is active.",
                "Fixes gains a Make your fix guide: how online fixes work, packaging the .zip with its SHA-256, testing locally, and submitting to ArthurS357/LuaTools-Catalog, with a copyable submission template. No new network request.",
                "Theme tests now start from and return to the Amethyst palette, so their result no longer depends on the order they run in.",
            ]),
        new("1.9.0", "2026-12-02",
            "Every page on the modern layout, one Extensions page, Settings in four tabs, a collapsible sidebar with keyboard shortcuts and update dots, and a fourth Charcoal palette.",
            [
                "Every page uses the modern layout; Mode and Plugin are two tabs of one Extensions page, and Settings is split into four tabs.",
                "The collapsible sidebar's expanded collapse button spans the row with its label and a Ctrl+B hint, while the collapsed expand button stays exactly where it was.",
                "Ctrl+B collapses or expands the sidebar from any page, and Ctrl+K jumps to the search box (or to Add's when the page has none); both stay off while a confirmation is open.",
                "A discreet dot marks Extensions (and its Mode or Plugin tab) when AmethystTool or the active plugin has an update, and About when a downloaded app update is waiting; it clears once updated. The only new request: one AmethystTool release lookup at startup, and only when AmethystTool is installed.",
                "AmethystTool exposes its [shadow] record and auto_migrate switches, the Depots page guards concurrent removals, batch actions report their reasons, screen readers hear live status lines, and Add's cover art stays in memory only.",
                "Appearance gains a fourth palette, Charcoal (Preto acinzentado): graphite surfaces with a steel-silver accent and dark text on accent fills, readable at WCAG AA with or without glass and applied live like the other three.",
            ]),
        new("1.8.13", "2026-11-29",
            "Internal build: the sidebar toggle shows a panel icon lined up with the rail, and the Add page gets an inline drop bar, edge-to-edge covers and elevated cards.",
            [
                "The sidebar toggle shows PanelLeftContract when the rail is open and PanelLeftExpand when it is collapsed, centred on the icon column at both widths.",
                "Add puts a compact inline drop bar right under the search box, so dropping files or a Steam link no longer needs a scroll to the bottom.",
                "Top sellers and new releases use edge-to-edge covers with truly rounded top corners; the game details and search thumbnails are rounded the same way.",
                "Game details, Fast fetch and the Fetch button share one card; the DLC depots and the overwrite confirmation are elevated too, and the wider confirmation still fits the narrowest window. Screen readers hear a drop result once.",
            ]),
        new("1.8.12", "2026-11-29",
            "Internal build: a leaner Home, a cleaner collapsible sidebar, a shared high-contrast tab bar and one Extensions page for Mode and Plugin.",
            [
                "Home drops the 3x3 quick-actions grid: a discreet Add button sits next to Refresh and Recently added comes right after the environment card.",
                "The collapsible sidebar loses the duplicated logo and title and the green status dot; a single borderless toggle lines up with the icon column in both states.",
                "Settings uses a reusable high-contrast tab bar whose text and icons follow the theme in every accent palette.",
                "Mode and Plugin are now two tabs of one Extensions page; Home's shortcuts open the right tab, the hidden tab stays offline, and flicking between tabs never stacks network calls.",
            ]),
        new("1.8.11", "2026-11-29",
            "Internal build: Add art kept in memory with calmer cards, Settings in four tabs, a new About page and a collapsible sidebar.",
            [
                "Search and featured art on Add is fetched once into memory (never into the covers folder, never marked missing), a failed fetch is retried on the next visit, and a selected card gets a subtle tint instead of a solid accent fill.",
                "Settings is split into four tabs (General, Install & Network, Backup & Maintenance, Appearance); Home's backup and Steam cards open the matching tab, and a sign-in redirect always lands on General.",
                "About opens with a hero header and a two-column grid of info cards that folds to one column on narrow windows, and AmethystTool's description is now translated into Brazilian Portuguese.",
                "The sidebar collapses to a 64 px icon rail (remembered between sessions) with tooltips on every item, and Restart Steam and Settings stay visible and clickable in both states.",
            ]),

        new("1.8.10", "2026-11-29",
            "Internal build: every page on one modern layout, covers that stay correct, and AmethystTool [shadow] settings that survive updates.",
            [
                "AmethystTool keeps your [shadow] record and auto_migrate choices across engine updates, and its card on the Mode page exposes both toggles.",
                "Depots' Remove game… ignores a second click while one runs, batch removals report each failure's reason, the lua vault's .bak stays in sync, and a timed-out CEF call is matched by its callId.",
                "Add, Plugin, About, Mode and Settings now share one 960 px column (Home 1120 px, Fixes and Downloads full width), all built from design tokens, with GPU-only motion that honours Windows' animation setting, virtualized lists, and status lines screen readers actually announce.",
                "Search and featured art on Add no longer overwrite a game's cached cover, Home's backup card follows the backup service's own folder check, and Settings' delete-backups and clear-appinfo prompts use the dark confirmation (declined unless you say yes).",
            ]),

        new("1.8.9", "2026-11-28",
            "Internal build: Steam-style Grid/List libraries, dark confirmations everywhere, and safer backup and cleanup.",
            [
                "Manage and Depots switch between Grid and a Steam-style List (remembered per page, real radio buttons for screen readers), with GPU-only motion, recycled virtualization and covers decoded once at your display's DPI.",
                "Every remaining white MessageBox in Manage and Depots (delete preset, restart Steam, Steamless, bulk removal) is now the dark confirmation with Cancel as the safe default; failures show as toasts.",
                "Remove game… says up front when the install folder is shared with another app and disables those scopes; cleanup refuses while the game is downloading, installing, being backed up or restored.",
                "Manifest backup gains Cancel for back up all and verify, and anti-downgrade orders builds by Steam's own creation_time, so a PC whose clock ran ahead no longer pins an old build (older backups fall back to write times).",
            ]),

        new("1.8.8", "2026-11-27",
            "Internal build: one shared, fail-closed cleanup service for Manage and a full-width Depots page.",
            [
                "Manage > Remove game… opens one dialog with 4 scopes (uninstall game files, .lua only, .lua + manifests, everything); Depots gets full-width cards, quick filters and a 3-scope Remove files… in the game detail.",
                "Every removal goes through GameCleanupService: install path contained in steamapps\\common, a folder shared with another app (Half-Life 2 and its episodes) refused, junctions and symlinks severed and never walked, game blocked while running, and the manifest backup vault never touched.",
                "Shared manifests stay when another lua (active or disabled), stored build or Steam app manifest uses the depot; an unreadable one or a disconnected library blocks the removal instead of guessing (39 new keys translated across all 30 resource files).",
            ]),

        new("1.8.7", "2026-11-26",
            "Internal build: structural manifest validation, read-only vault integrity check, and strict atomic writes.",
            [
                "Only whole manifests (ManifestFile.IsIntact) and luas the installer would accept enter or leave the backup; restore also verifies per-entry SHA-256 and caps lua/manifest sizes against zip bombs.",
                "Backup zips and metadata.json never fall back to in-place writes when held by a cloud client or antivirus (AtomicFile), anti-downgrade isolates damaged legacy entries per depot, and offline drives, null JSON entries, shutdown and concurrent restores fail cleanly.",
                "Settings > Manifest backup > Verify integrity runs a read-only, cancellable background check across every backup, index.json drift and orphan .tmp files (5 new keys translated across all 30 resource files).",
            ]),

        new("1.8.6", "2026-11-26",
            "Internal build: opt-in local manifest backup, verified fallback restore, and local discovery routes.",
            [
                "Settings > Manifest backup (off by default) keeps one flat zip and metadata.json per game in a folder you choose, including cloud-synced folders, without re-hashing unchanged zips or modifying Steam.",
                "When a download source fails (never on cancel or pause), a verified backup copy is staged in %TEMP% and checked fail-closed by SHA-256, entry allow-list and symlink refusal before install; metadata.json keeps plain SHA-256 without HMAC (M5) for cross-PC portability.",
                "Adds a root index.json catalog with manifest completeness flags (hasManifests/manifestCount) and authenticated loopback endpoints (/backup/index, /backup/status, /backup/install) for the Add via Backup flow.",
            ]),

        new("1.8.5", "2026-11-24",
            "Internal build: safer launch-option records and uninstall, and a quieter log.",
            [
                "If the launch-options record cannot be read for a moment (locked by an antivirus or a sync tool), it is left in place and saving is refused until it reads again, instead of being set aside as corrupt and replaced by an empty one. At most five timestamped backups of it are kept.",
                "Uninstalling removes only the link when the data folder is a junction, never the folder it points to, and recognises this app's own protocol registration even without quotes.",
                "The plugin log reports a skipped multi-line command once instead of on every status check.",
            ]),

        new("1.8.4", "2026-11-23",
            "Internal build: cached game details are read off the UI thread, and the app-list cache recovery is tested end to end.",
            [
                "Manage, Builds and the replace-confirmation dialogs now read cached game details on a background thread, so looking up a game name or cover for the first time no longer waits on a disk read in those screens.",
                "The Steam app-list cache (the names of every game) is covered end to end: an expired or corrupt file falls back to a fresh download, and when both sources are down the old copy is still used.",
                "No new feature, no new dependency, and nothing to migrate in your LuaToolsAmethyst data folder.",
            ]),

        new("1.8.3", "2026-11-23",
            "Internal build: safer Hubcap key storage, log hardening and small fixes.",
            [
                "If Windows cannot encrypt your Hubcap key (DPAPI), it is now kept in memory for the session only and never written to settings.json. Settings shows a notice, and the key must be entered again after a restart.",
                "Log lines now hide your Windows profile folder as %USERPROFILE%, in addition to credentials.",
                "Switching the DNS fallback back to Auto clears an earlier DNS failure; API responses are now disposed promptly.",
            ]),

        new("1.8.2", "2026-11-21",
            "An independent Fixes catalog mirror, fixes that official lists do not carry, and a round of security hardening.",
            [
                "The Fixes catalog now has its own mirror (ArthurS357/LuaTools-Catalog on GitHub). The app reads it first, then lua.tools, then the saved offline copy, so the tab keeps working when either site is down.",
                "Orphan fixes (listed in the mirror but not by lua.tools) appear in the game's fix list. A repeated id keeps the official one. An orphan fix is downloaded only if its SHA-256 matches the catalog, otherwise it is discarded, and the file stays locked until it is applied.",
                "Downloads are checked harder: the Steamless digest is always the one compiled into the app, GitHub redirects are validated hop by hop, mirrors must be public named hosts, and cover images are limited to https, 2 MB and a read deadline.",
                "Smaller hardening: the Steam store bridge is injected only into store.steampowered.com, staged files use fixed local names, fix links open only as http(s), and DNS-fallback requests no longer keep cookies.",
                "Logs and on-screen messages are cleaner: user input is sanitized before it is logged, and your Windows profile folder is masked in toasts. No new dependency.",
            ]),

        new("1.8.1", "2026-11-20",
            "A Network setting for the Cloudflare DNS fallback, and a Fixes catalog that still shows when lua.tools is down.",
            [
                "Settings > Network has a new DNS fallback selector for the Cloudflare DNS-over-HTTPS fallback added in 1.8.0: Auto (default, only if system DNS fails), Always or Never. Until now it could only be changed by editing settings.json.",
                "The choice is saved to settings.json and applies immediately, without restarting the app. Always sends the names of the hosts on the fixed list to Cloudflare (1.1.1.1) before connecting; Never keeps every lookup on system DNS.",
                "The Fixes tab keeps a saved copy of the catalog (%AppData%\\LuaToolsAmethyst\\cache\\denuvo_listings.json). If lua.tools cannot be reached or answers with an error, the tab shows that copy with an Offline mode banner saying when it was saved, instead of looking broken. The copy is used for up to 24 hours; Refresh switches back to the live catalog once the connection is back.",
                "The new texts are in English and Portuguese (Brazil) for now. No new dependency and no new network request.",
            ]),

        new("1.8.0", "2026-11-19",
            "AmethystTool engine v1.5.3, your data in its own folder, and an optional Cloudflare DNS fallback for blocked regions.",
            [
                "AmethystTool engine v1.5.3 (its startup fix and family-tag fix live in the engine) installs from the latest release as before; the app needed no change to take it.",
                "Your data now lives in %AppData%\\LuaToolsAmethyst. On first start it is copied from %AppData%\\LuaToolsGui, never moved: the old folder stays, so upstream LuaTools keeps working. If the copy cannot finish, the app keeps using the old folder and tries again next start.",
                "The old folder's settings.json gets \"DonateKeys\": false once, so opening upstream LuaTools cannot upload Steam decryption keys over plain HTTP.",
                "New network request: when system DNS cannot resolve a host on a fixed list (LuaTools, Hubcap, GitHub and its download mirrors), the app asks Cloudflare DNS-over-HTTPS (1.1.1.1/dns-query) for its IPv4 address. HTTPS only; TLS and certificate checks are unchanged, and private, loopback and link-local answers are refused. After one failure it stays on for every host on that list until you close the app.",
                "The Clear content cache (AppInfo) button now says it is also the definitive fallback if a Steam update changes the signature the engine (v1.5.1+) hooks.",
                "The DNS mode (DnsMode: Auto, Always or Never) is set in settings.json in this version; 1.8.1 adds a selector under Settings > Network. The button's new text is in English and Portuguese (Brazil). No new dependency.",
            ]),

        new("1.7.13.5", "2026-11-19",
            "AmethystTool engine v1.5.1: a content-cache rescue button, the engine's new CLIs kept on disk, and safer fix downloads.",
            [
                "Settings > Maintenance has a new Clear content cache (AppInfo) button for an installed game stuck on \"Invalid content configuration\": it closes Steam, moves appinfo.vdf into a backup folder and restarts Steam.",
                "Installing AmethystTool v1.5.1 now keeps version_pin.exe and pattern_migrate.exe from the release's tools folder, in the app's own data folder, never next to steam.exe.",
                "The engine's new [manifest] failover and [shadow] record settings are read with the engine's defaults, and toggling Denuvo Mode never touches them.",
                "Signed fix downloads re-check every redirect hop: plain http, IP addresses and localhost names are refused at any hop, and a redirect loop stops after 5.",
                "The new button's text is in English and Portuguese (Brazil) for now. No new dependency.",
            ]),

        new("1.7.13.3", "2026-11-08",
            "Fixes tab: the whole LuaTools catalog, with an Installed badge on the games you have and those games first.",
            [
                "Fixes tab now lists the full LuaTools catalog with an Installed badge, the same one as Manage; installed games sort first, then A–Z.",
                "A new banner warns when some of your installed games have no fix in the catalog; expand it to see which.",
                "If the Steam library can't be read, the list stays and a message says the badges are hidden; a catalog that can't be loaded is reported on its own.",
                "A fix link (luatools://fix/…) opens the game's fixes even when the game isn't installed.",
                "The two new messages are in English for now. No new dependency and no new network request.",
            ]),

        new("1.7.13.2", "2026-11-05",
            "Launch options: a list of every game you changed, a safe Restore all, and a button to open the game's folder.",
            [
                "Manage → All launch overrides: lists every game whose launch options LuaTools changed, with its App ID, name and the current override.",
                "Restore all puts every game back in one safe step. Your saved changes and Steam's app cache are backed up first, and if that backup fails, nothing is changed.",
                "A game that can't be restored stays on the list with its saved options and doesn't stop the others. A game LuaTools never changed is left untouched.",
                "Restore original in the launch options window no longer forgets a game when the write fails, and re-applying after a Steam update no longer records your edit as the original.",
                "Show in folder opens the game's install folder, from the launch options window and from the list.",
                "Translated in all 29 languages. No new dependency and no new network request.",
            ]),

        new("1.7.13.1", "2026-11-03",
            "Denuvo Mode (Aliases) on the AmethystTool card: one switch for AmethystTool 1.3.5's compatibility mode for the Denuvo validator.",
            [
                "Mode tab → AmethystTool card: new Denuvo Mode (Aliases) switch. It sets [compatibility] denuvo_aliases in amethysttool.toml, and AmethystTool then creates the OpenSteamTool compatibility files the Denuvo (TokeerDRM) validator looks for. Off by default; it takes effect the next time Steam starts.",
                "Only that one line of the config is changed: other settings, comments and line endings stay as they were, and the file is written atomically (temp file + rename), so a crash cannot leave a half-written config. A config that defines the section in a way the edit could break is left untouched and reported.",
                "The switch is available only when AmethystTool is installed and amethysttool.toml exists; it is never created from scratch. Updating or reinstalling AmethystTool keeps the switch on if it was on.",
                "Translated in all 29 languages. No new dependency and no new network request.",
            ]),

        new("1.7.13", "2026-11-02",
            "The biggest update of this fork so far: a frosted-glass (Acrylic) window, save backups for saves outside Steam, an Installed badge, a self-update that only trusts GitHub and checks the file's SHA-256, CloudRedirect removed, and the whole app translated.",
            [
                "App update: the new version is downloaded only from this project's GitHub releases, never through a mirror, and its SHA-256 must match the digest GitHub publishes for that file. Any mismatch, missing digest or unreachable GitHub refuses the update and leaves the current version in place. Where github.com is blocked, update by hand from the releases page (About).",
                "Save backups: the window lists every place a game keeps saves (Steam userdata, Documents, My Games, Saved Games, AppData Local, LocalLow and Roaming) and you tick which ones go into the backup. One zip holds them all and Restore puts each back where it came from.",
                "Backups are filed in one folder per game, can go to a folder you choose in Settings (Save backup folder), and Import save (.zip)… restores a save zip from anywhere with the same checks as a restore.",
                "Manage: a green Installed badge on games Steam has fully on disk, and the new default sort Installed first.",
                "CloudRedirect was removed: its project no longer exists and it is outside this fork's privacy and trust policy. The app no longer downloads, runs, detects or offers it. If an older build left cloud_redirect.dll next to steam.exe, it stays there untouched; delete it by hand if you do not want it.",
                "Performance: game covers are decoded at the size they are shown (Downloads, Fixes), the 341k-name game list and the cached Steam details are read as a stream instead of one huge string, and the store-page script is no longer rebuilt every second.",
                "Glass effect (Settings → General): on Windows 11 the title bar and side menu turn into frosted glass over a blurred Acrylic backdrop (the shell is 65% opaque so the blur shows), while pages stay solid so text keeps its contrast. On by default; it uses more GPU, so turn it off on slower PCs. Windows 10 and high contrast keep the solid window.",
                "Mode tab: the card is BetterSteamTools again (madoiscool/BetterSteamTools), with a warning about its telemetry and the DonateKeys system. The welcome screen installs only AmethystTool and the Amethyst frontend.",
                "Settings → Maintenance: a backup less than 5 minutes old is no longer deleted (an install may still be writing it), a refused batch now says that nothing was deleted and names the item, and the Mode card stops showing a backup folder that was already deleted.",
                "Translations: the 273 strings that were still English-only are now translated in all 29 languages (AI-assisted, awaiting review by native speakers).",
                "Diagnostics: 49 places that used to swallow errors silently now write the cause to the log, so a generic error message comes with a reason in the log file.",
                "Build: SDK pinned in global.json, line endings fixed by .gitattributes and package versions kept in one place (Central Package Management). No new dependency.",
            ]),

        new("1.7.12", "2026-11-01",
            "Cancelling the Discord sign-in is handled at once, the welcome screen stops coming back after you sign in, and save backups check disk space and a running Steam.",
            [
                "Sign-in: if you press Cancel on the Discord page, the app notices immediately instead of sitting on the five-minute timeout, and asks whether to Try again or Use manual code. Closing the browser window without answering still waits for the timeout, then asks the same question.",
                "Use manual code closes the welcome screen if it is open, opens Settings and puts the cursor in the code box. Any other error the sign-in server reports is still ignored for the first 30 seconds, so a stray page cannot cancel a sign-in you just started.",
                "Welcome screen: after Use manual code it still comes back on the next launch until a sign-in succeeds (browser or manual code). Once you are signed in it no longer reappears. Giving up halfway keeps it.",
                "Save backups: creating a backup now needs the raw size of the saves plus 10% plus 50 MB free on the drive that holds the backups, and says how much it needs when there is not enough. Nothing is written in that case.",
                "Restoring a save backup while Steam is running now asks first: Close Steam and continue, or Cancel. Steam is asked to exit cleanly and never killed; if it does not close, nothing is restored.",
                "No new setting, no new dependency and no new network request.",
            ]),

        new("1.7.11", "2026-10-31",
            "Asks before touching a Steam that is already running, adds per-game save backups, and warns when a source delivers no manifests.",
            [
                "Startup Guard: if Steam is already running when LuaTools opens, a dialog offers Restart Steam, Exit, or Continue anyway (not recommended), instead of closing Steam without asking. Continuing leaves Steam alone and warns that the hook may not attach.",
                "Save backups: the Manage page has a new \"Save backup…\" action that zips a game's Steam userdata folder to %AppData%\\LuaToolsGui\\SaveBackups, with Restore and Delete for each backup. It is greyed out for a game with neither saves nor backups.",
                "Restoring validates the whole archive first (zip-slip, links, other games, size), checks there is room on the disk for all of it, and zips the current saves before overwriting them. Only Steam's own per-game folder is covered.",
                "No-manifests warning: when a source installs a lua without manifests, a yellow warning says the download in Steam may fail with a false \"No internet connection\" and recommends the Sadie (Hubcap) source. Skipped for DLC unlocks and when the source already is Sadie.",
                "The Mode page card now uses the real project name, OpenSteamTool (and OpenSteamTool Nightly), instead of BetterSteamTools, which is a different fork.",
            ]),

        new("1.7.10", "2026-10-23",
            "Hotfix: the AmethystTool card no longer shows Install for a copy that is already on disk when the PC has no usable internet, and says so plainly instead of claiming it is up to date.",
            [
                "AmethystTool card: an installed copy is now shown as installed straight away, from the files in the Steam folder, instead of waiting for the update lookup. On a network that is connected but offline the card used to sit on Install for minutes.",
                "The update lookup now gives up after 8 seconds. Downloading the archive keeps its longer limit.",
                "Offline, the card says Local version (Offline) with a warning that there is no connection, rather than Up to date, and the button stays Reinstall.",
                "Installing or updating with no internet now says so (Cannot download a new version without internet) and the card goes back to where it was.",
                "Nothing else changed: no new setting, no new dependency and no new network request.",
            ]),

        new("1.7.9", "2026-10-20",
            "Fixes store-page replies that could be matched to the wrong request, makes dropped manifest files follow the same name rule as every other install path, tells you honestly when CloudRedirect cannot be downloaded, corrects the badges on the Mode tab, and keeps sign-in usable when the sign-in server is down.",
            [
                "Replies to store-page requests are now matched to their request by id, so a slow or lost reply can no longer be answered with another request's result. Timeouts and unknown methods are now written to the log.",
                "A dropped manifest file is only accepted when it is named <depot>_<manifest>.manifest. A bare 1234.manifest or a browser duplicate such as 123_456 (1).manifest is refused with a readable error instead of being written into Steam's depotcache.",
                "CloudRedirect: when its download source is unavailable the app now says so, instead of blaming GitHub, and hides the add-on panel until the source is back.",
                "Mode tab badges corrected: AmethystTool is Recommended, BetterSteamTools is Upstream, and BetterSteamTools Nightly is only Experimental.",
                "Sign-in: before the browser opens, the app checks that the sign-in server is answering. If it is not, a dialog says so and offers Try anyway, Use manual code or Cancel, instead of a silent five-minute wait.",
                "Sign-in: when a browser sign-in fails or times out, a Use manual code button takes you straight to the Discord /login code box in Settings.",
                "Sign-in: you stay signed in when the sign-in server is down, slow or unreachable. Only a token the server proves revoked ends the session; before, any failed refresh at startup signed you out for good.",
                "Nothing else changed: no new setting and no new dependency. The only new network request is the sign-in server check, sent when you click Sign in.",
            ]),

        new("1.7.8", "2026-10-09",
            "Fixes a tray exit that left the process running, makes theme colour changes stick, hardens the local log and the sign-in callback, and moves the service error messages into the language files.",
            [
                "Quit from the tray no longer leaves the process running, and Steam is only closed on exit when LuaTools was the one that started it.",
                "Cancel now also stops a game being added from the store page.",
                "Changing the accent colour or the neutral palette updates the whole window, including after several changes in a row; a regression that crashed the Depots page after a theme swap is fixed.",
                "A burst of errors now shows a single error toast instead of a queue of them.",
                "Dropped lua files and zips install one at a time and join the batch in progress; the lua picked from a zip is chosen the same way for the preview and the install.",
                "Sign-in no longer freezes the window while the session is saved. The local sign-in callback only accepts the real browser redirect, ignores a sign-in error for the first 30 seconds, and a forged code cannot end the attempt.",
                "The local bridge log no longer accepts text that fakes extra log lines, log entries carry the date, and error details are kept in the log instead of being sent back to the caller.",
                "The harmless listener-stopped error that kept appearing in crash.log on exit is gone.",
                "Error messages from the installer, the unlocker, sign-in and downloads now come from the language files, with a Portuguese (Brazil) translation. Other languages show English for these until their translation lands.",
                "Nothing else changed: no new setting, no new network request, and no new dependency.",
            ]),

        new("1.7.7", "2026-10-08",
            "Security and reliability fixes from an internal audit: the local bridge requires its token, the store plugin no longer updates itself unless you turn that on, and downloads and saved builds are harder to damage.",
            [
                "The Steam store plugin no longer updates itself when Steam opens unless PluginAutoUpdate is on. It was being replaced, and Steam restarted, even with that setting off.",
                "The local bridge on port 6767 now requires the app's token on every request and the right HTTP method on every route, so a web page open in your browser can no longer add or remove games behind your back.",
                "A manifest zip can only write files named <depot>_<manifest>.manifest into Steam's depotcache. Anything else in the archive is skipped and reported instead of written wherever its name pointed.",
                "Luas, manifests, cached game details and the sign-in file are written atomically, so a crash or power cut mid-write no longer leaves a truncated file that the app then trusts.",
                "A download that fails, is cancelled or stops sending data no longer leaves a partial file in %TEMP%, and a server that goes silent for 60 seconds now ends the download with an error instead of hanging it.",
                "Denuvo fix downloads only follow https links to a named host. Anything else is refused, and its host is logged so it can be reported.",
                "A damaged Builds index is now recovered from its backup, and the backup is no longer overwritten by the damaged copy.",
                "Nothing else changed: no new setting, no new network request, and no new dependency.",
            ]),

        new("1.7.6", "2026-09-25",
            "Game names, covers, genres and descriptions resolve again for popular games that Steam's store data had silently stopped answering for, and the app no longer updates itself unless you ask it to.",
            [
                "Automatic updates are now off by default: the app no longer checks for new versions or installs them on its own. Update by installing a release by hand, or turn automatic updates back on in settings.json - the About page shows where, and what is in effect.",
                "Steam changed how it answers store-detail requests: for any game that has a DLC or soundtrack, the answer now arrives filed under that add-on's id instead of the game's own. The app looked only under the game's id, found nothing and gave up without a word, so games like Counter-Strike 2, Portal 2, Dota 2, Elden Ring and Cyberpunk 2077 showed no name, cover, genres or description unless they were already cached.",
                "The answer is now matched by the game id Steam puts inside it. One that cannot be proven to belong to the game is refused rather than guessed at, so one game's details can never be saved under another's.",
                "Affected games fill in again as the background refresh reaches them; nothing needs to be re-added. A game added while the app is open now gets its name and cover without a restart. Details saved before Steam's change were never affected.",
                "Nothing else changed: no new setting, no new network request, and no change to how luas or fixes are installed.",
            ]),

        new("1.7.5", "2026-09-14",
            "Removes the notice about how depot manifests are obtained, which had stopped being true, and fixes the build that 1.7.4 broke.",
            [
                "Removed the out-of-date notice about manifest sources from the Add and Builds pages. The upstream BetterSteamTools mode resolved the problem in its latest version.",
                "The project file had been saved in the wrong text encoding, so a clean build stopped with \"Invalid character in the given encoding\". It is UTF-8 again, and the build now checks every committed text file for the same mistake before compiling.",
                "The version shown in the footer and on the About page is correct again. 1.7.4 still identified itself as 1.7.3.1.",
                "Nothing else changed: no new setting, no new network request from the app, and no change to how luas or fixes are installed.",
            ]),

        new("1.7.4", "2026-09-09",
            "Repackages 1.7.3, whose installer contained the 1.7.2 program.",
            [
                "The 1.7.3 package was built while the previous program was still locked, so it shipped LuaTools.exe 1.7.2. 1.7.4 is the same code rebuilt and packaged again.",
                "(Entry added retroactively in 1.7.5 as a process correction.)",
            ]),

        new("1.7.3", "2026-09-09",
            "Manifests were being written where Steam never looks, which silently broke pinned downloads. They are now written to the right folder, existing ones are moved there, and Denuvo fixes can finally be undone.",
            [
                "Manifests now go to Steam's real depotcache. The app had been writing them to config\\depotcache, a folder Steam does not read, so a pinned depot resolved to nothing and the download simply never started - with no error shown anywhere. Anything already stranded there is moved into the right place on the next launch, silently and without overwriting anything.",
                "A Denuvo fix can now be reverted. Applying one records exactly which files it replaced or added, and keeps a backup of each, so Revert puts the game back the way it was. If something else has changed one of those files since - a game update, a hand-edit, or a second fix applied on top - the revert stops and says so rather than overwriting it.",
                "The Fixes page has a \"My games\" filter, showing only games you have added a lua for. The count in its tooltip is the number that actually have fixes, not the size of your whole library.",
                "A fix that is already applied no longer offers to apply itself again, and one whose game is not installed says why it is greyed out.",
                "The Add and Builds pages carried a short notice about Steam's September change to how depot manifests are obtained. It was removed in 1.7.5, when its advice stopped being true.",
            ]),

        new("1.7.2", "2026-09-02",
            "Finishes the accent fix 1.7.1 only half made: the colour now reaches the buttons, toggles and accent text inside the pages, not just the window around them.",
            [
                "Choosing an accent now repaints the accent-coloured controls in the middle of the window. The primary buttons, toggles, focus rings and accent text kept whichever colour was active when their page first loaded, so picking Red gave a wine window and rail with violet buttons still sitting inside it.",
                "The cause was that those controls are painted by the UI library, which REPLACES its accent brushes on every change instead of recolouring them. Anything already on screen went on using the brush it had picked up at load. The app now owns those brushes and recolours them in place, the same way it already did for every surface.",
                "It still takes effect immediately, with no restart, and picking the same accent twice does nothing visible - the second switch used to be the one that quietly stopped working.",
                "Body text, fixed in 1.7.1, is unchanged. This is the other half of the same seam.",
            ]),

        new("1.7.1", "2026-09-02",
            "The accent now reaches the text inside the pages, not just the rail around them, and DLC unlocks go through the same download queue as everything else.",
            [
                "Switching accent repaints the text in the central container. Every page sets its body text from a WPF-UI key that shipped as untokenised pure white, so the rail followed the accent while the pages inside it stayed stock white: the seam that read as \"the accent stopped applying\". That key is now part of the theme like every other colour.",
                "A DLC unlock now appears on the Downloads page. It was the last path that still downloaded and installed inline, so it was invisible from the queue and could run at the same time as a manifest install writing the same file for that game. The two now exclude each other.",
                "The Add page no longer draws its own bar under a source. It went blank the moment the queue took over the bytes, so it was a second, emptier copy of the real one; the row now reads \"Queued\" and links to the Downloads page, where the size, speed and controls actually are.",
                "Removed the download-and-install code left stranded by that move, including a field that was written and never read again: a build failure waiting for the next warning sweep.",
            ]),

        new("1.7.0", "2026-08-30",
            "Downloads are now one queue with its own page: manifests and depot content share it, they survive leaving the page they were started from, and finished ones are kept in a history.",
            [
                "New Downloads page in the nav rail. Every download the app runs shows up there with its size, speed and time remaining, and can be cancelled or retried from one place. Previously each page drew its own bar and a download that was started on one page was invisible from every other.",
                "Depot downloads can be paused and resumed. They are the only kind whose partial work survives being interrupted (the bytes are already on disk), so Resume picks up from the first depot that had not finished instead of re-fetching tens of GB.",
                "A download no longer dies when you navigate away. The Depots page hands its selection to the queue and says so, rather than holding a multi-hour transfer open inside the page's own command.",
                "Finished downloads are kept in a history that survives a restart, with per-row and bulk clearing. It is stored in cache.json, so nothing about the settings file changes; failure messages are sanitized on the way in, the same as the crash log.",
                "The Add page, the Steam store plugin and the store-page bridge now share one download-and-install path. All three had their own copy of it, and they had drifted: the same download reported its result differently depending on where it was started.",
                "Starting the same game twice joins the download already running instead of racing it. That check used to be per-page, so the app window and the store plugin could each start one over the same file.",
            ]),
        new("1.6.3", "2026-08-30",
            "Installing AmethystTool no longer leaves BetterSteamTools' engine hooked into Steam beside it, and the Mode page stops claiming the wrong backend is the installed one.",
            [
                "Installing AmethystTool over BetterSteamTools now moves that tool's OpenSteamTool.dll and opensteamtool.toml into the backup folder first. They were the one pair the install did not overwrite, and the forked loader could still pick the DLL up: leaving two engines hooked into one Steam. They are MOVED, not deleted, and the card names the folder they went to.",
                "Installing a Mode over AmethystTool no longer leaves the AmethystTool card reporting \"up to date\" next to the Mode card holding the ACTIVE badge. Two of the four files are shared, so their names alone could never tell the two apart; the card now reads the one slot that says who actually owns the proxy DLLs.",
                "The Mode cards no longer read as installed while AmethystTool holds those DLLs, which used to offer an Update button that would silently hand the slot back.",
                "First-run detection now abstains on a Steam folder that is AmethystTool's rather than adopting BetterSteamTools. The fork's proxy DLLs can be byte-identical to the ones it forked from, so with no choice stored yet the hash check put the ACTIVE badge on the wrong card.",
                "AmethystTool's Uninstall button stays available when a Mode has taken the slot, so its two leftover files can still be removed from inside the app.",
                "The Plugin page's 20 source-picker strings are registered as awaiting translation, so the language check reports them instead of failing CI.",
            ]),

        new("1.6.2", "2026-08-27",
            "The Plugin page now lists every creator who publishes the plugin and lets you pick which one is installed, and never switches for you.",
            [
                "The Plugin page shows one card per creator, laid out like the Mode page's cards, with the active one outlined. Press \"Use this source\" to switch; it runs a full install of that repository and only records your choice once that has succeeded.",
                "There is no automatic fallback any more. If the source you are on publishes nothing installable, the page says exactly why and the install fails: it does not quietly install the other creator's build instead.",
                "Each source is checked on its own and fail-closed: its release must carry every asset, point each one at its own repository, and publish a SHA-256 for it. One creator's hashes are never used to judge another's files.",
                "Anyone already installed from madoiscool/LTSP stays there. The fork's own frontend is only the default for a fresh install, so an app update never moves you.",
                "The loader row no longer reports \"Up to date\" or \"Out of date\" when it could not reach a release to compare against: offline, or a broken source, now reads as simply \"Installed\".",
            ]),

        new("1.6.1", "2026-08-27",
            "A fix for a manifest deadlock between backends, a Home page that finally shows what state everything is in, and more translations.",
            [
                "Fixed a case where AmethystTool and a Mode could each end up claiming the same proxy DLLs in the install record, which made Uninstall refuse to remove them from either. Recording an install now always takes those names off whichever entry held them before.",
                "Home now shows whether Steam is open or closed, which backend actually holds the proxy DLLs (including AmethystTool, which used to read as \"no mode selected\"), this build's version, and whether self-update is on, with a Refresh button and quick actions to Mode, Plugin and About.",
                "The store-page plugin's install record now goes through the same exclusive-claim write as the other two backends, for consistency; its files never overlapped so nothing about it actually changes.",
                "12 more strings translated across all 29 languages, plus two diacritics fixed in Polish and Romanian.",
            ]),

        new("1.6.0", "2026-08-26",
            "One backend can be active at a time, AmethystTool leads the Mode list, and SteamTools is retired.",
            [
                "Fixed AmethystTool and a Mode both showing ACTIVE at once: installing one now always demotes the other, from a single stored slot instead of two flags that could disagree.",
                "AmethystTool is now the first card on the Mode page, with a description explaining what the fork actually does: auto-update off, nothing reported back.",
                "SteamTools is retired from the Mode page: upstream stopped updating it. Anyone still running it keeps their card and their Uninstall button.",
                "Installing AmethystTool over an old Mode now cleans up that Mode's stale claim on the shared proxy DLLs, so uninstalling AmethystTool no longer reports files as \"still needed\" when they are not.",
            ]),

        new("1.5.4", "2026-08-22",
            "Play a game straight from Manage, and the whole app moves to .NET 10 LTS.",
            [
                "Every game in Manage now has a Play button. If the game is not on disk it says Install and opens Steam's download for it instead.",
                "Steam is started for you when it is not already up, and the game is only handed over once it can accept it.",
                "Moved to .NET 10 LTS, supported until November 2028: .NET 8 stops getting security fixes in November 2026.",
                "Internal: the whole solution is checked by `dotnet format` in CI, and code signing for releases is documented and wired up.",
            ]),

        new("1.5.2", "2026-08-19",
            "Closing the window sends LuaTools to the tray instead of killing it, plus the follow-ups that were outstanding.",
            [
                "The window's X now hides LuaTools in the system tray and leaves it running: the Steam plugin's local bridge no longer dies with the window.",
                "Quit from the tray icon's Exit; double-click or Open restores the window. Turn the whole behaviour off under Settings → Startup.",
                "A silent install triggered by a web page still exits when it is done, so it leaves no process behind you never started.",
                "Hubcap no longer refuses a key by naming a key format it does not actually require.",
                "The Home greeting and the navigation rail now name this build correctly and read every label from the translations.",
                "Internal: the tray rule moved out of the window into a tested service, and API models are immutable once parsed.",
            ]),

        new("1.5.1", "2026-08-18",
            "A launch sequence that explains itself, a working Discord sign-in, and an accent switch that repaints.",
            [
                "Startup is a sequence now: Steam closes first, setup runs only if there is any, then you are offered Steam back.",
                "Steam is asked to close before it is forced, so the client gets the clean shutdown it expects.",
                "Fixed Discord sign-in: the app sent an OAuth parameter that broke the redirect back, so it always timed out.",
                "Accent colour applies when you choose Apply, and the switch now actually repaints: every palette brush was frozen.",
                "A colour retints the whole app (window, cards, borders and text), not only the highlights.",
                "Games can be removed from the Depots list, clearing their lua files and stored builds.",
                "Hubcap: a warning before the key expires, a masked key field, and a looser key-format check.",
            ]),

        new("1.5.0", "2026-08-18",
            "Hubcap integration follow-ups, plus a choice of accent colour.",
            [
                "Accent colour is now selectable: Amethyst, Green or Red, applied without a restart.",
                "Hubcap failure messages are translatable instead of hardcoded English.",
                "Outbound requests identify the app and retire pooled connections, so DNS changes are picked up.",
                "This changelog, readable from the About page.",
            ]),

        new("1.4.0", "2026-08-16",
            "Post-audit hardening. No new features; the theme is removing attack surface.",
            [
                "Store-page plugin auto-update is now OFF by default: it replaced a DLL in Steam's root without asking.",
                "Pre-install disclosure showing source, version, hash and which checks passed.",
                "Native directory junctions, replacing the shell-out that could be redirected.",
                "The Hubcap API key is stored DPAPI-protected rather than as plain text.",
            ]),

        new("1.3.0", "2026-08-16",
            "The Amethyst fork: private build, own identity, telemetry removed.",
            [
                "Renamed to LuaTools Amethyst, with an About page describing what this build is.",
                "Amethyst palette replacing ~376 scattered hex literals, checked for WCAG contrast.",
                "Telemetry and the DonateKeys upload removed.",
                "A startup guard that says so when the theme fails to apply.",
            ]),
    ];
}
