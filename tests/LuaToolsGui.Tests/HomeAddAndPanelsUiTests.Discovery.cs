using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using AwesomeAssertions;
using LuaToolsGui.Models;
using LuaToolsGui.Services;
using LuaToolsGui.Services.Backups;
using LuaToolsGui.Themes;
using LuaToolsGui.ViewModels;
using LuaToolsGui.Views;
using Xunit;

namespace LuaToolsGui.Tests;

/// <summary>
/// 1.10.1 Add-page redesign: the top-seller spotlight and the strip pagers, the unified search box (in-box × and
/// detected mode), the local "installed / in the offline vault" status on tiles and the direct-resolution card,
/// the one-click App ID copy, the no-results state, and the offline rows' complete / lua-only badges.
/// </summary>
public sealed partial class HomeAddAndPanelsUiTests
{
    private sealed class RecordingToast : ToastService
    {
        public List<(string Title, string Message, bool Error)> Shown { get; } = [];

        public override void Show(string title, string message, bool error = false, TimeSpan? duration = null) =>
            Shown.Add((title, message, error));
    }

    private static DownloadViewModel CreateDownloadVm(TestEnv env, ToastService toast, bool offline = false) =>
        new(env.Api, env.Hubcap, env.Settings, env.Auth, toast, env.Installer, env.AppList, env.AppInfo, env.Covers,
            env.DepotInfo, env.Hardware, new DropInstallViewModel(env.Installer, env.AppList, env.AppInfo, env.DepotInfo),
            env.Cache, env.Queue, env.Jobs, offline ? env.Backup : null);

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("condition never held");
            await Task.Delay(20);
        }
    }

    [Theory]
    [InlineData("", SearchInputKind.None)]
    [InlineData("   ", SearchInputKind.None)]
    [InlineData("1245620", SearchInputKind.AppId)]
    [InlineData(" 1245620 ", SearchInputKind.AppId)]
    [InlineData("620", SearchInputKind.Name)]        // short numbers are titles ("1942"), like ExtractAppId
    [InlineData("https://store.steampowered.com/app/1245620/ELDEN_RING/", SearchInputKind.StoreLink)]
    [InlineData("steamdb.info/APP/730/charts/", SearchInputKind.StoreLink)]
    [InlineData("Elden Ring", SearchInputKind.Name)]
    public void AddVm_ClassifySearch_DetectsAppIdLinkOrName(string input, SearchInputKind expected) =>
        DownloadViewModel.ClassifySearch(input).Should().Be(expected);

    [Theory]
    [InlineData(0, 500, 1200, 1, 500)]
    [InlineData(900, 500, 1200, 1, 1200)]   // clamped to the end
    [InlineData(300, 500, 1200, -1, 0)]     // clamped to the start
    [InlineData(0, 500, 0, 1, 0)]           // nothing overflows: stays put
    public void FeaturedStrip_PageTarget_MovesOneViewportAndClamps(double offset, double viewport, double scrollable,
        int direction, double expected) =>
        DownloadView.PageTarget(offset, viewport, scrollable, direction).Should().Be(expected);

    [Fact]
    public async Task AddVm_LocalStatus_ComesFromStPlugInAndTheOfflineCatalog_AndFollowsANewInstall()
    {
        Directory.CreateDirectory(_root);
        var env = new TestEnv(_root, host);
        env.Settings.ManifestBackupFolder = env.BackupDir;
        env.Settings.ManifestBackupMode = ManifestBackupMode.LocalFolder;
        string depotCache = Path.Combine(_root, "steam-status", "depotcache");
        Directory.CreateDirectory(depotCache);
        ManifestBackupStore.BackupGenerated(999_971, "addappid(999971)\n"u8.ToArray(), new Dictionary<long, string>(),
            depotCache, env.BackupDir, "Vaulted Game").Failed.Should().BeFalse();
        File.WriteAllText(Path.Combine(env.PlugDir, "999972.lua"), "addappid(999972)\n");

        var vm = env.CreateDownloadVm(offline: true);
        try
        {
            var installed = new FeaturedItem(999_972, "Installed Game", null);
            var vaulted = new FeaturedItem(999_971, "Vaulted Game", null);
            var fresh = new FeaturedItem(999_973, "Fresh Game", null);
            host.On(_ =>
            {
                vm.TopSellers.Add(installed);
                vm.NewReleases.Add(vaulted);
                vm.NewReleases.Add(fresh);
            });

            int requestsBefore = env.Handler.CoverRequests;
            await vm.RefreshOwnershipAsync().WaitAsync(Timeout);

            installed.Ownership.Should().Be(LocalOwnership.Installed);
            installed.OwnershipLabel.Should().Be(Resources.Strings.Manage_Badge_Installed);
            vaulted.Ownership.Should().Be(LocalOwnership.InVault);
            vaulted.OwnershipLabel.Should().Be(Resources.Strings.Add_Badge_InVault);
            fresh.HasOwnership.Should().BeFalse();
            fresh.OwnershipLabel.Should().BeNull();
            env.Handler.CoverRequests.Should().Be(requestsBefore, "the local status never touches the network");

            // The direct-resolution card always names one of the three states.
            host.On(_ => vm.Details = new GameDetails { AppId = 999_971, Name = "Vaulted Game" });
            vm.DetailsOwnership.Should().Be(LocalOwnership.InVault);
            vm.DetailsOwnershipLabel.Should().Be(Resources.Strings.Add_Badge_InVault);
            host.On(_ => vm.Details = new GameDetails { AppId = 999_973, Name = "Fresh Game" });
            vm.DetailsIsNew.Should().BeTrue();
            vm.DetailsOwnershipLabel.Should().Be(Resources.Strings.Add_Badge_New);

            // Every install goes through LuaInstaller.Installed: the tile and the card flip without a rescan.
            string lua = Path.Combine(_root, "999973.lua");
            File.WriteAllText(lua, "addappid(999973)\n");
            env.Installer.InstallLuaFile(lua, 999_973).LuaInstalled.Should().BeTrue();
            await WaitUntil(() => fresh.IsInstalled);
            await WaitUntil(() => vm.DetailsOwnership == LocalOwnership.Installed);
            vm.DetailsOwnershipLabel.Should().Be(Resources.Strings.Manage_Badge_Installed);
        }
        finally
        {
            await env.Queue.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task AddVm_Spotlight_CyclesTheTopFiveTopSellers_AndRanksThem()
    {
        Directory.CreateDirectory(_root);
        var env = new TestEnv(_root, host);
        var vm = env.CreateDownloadVm();
        try
        {
            vm.HasSpotlight.Should().BeFalse();
            vm.Spotlight.Should().BeNull();
            vm.NextSpotlightCommand.Execute(null); // nothing to cycle: no throw, no move
            vm.SpotlightIndex.Should().Be(0);

            host.On(_ =>
            {
                for (int i = 0; i < 7; i++) vm.TopSellers.Add(new FeaturedItem(999_960 + i, "Top " + i, null));
            });

            vm.HasSpotlight.Should().BeTrue();
            vm.CanCycleSpotlight.Should().BeTrue();
            vm.Spotlight.Should().BeSameAs(vm.TopSellers[0]);
            vm.SpotlightRankText.Should().Be(string.Format(CultureInfo.CurrentCulture, Resources.Strings.Add_Spotlight_Rank, 1));

            vm.PreviousSpotlightCommand.Execute(null);
            vm.Spotlight.Should().BeSameAs(vm.TopSellers[DownloadViewModel.SpotlightCount - 1], "‹ wraps to #5, never past it");
            vm.SpotlightRankText.Should().Be(string.Format(CultureInfo.CurrentCulture, Resources.Strings.Add_Spotlight_Rank, 5));
            vm.NextSpotlightCommand.Execute(null);
            vm.Spotlight.Should().BeSameAs(vm.TopSellers[0], "› wraps back to #1");

            // Selecting the spotlight is a featured-card click.
            await vm.SelectFeaturedCommand.ExecuteAsync(vm.Spotlight);
            vm.SearchText.Should().Be("Top 0");
        }
        finally
        {
            await env.Queue.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task AddVm_CopyAppId_CopiesAndToasts_AndABusyClipboardSaysSo()
    {
        Directory.CreateDirectory(_root);
        var env = new TestEnv(_root, host);
        var toast = new RecordingToast();
        var vm = CreateDownloadVm(env, toast);
        try
        {
            string? copied = null;
            vm.SetClipboardText = text => copied = text;
            vm.CopyAppIdCommand.Execute(1_245_620L);
            copied.Should().Be("1245620");
            toast.Shown.Should().ContainSingle().Which.Should().Be((Resources.Strings.Manage_Action_CopyAppId,
                string.Format(CultureInfo.CurrentCulture, Resources.Strings.Common_AppIdCopied, "1245620"), false));

            vm.SetClipboardText = _ => throw new ExternalException("held by another app");
            vm.CopyAppIdCommand.Execute(1_245_620L);
            toast.Shown[^1].Should().Be((Resources.Strings.Manage_Action_CopyAppId, Resources.Strings.Downloads_Err_ClipboardBusy, true));

            int shown = toast.Shown.Count;
            vm.CopyAppIdCommand.Execute(0L);
            toast.Shown.Should().HaveCount(shown, "no App ID, nothing to copy");
        }
        finally
        {
            await env.Queue.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task AddVm_NoResultsState_AndTheDropZone_FollowSearchAndSelection()
    {
        Directory.CreateDirectory(_root);
        var env = new TestEnv(_root, host);
        var vm = env.CreateDownloadVm();
        try
        {
            host.On(_ =>
            {
                vm.ShowNoResults.Should().BeFalse("idle page");
                vm.SearchText = "zz no such game zz";
                vm.SearchMode.Should().Be(SearchInputKind.Name);
                vm.SearchModeLabel.Should().Be(Resources.Strings.Add_Mode_Name);
                vm.ShowNoResults.Should().BeFalse("the online search has not answered yet");

                vm.SearchSettled = true; // what SearchDebouncedAsync sets once it answers with nothing
                vm.ShowNoResults.Should().BeTrue();
                vm.ShowImportPanel.Should().BeTrue("the empty state points at the import zone, so it is shown");

                // A selected game (or an App ID resolving) takes the card: no empty state, the zone steps aside.
                vm.Details = new GameDetails { AppId = 999_951, Name = "Picked" };
                vm.ShowNoResults.Should().BeFalse();
                vm.ShowImportPanel.Should().BeFalse("the zone steps aside while a game is selected");

                vm.ClearSearchCommand.Execute(null);
                vm.HasDetails.Should().BeFalse();
                vm.ShowImportPanel.Should().BeTrue();
                vm.HasSearchMode.Should().BeFalse();
            });
        }
        finally
        {
            await env.Queue.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>760 px and 1280 px windows minus the 212 px expanded pane: the spotlight and both pagers fit, ‹ is off
    /// at the start, › pages the strip, and the strips hide their scrollbar.</summary>
    [Theory]
    [InlineData(548)]
    [InlineData(1068)]
    public async Task DownloadView_Spotlight_AndStripPagers_FitAndPage(double width)
    {
        Directory.CreateDirectory(_root);
        var env = new TestEnv(_root, host);
        var vm = env.CreateDownloadVm();
        Window? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                for (int i = 0; i < 9; i++)
                {
                    vm.TopSellers.Add(new FeaturedItem(999_940 + i, "A long top seller title that has to wrap " + i, null));
                    vm.NewReleases.Add(new FeaturedItem(999_920 + i, "New " + i, null));
                }
                var view = new DownloadView(vm);
                window = MakeOffscreenWindow(view, width: width, height: 900);
                window.Show();
                window.UpdateLayout();
                Flush();

                var card = Named<Border>(view.SpotlightHost, "SpotlightCard");
                card.IsVisible.Should().BeTrue();
                Rect cardBox = card.TransformToAncestor(view.ContentHost).TransformBounds(new Rect(card.RenderSize));
                foreach (string part in new[] { "SpotlightSelectButton", "SpotlightAppIdPill", "SpotlightTitle", "SpotlightRankBadge" })
                {
                    var element = Named<FrameworkElement>(view.SpotlightHost, part);
                    element.IsVisible.Should().BeTrue(part);
                    Rect box = element.TransformToAncestor(view.ContentHost).TransformBounds(new Rect(element.RenderSize));
                    box.Right.Should().BeLessThanOrEqualTo(cardBox.Right + 0.5, $"{part} must not overflow the spotlight at {width} px");
                    box.Bottom.Should().BeLessThanOrEqualTo(cardBox.Bottom + 0.5, $"{part} must not overflow the spotlight at {width} px");
                }
                Named<Wpf.Ui.Controls.Button>(view.SpotlightHost, "SpotlightNextButton").IsVisible.Should().BeTrue();
                ((Wpf.Ui.Controls.Button)Named<FrameworkElement>(view.SpotlightHost, "SpotlightSelectButton")).Command
                    .Should().BeSameAs(vm.SelectFeaturedCommand);

                ScrollViewer.GetHorizontalScrollBarVisibility(view.TopSellersList).Should().Be(ScrollBarVisibility.Hidden);
                ScrollViewer.GetHorizontalScrollBarVisibility(view.NewReleasesList).Should().Be(ScrollBarVisibility.Hidden);

                var strip = Descendant<ScrollViewer>(view.TopSellersList);
                strip.ScrollableWidth.Should().BeGreaterThan(0, "nine cards overflow the strip");
                view.TopSellersPrevButton.IsEnabled.Should().BeFalse("‹ is off at the start");
                view.TopSellersNextButton.IsEnabled.Should().BeTrue();
                System.Windows.Automation.AutomationProperties.GetName(view.TopSellersNextButton).Should().Be(Resources.Strings.Pager_Next);

                view.TopSellersNextButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                window.UpdateLayout();
                Flush();
                strip.HorizontalOffset.Should().BeApproximately(Math.Min(strip.ViewportWidth, strip.ScrollableWidth), 1);
                view.TopSellersPrevButton.IsEnabled.Should().BeTrue();

                view.TopSellersPrevButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                window.UpdateLayout();
                Flush();
                strip.HorizontalOffset.Should().Be(0);
            });
        }
        finally
        {
            host.On(_ =>
            {
                window?.Close();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
            await env.Queue.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>Compiled BAML: the × and the mode chip live inside the search box, typed text keeps clear of them,
    /// and search rows carry the status badge, the App ID pill and the store / select actions.</summary>
    [Theory]
    [InlineData(548)]
    [InlineData(1068)]
    public async Task DownloadView_UnifiedSearchBox_AndEnrichedRows(double width)
    {
        Directory.CreateDirectory(_root);
        var env = new TestEnv(_root, host);
        File.WriteAllText(Path.Combine(env.PlugDir, "999931.lua"), "addappid(999931)\n");
        var vm = env.CreateDownloadVm();
        Window? window = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            await vm.RefreshOwnershipAsync().WaitAsync(Timeout);
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                var view = new DownloadView(vm); // the real view: the in-box padding comes from its SizeChanged handler
                window = MakeOffscreenWindow(view, width: width, height: 900);
                window.Show();

                vm.SearchText = "https://store.steampowered.com/app/999931/";
                window.UpdateLayout();
                Flush();

                var box = Named<Wpf.Ui.Controls.TextBox>(view, "SearchBox");
                var clear = Named<Wpf.Ui.Controls.Button>(view, "ClearSearchButton");
                var chip = Named<Border>(view, "SearchModeChip");
                var adornments = Named<StackPanel>(view, "SearchAdornments");
                clear.IsVisible.Should().BeTrue();
                chip.IsVisible.Should().BeTrue();
                AllDescendants<TextBlock>(chip).Single().Text.Should().Be(Resources.Strings.Add_Mode_Link);
                System.Windows.Automation.AutomationProperties.GetHelpText(box).Should().Be(Resources.Strings.Add_Mode_Link);

                Rect boxRect = box.TransformToAncestor(view).TransformBounds(new Rect(box.RenderSize));
                foreach (FrameworkElement inside in new FrameworkElement[] { clear, chip })
                {
                    Rect r = inside.TransformToAncestor(view).TransformBounds(new Rect(inside.RenderSize));
                    boxRect.Contains(r).Should().BeTrue($"{inside.Name} sits inside the search box's border at {width} px");
                }
                box.Padding.Right.Should().BeGreaterThanOrEqualTo(adornments.ActualWidth, "typed text must stop before the chip and ×");

                // Enriched rows: local status, App ID pill (copies), store and select, all reachable by Tab.
                vm.SearchResults.Add(new SearchResultItem(new SteamSearchResult { AppId = 999_931, Name = "Owned" })
                {
                    Ownership = vm.OwnershipOf(999_931),
                });
                vm.SearchResults.Add(new SearchResultItem(new SteamSearchResult { AppId = 999_932, Name = "Not owned" }));
                vm.IsResultsOpen = true;
                window.UpdateLayout();
                Flush();

                var list = Named<ListBox>(view, "SearchResultsList");
                KeyboardNavigation.GetTabNavigation(list).Should().Be(KeyboardNavigationMode.Continue);
                var row0 = (DependencyObject)list.ItemContainerGenerator.ContainerFromIndex(0);
                var row1 = (DependencyObject)list.ItemContainerGenerator.ContainerFromIndex(1);
                AllDescendants<TextBlock>(row0).Where(t => t.IsVisible).Select(t => t.Text)
                    .Should().Contain(Resources.Strings.Manage_Badge_Installed);
                AllDescendants<TextBlock>(row1).Where(t => t.IsVisible).Select(t => t.Text)
                    .Should().NotContain(Resources.Strings.Manage_Badge_Installed);

                var buttons = AllDescendants<Wpf.Ui.Controls.Button>(row0);
                var pill = buttons.Single(b => ReferenceEquals(b.Command, vm.CopyAppIdCommand));
                pill.CommandParameter.Should().Be(999_931L);
                pill.Content.Should().Be("999931");
                System.Windows.Automation.AutomationProperties.GetName(pill).Should().Be(Resources.Strings.Manage_Action_CopyAppId);
                buttons.Should().Contain(b => ReferenceEquals(b.Command, vm.OpenStorePageCommand));
                buttons.Single(b => ReferenceEquals(b.Command, vm.SelectResultCommand)).CommandParameter
                    .Should().BeSameAs(vm.SearchResults[0]);

                // The direct-resolution card: status, App ID pill and store; the drop zone steps aside.
                vm.Details = new GameDetails { AppId = 999_931, Name = "Owned" };
                window.UpdateLayout();
                Flush();
                Named<StackPanel>(view, "ImportPanel").Visibility.Should().Be(Visibility.Collapsed);
                AllDescendants<TextBlock>(Named<Border>(view, "DetailsStatusBadge")).Single().Text
                    .Should().Be(Resources.Strings.Manage_Badge_Installed);
                Named<Wpf.Ui.Controls.Button>(view, "DetailsAppIdPill").Command.Should().BeSameAs(vm.CopyAppIdCommand);
                Named<Wpf.Ui.Controls.Button>(view, "DetailsStoreButton").Command.Should().BeSameAs(vm.OpenStorePageCommand);
            });
        }
        finally
        {
            host.On(_ =>
            {
                window?.Close();
                Motion.AnimationsEnabledProvider = originalMotion;
            });
            await env.Queue.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task AddLocalPackagesSection_LabelsCompleteAndLuaOnly_NeverALooseZip_AndKeepsInstallOffTheEdge()
    {
        Directory.CreateDirectory(_root);
        var env = new TestEnv(_root, host);
        var vm = env.CreateDownloadVm(offline: true);
        Window? window = null;
        try
        {
            var complete = new LocalPackageRowViewModel(vm, new LocalPackageHit(999_901, "Complete", LocalPackageOrigin.LocalBackup, LuaOnly: false));
            var luaOnly = new LocalPackageRowViewModel(vm, new LocalPackageHit(999_902, "Lua only", LocalPackageOrigin.CustomSource, LuaOnly: true));
            var loose = new LocalPackageRowViewModel(vm,
                new LocalPackageHit(999_903, "Loose zip", LocalPackageOrigin.CustomSource, LuaOnly: false, KindKnown: false));

            complete.IsComplete.Should().BeTrue();
            complete.KindLabel.Should().Be(Resources.Strings.Add_Local_Kind_Complete);
            luaOnly.KindLabel.Should().Be(Resources.Strings.Add_Local_Kind_LuaOnly);
            loose.IsComplete.Should().BeFalse();
            loose.KindLabel.Should().BeNull("a loose zip carries no metadata");

            // The thumbnail only reads the local cover cache: no URL, so nothing is fetched.
            host.On(_ => vm.LocalResults.Add(complete));
            int before = env.Handler.CoverRequests;
            await vm.ResolveLocalCoverAsync(complete).WaitAsync(Timeout);
            env.Handler.CoverRequests.Should().Be(before);

            host.On(_ =>
            {
                vm.LocalResults.Add(luaOnly);
                vm.LocalResults.Add(loose);
                var section = CompiledBaml.LoadView("Views/AddLocalPackagesSection.xaml");
                section.DataContext = vm; // HasLocalResults is read as the binding attaches: the rows are already in
                window = MakeOffscreenWindow(section, width: 548, height: 600);
                window.Show();
                window.UpdateLayout();
                Flush();

                var kinds = AllDescendants<Border>(section).Where(b => b.Name == "KindBadge").ToList();
                kinds.Should().HaveCount(3);
                kinds.Count(b => b.IsVisible).Should().Be(2, "complete and lua-only say so; the loose zip says nothing");
                var texts = kinds.Where(b => b.IsVisible).SelectMany(AllDescendants<TextBlock>).Select(t => t.Text).ToList();
                texts.Should().BeEquivalentTo([Resources.Strings.Add_Local_Kind_Complete, Resources.Strings.Add_Local_Kind_LuaOnly]);

                var presenter = Descendant<ItemsPresenter>(section);
                presenter.Margin.Right.Should().Be(12, "Install keeps clear of the scrollbar");
                foreach (var install in AllDescendants<Wpf.Ui.Controls.Button>(section).Where(b => b.IsVisible))
                {
                    Rect r = install.TransformToAncestor(section).TransformBounds(new Rect(install.RenderSize));
                    r.Right.Should().BeLessThanOrEqualTo(section.ActualWidth - 12 + 0.5);
                }
            });
        }
        finally
        {
            host.On(_ => window?.Close());
            await env.Queue.StopAsync(CancellationToken.None);
        }
    }
}
