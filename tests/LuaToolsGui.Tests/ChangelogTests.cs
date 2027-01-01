using AwesomeAssertions;
using LuaToolsGui;
using LuaToolsGui.Resources;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// Keeps the in-app changelog honest about the build it ships in.
///
/// <para>
/// The csproj <c>&lt;Version&gt;</c> has drifted before — it sat at 1.1.3 through the whole 1.2.8
/// release, so the footer told every user the wrong version. A changelog is a second thing that can say
/// something untrue about the running build, and it is worse than no changelog when it does.
/// </para>
/// </summary>
public class ChangelogTests
{
    [Fact]
    public void The_assembly_reports_the_version_this_release_claims()
    {
        AppVersion.Current.Should().Be("1.11.5");
    }

    [Fact]
    public void The_newest_entry_is_the_version_actually_running()
    {
        // The check that catches a bump made in the csproj but not here, or the reverse.
        Changelog.Entries.Should().NotBeEmpty();
        Changelog.Entries[0].Version.Should().Be(AppVersion.Current);
    }

    [Fact]
    public void The_release_this_build_is_lists_what_changed_in_it()
    {
        var current = Changelog.Entries[0];

        // Deliberately NOT a hardcoded date. Pinning one here means every bump has to remember to edit a
        // test that is not about the date, and it passes or fails for a reason unrelated to what this test
        // is checking — 1.6.2 only stayed green because it happened to ship the same day as 1.6.1. Shape
        // is covered by Every_entry_is_complete_enough_to_render; ordering by Release_dates_never_go_backwards.
        current.Summary.Should().NotBeNullOrWhiteSpace();
        current.Highlights.Should().HaveCountGreaterThanOrEqualTo(3);
        current.Highlights.Should().AllSatisfy(h => h.Should().NotBeNullOrWhiteSpace());
    }

    [Fact]
    public void The_1_8_3_entry_still_names_what_that_release_was_about()
    {
        string text = string.Join(" ", Changelog.Entries.Single(e => e.Version == "1.8.3").Highlights);

        text.Should().ContainEquivalentOf("DPAPI");                          // fail-closed Hubcap key storage
        text.Should().ContainEquivalentOf("memory for the session only");    // never written to settings.json
        text.Should().ContainEquivalentOf("%USERPROFILE%");                  // profile masking in logs
        text.Should().ContainEquivalentOf("DNS fallback");                   // Auto clears the failure flag
    }

    [Fact]
    public void The_1_11_5_entry_names_the_engine_bump_the_close_choice_and_the_compat_fixes()
    {
        var entry = Changelog.Entries.Single(e => e.Version == "1.11.5");
        entry.Released.Should().Be("2027-01-01");
        entry.Summary.Should().ContainEquivalentOf("Maintenance release");
        string text = string.Join(" ", entry.Highlights);

        text.Should().ContainEquivalentOf("v1.8.7");
        text.Should().ContainEquivalentOf("does not replace an installed AmethystTool"); // the user must act
        text.Should().ContainEquivalentOf("seteticketurl");
        text.Should().ContainEquivalentOf("manifest.lua");
        text.Should().ContainEquivalentOf("Close LuaTools and Steam");
        text.Should().ContainEquivalentOf("never killed");
        text.Should().ContainEquivalentOf("Nightly");
        text.Should().ContainEquivalentOf("steamui.dll");
        text.Should().ContainEquivalentOf("desktop shell");
        text.Should().ContainEquivalentOf("junctions");
        text.Should().ContainEquivalentOf("Screen readers");
        text.Should().ContainEquivalentOf("Debug builds");
        text.Should().ContainEquivalentOf("No new network request");
        (entry.Summary + text).Should().NotContain("\u2014", "the interface text drops long dashes");
    }

    [Fact]
    public void The_1_11_4_entry_names_the_engine_bump_the_appinfo_layout_and_the_dates()
    {
        var entry = Changelog.Entries.Single(e => e.Version == "1.11.4");
        entry.Released.Should().Be("2026-12-30");
        entry.Summary.Should().ContainEquivalentOf("Maintenance release");
        string text = string.Join(" ", entry.Highlights);

        text.Should().ContainEquivalentOf("v1.8.6");
        text.Should().ContainEquivalentOf("Invalid content configuration");
        text.Should().ContainEquivalentOf("11.36.18.21");
        text.Should().ContainEquivalentOf("does not replace an installed AmethystTool"); // the user must act
        text.Should().ContainEquivalentOf("appcache\\appinfo");
        text.Should().ContainEquivalentOf("not supported");
        text.Should().ContainEquivalentOf("2569");
        text.Should().ContainEquivalentOf("Activity Center");
        text.Should().ContainEquivalentOf("No new network request");
        (entry.Summary + text).Should().NotContain("\u2014", "the interface text drops long dashes");
    }

