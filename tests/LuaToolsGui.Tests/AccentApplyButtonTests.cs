using System.IO;
using System.Windows;
using AwesomeAssertions;
using LuaToolsGui.Services;
using LuaToolsGui.Themes;
using LuaToolsGui.ViewModels;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// Covers 1-click visual swatch selection in Settings → Appearance: clicking/selecting a palette card
/// immediately applies and persists without affecting language, glass, or other settings.
/// </summary>
public class AccentApplyButtonTests : IDisposable
{
    private readonly string _dir =
        Path.Combine(Path.GetTempPath(), "luatools-tests", Guid.NewGuid().ToString("N"));

    public AccentApplyButtonTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
        GC.SuppressFinalize(this);
    }

    private SettingsService Settings() => new(_dir);

    private (SettingsViewModel Vm, List<AccentPalette> Painted, SettingsService Store) Build()
    {
        var store = Settings();
        var vm = new SettingsViewModel(store, new AuthService(), new SteamService(store), new HubcapService());
        var painted = new List<AccentPalette>();
        vm.ApplyAccentPalette = painted.Add;
        return (vm, painted, store);
    }

    private static AccentOption OptionFor(SettingsViewModel vm, AccentPalette palette) =>
        vm.AccentOptions.First(o => o.Id == palette.Id);

    [Fact]
    public void Startup_reflects_saved_accent_without_repainting_or_writing_settings()
    {
        var (vm, painted, _) = Build();

        painted.Should().BeEmpty();
        vm.AppliedAccentId.Should().Be(AccentPalette.Amethyst.Id);
        vm.SelectedAccent.Id.Should().Be(AccentPalette.Amethyst.Id);
        vm.AccentOptions.Single(o => o.IsSelected).Id.Should().Be(AccentPalette.Amethyst.Id);
        File.Exists(Path.Combine(_dir, "settings.json")).Should().BeFalse();
    }

    [Fact]
    public void Selecting_a_card_immediately_applies_persists_and_updates_IsSelected()
    {
        var (vm, painted, _) = Build();
        var green = OptionFor(vm, AccentPalette.Green);
        var red = OptionFor(vm, AccentPalette.Red);

        vm.SelectAccentCommand.Execute(green);

        painted.Should().Equal(AccentPalette.Green);
        vm.AppliedAccentId.Should().Be(AccentPalette.Green.Id);
        vm.AccentOptions.Single(o => o.IsSelected).Should().BeSameAs(green);
        Settings().AccentColor.Should().Be(AccentPalette.Green.Id);

        vm.SelectedAccent = red;

        painted.Should().Equal(AccentPalette.Green, AccentPalette.Red);
        vm.AppliedAccentId.Should().Be(AccentPalette.Red.Id);
        vm.AccentOptions.Single(o => o.IsSelected).Should().BeSameAs(red);
        Settings().AccentColor.Should().Be(AccentPalette.Red.Id);
    }

    [Fact]
    public void Clicking_the_active_card_again_is_an_idempotent_noop()
    {
        var (vm, painted, _) = Build();
        var amethyst = OptionFor(vm, AccentPalette.Amethyst);

        vm.SelectAccentCommand.Execute(amethyst);

        painted.Should().BeEmpty();
        vm.AppliedAccentId.Should().Be(AccentPalette.Amethyst.Id);
        amethyst.IsSelected.Should().BeTrue();
    }

    [Fact]
    public void An_applied_colour_survives_a_restart_and_consecutive_switches_always_paint()
    {
        var (vm, painted, _) = Build();
        vm.SelectAccentCommand.Execute(OptionFor(vm, AccentPalette.Green));
        vm.SelectAccentCommand.Execute(OptionFor(vm, AccentPalette.Red));

        painted.Should().Equal(AccentPalette.Green, AccentPalette.Red);
        Settings().AccentColor.Should().Be(AccentPalette.Red.Id);

        var (reopened, reopenedPainted, _) = Build();
        reopenedPainted.Should().BeEmpty();
        reopened.SelectedAccent.Id.Should().Be(AccentPalette.Red.Id);
        reopened.AppliedAccentId.Should().Be(AccentPalette.Red.Id);
        reopened.AccentOptions.Single(o => o.IsSelected).Id.Should().Be(AccentPalette.Red.Id);
    }

    [Fact]
    public void The_picker_offers_all_four_palettes_in_order_with_distinct_swatch_keys_and_Charcoal_works()
    {
        var (vm, painted, _) = Build();
        var shipped = (ResourceDictionary)Application.LoadComponent(
            new Uri("/LuaTools;component/Themes/Colors.xaml", UriKind.Relative));

        vm.AccentOptions.Select(o => o.Id).Should().Equal(AccentPalette.All.Select(p => p.Id));
        vm.AccentOptions.Select(o => o.Display).Should().OnlyContain(d => !string.IsNullOrWhiteSpace(d));
        foreach (var opt in vm.AccentOptions)
        {
            shipped.Contains(opt.SurfaceKey).Should().BeTrue();
            shipped.Contains(opt.CardKey).Should().BeTrue();
            shipped.Contains(opt.AccentKey).Should().BeTrue();
            shipped.Contains(opt.FillKey).Should().BeTrue();
        }
        vm.AccentOptions.Select(o => o.AccentKey).Should().OnlyHaveUniqueItems();

        vm.SelectAccentCommand.Execute(OptionFor(vm, AccentPalette.Charcoal));

        painted.Should().ContainSingle().Which.Should().Be(AccentPalette.Charcoal);
        Settings().AccentColor.Should().Be(AccentPalette.Charcoal.Id);
        Build().Vm.SelectedAccent.Id.Should().Be(AccentPalette.Charcoal.Id, "a relaunch reopens on Charcoal");
    }

    [Fact]
    public void Language_and_glass_settings_keep_persisting_independently_of_palette_swatches()
    {
        var (vm, _, _) = Build();
        bool restartPrompted = false;
        bool? glassApplied = null;
        vm.RequestRestartPrompt = () => restartPrompted = true;
        vm.ApplyGlass = enabled => glassApplied = enabled;

        vm.SelectedLanguage = vm.LanguageOptions.First(o => o.Tag == "pt-BR");
        vm.EnableGlassmorphism = false;
        vm.SelectAccentCommand.Execute(OptionFor(vm, AccentPalette.Green));

        restartPrompted.Should().BeTrue();
        glassApplied.Should().BeFalse();

        var reloaded = Settings();
        reloaded.Language.Should().Be("pt-BR");
        reloaded.EnableGlassmorphism.Should().BeFalse();
        reloaded.AccentColor.Should().Be(AccentPalette.Green.Id);
    }
}
