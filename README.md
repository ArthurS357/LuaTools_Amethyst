<p align="center">
  <img height="336" alt="luatools" src="https://github.com/user-attachments/assets/54702ada-93a8-439b-ab3e-5cd73747ed46" />
</p>

# LuaTools Amethyst

**An unofficial, privacy-focused fork of [LuaTools](https://lua.tools).** Not affiliated with or endorsed
by the upstream project.

A Windows desktop client for managing Steam manifest/lua configurations, built with WPF on .NET 10.
It browses and installs manifest sources, edits `stplug-in` lua files (depot pinning, per-depot
enable/disable), manages unlocker modes, launches games through Steam, and injects a companion plugin
into Steam's store pages. It ships translated in 29 languages and installs via Velopack; updating itself
is opt-in (see [Updating](#updating)).

Latest public release: **[v1.11.5](https://github.com/ArthurS357/LuaTools_Amethyst/releases/tag/v1.11.5)** (2027-01-01), a maintenance release with AmethystTool v1.8.7 (1.11.0 was the last big feature release) · Repository: <https://github.com/ArthurS357/LuaTools_Amethyst>

**Maintenance mode.** Since 1.11.0 the project is in maintenance and stabilization: new versions bring only bug,
security and Steam compatibility fixes.

### Checking which build you are running

Open the **About** tab in the app. It shows the product name, the exact version, and the repository
updates come from. The window title and the navigation footer show the name and version too.

If the app ever warns that it "may not be LuaTools Amethyst", the binary that is running does not
identify itself as this fork: most likely an official LuaTools installer was run over it, which brings
back analytics and the Steam key upload. Reinstall from the repository above.

---

## What is different from the official build

| | Official | This fork |
|---|---|---|
| Umami telemetry | Per-launch ping, no opt-out anywhere in the UI, spoofed Chrome User-Agent to get past bot filtering | **Removed.** No analytics request is made at all |
| DonateKeys | **On by default.** Scraped per-depot `DecryptionKey` values out of Steam's `config.vdf` and uploaded them over plain HTTP to a bare IP | **Removed.** See below |
| Cleartext requests | Key upload + manifest lookups | Only one metadata lookup remains, and it announces itself |
| App auto-update | Points at the official release feed | **Off by default**; opt in to this fork's own repo with `AppUpdateRepos`, official repos refused ([Updating](#updating)) |
| Theme | Default | "Amethyst" purple palette, centralised and contrast-checked; type, spacing and corner tokens, a visible keyboard focus ring, and a translucent shell that keeps WCAG AA text contrast |

### Why DonateKeys was not re-enabled

Reinstating it HTTPS-only was evaluated and rejected on evidence, not preference:

- The endpoint answers `401` over `http://` but `404` over `https://`: the route exists **only** on the
  cleartext entrypoint.
- Port 443 does complete a TLS handshake, but serves Traefik's **default self-signed placeholder
  certificate** (`CN=TRAEFIK DEFAULT CERT`), which is what Traefik returns when no certificate is
  configured. There is nothing to validate against.
- The host is a bare IP with no domain name, so a publicly trusted certificate cannot simply be pointed
  at it.

The only way to "use HTTPS" here would be to pin or ignore that self-signed certificate, which removes
peer authentication entirely: the decryption keys would go to whoever answered the connection. That is
worse than plain HTTP, because the padlock implies a protection that is not there. The feature stays out
until the operator publishes the endpoint on a domain with a CA-issued certificate; at that point it can
return as opt-in, default off. The full probe is recorded in
[`AppConfig.cs`](src/LuaToolsGui/AppConfig.cs).

---

## Updating

Automatic updates are **off by default** (since 1.7.6). The app makes **no update request at all** and never
replaces itself on its own. To update, download the latest release and run the installer:

```
https://github.com/ArthurS357/LuaTools_Amethyst/releases
```

The **About** tab links to the repository and says that automatic updates are off.

### Turning automatic updates on

Opt in by adding this fork's repository to `settings.json` (the **About** tab shows the folder):

```json
{ "AppUpdateRepos": ["https://github.com/ArthurS357/LuaTools_Amethyst"] }
```

The app then checks on launch and stages the update in the background; it is applied when you close the
app. The **About** tab's "Check for updates" uses exactly the same path. An update that was already
downloaded is **not** applied at the next launch, only on exit, so switching back to off never leaves a
pending version to swap in behind you.

List more than one repo for fallback: they are tried in order, which covers a primary repo becoming
unreachable (banned, DMCA'd, account removed) rather than merely being out of date. To turn automatic
updates off again, delete the key or set it to an empty array (`"AppUpdateRepos": []`).

The About tab always shows the feed that is actually in use (or that updates are off), so you can confirm
what took effect.

Entries are validated before use ([`AppUpdateSources.cs`](src/LuaToolsGui/Services/AppUpdateSources.cs)):

- `https://github.com/<owner>/<repo>` only. **`http://` is refused**: an update feed decides which
  executable replaces this one, so it is never accepted over a transport that can be rewritten.
- **The official LuaTools release repos are refused outright**, however they are spelled (casing,
  trailing slash, `.git`, `www.`). This is the backstop for the realistic mistake: someone pasting the
  upstream URL in to "get updates working" and quietly reinstating telemetry and the key upload.
- Rejected entries are logged to `plugin-backend.log` with the reason, so ignored config does not look
  like a broken app.

### Still: do not install official releases over this build

The blocklist protects the *auto*-updater. It cannot stop you running an official LuaTools installer by
hand: that restores telemetry and DonateKeys, in a program that still launches and looks the same.
The app warns at startup if the binary no longer identifies as LuaTools Amethyst, and the **About** tab
always shows what is actually running.

> **Scope:** all of the above concerns the app updating **itself**. Plugin, unlocker, Steamless and
> manifest downloads use entirely separate sources and are unaffected whether self-update is on or off.

---

## Remaining cleartext endpoint

Exactly one HTTP request survives, and the app tells you about it.

**`http://167.235.229.108/check_apis?appid=<id>`**: the source-availability lookup.

### What it is, precisely

It is **metadata only**. It returns a `{ source name → "available" | "unavailable" }` map. It never
transfers a manifest, a zip, a lua file or anything else that gets installed: downloading resolves a
source **by name** against lua.tools and fetches a **signed HTTPS** URL.

- **What is exposed:** the appid you are looking up, and nothing else. No account, token, API key or
  Steam credential is involved. An observer can also forge the answer, so treat "available/unavailable"
  as a hint rather than a fact: a forged reply can hide a source or advertise a dead one, but it cannot
  redirect a download.
- **Why it is still HTTP:** the server has no working TLS (probe above). Pointing the constant at
  `https://` would break the feature rather than secure it.

### Why it is not disabled by default

It is metadata, but it is not optional-feeling: **the source list you pick from IS its response.** With
it off, most users see no sources at all except the key-gated Hubcap one. Defaulting it off would
disable the app's main function to hide an appid, so the trade-off is made explicit instead of silently
chosen for you.

### Controlling it

**Stop the call entirely** (LuaTools then never contacts that host):

```json
{ "EnableSourceAvailabilityChecks": false }
```

Downloading still works for everything that doesn't depend on the lookup: Hubcap with your own API key,
drag-and-drop `.lua`/`.manifest`/`.zip`, and `luatools://` links. Turning it off degrades gracefully:
the source list is simply empty, not an error.

**Or keep it and tune the disclosure:**

```json
{ "InsecureMetadataNotice": "once" }
```

| Value | Behaviour |
|---|---|
| `"once"` | *(default)* One notice per session |
| `"always"` | A notice before **every** call: noisy on purpose, for auditing what the app contacts |
| `"off"` | No notice. The request still happens |

An unrecognised value falls back to `"once"` rather than `"off"`: a typo must not silently switch a
privacy disclosure off. The older `"WarnOnInsecureMetadata": false` is still honoured as `"off"`.

Everything else (sign-in, manifest/plugin/unlocker downloads, GitHub access) is HTTPS.

A second HTTP URL used to exist: a hardcoded `http://167.235.229.108/<appid>` download source in the
built-in fallback list. It turned out to be dead data (nothing ever read the field), so it was deleted
rather than gated.

---

## Where the Fixes catalog comes from

The Fixes tab no longer depends on a single site. It reads, in order:

1. **This project's own catalog mirror**, [`ArthurS357/LuaTools-Catalog`](https://github.com/ArthurS357/LuaTools-Catalog)
   (`catalog.json`, refreshed by a GitHub Action). It carries the lua.tools listing **plus fixes lua.tools does not list**.
2. **lua.tools**, if the mirror cannot be reached.
3. **A saved copy on disk**, so the tab still opens with the network cut. The page says when it is showing the saved copy.

A fix that only the mirror carries (an "orphan", `source: "merged"` in the catalog) is held to a stricter rule than the
rest: it is downloaded only from a public `https` link, and only if its **SHA-256 matches the catalog**. A mismatch discards
the file; there is no "download anyway". The file stays opened and locked from the moment it is hashed until it is applied,
so it cannot be swapped in between. Installed games with no fix at all in the catalog are listed in a banner you can close;
the app remembers that you closed it.

**DNS fallback.** If your system DNS fails for LuaTools, Hubcap or GitHub hosts, the app can resolve them through Cloudflare
DoH (`1.1.1.1`, HTTPS only). **Settings → Network** has three modes: *Auto* (default: only after a real DNS failure),
*Always* and *Never*. When it is active, those host names are sent to Cloudflare; nothing else is. Switching back to *Auto*
forgets an earlier failure in the same session.

---

## Downloaded fixes are screened before they touch your disk

Fixes and manifests downloaded on the Fixes page arrive as archives that end up either in Steam's folders or
inside a game's install directory. Before anything is written, [`FixAnalyzer`](src/LuaToolsGui/Services/FixAnalyzer.cs) inspects
the staged download and **refuses** it on:

- **Path escapes (zip-slip)**: entries traversing out of the target folder with `..`, or using absolute
  or UNC paths. This closed a real hole: the fix extractor previously joined entry paths straight onto
  the game folder, so an entry named `C:\Windows\...` wrote there.
- **Duplicate destinations**: two entries resolving to the same file, a known way to have a checker
  inspect one payload while the extractor writes another.
- **Absurd size or shape**: implausible entry counts, oversized entries, and decompression bombs
  (measured by expansion ratio, and only above a size floor so ordinary compressible files are unaffected).
- **Dangerous lua**: `os.execute`, `io.open`, `loadstring` and friends, screened by the same denylist
  the installer uses, and screened a **second time** after de-obfuscation so `"os" .. ".execute"` or
  `"\x6f\x73"` is caught too.
- **Unreadable archives**: something that cannot be inspected is not extracted.

Things that are **recorded but allowed**, because blocking them would break legitimate fixes: executables
(a game fix is executables), nested archives, and lua lines that are not recognised manifest directives.
Every decision is written to `plugin-backend.log`, and a refusal is shown as a toast explaining why.
(The file keeps that name for continuity: it is the app's only log, not just the plugin bridge's. The
class behind it is `AppLog`.)

Manifest zips installed any other way (the Add page's downloads, the store plugin, the local bridge)
do **not** go through `FixAnalyzer`. For those, [`LuaInstaller.InstallZip`](src/LuaToolsGui/Services/LuaInstaller.cs)
only extracts `.manifest` entries named `<depot>_<gid>.manifest`; anything else in the archive is skipped
and reported.

A zip **you** hand in, dropped on the drop zone, picked with Browse, or pasted with **Ctrl+V** on the Add page
(1.9.4), does go through `FixAnalyzer` first, with a stricter rule than Fixes: an `.exe`/`.dll`/`.bat`, a symlink
entry or a path outside the archive's folder refuses the whole zip, because a manifest package never needs any of
them. A package wrapped in one folder with a readme next to it (the usual Discord shape) installs as is.

## Where Modes and the Plugin come from

The Mode and Plugin pages are **managers, not bundlers**: nothing they install ships inside this app. Each
one fetches a GitHub release, verifies it, and places the result. These are the sources:

| Page | Source repository | What it places | Where |
|---|---|---|---|
| Mode: AmethystTool | `ArthurS357/BetterSteamTools-Amethyst` | `AmethystTool.dll`, `amethysttool.toml`, `dwmapi.dll`, `xinput1_4.dll` | Steam root |
| Mode: BetterSteamTools | `OpenSteam001/OpenSteamTool` | `dwmapi.dll`, `xinput1_4.dll`, `OpenSteamTool.dll` | Steam root |
| Mode: BST Nightly | `madoiscool/OST-Nightly` | the same three | Steam root |
| Plugin: ArthurS357 (default) | `ArthurS357/Front-end-Amethyst` | `plugin.zip`, `winmm.dll` | `%AppData%`, Steam root |
| Plugin: madoiscool | `madoiscool/LTSP` | `plugin.zip`, `winmm.dll` | `%AppData%`, Steam root |
| Manage: Remove Steam DRM | `atom0s/Steamless` | `Steamless.CLI.exe` (**executed**) | cache |

**SteamTools** (`mendy-tools/verynotsusdllsthataredefnotstrelated`, `dwmapi.dll` + `xinput1_4.dll`) is no
longer offered: upstream stopped publishing updates for it, so LuaTools will not install it any more. Its
definition stays in the app so an existing install keeps its uninstall record and keeps its proxy DLLs protected
from being removed by something else, and if SteamTools is still your active Mode, its card stays on the page so
you can uninstall it.

**CloudRedirect** was removed entirely: its repository and account no longer exist, and it is outside this fork's
privacy and trust policy. LuaTools does not download, run, detect or offer it, and contacts no CloudRedirect
server. A `cloud_redirect.dll` an older build placed in the Steam root is left where it is; delete it by hand if you
no longer want it.

### The Plugin has two sources, and you pick one

The Plugin row is the only one with more than one entry, because more than one creator publishes a build of
the plugin. The page lists each as its own card (the same layout the Mode page uses for its mutually
exclusive backends) and **you choose which one is active**. The active source is the one that gets
installed, updated and reported on; `ArthurS357/Front-end-Amethyst` is the default for a fresh install, and
anyone already installed from `madoiscool/LTSP` stays there until they say otherwise.

**A failure never switches source.** If the active source publishes nothing installable (no release, no
tag, a missing asset, an asset URL pointing outside its own repository, or no published SHA-256) the page
says so in plain words and the install fails. It does not quietly install the other creator's build
instead. That is a deliberate change from an earlier build, which fell back automatically: falling back
sounds like resilience, but it means anyone who can make one source fail (a block, a rate limit, an outage)
also decides what lands next to `steam.exe` in its place.

The active source changes when (and only when) **you** change it: *Use this source* on a card, or the
`PluginSource` key in `settings.json`. Nothing else moves it, and no failure, outage or app update ever
does. See [`PluginSource`](#pluginsource) for what editing that key by hand means for auto-update.

Each source faces the **same fail-closed check**, and it is applied per-source: its newest release must
carry a tag, carry every asset an install places, point every one of those assets at *its own* repository,
and publish a SHA-256 for each. A source failing any of those is refused whole: its assets are never mixed
with the other's, and one repository's digest is never accepted for another repository's bytes.

**To switch**, press *Use this source* on the card you want. That runs a complete install of that
repository (the same download, pin, hash and archive-screen checks as any other) and only writes your
preference once it has fully succeeded. A failed switch leaves you exactly where you were: same source,
same files, same recorded install. A successful one replaces the frontend directory outright, so the
previous creator's files do not survive underneath the new one's.

The choice lives in `settings.json` as `"PluginSource": "owner/repo"`, and the list of sources itself is
**compiled in and not configurable**: for the same reason the AmethystTool pin is. The file *selects* from
the two repositories this build ships and cannot name a third, so hand-editing it (or anything else running
as your user editing it) can change which vetted source you are on but cannot introduce an unvetted one. A
value naming anything else is ignored and the default is used.

The Plugin page shows the active source on the status card and on the source cards, and the pre-install
notice names it too, so which creator you are installing from is never implicit.

Every one of them is verified as described under [GitHub mirrors](#github-mirrors) (HTTPS, GitHub host,
**pinned to the owner/repo in this table**, and SHA-256 fail-closed) and `plugin.zip` and
`AmethystTool-*.zip` additionally go through the same
[archive screen](#downloaded-fixes-are-screened-before-they-touch-your-disk) the Fixes page uses, so a
decompression bomb inside a genuinely-published release is refused too.

### AmethystTool

`AmethystTool` is an independent fork of BetterSteamTools maintained alongside this app, focused on
privacy: **auto-update is disabled and it reports nothing back**. Its card is **first** on the **Mode**
page, above the other unlockers. It belongs there rather than with the store-page plugin because it is the
same kind of thing they are: `dwmapi.dll` and `xinput1_4.dll` are proxy DLLs that `steam.exe` loads by name
and that forward into `AmethystTool.dll`, all of it sitting in the Steam install root next to `steam.exe`,
and those first two are the very files BetterSteamTools and BST Nightly place. Having AmethystTool
installed and having a Mode installed are the same slot, so LuaTools shows them in the same list, and a
Mode install and an AmethystTool install cannot run at the same time. Install it from the **Install**
button on the Mode page; Steam is stopped for the copy and relaunched afterwards, because those DLLs are
locked while it runs.

**Exactly one backend shows as ACTIVE.** Which one holds the proxy-DLL slot is a single stored value, not a
flag per card, so installing AmethystTool demotes whichever Mode was active and installing a Mode demotes
AmethystTool. The badge also needs the payload to still be on disk, so deleting the files by hand outside
the app does not leave a card claiming to be active.

Three things about it are worth knowing before you press it:

- **Exactly four files are ever written.** The release archive also carries `INSTALL.txt`, `README.md`,
  `RELEASE_NOTES.md` and `TESTING.md`; those are documentation and never reach your Steam folder. The list
  is an allow-list, so a file a future release adds is ignored rather than installed by default.
- **Nothing is overwritten without a copy first.** If `dwmapi.dll` or `xinput1_4.dll` is already there
  (because another tool owns it, or because you are reinstalling) the existing file is moved into
  `AmethystTool-backup-<timestamp>\` inside your Steam folder *before* the replacement is written. The
  Mode page tells you which folder. That includes `amethysttool.toml`: reinstalling replaces the config,
  and your previous one is in that folder. The settings you changed in `[compatibility]`, `[shadow]`, `[log]`,
  `[manifest]` (`url`, `failover`, `url_template`), `[remote] url_template` and `[lua] paths` are copied into
  the new file.
- **An unverifiable release is refused, not installed.** The pinned `v1.8.7` archive
  (`AmethystTool-v1.8.7.zip`) must match the SHA-256 compiled into the app
  (`be169d4e7ab2311adf4db794b5a73a8eb68973d6c9fd59a7b165e3f53b3d0ed3`), whatever the release metadata says;
  any other release needs the SHA-256 GitHub itself publishes for the asset (a digest served by a mirror is
  refused). If it is missing or does not match, the install stops. There is no setting to turn the check off.
- **`seteticketurl` only in `manifest.lua` (v1.8.7).** In any other `.lua` the call no longer exists, and the sandbox
  compatibility check flags those files.
- **The engine's Lua sandbox (v1.8.3, Lua 5.5.0).** AmethystTool v1.8.3 loads only `base`, `coroutine`, `table`,
  `string`, `math` and `utf8`; `os`, `io`, `package`, `debug`, `require`, `load`, `dofile`, `loadfile`,
  `collectgarbage` and `xpcall` are gone (`pcall` stays), `setmetatable` refuses `__gc` and `__close`, a script
  gets 5 s of CPU per call and 128 MB of memory, and `addappid` keeps a key only if it is exactly 64 hex digits.
  The manifest screen refuses those names too and logs a keyed `addappid` whose key the engine would drop. `http_get`, `http_post`, `fetch_manifest_code` and `fetch_manifest_code_ex` exist only for your
  own `config\stplug-in\manifest.lua`; a game's `<appid>.lua` sees `nil`, reaches another file's global only
  as `_G.name`, and calls a `string` extension as `string.x(s)`, not `s:x()`. The lua this app generates uses
  only `addappid` and `setManifestid`, the manifest screen refuses any lua that names those four functions,
  and the app never lists, replaces or removes `manifest.lua`. A default v1.8.3 build compiles `[cloud]` and
  `[[inject]]` out and reads no `[update]` table; the app never writes any of them, nor the `[http]` timeouts.

### Uninstalling a plugin or a Mode

The Plugin page's card, and every card on the Mode page, have an **Uninstall** button. It works from an
**install record**, not from a list of file names, and that distinction is the whole reason it is safe to press.

LuaTools keeps that record in `%AppData%\LuaToolsAmethyst\install-manifest.json`: which plugin placed which
files in your Steam folder, when, and what each one hashed to. Uninstall removes exactly those, and:

- **A file another install still needs is kept.** `dwmapi.dll` and `xinput1_4.dll` are placed by
  AmethystTool *and* by every one of the Mode page's unlockers, and only one of them ever holds the slot at
  once (see above), so removing them out from under the other is the one thing that must never happen.
- **Whichever one you install last takes those two names off the other's record: in both directions.**
  Installing AmethystTool over a Mode, or a Mode over AmethystTool, ends with exactly one install claiming
  the proxies: the one whose bytes are actually on disk. This matters more than "leftover clutter" would
  suggest, because a name claimed by *two* records is a name **neither** can remove: each reads the other's
  claim as "still needed by another install", and both Uninstall buttons then report the files as kept.
  Only the names the new install genuinely overwrote are taken over: `AmethystTool.dll` and
  `amethysttool.toml` are never touched by a Mode, so they stay AmethystTool's, and its record survives
  reduced to them. A file the install could not write (Steam had it locked, or the folder needs
  administrator rights) stays claimed by whoever did place it.
- **A stale claim is still honoured.** One left over from before this cleanup existed keeps the files in
  place and says so, rather than guessing them safe to delete.
- **Nothing is deleted, it is moved.** Everything removed goes to `Removal-backup-<timestamp>\<plugin>\`
  inside your Steam folder. Changed your mind, or something else needed that file? Move it back.
- **Steam is closed and is not reopened for you.** The files are locked while it runs, so it has to go
  down; bringing it back up unasked (onto a client that was loading a DLL a moment ago and now is not)
  is not the uninstaller's call. Reopen it when you are ready.
- **No record, no removal.** If the button is disabled, LuaTools cannot prove which files next to
  `steam.exe` are its own: most likely you placed them by hand. It will not guess. Reinstall through the
  app to create a record, or remove the files yourself.

To remove AmethystTool by hand instead: close Steam, delete `AmethystTool.dll`, `amethysttool.toml`,
`dwmapi.dll` and `xinput1_4.dll` from the Steam root (leave the last two if a Mode is active), and (if you
want the files it displaced back) move them out of the newest `AmethystTool-backup-*` folder.

### Uninstalling a Mode

The active Mode's card gains an **Uninstall** button, and it runs the same machinery as the Plugin page:
same install record, same shared-file rule, same backup folder, same "Steam stays closed" decision.

A Mode only becomes uninstallable once LuaTools has installed it. Installing or switching a Mode now writes
an `install-manifest.json` entry naming the files it placed; only one Mode entry exists at a time, and
switching folds any file the previous Mode abandoned (`OpenSteamTool.dll`, typically) into the new entry, so
one uninstall clears the whole chain instead of stranding a file nothing admits to owning.

AmethystTool's entry is handled differently, and deliberately: it is **trimmed**, not folded in. It is not a
Mode, so it is not part of that chain, and it names two files (`AmethystTool.dll`, `amethysttool.toml`) that
no Mode places and no Mode may claim. Installing a Mode takes only the proxies off it.

The store-page plugin records through the same call, and nothing about it changes: it claims `winmm.dll` and
`winmm_real.dll`, which no Mode and no AmethystTool payload ever places, so there is never anything to take
off anyone. It goes through that call so all three installers write the record the same way: a new loader
slot cannot quietly bring the two-claims-one-file deadlock back by being wired up the old way.

Two consequences worth knowing:

- **A Mode that was auto-detected cannot be uninstalled from the app.** On first run with no Mode selected,
  LuaTools hashes the DLLs next to `steam.exe` against published releases and adopts a match as the active
  Mode. That proves what those files *are*, and nothing about who put them there, so no record is written,
  and the card shows a short explanation instead of a button you would not want enabled. Reinstall the Mode
  through the app to create a record, or remove the files yourself.
- **A file AmethystTool still claims is left alone**, exactly as a Mode's files are left alone when
  AmethystTool is uninstalled. You are told which names stayed.

After a successful uninstall the Mode selection returns to "none" and the Mode page goes back to offering
each Mode as something to install. `settings.json` is unaffected beyond that one field, which has always
been allowed to be absent.

### Steam is closed and is not reopened, on purpose

This is true of **every** uninstall path (the store-page plugin, AmethystTool, and now Modes) and it is a
deliberate difference from install, which does relaunch Steam.

The files being removed are proxy DLLs that `steam.exe` loads by name, so they cannot be moved while it is
running: the uninstall asks Steam to close, and forces it only if it refuses. Bringing it back up
afterwards would put a client on screen that was loading a DLL a moment ago and now is not: an unasked-for
restart into a state the user has not yet had a chance to look at. That call is yours. Every uninstall toast
says Steam was closed, and the **Restart Steam** item in the sidebar reopens it when you are ready.

### You are told before anything is applied

Verification used to be entirely silent: it worked, and you had no way to see that it had. Immediately
before an artifact is written (after it is downloaded and verified, before it goes anywhere near your
Steam folder) a notice shows what is about to happen:

```
Installing from ArthurS357/Front-end-Amethyst
plugin.zip · version v1.0.0 · 2 file(s)
SHA-256 e3e2d22e098ff3fb
Verified: repository pinned · SHA-256 matched · archive screened
```

It carries a **Cancel** button and waits a few seconds before continuing on its own. Cancelling costs
nothing: at that point everything still lives in a temp folder and not a byte has been written to the
Steam root.

The notice is **advisory and deliberately fails open**: if it cannot be shown (a silent auto-update, the
HTTP bridge, no window), the install proceeds. That is not a hole. The checks that actually protect you
already ran and already refused anything they could not prove; making a UI fault block installs would
create an outage without adding safety. The short hash is there so you can compare it against what the
release publishes if you want to.

### Honest limits of that

**Most of these are not this fork's repositories, and this fork cannot make them so.** They are the
upstream and community projects that actually build these binaries; there is nothing to mirror that would
not just be a stale copy of someone else's work, re-signed by us and no more trustworthy for it. Two
consequences are worth stating plainly rather than leaving implied:

- **The pinning guarantees provenance, not intent.** It proves the bytes are the ones the pinned
  repository published. It cannot tell you whether that release is benign. If one of these projects ships
  something hostile, this app will faithfully verify it and install it. That applies to the fork's own
  plugin repository exactly as much as to anyone else's: being ours is not evidence.
- **There is a deliberate asymmetry with the app's own updates.** `AppUpdateSources` refuses to let the
  app update *itself* from `madoiscool/LuaTools`, because that repo publishes the official build with the
  telemetry and key-upload this fork removed. That refusal does not, and cannot, extend to the loader DLL:
  upstream's `madoiscool/LTSP` is still one of the plugin sources you can select, and keeping it selectable
  is the point; it is what users who were installing from there before continue to get. The difference is
  that it is now a choice you make and can see, not a place an install can end up on its own.

What is available today to reduce exposure, in rough order of effect:

1. **`PluginAutoUpdate` is off by default.** Nothing in the Steam root changes unless you press
   Install/Update on the Plugin page. Set it to `true` only if you want silent updates back.
2. **Read the pre-install notice** and press Cancel if the source or version is not what you expected.
3. `"GithubDownloadMirrors": []` and `"GithubApiMirrors": []`: direct connections only, which removes the
   mirror operator from the picture entirely and makes the repository pin belt-and-braces.
4. Don't install the Plugin at all. Modes, downloads and the Fixes page work without it; the Plugin only
   adds the "Add via LuaTools" button on Steam store pages.

Running a curated mirror of these projects is the one real alternative, and it is a maintenance commitment
(tracking five upstreams, re-publishing, and owning the delay when a fix lands upstream and not on the
mirror) rather than a code change. It is not done here, and the code does not pretend otherwise.

### If an install is refused

A refusal is the app doing its job: it could not prove the bytes were what the project published, so it
stopped. The message names which check failed. Do **not** work around it by disabling verification; there
is deliberately no setting for that. Instead:

1. **Try again.** The most common cause is a mirror serving a stale or truncated response. Retrying often
   hits a different mirror, or GitHub directly.
2. **Cut the mirrors out.** Set `"GithubDownloadMirrors": []` and `"GithubApiMirrors": []` in
   `settings.json` and retry. If it now succeeds, a mirror was the problem.
3. **Install by hand.** Go to the release page for the repository in the table above, download the asset
   yourself over HTTPS, and compare its SHA-256 against the digest GitHub shows for that asset:
   ```powershell
   Get-FileHash .\winmm.dll -Algorithm SHA256
   ```
   Only if they match, place the file yourself: loader DLLs and Mode DLLs go in the Steam root (next to
   `steam.exe`, with Steam fully closed); `plugin.zip` extracts to `%AppData%\LuaToolsAmethyst\plugin`. You are
   performing the verification the app would have performed: if the hashes differ, do not use the file.
4. **A release with no published digest cannot be verified at all.** GitHub only began populating the
   asset `digest` field in mid-2025, so older releases carry none. The app refuses those rather than
   guessing, with one audited exception (`SteamlessPinnedSha256`, a hash compiled into this build).

## The Home page says what state everything is in

The Home page is a dashboard, not a splash screen: it answers the questions the other pages own, without
you having to open them.

- **Steam: where it is, and whether it is running right now.** Those are separate facts, and the second is
  the one that decides whether an install can write to your Steam folder at all. It is stated in words, not
  only by colour.
- **Which backend holds the proxy DLLs**: a Mode, AmethystTool, or nothing. There is one slot, so there is
  one answer. AmethystTool counts as active only when it is *selected* **and** its files are still on disk,
  so a payload deleted outside the app is not reported as running.
- **The store-page plugin's status**, with an inline Install when it is not there.
- **Which build you are running**, read from the same place as the nav footer and the User-Agent, so the
  three cannot disagree about it.
- **Whether self-update is off.** That is the property this fork exists for, so it is stated on the first
  page rather than left for you to find under About. It reads the updater's live resolution, not the raw
  `settings.json`: what the page says is what the app actually does.

A **Refresh** button re-reads all of it. Steam can be opened or closed, and a Mode installed, entirely
outside LuaTools; without that the dashboard would go stale and keep asserting the old state.

Nothing on the page makes a network call while it loads. The only path that can reach the network is the
plugin tile's version check, which does not hold the page up, and the **Updates** shortcut, which just
opens the About page, where the manual check already lives. Home holds no second route to the updater.

## Closing the window leaves LuaTools in the tray

Clicking the window's **X** hides LuaTools to the system tray and leaves it running. The tray icon
double-clicks to restore, and its right-click menu offers **Open** and **Exit**: **Exit** quits.

That is the default because the window is not the whole app. LuaTools runs a local HTTP bridge on
`127.0.0.1:6767` that the Steam store-page plugin talks to; quitting takes it down, and the store-page
integration then stops answering with nothing on screen to say why. It used to quit, with close-to-tray
available but switched off by default.

**Settings → Startup → When closing the window** has three choices:

- **Minimize to System Tray** (default).
- **Close LuaTools only**: the X quits.
- **Close LuaTools and Steam**: the X also asks Steam to exit. It is never killed, and only your click on the X does
  this: a language relaunch, the startup guard and Windows sign-out leave Steam alone.

The choice is persisted, so the default only decides for anyone who has not expressed one.

One deliberate exception: a headless `luatools://install/silent/<appid>` launch (which any web page can
trigger) still exits once it has reported the result, unless you have explicitly asked for a tray-resident
app. It does not leave behind a process you never started.

## The Downloads page

Manifest and depot downloads share one queue, and the **Downloads** tab shows everything the app is fetching right now and
what it fetched before. It is empty until something has been added from the **Add** page or fetched from **Depots**.
Destructive actions anywhere in the app (uninstall, delete, clear history, restore all) use the red *Danger* button and are
never the default button of a dialog.

## Playing a game from the Manage tab

Each game in **Manage** has a primary action button, and the same action is on the card's right-click
menu. The label follows the game's state on disk:

| Files on disk | Button says | What it fires |
|---|---|---|
| Yes | **Play** | `steam://rungameid/<appid>` |
| No | **Install** | `steam://install/<appid>`: Steam's download dialog |
| Steam not located | **Play** | `steam://rungameid/<appid>` |

The third row is not a bug. When Steam cannot be located the library is *unreadable*, which is a
different answer from "read it, the game is not there", so the app does not claim to know. `rungameid`
is self-correcting in that case: Steam answers it with its own install prompt for a game you own but do
not have, and with the store page for one you do not own. Refusing instead would strand you behind a dead
button in exactly the case where the app is the one that is unsure.

If Steam is not running it is started first, and the URL is held back until the client can actually accept
it: `steam://` sent at a Steam that is still booting is dropped silently, which reads as "the button did
nothing". Steam gets 45 seconds to come up. Nothing blocks the window while that happens.

Only a numeric appid in a closed range reaches the shell. The URL is handed to `Process.Start` with
`UseShellExecute = true`, so a validated `long` (never a passed-through string) is what makes the result
provably a well-formed `steam://` URL. An appid that fails validation starts no process at all; there is
no raw-string fallback. See `SteamLaunchPolicy` (the decision, pure and tested) and `SteamGameLauncher`
(the I/O).

## Recent features

Public through 1.9.0:

- **Independent Fixes catalog** with an offline copy and checked orphan fixes (see above), 1.8.2.
- **DNS fallback** with a Settings → Network selector (1.8.0 / 1.8.1).
- **Hardening round after the catalog** (1.8.2): the Steamless download pinned to `atom0s/Steamless` and screened, the CEF
  bridge restricted to `https://store.steampowered.com`, fixed staging file names, redirects checked hop by hop, cookies off
  for the DoH client, log lines and toasts that hide your profile folder.
- **Hubcap key kept safe** (1.9.0): stored with Windows DPAPI; if DPAPI cannot encrypt it, it is kept in memory for
  the session only and never written to `settings.json`, and Settings tells you to enter it again after a restart.
- **Redesigned UI** (1.9.0): one set of type, spacing and corner tokens across every page and dialog, names and
  tooltips on icon-only buttons, a keyboard focus ring, empty/loading/error states, and a closable banner for installed games
  with no fix. The accent still switches live.
- **Install status.** The Manage tab shows which games are already installed on disk.
- **Save backup.** Back up and restore game progress, with custom folders supported and backups organised
  in one folder per game name.
- **Startup guard.** The app refuses to open while Steam is already running, so AmethystTool is injected
  correctly.
- **Manifest warning.** You are notified when a source does not deliver the manifests needed for the
  download.

Public in 1.10.0 (built in the 1.9.1–1.9.5 internal builds), working without Hubcap:

- **Paste to install** (1.9.4): Ctrl+V on the Add page installs `.zip`/`.lua`/`.manifest` files copied in Explorer,
  the same way as dropping them.
- **Generate local package** (1.9.4): Manage builds a package for a game Steam already has installed, from its
  appmanifest, depotcache and `config.vdf` only (read-only, offline), into the manifest backup folder. A key
  `config.vdf` lacks (a game installed through a lua) comes from the installed `config\stplug-in\<appid>.lua`. Every
  depot needs its manifest and decryption key, or nothing is written. A lua-only backup is completed with the
  manifests and keeps every DLC and key its lua unlocked; a backup that already holds manifests is kept, not
  replaced; keys never reach the log. Note that the package holds
  those keys, so a backup folder synced to a cloud drive uploads them with it.
- **Export index** (1.9.5): Settings › Manifest backup writes `manifest-index.json` at the vault root: appid, name,
  `complete`/`lua-only`, depot count, zip name, size and SHA-256 of every backup that verifies. Never a key or lua text;
  once exported, it stays automatically in sync across vault writes, promotions and imports.
- **Custom source** (1.9.5): a read-only folder (another vault, or loose `<appid>.zip` files) set in Settings. The Add
  search lists matches from it and from the local backup, with an origin badge and a one-click Install that works
  without Hubcap. The copy is checked against `manifest-index.json`/`metadata.json` (SHA-256) and the drop screen
  first; any mismatch installs nothing. The folder is never written.
- **Import folder** (1.9.5): brings packages from a folder into the vault after the same checks: new games are
  imported, lua-only backups are completed, backups with manifests are kept, bad zips are refused.
- **Coverage** (1.9.5): Verify also reports the installed games with no backup, and one button generates their
  packages with Generate local package.

Public in 1.10.5 (built in the 1.10.1 to 1.10.3 internal builds):

- **AmethystTool v1.8.1** pinned to its SHA-256, with a stricter manifest screen to match (see [AmethystTool](#amethysttool)).
- **Add page redesign**: a spotlight of the top sellers, ‹ › pagers on the featured strips, and an *Installed* /
  *In offline vault* badge on cards, results and the game card, read from your own `stplug-in` and vault only. The
  search box holds its × and the detected mode (App ID, Steam link or game name); results copy their App ID in one
  click and open the store page in Steam; offline packages show a cached cover and a *complete* / *lua only* badge.
- **Settings redesign**: the General tab shows the Hubcap key as a card (status, days left, expiry date, daily quota,
  Refresh / Replace key / Clear) next to the Discord account card and a language picker with its code. Install &
  Network gets icon rows, a card picker for DNS fallback, separate Steam and Saves cards, and custom save folders as
  rows with their App ID. Backup & Maintenance shows the manifest backup mode as option cards, the vault and custom
  source folders with an *Open* button, and every action (back up, verify, export / import, *Clear Content Cache
  (AppInfo)*, backup cleanup) as one row with its buttons on the right (under the text in a narrow window).
- **FastFetch stays off** unless you turn it on: a `luatools://` install fetches the manifest for that install only
  and no longer saves FastFetch as on, and the first-run *Apply recommended settings* no longer turns it on. If an
  earlier version already turned it on, it stays on until you switch it off in Settings.
- **Local health scan (`AmethystTool` × Steam)**: 100% offline diagnostics checking `steam.exe` and `steamclient64.dll`
  against a local `health-baseline.json` baseline, `AmethystTool v1.8.1` payload and `tools/` binaries
  (`version_pin.exe`, `pattern_migrate.exe`), and recent engine logs for hook, signature, or Lua sandbox failures. Runs
  in the background on startup (popping up on alerts, or always if opted in) and on demand via *Check health now* in
  *Settings → Backup & Maintenance*.
- **Pre-release audit**. Security: the local API's URL reservation uses the System32 `netsh` with your account SID,
  the plugin bridge only talks to a loopback DevTools socket, the local API caps request bodies (413) and rejects
  malformed JSON (400), a GitHub 404 is never retried on a mirror and a mirror's digest never vouches for a mirror's
  download, fix/manifest zips with alternate data streams, symlinks or oversized entries are refused, and the Hubcap
  key no longer stays in plain text in `settings.json.bak`. Performance: *Restart Steam* runs off the UI thread and
  hidden progress rings stop animating. Accessibility: Manage tiles are keyboard/Narrator buttons, dialogs and
  flyouts keep focus inside and give it back, Esc closes every dialog, text keeps 4.5:1 contrast in all four
  palettes, and long titles, banners and the pager no longer clip or overlap in a narrow window.
- **Audit gaps closed.** Security: `luatools://` App IDs are bounded, logs mask more forms of your user folder plus the
  local API token and decryption keys, helper processes start from their full Windows path, and repairing the local
  API's URL reservation first removes an old one open to Everyone. Performance: fewer file hashes in Builds.
  Interface: narrow windows no longer clip the Manage toolbar, depot header, Add sources or download
  rows, `Ctrl+K` searches depots on a build page, `F5` checks for updates on Extensions, and more controls are named
  for screen readers.
- **Cards and headers.** Manage and Depots grid cards have one uniform width, matching Fixes, and the game header on a
  Depots page wraps flush with the title.

Public in 1.11.5, a maintenance release:

- **AmethystTool v1.8.7.** The engine pin moves to `v1.8.7`. Update the engine on the Extensions page; updating the app
  does not replace an installed AmethystTool.
- **Close button.** Three choices: tray, close LuaTools only, or close LuaTools and Steam.
- **Steam compatibility.** The BetterSteamTools Nightly is retired, Steam is no longer started with a System32 DLL
  preference inherited from LuaTools, and Remove Steam DRM looks behind launchers.
- **Safer writes and screen readers.** Install records and covers survive a failed write, and more lists are named for
  screen readers.

Public in 1.11.4, a maintenance release:

- **AmethystTool v1.8.6.** The engine pin moves to `v1.8.6` (SHA-256 `5D53C587...A9B6EA3C`), which fixes lua games
  failing with "Invalid content configuration" on Steam 11.36.18.21. Update the engine on the Extensions page;
  updating the app does not replace an installed AmethystTool.
- **AppInfo cache.** *Clear content cache (AppInfo)* also moves Steam's new `appcache\appinfo\` folder aside, and the
  launch options editor says that format is not supported.
- **Dates.** Backup names, log lines and the daily download count no longer follow the interface language.

Public in 1.11.3, a maintenance release:

- **Engine update keeps your config.** The `amethysttool.toml` keys listed under [AmethystTool](#amethysttool) survive an update. A
  `url = "opensteamtool"` left from before engine `v1.3.0` is kept too: change it to `wudrm` or `steamrun` by hand.
- **Held lua and logs.** A live lua held open is retried for up to 370 ms, and the log masks more of what the engine
  writes (hex dumps, tokens, CD keys, engine links).

Public in 1.11.2, a maintenance release:

- **Safer writes.** Re-applying a Denuvo fix keeps the originals, and a file held by another program is left intact
  and logged instead of half written (Denuvo fixes, the live lua, `opensteamtool.toml`, the Millennium plugin config,
  Steamless). If you re-applied a fix on 1.11.1 or earlier, run *Verify integrity of game files* in Steam.
- **Screen readers.** List rows are announced by their own text.
- **Store bridge, stability and logs.** One time limit covers each call to the store page, a page that fails to load
  no longer closes the app, and depot manifest names stay readable in the log.

Public in 1.11.1, a hotfix:

- **AmethystTool v1.8.4.** The engine pin moves to `v1.8.4` (SHA-256 `DBE24BE7...AF4A3204`). Its `dwmapi.dll` proxy
  no longer forwards to itself, which stopped Steam 11.34.72.15 with "Failed to load steamui.dll". Update the engine
  on the Extensions page; updating the app does not replace an installed AmethystTool.

Public in 1.11.0 (with the 1.10.6 to 1.10.8 internal builds below), the last big feature release:

- **Offline vault browser.** A fourth **Vault** tab in Games lists your manifest vault with search, filters and
  one-click reinstall through the usual overwrite confirmation.
- **Saves and snapshots.** Back up every game's saves at once from Manage or Settings, see the last save backup in
  the Manage detail, and opt in to a snapshot (saves plus the current lua) before a Fix or a Depots preset switch.
- **Activity Center.** A title bar button opens a filterable timeline of backups, installs, removals, health scans
  and errors, and exports a sanitized diagnostic `.txt` that never leaves your computer.
- **Depots and engine tools.** Compare the active lua with a preset or the vault copy, set the engine log level
  (`[log] level` only) and run an offline sandbox compatibility check of every installed lua.
- **Command palette.** `Ctrl+P` reaches pages, quick actions and installed games from the keyboard.

The 1.10.8 internal build before it:

- **Unified Games hub.** Add, Manage and Downloads are consolidated under one **Games** sidebar item with three segmented top tabs matching Extensions (`GamesHubView`), keeping search queries, filters, pagination and queue state intact across tab switches, showing a live active-download count badge on the Downloads tab, updating sidebar shortcuts to `Ctrl+1..6`, and routing every Home, Depots, queue and `luatools://` redirect straight to the matching sub-tab.
- **Hideable hub header.** Games and Extensions can hide their title, subtitle and tabs down to a one-line strip
  naming the open tab, giving that height to the list below; one click brings it back and each page remembers it.

The 1.10.7 internal build before it:

- **Functional hardening.** Two overwrite confirmations on the Add page open one at a time under their own game's
  name, and plugin install, source switch and uninstall run one at a time (a second request gets a notice). Removing
  a game from the store page or from Depots refreshes Home and Manage by itself, the log no longer repeats a CEF
  bridge error while a store tab reloads, and Start with Windows reverts and explains itself when Windows refuses
  it, and is registered again at startup if its saved "on" lost its entry.
- **AmethystTool v1.8.3.** The engine pin moves to `v1.8.3` (SHA-256 `9D50836A...6B368BB467`), and the manifest
  screen follows its Lua 5.5.0 sandbox: `collectgarbage`, `xpcall`, `__gc` and `__close` are refused, and a keyed
  `addappid` whose key is not 64 hex digits is logged.

The 1.10.6 internal build before it:

- **Manifest backup feedback and catch-up.** A notice confirms each new or changed game saved after an install. The
  app also runs one background backup pass when it starts, and again when an offline backup drive comes back; it
  speaks only when something was saved. A lua edited or switched in Builds therefore reaches the vault on the next
  start.

## Configuration

Settings live in `%AppData%\LuaToolsAmethyst\settings.json`. Most are managed from the Settings page; the
keys below are advanced and have no UI. The file is only written when something is worth persisting, so
it may not exist until you change a setting: you can create it by hand. (Before 1.8.0 the folder was
`%AppData%\LuaToolsGui`, shared with upstream LuaTools; it is copied once on first start and the old folder is left in place.)

### GitHub mirrors

github.com is unreachable or throttled in some regions, so any GitHub request is tried **direct first**,
then through mirror prefixes until one works. The defaults are public third-party proxies. Point them at
your own, or disable them entirely.

```json
{
  "GithubDownloadMirrors": ["https://your-mirror.example/"],
  "GithubApiMirrors": ["https://your-api-proxy.example/"]
}
```

- Each entry is a **prefix** and must end with `/`. Requests become `<prefix>https://github.com/...`.
- `[]` disables mirrors entirely: direct connections only. This is the most private option: no third
  party sees which releases you fetch.
- Omitting a key keeps the compiled-in default.
- The two lists are separate on purpose: public proxies serve downloads but `403` the REST API, and the
  API proxy `400`s downloads. Mixing them just wastes a round trip.

Downloads stay integrity-checked regardless of which mirror serves them. Any asset that gets executed, or
placed where another program will load it, is pinned three ways before a byte is written:

1. **HTTPS, GitHub-owned host**: a plaintext URL is modifiable in transit no matter what is checked later.
2. **The publishing repository**: the URL must be that project's own
   `github.com/<owner>/<repo>/releases/download/…`. This one matters more than it looks: the download URL
   and the SHA-256 come from the *same* release JSON, and an API mirror can serve that JSON. Host pinning
   alone left a hostile mirror free to name any *other* github.com repository and hand over that payload's
   matching hash: both checks would pass and the file would still land next to `steam.exe`.
3. **SHA-256, fail-closed**: a missing or malformed digest is a refusal, not a skipped check.

A hostile mirror can therefore still lie, but only about *which release of the real project* you get: it
cannot substitute a different project's content.

### Privacy and update keys

| Key | Default | Effect |
|---|---|---|
| `EnableSourceAvailabilityChecks` | `true` | `false` stops the cleartext lookup entirely (see above) |
| `InsecureMetadataNotice` | `"once"` | `"always"` / `"off"`: how often the lookup is disclosed |
| `AppUpdateRepos` | unset (off) | Opt in to self-update by listing this fork's repo. Unset or `[]` = no update request |
| `PluginAutoUpdate` | `false` | `true` lets the store-page plugin update itself unattended |
| `PluginSource` | unset | Which creator's plugin build is active: set from the Plugin page, not by hand |

**The Hubcap API key** is stored with Windows DPAPI (current-user scope) and is never written to `settings.json` in clear.
If DPAPI cannot encrypt it, the key stays in memory for that session only and Settings says so. **Log lines and toasts** hide
your Windows profile folder (`%USERPROFILE%`) as well as credentials.

<a id="pluginsource"></a>
`PluginSource` holds `"owner/repo"` and is written by the Plugin page when you press *Use this source*.
Unset means "never chosen", which is what lets an existing install keep the source it actually came from
instead of being moved by an app update. It **selects** from the two repositories this build ships and
cannot name a third: a value matching neither is ignored and the default (`ArthurS357/Front-end-Amethyst`)
is used.

Auto-update, when on, installs **whatever this key says is active**; it never chooses a creator on its own.
So editing this key by hand *is* changing your source: the app sees a value that disagrees with what is
installed, treats that as an update to apply, and the next auto-update moves you there. That is your
change taking effect, not the app switching for you, but it lands without a prompt. Prefer the Plugin page:
it asks first and installs immediately, so the file and the disk never disagree in between.

`PluginAutoUpdate` defaults to **off**, and that is a deliberate change from earlier builds. With it on,
an out-of-date plugin is updated the moment you open Steam: the new release is downloaded, `winmm.dll` in
the **Steam root** is replaced, and Steam is stopped and restarted; no prompt. That is the most powerful
thing this app does, and it was previously happening without asking. `AppUpdateRepos` does **not** cover
it; that key governs only the app updating itself.

Left off, the plugin still updates: just when you press Install/Update on the Plugin page, which tells you
an update is available. Turn it on with `"PluginAutoUpdate": true` if you prefer the old behaviour.

A full example:

```json
{
  "AppUpdateRepos": ["https://github.com/ArthurS357/LuaTools_Amethyst"],
  "EnableSourceAvailabilityChecks": true,
  "InsecureMetadataNotice": "always",
  "PluginAutoUpdate": true,
  "PluginSource": "ArthurS357/Front-end-Amethyst",
  "GithubDownloadMirrors": []
}
```

---

## Building

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). The released installer is
self-contained (about 84 MB) and needs no .NET runtime on the machine.

Both projects target `net10.0-windows` as of 1.5.4. The move off `net8.0-windows` is a support deadline,
not a feature: .NET 8 stops receiving security fixes in November 2026, and .NET 10 is LTS until November
2028. `LangVersion` is deliberately not declared anywhere: it follows the TFM, so this is also what puts
the compiler on C# 14.

```bash
dotnet build LuaToolsGui.sln -c Release
```

```bash
dotnet test LuaToolsGui.sln -c Release
```

```bash
py scripts/check-i18n.py
```

```bash
py scripts/check-encoding.py
```

```bash
dotnet format LuaToolsGui.sln --verify-no-changes
```

All five must pass before a release (CI runs build, test, `check-encoding.py` and `check-i18n.py`). `check-i18n.py` validates the 29 translation files against the
English baseline: key parity, no duplicate keys, valid XML, matching `{0}` placeholders, and that
`Strings.Designer.cs` exposes every key. It resolves the repository from its own location, so it can be
run from any working directory (`--root` overrides that). `dotnet format` reads its rules from
[`.editorconfig`](.editorconfig).

### Producing a release binary

Use the script rather than pasting the `dotnet publish` line by hand: it resolves the repository root from
its own location, so there is no drive letter to edit, and it prints the artifact path instead of leaving
you to reconstruct it:

```powershell
.\scripts\build-release.ps1
```

It publishes a self-contained single-file `win-x64` build and writes
`src/LuaToolsGui/bin/Release/<tfm>/win-x64/publish/LuaTools.exe` (~178 MB). `-RepoRoot`, `-Configuration`
and `-Runtime` are accepted if you need to override any of them. A non-zero exit code means the publish
failed; nothing downstream should run.

It resolves `<tfm>` by reading `TargetFramework` out of the project rather than hardcoding it, so the
1.5.4 move to `net10.0-windows` needed no change to the published path.

This produces the **binary only**. Packaging it into an installer is a separate `vpk pack` step and is
deliberately not part of the script. The local command, run from the repository root:

```powershell
vpk pack --packId LuaToolsAmethyst --packVersion <x.y.z> --runtime win-x64 `
  --packDir src\LuaToolsGui\bin\Release\net10.0-windows\win-x64\publish `
  --mainExe LuaTools.exe --packTitle "LuaTools Amethyst" --packAuthors LuaToolsAmethyst `
  --icon src\LuaToolsGui\icon.ico --outputDir Releases\vpk-<x.y.z>-local --yes
```

> **The `packId` never changes**: it keys every existing install and renaming it orphans them. The pack version is
> the app version. Packages are published manually, not by a workflow; `Releases/` is git-ignored. A build on `main`
> with no tag is only ever packed locally (`Releases\vpk-<x.y.z>-local`); a public release is packed to `Releases\vpk-<x.y.z>-final`.

### Code signing (optional)

`build-release.ps1` signs `LuaTools.exe` with `signtool.exe` when a certificate is configured, and skips
signing with a warning when it isn't: releases build unsigned by default, exactly as before this existed.
**An unsigned `LuaTools.exe` is expected to trigger Windows SmartScreen** ("Windows protected your PC") on
a machine that has never run it before; signing with a certificate that has built up reputation is what
suppresses that.

**Requirements:**

- [Windows SDK](https://developer.microsoft.com/windows/downloads/windows-sdk/) for `signtool.exe`
  (installed by default under `C:\Program Files (x86)\Windows Kits\10\bin`; the script also checks `PATH`).
- A code-signing certificate. **OV (Organization Validation) or EV (Extended Validation)**: a plain
  self-signed or DV certificate will not clear SmartScreen's reputation check regardless of signing, so it
  is not worth configuring here. Purchased from a CA (DigiCert, Sectigo, SSL.com, etc.); EV additionally
  requires the private key live on a hardware token (USB HSM) rather than a plain file, which this
  file-based `/f`+`/p` flow does not support: an EV setup needs `signtool`'s `/csp`+`/kc` token form
  instead of `CERTIFICATE_PATH`/`CERTIFICATE_PASSWORD`, and is out of scope for this script as written.
- The certificate exported as a **`.pfx`** (PKCS#12) file, password-protected. From the Windows certificate
  store: `certmgr.msc` → find the cert → All Tasks → Export → **Yes, export the private key** → `.pfx`,
  set a password on export. From the CA directly: most issue the `.pfx` (or a `.p12`, same format) at
  enrollment.

**Configuring it:**

```powershell
$env:CERTIFICATE_PATH = 'C:\path\to\certificate.pfx'
$env:CERTIFICATE_PASSWORD = 'the PFX password'
.\scripts\build-release.ps1
```

Neither is a script parameter, specifically so a value never lands in a CI job's recorded command line.
**Locally**, prefer setting them from a file you `Get-Content` rather than typing the password directly at
an interactive prompt: PowerShell's PSReadLine module persists interactive command history to
`$env:APPDATA\Microsoft\Windows\PowerShell\PSReadLine\ConsoleHost_history.txt` in **plain text** by
default, and a literal `$env:CERTIFICATE_PASSWORD = '...'` typed at the prompt lands in it. Running it from
a `.ps1` file (this script, or a local untracked wrapper) is not affected: PSReadLine only records what is
typed interactively.

If a certificate is configured but `signtool.exe` cannot be found, the script **fails** rather than
shipping an unsigned binary silently: a certificate being set is read as "this build must be signed."

**Never commit the `.pfx`**: `.gitignore` already excludes `*.pfx`, `*.p12`, and `*.pem` repository-wide,
but a certificate placed inside the repo tree is one `git add -A` away from being staged regardless; keep
it outside the working copy (e.g. a machine-local secrets folder) as a second line of defense. **In CI**,
supply both variables from the platform's own secret store, for GitHub Actions, repository or
environment **encrypted secrets** (`Settings → Secrets and variables → Actions`) injected via
`env: CERTIFICATE_PATH: ${{ secrets.CERTIFICATE_PATH }}` (with the `.pfx` itself uploaded as a separate
secret or artifact, decoded to a temp path at job start), never a plaintext value in the workflow YAML,
and scope the secret to the release job/environment only, not every workflow in the repository.

The certificate itself is never committed, logged, or read from a repository file by this script.
`signtool sign` takes the PFX password on its own command line; that is the one place the secret is
visible (to any process on the same machine that inspects `signtool.exe`'s command line during that
single call) and is a limitation of `signtool` itself rather than something this script adds. On a
single-tenant, ephemeral CI runner (e.g. a fresh GitHub-hosted runner) this is a low, generally-accepted
risk; on a shared or long-lived build machine, prefer a dedicated, access-controlled signing host.

### Repository layout

```
src/LuaToolsGui/     the application (Models, Services, ViewModels, Views, Themes, Resources)
  Themes/            palette (Colors.xaml) and the design system: Typography, Spacing and Controls.xaml
tests/               xUnit suite
scripts/             build-release.ps1, check-i18n.py, check-encoding.py
docs/                CHANGELOG, audits and per-release notes
.github/workflows/   build + test on Windows, i18n check on Linux
```

`LuaToolsGui.sln` and `Directory.Build.props` stay at the root because `dotnet`, the CI workflows and
Velopack all resolve them from there.

### Known: one remaining `cmd.exe` call

Three places used to build a shell command by pasting a path into a string
(`cmd.exe /c mklink /j "{path}"` and `cmd.exe /c rmdir "{path}"`) where the path came from
`SteamPathOverride` in `settings.json`. A quote in it closed the literal and cmd ran whatever followed.
All three now go through `DirectoryJunction`, which drives the NTFS reparse point through
`DeviceIoControl` directly: no shell, no command string, nothing to escape.

One call survives, in `App.RelaunchApp` (used after a language change):

```csharp
new ProcessStartInfo("cmd.exe", $"/c timeout /t 2 /nobreak >nul & start \"\" \"{exe}\"")
```

It is **not exploitable**, for a specific reason rather than by luck: `exe` is
`Environment.ProcessPath`, supplied by the OS, and `"` is not a legal character in a Windows path, so the
interpolated value cannot carry the quote the attack needs. It is not reachable from `settings.json`, the
HTTP bridge, or any downloaded content.

It stays because the shell is doing real work here: waiting for this process's single-instance mutex to
release before launching the replacement. Rewriting it natively means redesigning the relaunch handshake,
which is a behaviour change to a release-critical path and not worth making for a non-issue. Anyone
touching it should keep `DirectoryJunction`'s approach in mind and not reintroduce a path-in-a-command-
string anywhere it *is* reachable.

### `dotnet format --verify-no-changes` is a CI gate

It passes clean. It used to fail with 8 whitespace violations, which turned out (checked byte-for-byte,
before vs. after, rather than assumed) to be two unrelated things, not a style the tooling didn't
understand:

- **4 files** (`LaunchOptionsService.cs`, `LuaEditor.cs`, `ManageViewModel.cs`, `PagedListViewModel.cs`)
  had a lone `\n` on specific lines inside an otherwise `\r\n` file: invisible in an editor, and not a
  content change at all once normalized: the fixed file is byte-identical to the original except for that
  one character per line.
- **4 files** had a real, narrow formatting slip each: a missing space after `[assembly:` in the WPF
  template boilerplate (`AssemblyInfo.cs`), an attribute that belongs on its own line above a block-bodied
  property, not inline (`ApiModels.cs`), a couple of stray alignment spaces that didn't actually line up
  with anything (`HomeViewModel.cs`), and a compact one-line object initializer where every sibling of the
  same shape elsewhere in the test suite (`LaunchOptionsServiceTests.cs`, `AppInfoCodecTests.cs`) already
  puts each property on its own line (`LaunchModStoreTests.cs`).

None of it was a deliberate style the formatter was fighting: it was accidental drift. `.editorconfig`
now exists, but deliberately encodes only what already matches 100% of the codebase (charset, indent
style/size, final newline, trailing whitespace): verified with `--verify-no-changes` before and after
adding it, zero new violations. It does **not** set `end_of_line`: the repo has a genuine per-file split
(CRLF in most `.cs` files, LF in `Resources/*.resx` and a minority of `.cs` files), and forcing one would
flag every file on the losing side. `dotnet format`'s default (detect and preserve each file's own line
ending) is what already lets both conventions coexist, and stays that way.

### A note on the WPF-UI dependency

The theme depends on WPF-UI's **internal** resource key names, which are not a public contract. The
package is therefore pinned to `[4.3.0]` in
[`LuaToolsGui.csproj`](src/LuaToolsGui/LuaToolsGui.csproj): the bracket form makes NuGet refuse to
substitute another version instead of silently resolving one.

Other pinned versions are in [`Directory.Packages.props`](Directory.Packages.props) (central package management):
CommunityToolkit.Mvvm, Microsoft.Extensions.Hosting, Velopack, VirtualizingWrapPanel, Markdig.Wpf and, for tests, xunit,
AwesomeAssertions and Microsoft.NET.Test.Sdk.

If you deliberately upgrade it, **run the app once**. A startup guard verifies the accent actually
applied and, if it did not, writes a `THEME:` line to `%AppData%\LuaToolsAmethyst\crash.log` and shows a
warning. Without that check the failure is invisible: nothing throws, and the app just quietly reverts to
grey chrome with the Windows accent colour. `App.VerifyAccentApplied` documents how to re-map the keys.

---

## Uninstalling

Uninstalling through Windows **Apps & features** runs a cleanup hook that removes what Velopack itself
does not: the CDP marker next to `steam.exe`, the loader DLLs in the Steam root, the `luatools://`
protocol registration, and `%AppData%\LuaToolsAmethyst` (which holds your saved token and API key). The legacy
`%AppData%\LuaToolsGui` folder is shared with upstream LuaTools and is left alone.

The CDP marker matters most: while it exists, Steam opens an **unauthenticated debug port** on
`127.0.0.1:8080` on every launch, which lets any local process drive Steam's built-in browser under your
session. It is only ever created after an explicit consent prompt, and that consent should not outlive
the app.

### Manual verification checklist

The uninstall hook runs once, on a real machine, while the app is being deleted, and it deliberately
swallows its own errors so it can never block the uninstall. The automated tests in
[`UninstallCleanupTests.cs`](tests/LuaToolsGui.Tests/UninstallCleanupTests.cs) cover the logic against
temp directories, but the Velopack hook itself is only exercisable from a packaged install. Verify it by
hand after any change to the removal path:

1. Install a packaged build and let the store-page plugin install.
2. **Accept** the CDP consent prompt, so the marker is actually created.
3. Confirm the starting state:
   - `dir /a "<Steam>\.cef-enable-remote-debugging"`: the junction exists.
   - `<Steam>\winmm.dll` and `winmm_real.dll` exist.
   - `reg query "HKCU\Software\Classes\luatools"` returns a key.
   - `%AppData%\LuaToolsAmethyst\` exists.
4. **Fully close Steam** (tray included). A running Steam locks `winmm.dll`; the hook reports the failure
   and continues rather than blocking, which is correct but leaves the file behind.
5. Uninstall via Windows Apps & features.
6. Confirm every item from step 3 is gone. The junction is the important one: if it survives, Steam
   keeps opening port 8080.
7. Check `%TEMP%\luatools-uninstall.log`. It is written **only** when a step failed; its absence means a
   clean pass.
8. Start Steam and confirm it launches normally with no leftover LuaTools behaviour.

Repeat step 5 on a machine where Steam was never installed: cleanup must complete without errors when
the Steam directory cannot be detected.

---

## Credits / Adjacent software

This project is a fork of [LuaTools](https://github.com/madoiscool/LuaTools), originally created by
madoiscool. Thanks for the excellent original work.

- [LuaTools](https://lua.tools): the upstream project this is forked from
- [Millennium](https://steambrew.app/): the Steam plugin framework whose injection API this app
  polyfills when Millennium isn't installed
- [Velopack](https://velopack.io/): installer and auto-update framework

## Licence

MIT, same as upstream: see [LICENSE](LICENSE). The upstream copyright notice is retained; this fork
adds no additional restrictions.
