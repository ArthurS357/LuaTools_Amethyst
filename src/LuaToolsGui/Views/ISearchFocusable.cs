using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace LuaToolsGui.Views;

/// <summary>
/// A page with a search box Ctrl+K can jump to (Add, Manage, Depots, Fixes). The shell only knows this, never
/// the page's controls.
/// </summary>
public interface ISearchFocusable
{
    /// <summary>Focus the page's search box and select its text, so typing replaces the last query.</summary>
    void FocusSearch();

    /// <summary>
    /// The shared body of <see cref="FocusSearch"/>. A page Ctrl+K has just navigated to is not loaded yet, and
    /// a box that is not loaded cannot take focus: wait for its Loaded, then one input pass for the transition.
    /// </summary>
    static void Focus(TextBox box)
    {
        if (box.IsLoaded)
        {
            Apply(box);
            return;
        }

        void OnLoaded(object sender, RoutedEventArgs e)
        {
            box.Loaded -= OnLoaded;
            box.Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Apply(box));
        }
        box.Loaded += OnLoaded;
    }

    private static void Apply(TextBox box)
    {
        box.Focus();
        box.SelectAll();
    }
}