    [Fact]
    public void The_1_11_3_entry_names_the_engine_config_and_log_fixes()
    {
        var entry = Changelog.Entries.Single(e => e.Version == "1.11.3");
        entry.Released.Should().Be("2026-12-22");
        entry.Summary.Should().ContainEquivalentOf("Maintenance release");
        string text = string.Join(" ", entry.Highlights);

        text.Should().ContainEquivalentOf("[log] level");
        text.Should().ContainEquivalentOf("[manifest] url");
        text.Should().ContainEquivalentOf("\"opensteamtool\"");  // whoever still has the dead provider
        text.Should().ContainEquivalentOf("wudrm");
        text.Should().ContainEquivalentOf("[[section]]");
        text.Should().ContainEquivalentOf("370 ms");
        text.Should().ContainEquivalentOf("with offset");        // bytes without one stay readable
        text.Should().ContainEquivalentOf("No new network request");
        (entry.Summary + text).Should().NotContain("\u2014", "the interface text drops long dashes");
    }

    [Fact]
    public void The_1_11_2_entry_names_the_integrity_and_accessibility_fixes()
    {
        var entry = Changelog.Entries.Single(e => e.Version == "1.11.2");
        entry.Released.Should().Be("2026-12-22");
        entry.Summary.Should().ContainEquivalentOf("Maintenance release");
        string text = string.Join(" ", entry.Highlights);

        text.Should().ContainEquivalentOf("Verify integrity of game files"); // whoever re-applied before
        text.Should().ContainEquivalentOf("no in-place fallback");           // behaviour change
        text.Should().ContainEquivalentOf("Steamless");
        text.Should().ContainEquivalentOf("Screen readers");
        text.Should().ContainEquivalentOf("10 second");
        text.Should().ContainEquivalentOf("manifest file names");
        text.Should().ContainEquivalentOf("No new network request");
        (entry.Summary + text).Should().NotContain("\u2014", "the interface text drops long dashes");
    }

    [Fact]
    public void The_1_11_1_entry_is_the_hotfix_that_pins_engine_1_8_4_for_the_dwmapi_fix()
    {
        var entry = Changelog.Entries.Single(e => e.Version == "1.11.1");
        entry.Released.Should().Be("2026-12-17");
        entry.Summary.Should().ContainEquivalentOf("Hotfix");
        entry.Summary.Should().ContainEquivalentOf("AmethystTool v1.8.4");
        entry.Summary.Should().ContainEquivalentOf("steamui.dll");
        string text = string.Join(" ", entry.Highlights);

        text.Should().ContainEquivalentOf("dwmapi.dll");
        text.Should().ContainEquivalentOf("11.34.72.15");
        text.Should().ContainEquivalentOf("DBE24BE7...AF4A3204");
        text.Should().ContainEquivalentOf("Extensions page");
        text.Should().ContainEquivalentOf("no new network request");
        (entry.Summary + text).Should().NotContain("\u2014", "the interface text drops long dashes");
    }

    [Fact]
    public void The_1_11_0_entry_is_the_public_release_that_names_the_offline_tools_and_maintenance()
    {
        var entry = Changelog.Entries.Single(e => e.Version == "1.11.0");
        entry.Released.Should().Be("2026-12-09");
        entry.Summary.Should().ContainEquivalentOf("Public release");
        entry.Summary.Should().ContainEquivalentOf("1.10.6 to 1.10.8");
        entry.Summary.Should().ContainEquivalentOf("AmethystTool v1.8.3");
        string text = string.Join(" ", entry.Highlights);

        text.Should().ContainEquivalentOf("Last big feature release");
        text.Should().ContainEquivalentOf("maintenance");
        text.Should().ContainEquivalentOf("no longer stops the batch");

        text.Should().ContainEquivalentOf("Vault");
        text.Should().ContainEquivalentOf("Snapshot before changes");
        text.Should().ContainEquivalentOf("Activity Center");
        text.Should().ContainEquivalentOf("Compare");
        text.Should().ContainEquivalentOf("[log] level");
        text.Should().ContainEquivalentOf("Ctrl+P");
        text.Should().ContainEquivalentOf("No new network request");
        (entry.Summary + text).Should().NotContain("\u2014", "the interface text drops long dashes");
    }

    [Fact]
    public void The_1_10_8_entry_names_the_unified_games_hub_and_stays_an_internal_build()
    {
        var entry = Changelog.Entries.Single(e => e.Version == "1.10.8");
        entry.Released.Should().Be("2026-12-09");
        entry.Summary.Should().ContainEquivalentOf("Internal build");
        string text = string.Join(" ", entry.Highlights);

        text.Should().ContainEquivalentOf("Games page");
        text.Should().ContainEquivalentOf("segmented tabs");
        text.Should().ContainEquivalentOf("Downloads tab badge");
        text.Should().ContainEquivalentOf("Ctrl+1..6");
        text.Should().ContainEquivalentOf("luatools://");
        text.Should().ContainEquivalentOf("No new network request");
        (entry.Summary + text).Should().NotContain("\u2014", "the interface text drops long dashes");
    }

