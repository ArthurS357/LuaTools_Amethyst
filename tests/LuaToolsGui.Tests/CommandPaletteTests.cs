using System.IO;
using AwesomeAssertions;
using LuaToolsGui.Resources;
using LuaToolsGui.ViewModels;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>1.11.0 Feature 5: Ctrl+P palette search, selection and execution (local data only).</summary>
public sealed class CommandPaletteTests
{
    private readonly List<string> _ran = [];

    private CommandPaletteViewModel Build(int games = 2)
    {
        var vm = new CommandPaletteViewModel
        {
            Commands = () =>
            [
                new PaletteEntry("Configurações", "Página", () => _ran.Add("settings")),
                new PaletteEntry("Depots", "Página", () => _ran.Add("depots")),
                new PaletteEntry("Back up manifests", "Action", () => _ran.Add("backup")),
            ],
            Games = () => [.. Enumerable.Range(0, games).Select(i => (1000L + i, i == 0 ? "Half-Life" : $"Game {i}"))],
            OpenInManage = id => _ran.Add($"manage:{id}"),
            OpenInDepots = id => _ran.Add($"depots:{id}"),
        };
        return vm;
    }

    [Theory]
    [InlineData("Configurações", "config", true)]
    [InlineData("Configurações", "CONFIGURACOES", true)]
    [InlineData("Back up manifests", "up man", true)]
    [InlineData("Back up manifests", "man vault", false)]
    [InlineData("Depots", "", true)]
    public void Matches_ignores_case_and_accents_and_needs_every_word(string text, string query, bool expected) =>
        CommandPaletteViewModel.Matches(text, query).Should().Be(expected);

    [Fact]
    public async Task Opening_lists_pages_and_actions_and_games_appear_only_when_searched()
    {
        var vm = Build();
        await vm.OpenAsync();

        vm.IsOpen.Should().BeTrue();
        vm.Results.Select(r => r.Title).Should().Equal("Configurações", "Depots", "Back up manifests");
        vm.SelectedIndex.Should().Be(0);

        vm.Query = "half";
        vm.Results.Should().HaveCount(2);
        vm.Results.Select(r => r.Kind).Should().Equal(Strings.Palette_Game_Manage, Strings.Palette_Game_Depots);
        vm.Results.Should().OnlyContain(r => r.Title == "Half-Life" && r.Detail == "1000");

        vm.Query = "1001";
        vm.Results.Should().HaveCount(2).And.OnlyContain(r => r.Title == "Game 1");

        vm.Query = "depots";
        vm.Results.Select(r => r.Title).Should().Equal("Depots");

        vm.Query = "zzz";
        vm.IsEmpty.Should().BeTrue();
        vm.SelectedIndex.Should().Be(-1);
        vm.RunSelected();
        _ran.Should().BeEmpty();
    }

    [Fact]
    public async Task Arrows_wrap_and_Enter_closes_then_runs_the_highlighted_row()
    {
        var vm = Build();
        await vm.OpenAsync();

        vm.MoveSelection(-1);
        vm.Selected!.Title.Should().Be("Back up manifests", "Up from the first row wraps to the last");
        vm.MoveSelection(1);
        vm.Selected!.Title.Should().Be("Configurações");
        vm.MoveSelection(1);

        bool openWhileRunning = true;
        vm.Commands = () => [new PaletteEntry("Depots", "Página", () => openWhileRunning = vm.IsOpen)];
        vm.Query = "dep";
        vm.RunSelected();
        vm.IsOpen.Should().BeFalse();
        openWhileRunning.Should().BeFalse("the palette closes before the row runs (the row may open another modal)");

        vm = Build();
        await vm.OpenAsync();
        vm.Query = "half";
        vm.MoveSelection(1);
        vm.RunSelected();
        _ran.Should().Equal("depots:1000");
    }

    [Fact]
    public async Task Results_are_capped()
    {
        var vm = Build(games: 200);
        await vm.OpenAsync();
        vm.Query = "game";
        vm.Results.Should().HaveCount(CommandPaletteViewModel.MaxResults);
    }

    [Fact]
    public async Task OpenAsync_handles_IOException_and_ignores_slow_games_load_after_close()
    {
        var failing = Build();
        failing.Games = () => throw new IOException("denied");
        await failing.OpenAsync();
        failing.IsOpen.Should().BeTrue();
        failing.Results.Select(r => r.Title).Should().Contain("Depots");

        var stale = Build();
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        stale.Games = () =>
        {
            started.Set();
            release.Wait(TimeSpan.FromSeconds(5));
            return [(1000L, "Half-Life")];
        };

        var openTask = stale.OpenAsync();
        started.Wait(TimeSpan.FromSeconds(5)).Should().BeTrue();
        stale.Query = "half";
        stale.Close();
        release.Set();
        await openTask;

        stale.IsOpen.Should().BeFalse();
        stale.Results.Should().NotContain(r => r.Title == "Half-Life");
    }
}
