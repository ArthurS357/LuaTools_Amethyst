using System.ComponentModel;
using System.IO;
using System.Net;
using System.Net.Http;
using AwesomeAssertions;
using LuaToolsGui.Services;
using LuaToolsGui.ViewModels;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// The 1.10.2 Hubcap card against answers that land late: a validation the user backed out of must not save
/// its key, a refresh for a key that was cleared or replaced must not paint its numbers, and a failed refresh
/// with nothing on screen must say why. No network: the handler is scripted per key.
/// </summary>
public sealed class HubcapCardRaceTests : IDisposable
{
    private static readonly string KeyA = "smm_" + new string('a', 96);
    private static readonly string KeyB = "smm_" + new string('b', 96);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "luatools-hubcap-race", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    /// <summary>Answers per key. A key with a gate waits for it (ignoring the token, like a slow server whose
    /// reply arrives anyway); the rest answer at once.</summary>
    private sealed class ScriptedHubcap : HttpMessageHandler
    {
        public Dictionary<string, TaskCompletionSource> Gates { get; } = [];
        public Dictionary<string, int> Usage { get; } = [];
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string seen = request.RequestUri + " " + request.Headers.Authorization;
            string key = seen.Contains(KeyA, StringComparison.Ordinal) ? KeyA : KeyB;
            if (Gates.TryGetValue(key, out var gate)) await gate.Task;
            if (Status != HttpStatusCode.OK) return new HttpResponseMessage(Status) { Content = new StringContent("") };
            int used = Usage.GetValueOrDefault(key, 1);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($$"""{"daily_usage":{{used}},"daily_limit":25}"""),
            };
        }
    }

    private (SettingsViewModel Vm, SettingsService Store) Build(ScriptedHubcap handler, string? savedKey)
    {
        string steamRoot = Path.Combine(_root, "Steam");
        Directory.CreateDirectory(steamRoot);
        var store = new SettingsService(Path.Combine(_root, "settings")) { SteamPathOverride = steamRoot };
        if (savedKey is not null) store.HubcapApiKey = savedKey;
        var vm = new SettingsViewModel(store, new AuthService(handler, Path.Combine(_root, "auth.dat")),
            new SteamService(store), new HubcapService(handler, TimeSpan.FromSeconds(5)));
        return (vm, store);
    }

    [Fact]
    public async Task Cancelling_a_replacement_mid_validation_keeps_the_saved_key()
    {
        var handler = new ScriptedHubcap();
        handler.Gates[KeyB] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (vm, store) = Build(handler, KeyA);

        vm.BeginReplaceHubcapKeyCommand.Execute(null);
        vm.HubcapKeyInput = KeyB;
        Task validating = vm.ValidateAndSaveHubcapKeyCommand.ExecuteAsync(null);
        vm.CancelReplaceHubcapKeyCommand.Execute(null);
        handler.Gates[KeyB].SetResult();
        await validating;

        store.HubcapApiKey.Should().Be(KeyA, "Hubcap's late Ok is for a key the user backed out of");
        vm.HubcapStats.Should().BeNull();
        vm.IsReplacingHubcapKey.Should().BeFalse();
    }

    [Fact]
    public async Task Clearing_mid_validation_leaves_no_key_saved()
    {
        var handler = new ScriptedHubcap();
        handler.Gates[KeyB] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (vm, store) = Build(handler, savedKey: null);

        vm.HubcapKeyInput = KeyB;
        Task validating = vm.ValidateAndSaveHubcapKeyCommand.ExecuteAsync(null);
        vm.ClearHubcapKeyCommand.Execute(null);
        handler.Gates[KeyB].SetResult();
        await validating;

        store.HubcapApiKey.Should().BeNullOrEmpty();
        vm.HubcapIsKeyConfigured.Should().BeFalse();
        vm.HubcapState.Should().Be(HubcapKeyState.NoKey);
    }

    [Fact]
    public async Task A_refresh_for_a_replaced_key_never_paints_its_numbers_over_the_new_one()
    {
        var handler = new ScriptedHubcap();
        handler.Gates[KeyA] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        handler.Usage[KeyA] = 9;
        handler.Usage[KeyB] = 2;
        var (vm, store) = Build(handler, KeyA);

        Task refreshing = vm.RefreshHubcapStatsCommand.ExecuteAsync(null); // key A, still out
        vm.BeginReplaceHubcapKeyCommand.Execute(null);
        vm.HubcapKeyInput = KeyB;
        await vm.ValidateAndSaveHubcapKeyCommand.ExecuteAsync(null);
        store.HubcapApiKey.Should().Be(KeyB);
        vm.HubcapStats!.DailyUsage.Should().Be(2);

        handler.Gates[KeyA].SetResult();
        await refreshing;

        vm.HubcapStats!.DailyUsage.Should().Be(2, "key A's usage arrived after key B replaced it");
    }

    [Fact]
    public async Task A_refresh_that_lands_after_Clear_leaves_the_card_empty()
    {
        var handler = new ScriptedHubcap();
        handler.Gates[KeyA] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (vm, _) = Build(handler, KeyA);

        Task refreshing = vm.RefreshHubcapStatsCommand.ExecuteAsync(null);
        vm.ClearHubcapKeyCommand.Execute(null);
        handler.Gates[KeyA].SetResult();
        await refreshing;

        vm.HubcapStats.Should().BeNull();
        vm.HubcapState.Should().Be(HubcapKeyState.NoKey);
        vm.HubcapValidUntilText.Should().BeNull("no key, so no validity line");
    }

    [Fact]
    public async Task A_rejected_saved_key_is_said_on_the_card_and_a_later_good_refresh_clears_it()
    {
        var handler = new ScriptedHubcap { Status = HttpStatusCode.Unauthorized };
        var (vm, _) = Build(handler, KeyA);
        var raised = new List<string?>();
        ((INotifyPropertyChanged)vm).PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        await vm.RefreshHubcapStatsCommand.ExecuteAsync(null);

        vm.ShowHubcapKeyInput.Should().BeFalse("the input row is closed; the status line must not depend on it");
        vm.HubcapKeyStatus.Should().Be(Resources.Strings.Settings_HubcapKeyRejected);
        vm.HubcapKeyStatusColor.Should().Be("DangerBrush");
        raised.Should().Contain(nameof(SettingsViewModel.HubcapDaysLabel), "clock-based labels are re-read on every refresh");

        handler.Status = HttpStatusCode.OK;
        await vm.RefreshHubcapStatsCommand.ExecuteAsync(null);

        vm.HubcapKeyStatus.Should().BeNull();
        vm.HubcapState.Should().Be(HubcapKeyState.Active);
    }

    [Fact]
    public void A_language_option_reads_as_its_name_for_screen_readers_and_type_to_search() =>
        new LanguageOption("Português (Brasil)", "pt-BR").ToString().Should().Be("Português (Brasil)");
}