    [Fact]
    public void The_1_10_7_entry_names_the_hardening_fixes_and_stays_an_internal_build()
    {
        var entry = Changelog.Entries.Single(e => e.Version == "1.10.7");
        entry.Released.Should().Be("2026-12-09");
        entry.Summary.Should().ContainEquivalentOf("Internal build");
        string text = string.Join(" ", entry.Highlights);

        text.Should().ContainEquivalentOf("one at a time");              // overwrite dialog and plugin install
        text.Should().ContainEquivalentOf("drain pass failed");          // CEF log noise
        text.Should().ContainEquivalentOf("Remove game on Depots");      // Home and Manage refresh
        text.Should().ContainEquivalentOf("Start with Windows");
        text.Should().ContainEquivalentOf("AmethystTool v1.8.3");       // engine pairing
        text.Should().ContainEquivalentOf("9D50836A");                  // compiled-in pin
        text.Should().ContainEquivalentOf("xpcall");                    // v1.8.3 lua sandbox
        text.Should().ContainEquivalentOf("64 hex digits");             // addappid key rule
        text.Should().ContainEquivalentOf("No new network request");
        (entry.Summary + text).Should().NotContain("\u2014", "the interface text drops long dashes");
    }

    [Fact]
    public void The_1_10_6_entry_names_the_backup_notice_and_catch_up()
    {
        var entry = Changelog.Entries.Single(e => e.Version == "1.10.6");
        entry.Released.Should().Be("2026-12-08");
        entry.Summary.Should().ContainEquivalentOf("Internal build");
        string text = string.Join(" ", entry.Highlights);

        text.Should().ContainEquivalentOf("unchanged game stays silent");
        text.Should().ContainEquivalentOf("background backup pass");
        text.Should().ContainEquivalentOf("drive is offline");
        text.Should().ContainEquivalentOf("Builds");                    // what the pass also picks up
        text.Should().ContainEquivalentOf("228980");                    // redistributables are not a game
        text.Should().ContainEquivalentOf("No new network request");
    }

    [Fact]
    public void The_1_10_5_entry_is_the_public_release_that_consolidates_1_10_1_to_1_10_3()
    {
        var entry = Changelog.Entries.Single(e => e.Version == "1.10.5");
        entry.Released.Should().Be("2026-12-07");
        entry.Summary.Should().ContainEquivalentOf("Public release");
        string text = string.Join(" ", entry.Highlights);

        text.Should().ContainEquivalentOf("AmethystTool v1.8.1");       // engine pairing
        text.Should().ContainEquivalentOf("79B47DE9");                  // compiled-in pin
        text.Should().ContainEquivalentOf("manifest screen refuses");   // validator hardening
        text.Should().ContainEquivalentOf("Add page redesign");
        text.Should().ContainEquivalentOf("Settings redesign");
        text.Should().ContainEquivalentOf("FastFetch is off unless you turn it on");
        text.Should().ContainEquivalentOf("luatools://install");        // one download, setting untouched
        text.Should().ContainEquivalentOf("stays on until you switch it off"); // upgraders keep a saved "on"
        text.Should().ContainEquivalentOf("Offline health scan");
        text.Should().ContainEquivalentOf("loopback-only");             // audit: security
        text.Should().ContainEquivalentOf("4.5:1");                     // audit: accessibility
        text.Should().ContainEquivalentOf("Depots game header");        // cards and header polish
        text.Should().ContainEquivalentOf("No new network request");    // fork policy
    }

    [Fact]
    public void The_1_10_3_entry_names_what_that_release_was_about()
    {
        var entry = Changelog.Entries.Single(e => e.Version == "1.10.3");
        entry.Released.Should().Be("2026-12-07");
        entry.Summary.Should().Contain("Internal build");

        string text = string.Join(" ", entry.Highlights);
        text.Should().ContainEquivalentOf("Narrow windows");
        text.Should().ContainEquivalentOf("Ctrl+K");
        text.Should().ContainEquivalentOf("Everyone");
        text.Should().ContainEquivalentOf("addtoken");
        text.Should().ContainEquivalentOf("No new network request");
    }

