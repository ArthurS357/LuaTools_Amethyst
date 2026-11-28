using System.Windows;
using System.Windows.Controls;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace LuaToolsGui.Services;

/// <summary>
/// App-wide bottom-right toast feedback. Thin wrapper over Wpf.Ui's SnackbarService — the presenter
/// is attached once from MainWindow (see App.OnStartup). Safe to call from any thread.
/// </summary>
public class ToastService
{
    private readonly SnackbarService _snackbar = new();
    private SnackbarPresenter? _presenter;

    /// <summary>Wire the presenter that hosts the toasts (called once after the window is built).</summary>
    public void Attach(SnackbarPresenter presenter)
    {
        _presenter = presenter;
        _snackbar.SetSnackbarPresenter(presenter);
    }

    /// <summary>Show a transient toast (auto-dismiss). Marshals to the UI thread; no-ops if unattached.
    /// Virtual so tests can observe what a view model reported.</summary>
    public virtual void Show(string title, string message, bool error = false, TimeSpan? duration = null)
    {
        // Same guard as ShowAction: SnackbarService throws "presenter was never set" otherwise, which a live
        // Application without the main window (startup, or the test suite's theme host) used to surface.
        if (_presenter is null) return;
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null) return;

        // Toast text is on screen and ends up in screenshots and bug reports; error messages from any service
        // can carry a path under the user's profile, so the profile folder is masked here, once, for all.
        message = LogSanitizer.SanitizePath(message);

        void Post() => _snackbar.Show(
            title, message,
            error ? ControlAppearance.Caution : ControlAppearance.Secondary,
            null,
            duration ?? TimeSpan.FromSeconds(3));

        if (dispatcher.CheckAccess()) Post();
        else dispatcher.Invoke(Post);
    }

    /// <summary>
    /// Show a PERSISTENT toast with an action button (no auto-dismiss; user-closable). Used for the
    /// "update ready" prompt — the action runs <paramref name="onAction"/> (e.g. restart).
    /// </summary>
    public void ShowAction(string title, string message, string actionLabel, Action onAction, bool error = false)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null) return;

        message = LogSanitizer.SanitizePath(message); // see Show

        void Post()
        {
            if (_presenter is null) return;
            var bar = new Snackbar(_presenter)
            {
                Title = title,
                Appearance = error ? ControlAppearance.Caution : ControlAppearance.Secondary,
                Icon = new SymbolIcon(SymbolRegular.ArrowSync24),
                // No "infinite" sentinel exists — Timeout is how long it's VISIBLE (Zero = dismiss
                // instantly), so use a very large value to effectively persist until acted on / closed.
                Timeout = TimeSpan.FromDays(1),
                IsCloseButtonEnabled = true,
            };

            // Build the body: message + a real action button we fully control (TemplateButtonCommand
            // is read-only in this Wpf.Ui version, and its label isn't settable, so use our own button).
            var actionBtn = new Wpf.Ui.Controls.Button
            {
                Content = actionLabel,
                Appearance = ControlAppearance.Primary,
                Margin = new Thickness(0, 8, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            // The action (restart) tears down the app anyway; the close button handles manual dismiss.
            actionBtn.Click += (_, _) => onAction();

            bar.Content = new StackPanel
            {
                Children =
                {
                    new System.Windows.Controls.TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                    actionBtn,
                },
            };
            bar.Show();
        }

        if (dispatcher.CheckAccess()) Post();
        else dispatcher.Invoke(Post);
    }
}
