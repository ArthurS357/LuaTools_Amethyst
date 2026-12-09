using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using AwesomeAssertions;
using LuaToolsGui.Services;
using LuaToolsGui.Themes;
using LuaToolsGui.ViewModels;
using LuaToolsGui.Views;
using Xunit;

namespace LuaToolsGui.Tests;

[Collection(ThemeHostCollection.Name)]
public sealed class SidebarCollapseTests(ThemeHost host) : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "luatools-sidebar-collapse-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private sealed class NotFoundHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private sealed class StubServices : IServiceProvider
    {
        public object? GetService(Type serviceType) =>
            serviceType == typeof(HomeView) ? new UserControl() : null;
    }

    [Fact]
    public void SidebarCollapsed_DefaultsFalse_RoundTripsTrueAndOmitsFalseInSaveCore()
    {
        string settingsDir = Path.Combine(_root, "settings");
        string settingsFile = Path.Combine(settingsDir, "settings.json");

        var initial = new SettingsService(settingsDir);
        initial.SidebarCollapsed.Should().BeFalse("sidebar starts expanded by default");
        File.Exists(settingsFile).Should().BeFalse("reading default must not write settings.json");

        initial.SidebarCollapsed = true;
        File.Exists(settingsFile).Should().BeTrue("SaveCore must keep settings.json when only SidebarCollapsed is true");
        File.ReadAllText(settingsFile).Should().Contain("\"SidebarCollapsed\": true");

        var reloaded = new SettingsService(settingsDir);
        reloaded.SidebarCollapsed.Should().BeTrue();

        reloaded.SidebarCollapsed = false;
        File.Exists(settingsFile).Should().BeFalse("setting back to false omits SidebarCollapsed and cleans empty settings.json");
        new SettingsService(settingsDir).SidebarCollapsed.Should().BeFalse();
    }

    [Fact]
    public void MainWindow_PaneHeader_HasNoDuplicateBranding_AndNoCollapsedDotMarkup()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LuaToolsGui.sln")))
            dir = dir.Parent;
        string xaml = File.ReadAllText(Path.Combine(dir!.FullName, "src", "LuaToolsGui", "MainWindow.xaml"));

        int headerStart = xaml.IndexOf("<ui:NavigationView.PaneHeader>", StringComparison.Ordinal);
        int headerEnd = xaml.IndexOf("</ui:NavigationView.PaneHeader>", StringComparison.Ordinal);
        headerStart.Should().BePositive();
        headerEnd.Should().BeGreaterThan(headerStart);
        string paneHeader = xaml[headerStart..headerEnd];

        paneHeader.Should().NotContain("icon.ico", "title bar already displays the app icon");
        paneHeader.Should().NotContain("App_DisplayName", "title bar already displays the app name");
        paneHeader.Should().Contain("SidebarToggleButtonStyle");
        paneHeader.Should().Contain("PanelLeftContract24");
        paneHeader.Should().Contain("PanelLeftExpand24");
        paneHeader.Should().NotContain("Navigation24");

        int footerStart = xaml.IndexOf("<ui:NavigationView.PaneFooter>", StringComparison.Ordinal);
        int footerEnd = xaml.IndexOf("</ui:NavigationView.PaneFooter>", StringComparison.Ordinal);
        footerStart.Should().BePositive();
        footerEnd.Should().BeGreaterThan(footerStart);
        xaml[footerStart..footerEnd].Should().NotContain("<Ellipse");
    }

    [Theory]
    [InlineData(1080, 560)]
    [InlineData(760, 560)]
    public void CollapsedSidebar_AtMinimumHeight_KeepsRestartSteamAndSettingsVisibleAndClickable(int width, int height)
    {
        Directory.CreateDirectory(_root);
        MainWindow? mainWindow = null;
        var originalMotion = Motion.AnimationsEnabledProvider;
        try
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = static () => false;
                var settings = new SettingsService(Path.Combine(_root, "settings"))
                {
                    MinimizeToTray = true,
                    SidebarCollapsed = true,
                };
                var auth = new AuthService(new NotFoundHandler(), Path.Combine(_root, "auth.dat"));
                var steam = new SteamService(settings);
                var cache = new CacheService(Path.Combine(_root, "cache"));
                var onboarding = new OnboardingViewModel(auth, cache, settings, null!, steam, null!, new ToastService());
                var mainVm = new MainViewModel(auth, steam, onboarding, settings);
                // Both update dots on: they must sit beside the icons, never push them.
                mainVm.HasAppUpdate = true;
                mainVm.Extensions.HasModeUpdate = true;

                mainWindow = new MainWindow(mainVm, new StubServices(), settings, steam)
                {
                    Width = width,
                    Height = height,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -20000,
                    Top = -20000,
                    ShowActivated = false,
                    ShowInTaskbar = false,
                };
                mainWindow.Show();
                mainWindow.UpdateLayout();
                Flush();

                mainVm.IsSidebarCollapsed.Should().BeTrue();
                mainVm.IsSidebarExpanded.Should().BeFalse();
                mainWindow.RootNavigation.IsPaneOpen.Should().BeFalse();
                mainWindow.RootNavigation.CompactPaneLength.Should().Be(64);

                AssertFooterButtonVisible(mainWindow, mainWindow.RestartSteamNavItem);
                AssertFooterButtonVisible(mainWindow, mainWindow.SettingsNavItem);
                AssertToggleInsidePane(mainWindow, paneWidth: 64);
                mainWindow.SidebarToggleIcon.Symbol.Should().Be(Wpf.Ui.Controls.SymbolRegular.PanelLeftExpand24);

                var homeIcon = VisualTreeHelpers.FindDescendant<Wpf.Ui.Controls.SymbolIcon>(mainWindow.HomeNavItem);
                homeIcon.Should().NotBeNull();
                homeIcon!.ActualWidth.Should().BeGreaterThan(0);
                double collapsedToggleX = GetCenterXInNavigation(mainWindow, mainWindow.SidebarToggleIcon);
                double collapsedHomeX = GetCenterXInNavigation(mainWindow, homeIcon);
                Math.Abs(collapsedToggleX - collapsedHomeX).Should().BeLessThanOrEqualTo(
                    1.0,
                    $"collapsed toggle X ({collapsedToggleX:F2}) should align with Home icon X ({collapsedHomeX:F2})");
                // Collapsed expand button is exactly the old 40 x 36 icon box: no label, no shortcut hint.
                mainWindow.SidebarToggleButton.ActualWidth.Should().Be(40);
                mainWindow.SidebarToggleButton.ActualHeight.Should().Be(36);
                mainWindow.SidebarToggleText.IsVisible.Should().BeFalse();
                mainWindow.SidebarToggleShortcut.IsVisible.Should().BeFalse();
                AssertUpdateBadges(mainWindow, collapsedHomeX);

                // Toggle back to expanded via command and verify persistence.
                mainVm.ToggleSidebarCommand.Execute(null);
                mainWindow.UpdateLayout();
                Flush();

                mainVm.IsSidebarCollapsed.Should().BeFalse();
                mainWindow.RootNavigation.IsPaneOpen.Should().BeTrue();
                settings.SidebarCollapsed.Should().BeFalse();
                AssertToggleInsidePane(mainWindow, paneWidth: 212);
                mainWindow.SidebarToggleIcon.Symbol.Should().Be(Wpf.Ui.Controls.SymbolRegular.PanelLeftContract24);

                double expandedToggleX = GetCenterXInNavigation(mainWindow, mainWindow.SidebarToggleIcon);
                double expandedHomeX = GetCenterXInNavigation(mainWindow, homeIcon);
                Math.Abs(expandedToggleX - expandedHomeX).Should().BeLessThanOrEqualTo(
                    1.0,
                    $"expanded toggle X ({expandedToggleX:F2}) should align with Home icon X ({expandedHomeX:F2})");
                Math.Abs(expandedToggleX - collapsedToggleX).Should().BeLessThanOrEqualTo(
                    1.0,
                    $"toggle X should not jump between collapsed ({collapsedToggleX:F2}) and expanded ({expandedToggleX:F2})");

                // Expanded collapse button spans the row like a nav item: label in the nav text column, Ctrl+B hint
                // at the right, everything inside the pane.
                var toggle = mainWindow.SidebarToggleButton;
                PumpUntil(() => toggle.ActualWidth > 150, TimeSpan.FromSeconds(3)); // WPF-UI animates the pane open
                toggle.ActualWidth.Should().BeGreaterThan(150, "the expanded collapse button spans the row");
                mainWindow.SidebarToggleText.IsVisible.Should().BeTrue();
                mainWindow.SidebarToggleText.Text.Should().Be(LuaToolsGui.Resources.Strings.Nav_Sidebar_Collapse);
                mainWindow.SidebarToggleShortcut.IsVisible.Should().BeTrue();
                double labelX = mainWindow.SidebarToggleText.TranslatePoint(new Point(0, 0), mainWindow.RootNavigation).X;
                double homeLabelX = NavLabelX(mainWindow);
                Math.Abs(labelX - homeLabelX).Should().BeLessThanOrEqualTo(1.0,
                    $"toggle label X ({labelX:F2}) should share the nav items' text column ({homeLabelX:F2})");
                double hintRight = mainWindow.SidebarToggleShortcut
                    .TranslatePoint(new Point(mainWindow.SidebarToggleShortcut.ActualWidth, 0), mainWindow.RootNavigation).X;
                hintRight.Should().BeLessThanOrEqualTo(
                    toggle.TranslatePoint(new Point(toggle.ActualWidth, 0), mainWindow.RootNavigation).X);
                AssertUpdateBadges(mainWindow, expandedHomeX);

                // Collapse again and re-verify footer buttons remain visible inside viewport.
                mainVm.ToggleSidebarCommand.Execute(null);
                mainWindow.UpdateLayout();
                Flush();

                mainVm.IsSidebarCollapsed.Should().BeTrue();
                mainWindow.RootNavigation.IsPaneOpen.Should().BeFalse();
                settings.SidebarCollapsed.Should().BeTrue();
                AssertFooterButtonVisible(mainWindow, mainWindow.RestartSteamNavItem);
                AssertFooterButtonVisible(mainWindow, mainWindow.SettingsNavItem);

                // Collapsed sidebar hides PaneFooter cleanly (zero height, no green dot Ellipse) and keeps 6 items with unified Games and Extensions.
                var paneFooter = mainWindow.RootNavigation.PaneFooter as UIElement;
                paneFooter.Should().NotBeNull();
                paneFooter!.IsVisible.Should().BeFalse("collapsed rail must not show PaneFooter or a status dot");
                paneFooter.RenderSize.Height.Should().Be(0);
                VisualTreeHelpers.FindDescendant<System.Windows.Shapes.Ellipse>(paneFooter)
                    .Should().BeNull("green collapsed indicator dot must be removed");

                var navItems = mainWindow.RootNavigation.MenuItems
                    .OfType<Wpf.Ui.Controls.NavigationViewItem>()
                    .ToList();
                navItems.Should().HaveCount(6, "Add/Downloads/Manage are unified into Games and Mode/Plugin into Extensions");
                navItems.Should().Contain(i => i.TargetPageType == typeof(GamesHubView));
                navItems.Should().NotContain(i => i.TargetPageType == typeof(DownloadView));
                navItems.Should().NotContain(i => i.TargetPageType == typeof(DownloadsView));
                navItems.Should().NotContain(i => i.TargetPageType == typeof(ManageView));
                navItems.Should().Contain(i => i.TargetPageType == typeof(ExtensionsView));
                navItems.Should().NotContain(i => i.TargetPageType == typeof(ModeView));
                navItems.Should().NotContain(i => i.TargetPageType == typeof(PluginView));
            });
        }
        finally
        {
            host.On(_ =>
            {
                Motion.AnimationsEnabledProvider = originalMotion;
                if (mainWindow is null) return;

                // No assertions here: a throw in finally would hide the real failure of the test body.
                // The real close path ends in Application.Shutdown(), which would take ThemeHost down for
                // every later test: drop the tray icon, unhook the close-to-tray handler, then close for real.
                if (typeof(MainWindow).GetField("_tray", BindingFlags.NonPublic | BindingFlags.Instance)
                        ?.GetValue(mainWindow) is IDisposable tray)
                    tray.Dispose();
                if (Delegate.CreateDelegate(typeof(System.ComponentModel.CancelEventHandler), mainWindow,
                        "OnWindowClosing", ignoreCase: false, throwOnBindFailure: false)
                    is System.ComponentModel.CancelEventHandler closeToTray)
                    mainWindow.Closing -= closeToTray;
                mainWindow.Close(); // settings.MinimizeToTray = true: worst case it only hides, never Shutdown()
            });
        }
    }

    /// <summary>Left edge of the Home item's label (WPF-UI's ElementContentPresenter).</summary>
    private static double NavLabelX(MainWindow window)
    {
        var label = (FrameworkElement)window.HomeNavItem.Template.FindName("ElementContentPresenter", window.HomeNavItem);
        return label.TranslatePoint(new Point(0, 0), window.RootNavigation).X;
    }

    /// <summary>
    /// The About and Extensions dots: visible, in the accent colour, inside their item, and the item's icon still
    /// on the shared icon column (the dot must never push it).
    /// </summary>
    private static void AssertUpdateBadges(MainWindow window, double iconColumnX)
    {
        var accent = ((System.Windows.Media.SolidColorBrush)Application.Current.FindResource("AccentBrush")).Color;
        foreach (var (item, badge) in new[]
                 {
                     (window.AboutNavItem, window.AboutUpdateBadge),
                     (window.ExtensionsNavItem, window.ExtensionsUpdateBadge),
                 })
        {
            badge.IsVisible.Should().BeTrue();
            badge.ActualWidth.Should().BeInRange(4, 10);
            badge.ActualHeight.Should().BeInRange(4, 10, "a dot, not a bar");
            VisualTreeHelpers.FindDescendant<System.Windows.Shapes.Ellipse>(badge)!.Fill
                .Should().BeOfType<System.Windows.Media.SolidColorBrush>()
                .Which.Color.Should().Be(accent);

            var icon = VisualTreeHelpers.FindDescendant<Wpf.Ui.Controls.SymbolIcon>(item)!;
            Math.Abs(GetCenterXInNavigation(window, icon) - iconColumnX).Should().BeLessThanOrEqualTo(1.0,
                $"{item.Name} icon must stay on the icon column with its update dot shown");

            var badgeTopLeft = badge.TranslatePoint(new Point(0, 0), item);
            badgeTopLeft.X.Should().BeGreaterThanOrEqualTo(0);
            badgeTopLeft.Y.Should().BeGreaterThanOrEqualTo(0);
            (badgeTopLeft.X + badge.ActualWidth).Should().BeLessThanOrEqualTo(item.ActualWidth + 1);
            (badgeTopLeft.Y + badge.ActualHeight).Should().BeLessThanOrEqualTo(item.ActualHeight + 1);
            item.ToolTip.Should().Be(AutomationProperties.GetName(item));
            AutomationProperties.GetName(item).Should().EndWith(LuaToolsGui.Resources.Strings.Plugin_Badge_UpdateAvailable);
        }
    }

    private static double GetCenterXInNavigation(MainWindow window, FrameworkElement element) =>
        element.TranslatePoint(new Point(element.ActualWidth / 2.0, 0), window.RootNavigation).X;

    private static void AssertFooterButtonVisible(MainWindow window, UIElement item)
    {
        item.IsVisible.Should().BeTrue();
        item.RenderSize.Width.Should().BeGreaterThan(0);
        item.RenderSize.Height.Should().BeGreaterThan(0);
        var topLeft = item.TranslatePoint(new Point(0, 0), window);
        topLeft.Y.Should().BeGreaterThanOrEqualTo(0);
        (topLeft.Y + item.RenderSize.Height).Should().BeLessThanOrEqualTo(window.ActualHeight + 1);
    }

    private static void AssertToggleInsidePane(MainWindow window, double paneWidth)
    {
        var toggle = window.SidebarToggleButton;
        double Right() => toggle.TranslatePoint(new Point(toggle.ActualWidth, 0), window.RootNavigation).X;

        // WPF-UI animates the pane between its open and compact visual states: measure at rest, not mid-way.
        PumpUntil(() => toggle.ActualWidth > 0 && Right() <= paneWidth + 1, TimeSpan.FromSeconds(3));

        toggle.IsVisible.Should().BeTrue();
        toggle.IsEnabled.Should().BeTrue();
        toggle.ActualWidth.Should().BeGreaterThan(0);
        toggle.TranslatePoint(new Point(0, 0), window.RootNavigation).X.Should().BeGreaterThanOrEqualTo(0);
        Right().Should().BeLessThanOrEqualTo(paneWidth + 1, "the toggle stays clickable inside the pane");
    }

    private static void PumpUntil(Func<bool> done, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!done() && DateTime.UtcNow < deadline)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Background,
                (s, _) => { ((DispatcherTimer)s!).Stop(); frame.Continue = false; }, Dispatcher.CurrentDispatcher);
            timer.Start();
            Dispatcher.PushFrame(frame);
        }
    }

    private static void Flush() =>
        Dispatcher.CurrentDispatcher.Invoke(static () => { }, DispatcherPriority.Background);
}