    [Fact]
    public void The_1_10_2_entry_names_what_that_release_was_about()
    {
        var entry = Changelog.Entries.Single(e => e.Version == "1.10.2");
        entry.Released.Should().Be("2026-12-06");
        entry.Summary.Should().ContainEquivalentOf("Internal build");
        string text = string.Join(" ", entry.Highlights);

        text.Should().ContainEquivalentOf("Hubcap card");               // status, days left, expiry, quota
        text.Should().ContainEquivalentOf("days left");
        text.Should().ContainEquivalentOf("Replace key");               // add / replace / clear flow
        text.Should().ContainEquivalentOf("Discord · Connected");       // account card
        text.Should().ContainEquivalentOf("FastFetch is off by default");
        text.Should().ContainEquivalentOf("luatools://install");        // no longer persists FastFetch
        text.Should().ContainEquivalentOf("Apply recommended settings"); // onboarding no longer turns it on
        text.Should().ContainEquivalentOf("DNS fallback");
        text.Should().ContainEquivalentOf("custom save folder");
        text.Should().ContainEquivalentOf("Local health scan");         // AmethystTool × Steam offline check
        text.Should().ContainEquivalentOf("health-baseline.json");      // local baseline
        text.Should().ContainEquivalentOf("Check health now");          // manual trigger
        text.Should().ContainEquivalentOf("Backup & Maintenance");      // tab redesign
        text.Should().ContainEquivalentOf("Clear Content Cache (AppInfo)"); // emergency fallback stays
        // Pre-release audit (waves A, B, C)
        text.Should().ContainEquivalentOf("System32 netsh");            // SEC-H1
        text.Should().ContainEquivalentOf("loopback DevTools socket");  // SEC-H2
        text.Should().ContainEquivalentOf(@"\z");                       // SEC-H3
        text.Should().ContainEquivalentOf("GitHub 404 is final");       // SEC-H4
        text.Should().ContainEquivalentOf("64 KB (413)");               // SEC-M4
        text.Should().ContainEquivalentOf("settings.json.bak");         // SEC-M2
        text.Should().ContainEquivalentOf("off the UI thread");         // PERF-H1
        text.Should().ContainEquivalentOf("keep Tab inside");           // UX-C2
        text.Should().ContainEquivalentOf("4.5:1 contrast");            // UX-H1
        text.Should().ContainEquivalentOf("no longer overlap");         // UX-H2
        text.Should().ContainEquivalentOf("No new network request");    // fork policy
    }

    [Fact]
    public void The_1_10_1_entry_names_what_that_release_was_about()
    {
        var entry = Changelog.Entries.Single(e => e.Version == "1.10.1");
        entry.Released.Should().Be("2026-12-06");
        entry.Summary.Should().ContainEquivalentOf("Internal build");
        string text = string.Join(" ", entry.Highlights);

        text.Should().ContainEquivalentOf("AmethystTool v1.8.1");       // engine pairing
        text.Should().ContainEquivalentOf("79B47DE9");                  // compiled-in pin
        text.Should().NotContainEquivalentOf("v1.8.0");                 // superseded pin
        text.Should().ContainEquivalentOf("sandbox");                   // v1.8.1 lua sandbox
        text.Should().ContainEquivalentOf("http_get");                  // manifest screen refuses engine network calls
        text.Should().ContainEquivalentOf("fetch_manifest_code_ex");    // v1.8.1 manifest.lua-only callbacks
        text.Should().ContainEquivalentOf("manifest.lua");              // the user's file is never touched
        text.Should().ContainEquivalentOf("[cloud]");                   // never written
        text.Should().ContainEquivalentOf("[[inject]]");                // never written
        text.Should().ContainEquivalentOf("Clear Content Cache");       // kept fallback
        text.Should().ContainEquivalentOf("own folder");                // upstream WorkingDirectory fix
        text.Should().ContainEquivalentOf("reports a failure");         // upstream UpdateCheckResult fix
        text.Should().ContainEquivalentOf("No new network request");    // fork policy
    }

    [Fact]
    public void The_1_10_0_entry_is_the_public_release_that_consolidates_1_9_1_to_1_9_5()
    {
        var entry = Changelog.Entries.Single(e => e.Version == "1.10.0");
        entry.Released.Should().Be("2026-12-04");
        entry.Summary.Should().ContainEquivalentOf("Public release");
        string text = string.Join(" ", entry.Highlights);

        text.Should().ContainEquivalentOf("manifest-index.json");     // 1.9.5 offline index
        text.Should().ContainEquivalentOf("custom source");           // 1.9.5 BYOS
        text.Should().ContainEquivalentOf("Generate local package");  // 1.9.4
        text.Should().ContainEquivalentOf("Ctrl+1..8");               // 1.9.1
        text.Should().ContainEquivalentOf("F5 / Ctrl+R");             // 1.9.2
        text.Should().ContainEquivalentOf("Ctrl+V");                  // 1.9.4 + the F1 guide row
        text.Should().ContainEquivalentOf("AmethystTool v1.7.0");     // 1.9.3
        text.Should().ContainEquivalentOf("WCAG AA");                 // 1.9.1 swatches
        text.Should().ContainEquivalentOf("Minimize");                // 1.10.0 title bar fix
        text.Should().ContainEquivalentOf("No new network request");  // fork policy
    }

