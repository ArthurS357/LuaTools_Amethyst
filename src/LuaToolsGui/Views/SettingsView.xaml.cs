using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using LuaToolsGui.Themes;
using LuaToolsGui.ViewModels;

namespace LuaToolsGui.Views;

public partial class SettingsView : UserControl
{
    private readonly SettingsViewModel _vm;
    private readonly BackupCleanupViewModel _backups;

    /// <summary><paramref name="backupTools"/> is optional so isolated settings tests need not build it; without
    /// one the saves and activity card is hidden.</summary>
    public SettingsView(SettingsViewModel viewModel, BackupCleanupViewModel backups, ManifestBackupViewModel manifestBackup,
        HealthScanViewModel healthScan, BackupToolsViewModel? backupTools = null)
    {
        InitializeComponent();
        DataContext = viewModel;
        HealthScanSection.DataContext = healthScan;
        BackupsSection.DataContext = backups;
        SafetySection.DataContext = backupTools;
        if (backupTools is null) SafetySection.Visibility = Visibility.Collapsed;
        ManifestBackupSection.DataContext = manifestBackup;
        _vm = viewModel;
        _backups = backups;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        _vm.FocusCodeRequested += () => Dispatcher.BeginInvoke(FocusCodeBoxIfAsked, DispatcherPriority.ContextIdle);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _vm.PropertyChanged -= OnViewModelPropertyChanged;
        _vm.PropertyChanged += OnViewModelPropertyChanged;
        Motion.AnimateEntrance(ContentHost, fromY: 8, duration: Motion.ViewTransitionDuration);
        _vm.OnViewLoaded();
        _backups.RefreshCommand.Execute(null); // rescan on every visit: the Steam folder may have changed
        FocusCodeBoxIfAsked();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) =>
        _vm.PropertyChanged -= OnViewModelPropertyChanged;

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!IsLoaded || e.PropertyName != nameof(SettingsViewModel.SelectedCategory))
            return;

        FrameworkElement? active = _vm.SelectedCategory switch
        {
            SettingsCategory.General => GeneralPanel,
            SettingsCategory.InstallNetwork => InstallNetworkPanel,
            SettingsCategory.BackupMaintenance => BackupMaintenancePanel,
            SettingsCategory.Appearance => AppearancePanel,
            _ => null,
        };
        Motion.AnimateEntrance(active, fromY: 6, duration: Motion.ModeSwitchDuration);
    }

    /// <summary>Moves focus to the Discord code box when a cancelled sign-in sent the user here. After
    /// navigation the view may still be loading, so this runs from both Loaded and the request event.</summary>
    private void FocusCodeBoxIfAsked()
    {
        if (!IsLoaded || !_vm.TakeCodeFocusRequest()) return;
        if (_vm.SelectedCategory != SettingsCategory.General)
        {
            _vm.SelectedCategory = SettingsCategory.General;
            UpdateLayout(); // the panel was collapsed: measure it first, or BringIntoView has nothing to scroll to
        }
        AccountSection.CodeBox.BringIntoView();
        AccountSection.CodeBox.Focus();
    }
}