    [Fact]
    public void The_1_9_5_entry_names_what_that_release_was_about()
    {
        string text = string.Join(" ", Changelog.Entries.Single(e => e.Version == "1.9.5").Highlights);

        text.Should().ContainEquivalentOf("manifest-index.json");          // exported index
        text.Should().ContainEquivalentOf("automatically kept in sync");   // synced on vault writes
        text.Should().ContainEquivalentOf("never holding a depot key");    // no secret in the index
        text.Should().ContainEquivalentOf("custom source");              // BYOS folder
        text.Should().ContainEquivalentOf("origin badge");               // Add search rows
        text.Should().ContainEquivalentOf("SHA-256");                    // fail-closed install
        text.Should().ContainEquivalentOf("never written");              // read-only source
        text.Should().ContainEquivalentOf("Import folder");              // vault import
        text.Should().ContainEquivalentOf("no backup");                  // coverage
        text.Should().ContainEquivalentOf("No new network request");     // fork policy
    }

    [Fact]
    public void The_1_9_4_entry_names_what_that_release_was_about()
    {
        string text = string.Join(" ", Changelog.Entries.Single(e => e.Version == "1.9.4").Highlights);

        text.Should().ContainEquivalentOf("Ctrl+V");                    // paste into Add
        text.Should().ContainEquivalentOf("search box");                // text paste untouched
        text.Should().ContainEquivalentOf("Discord");                   // wrapped packages
        text.Should().ContainEquivalentOf(".exe");                      // refused content
        text.Should().ContainEquivalentOf("Generate local package");    // Manage action
        text.Should().ContainEquivalentOf("config.vdf");                // local, read-only source
        text.Should().ContainEquivalentOf("metadata.json");             // verified backup format
        text.Should().ContainEquivalentOf("stplug-in lua");             // second key source
        text.Should().ContainEquivalentOf("lua-only backup");           // completed, not narrowed
        text.Should().ContainEquivalentOf("full-width");                // detail actions no longer clipped
        text.Should().ContainEquivalentOf("No new network request");    // fork policy
    }

    [Fact]
    public void The_1_9_3_entry_names_what_that_release_was_about()
    {
        string text = string.Join(" ", Changelog.Entries.Single(e => e.Version == "1.9.3").Highlights);

        text.Should().ContainEquivalentOf("v1.7.0");                    // engine pairing
        text.Should().ContainEquivalentOf("D6BCE991");                  // compiled-in pin
        text.Should().ContainEquivalentOf("record");                    // [shadow] switch
        text.Should().ContainEquivalentOf("auto_migrate");              // [shadow] switch
        text.Should().ContainEquivalentOf("version_pin.exe");           // tools folder
        text.Should().ContainEquivalentOf("pattern_migrate.exe");       // tools folder
        text.Should().ContainEquivalentOf("Clear Content Cache");       // kept button
        text.Should().ContainEquivalentOf("No new network request");    // fork policy
    }

    [Fact]
    public void The_1_9_2_entry_names_what_that_release_was_about()
    {
        string text = string.Join(" ", Changelog.Entries.Single(e => e.Version == "1.9.2").Highlights);

        text.Should().ContainEquivalentOf("Fixes");                         // sort/clear/counter parity
        text.Should().ContainEquivalentOf("Copy App ID");                   // quick action
        text.Should().ContainEquivalentOf("Open game folder");              // quick action
        text.Should().ContainEquivalentOf(@"steamapps\common");            // fail-closed folder policy
        text.Should().ContainEquivalentOf("F5");                            // refresh shortcut
        text.Should().ContainEquivalentOf("Ctrl+R");                        // refresh shortcut
        text.Should().ContainEquivalentOf("F1");                            // shortcuts guide
        text.Should().ContainEquivalentOf("No new network request");        // fork policy
    }

    [Fact]
    public void The_1_9_1_entry_names_what_that_release_was_about()
    {
        string text = string.Join(" ", Changelog.Entries.Single(e => e.Version == "1.9.1").Highlights);

        text.Should().ContainEquivalentOf("swatch");                        // palette cards in Appearance
        text.Should().ContainEquivalentOf("on-accent text");                // WCAG AA on the 400 fills
        text.Should().ContainEquivalentOf("Ctrl+1");                        // page shortcuts
        text.Should().ContainEquivalentOf("Ctrl+,");                        // Settings shortcut
        text.Should().ContainEquivalentOf("Esc");                           // clears the search box
        text.Should().ContainEquivalentOf("Depots");                        // sort/clear/counter
        text.Should().ContainEquivalentOf("Make your fix");                 // Fixes guide
        text.Should().ContainEquivalentOf("No new network request");        // fork policy
    }

    [Fact]
    public void The_1_9_0_entry_names_what_that_release_was_about()
    {
        string text = string.Join(" ", Changelog.Entries.Single(e => e.Version == "1.9.0").Highlights);

        text.Should().ContainEquivalentOf("Extensions page");               // Mode + Plugin unified
        text.Should().ContainEquivalentOf("four tabs");                     // Settings split
        text.Should().ContainEquivalentOf("Ctrl+B");                        // sidebar shortcut + expanded hint
        text.Should().ContainEquivalentOf("Ctrl+K");                        // search shortcut
        text.Should().ContainEquivalentOf("dot");                           // update badges
        text.Should().ContainEquivalentOf("only new request");              // fork policy: new request declared
        text.Should().ContainEquivalentOf("[shadow]");                      // AmethystTool switches
    }

    [Fact]
    public void The_1_8_13_entry_names_what_that_release_was_about()
    {
        string text = string.Join(" ", Changelog.Entries.Single(e => e.Version == "1.8.13").Highlights);

        text.Should().ContainEquivalentOf("PanelLeftContract");             // open-rail toggle icon
        text.Should().ContainEquivalentOf("PanelLeftExpand");               // collapsed-rail toggle icon
        text.Should().ContainEquivalentOf("inline drop bar");               // DropZone.IsCompact on Add
        text.Should().ContainEquivalentOf("edge-to-edge covers");           // featured cards
        text.Should().ContainEquivalentOf("truly rounded");                 // ImageBrush clip, not Image
        text.Should().ContainEquivalentOf("still fits the narrowest window"); // overwrite dialog MaxWidth
    }

    [Fact]
    public void The_1_8_12_entry_names_what_that_release_was_about()
    {
        string text = string.Join(" ", Changelog.Entries.Single(e => e.Version == "1.8.12").Highlights);

        text.Should().ContainEquivalentOf("quick-actions grid");             // lean Home
        text.Should().ContainEquivalentOf("Recently added");                 // recents surfaced under environment
        text.Should().ContainEquivalentOf("green status dot");               // clean collapsed rail
        text.Should().ContainEquivalentOf("high-contrast tab bar");          // shared Settings/Extensions tabs
        text.Should().ContainEquivalentOf("Extensions page");                // Mode + Plugin unified
        text.Should().ContainEquivalentOf("never stacks network calls");     // coalesced page loads
    }

    [Fact]
    public void The_1_8_11_entry_names_what_that_release_was_about()
    {
        string text = string.Join(" ", Changelog.Entries.Single(e => e.Version == "1.8.11").Highlights);

        text.Should().ContainEquivalentOf("into memory");                    // transient Add art, never on disk
        text.Should().ContainEquivalentOf("subtle tint");                    // no solid accent on selected cards
        text.Should().ContainEquivalentOf("four tabs");                      // Settings categories
        text.Should().ContainEquivalentOf("two-column");                     // About hero + info grid
        text.Should().ContainEquivalentOf("Brazilian Portuguese");           // AmethystTool description
        text.Should().ContainEquivalentOf("icon rail");                      // collapsible sidebar
        text.Should().ContainEquivalentOf("Restart Steam");                  // footer items always visible
    }

    [Fact]
    public void The_1_8_10_entry_names_what_that_release_was_about()
    {
        string text = string.Join(" ", Changelog.Entries.Single(e => e.Version == "1.8.10").Highlights);

        text.Should().ContainEquivalentOf("[shadow]");                       // record/auto_migrate kept on update
        text.Should().ContainEquivalentOf("callId");                         // CEF timeout pairing
        text.Should().ContainEquivalentOf("960 px");                         // every page modernized, Settings too
        text.Should().ContainEquivalentOf("cached cover");                   // capsules never pollute CoverCache
        text.Should().ContainEquivalentOf("dark confirmation");              // Settings prompts via ConfirmRequest
    }

    [Fact]
    public void The_1_8_9_entry_names_what_that_release_was_about()
    {
        string text = string.Join(" ", Changelog.Entries.Single(e => e.Version == "1.8.9").Highlights);

        text.Should().ContainEquivalentOf("Steam-style List");               // Grid/List view mode
        text.Should().ContainEquivalentOf("screen readers");                 // RadioButton toggle
        text.Should().ContainEquivalentOf("dark confirmation");              // MessageBox replaced
        text.Should().ContainEquivalentOf("shared with another app");        // SharedInstallDir at inspect
        text.Should().ContainEquivalentOf("creation_time");                  // clock-skew-proof anti-downgrade
    }

    [Fact]
    public void The_1_8_8_entry_names_what_that_release_was_about()
    {
        string text = string.Join(" ", Changelog.Entries.Single(e => e.Version == "1.8.8").Highlights);

        text.Should().ContainEquivalentOf("GameCleanupService");             // one shared removal path
        text.Should().ContainEquivalentOf("4 scopes");                       // Manage dialog
        text.Should().ContainEquivalentOf("3-scope");                        // Depots detail
        text.Should().ContainEquivalentOf("never touched");                  // manifest backup vault
        text.Should().ContainEquivalentOf("blocks the removal");             // fail-closed shared depots
    }

    [Fact]
    public void The_1_8_7_entry_names_what_that_release_was_about()
    {
        string text = string.Join(" ", Changelog.Entries.Single(e => e.Version == "1.8.7").Highlights);

        text.Should().ContainEquivalentOf("whole manifests");                // ManifestFile.IsIntact gate
        text.Should().ContainEquivalentOf("never fall back to in-place");    // strict AtomicFile on vault writes
        text.Should().ContainEquivalentOf("anti-downgrade");                 // isolated per depot
        text.Should().ContainEquivalentOf("Verify integrity");               // read-only vault check
    }

    [Fact]
    public void The_1_8_6_entry_names_what_that_release_was_about()
    {
        string text = string.Join(" ", Changelog.Entries.Single(e => e.Version == "1.8.6").Highlights);

        text.Should().ContainEquivalentOf("Manifest backup");                // opt-in local vault
        text.Should().ContainEquivalentOf("fail-closed");                    // SHA-256 + allow-list restore gate
        text.Should().ContainEquivalentOf("index.json");                     // root completeness catalog
        text.Should().ContainEquivalentOf("/backup/install");                // L4 local bridge routes
    }

    [Fact]
    public void The_1_8_5_entry_names_what_that_release_was_about()
    {
        string text = string.Join(" ", Changelog.Entries.Single(e => e.Version == "1.8.5").Highlights);

        text.Should().ContainEquivalentOf("refused");                        // LaunchModStore fails closed on I/O
        text.Should().ContainEquivalentOf("junction");                       // uninstall severs the link only
        text.Should().ContainEquivalentOf("five timestamped backups");       // .bak.<ts> cap
    }

    [Fact]
    public void The_1_8_4_entry_names_what_that_release_was_about()
    {
        string text = string.Join(" ", Changelog.Entries.Single(e => e.Version == "1.8.4").Highlights);

        text.Should().ContainEquivalentOf("background thread");              // GetCachedAsync / PreloadAsync
        text.Should().ContainEquivalentOf("app-list cache");                 // SteamAppListCache end to end
        text.Should().ContainEquivalentOf("nothing to migrate");             // no data-folder change
    }

    [Fact]
    public void The_1_8_2_entry_still_names_what_that_release_was_about()
    {
        string text = string.Join(" ", Changelog.Entries.Single(e => e.Version == "1.8.2").Highlights);

        // One anchor per change the release was actually about, so an entry that got copied forward from
        // the previous version fails here rather than shipping a changelog describing the wrong release.
        text.Should().ContainEquivalentOf("LuaTools-Catalog");               // the independent mirror
        text.Should().ContainEquivalentOf("saved offline copy");             // GitHub, lua.tools, then disk
        text.Should().ContainEquivalentOf("Orphan fixes");                   // fixes only the mirror lists
        text.Should().ContainEquivalentOf("SHA-256 matches");                // fail-closed digest
        text.Should().ContainEquivalentOf("hop by hop");                     // redirect validation
        text.Should().ContainEquivalentOf("store.steampowered.com");         // bridge host restriction
        text.Should().ContainEquivalentOf("no longer keep cookies");         // useCookies = false
    }

    [Fact]
    public void The_1_8_1_entry_still_names_what_that_release_was_about()
    {
        string text = string.Join(" ", Changelog.Entries.Single(e => e.Version == "1.8.1").Highlights);

        text.Should().ContainEquivalentOf("Settings > Network");             // where the selector lives
        text.Should().ContainEquivalentOf("Auto (default");                  // the three modes, default first
        text.Should().ContainEquivalentOf("applies immediately");            // no restart
        text.Should().ContainEquivalentOf("Offline mode banner");            // the offline Fixes catalog
        text.Should().ContainEquivalentOf("up to 24 hours");                 // its TTL
        text.Should().ContainEquivalentOf("no new network request");         // the selector adds none
    }

    [Fact]
    public void The_1_8_0_entry_still_names_what_that_release_was_about()
    {
        string text = string.Join(" ", Changelog.Entries.Single(e => e.Version == "1.8.0").Highlights);

        text.Should().ContainEquivalentOf("engine v1.5.3");                  // the engine
        text.Should().ContainEquivalentOf("LuaToolsAmethyst");               // the new data folder
        text.Should().ContainEquivalentOf("never moved");                    // copy, legacy folder stays
        text.Should().ContainEquivalentOf("\"DonateKeys\": false");          // the legacy vaccine
        text.Should().ContainEquivalentOf("Cloudflare DNS-over-HTTPS");      // the new network request
        text.Should().ContainEquivalentOf("until you close the app");        // DoH state is session-wide
        text.Should().ContainEquivalentOf("definitive fallback");            // the button text
        text.Should().ContainEquivalentOf("set in settings.json");           // DnsMode had no UI in 1.8.0
        text.Should().NotContainEquivalentOf("only editable");               // and the claim is no longer made
    }

    [Fact]
    public void The_1_7_13_5_entry_still_names_what_that_release_was_about()
    {
        string text = string.Join(" ", Changelog.Entries.Single(e => e.Version == "1.7.13.5").Highlights);

        text.Should().ContainEquivalentOf("Clear content cache");            // the appinfo rescue
        text.Should().ContainEquivalentOf("backup folder");                  // backed up, never just deleted
        text.Should().ContainEquivalentOf("pattern_migrate.exe");            // the CLIs are kept
        text.Should().ContainEquivalentOf("[manifest] failover");            // the new config keys
        text.Should().ContainEquivalentOf("every redirect hop");             // F-09
    }

    [Fact]
    public void The_1_7_13_3_entry_still_names_what_that_release_was_about()
    {
        string text = string.Join(" ", Changelog.Entries.Single(e => e.Version == "1.7.13.3").Highlights);

        text.Should().ContainEquivalentOf("full LuaTools catalog");          // the whole catalog
        text.Should().ContainEquivalentOf("Installed badge");                // the badge
        text.Should().ContainEquivalentOf("installed games sort first");     // the order
        text.Should().ContainEquivalentOf("have no fix");                    // the banner
        text.Should().ContainEquivalentOf("badges are hidden");              // library failure
        text.Should().ContainEquivalentOf("luatools://fix");                 // link for a non-installed game
    }

    [Fact]
    public void The_1_7_13_2_entry_still_names_what_that_release_was_about()
    {
        string text = string.Join(" ", Changelog.Entries.Single(e => e.Version == "1.7.13.2").Highlights);

        text.Should().ContainEquivalentOf("All launch overrides");           // the list
        text.Should().ContainEquivalentOf("Restore all");                    // the batch restore
        text.Should().ContainEquivalentOf("backed up first");                // mandatory backups
        text.Should().ContainEquivalentOf("Show in folder");                 // opens the game's folder
    }

    [Fact]
    public void The_1_7_13_1_entry_still_names_what_that_release_was_about()
    {
        string text = string.Join(" ", Changelog.Entries.Single(e => e.Version == "1.7.13.1").Highlights);

        text.Should().ContainEquivalentOf("Denuvo Mode (Aliases)");          // the switch on the card
        text.Should().ContainEquivalentOf("denuvo_aliases");                 // the key it writes
        text.Should().ContainEquivalentOf("written atomically");             // AtomicFile
        text.Should().ContainEquivalentOf("keeps the switch on");            // survives an update
    }

    [Fact]
    public void The_1_7_13_entry_still_names_what_that_release_was_about()
    {
        // 1.7.13.1 is a point release on top of it; the big entry must not have been edited away.
        string text = string.Join(" ", Changelog.Entries.Single(e => e.Version == "1.7.13").Highlights);

        text.Should().ContainEquivalentOf("never through a mirror");         // F-04: self-update direct only
        text.Should().ContainEquivalentOf("SHA-256 must match");             // F-04: pinned digest
        text.Should().ContainEquivalentOf("LocalLow");                       // multi-location save backups
        text.Should().ContainEquivalentOf("Installed badge");                // Manage badge
        text.Should().ContainEquivalentOf("telemetry and the DonateKeys");   // Mode card privacy warning
        text.Should().ContainEquivalentOf("less than 5 minutes old");        // backup cleanup age gate
        text.Should().ContainEquivalentOf("all 29 languages");               // translation pass
        text.Should().ContainEquivalentOf("Central Package Management");     // F-17
        text.Should().ContainEquivalentOf("Glass effect");                   // glass shell toggle
        text.Should().ContainEquivalentOf("Acrylic");                        // 1.7.12.9: Mica read as no effect
        text.Should().ContainEquivalentOf("CloudRedirect was removed");       // backend removal
        text.Should().ContainEquivalentOf("decoded at the size");            // performance audit
    }

    [Fact]
    public void Entries_run_newest_first()
    {
        // The About page renders them in order and does no sorting of its own.
        var versions = Changelog.Entries.Select(e => Version.Parse(e.Version)).ToList();

        versions.Should().BeInDescendingOrder();
    }

    [Fact]
    public void Every_entry_is_complete_enough_to_render()
    {
        // A blank field would show as an empty row rather than as an error, which is the kind of defect
        // that survives review precisely because nothing throws.
        Changelog.Entries.Should().AllSatisfy(e =>
        {
            e.Version.Should().MatchRegex(@"^\d+\.\d+\.\d+(\.\d+)?$");
            e.Released.Should().MatchRegex(@"^\d{4}-\d{2}-\d{2}$");
            e.Summary.Should().NotBeNullOrWhiteSpace();
            e.Highlights.Should().NotBeEmpty();
        });
    }

    [Fact]
    public void Release_dates_never_go_backwards()
    {
        // Replaces the hardcoded date that used to sit in the current-release test. This checks the thing
        // that would actually be wrong — a new entry dated before the one it supersedes — instead of
        // needing an edit on every bump. Equal dates are allowed: two releases can ship the same day.
        var dates = Changelog.Entries
            .Select(e => DateOnly.ParseExact(e.Released, "yyyy-MM-dd"))
            .ToList();

        dates.Should().BeInDescendingOrder();
    }

    [Fact]
    public void Versions_are_not_repeated()
    {
        Changelog.Entries.Select(e => e.Version).Should().OnlyHaveUniqueItems();
    }
}
