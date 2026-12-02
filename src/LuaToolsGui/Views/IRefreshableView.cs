using System.Windows.Input;

namespace LuaToolsGui.Views;

/// <summary>
/// A page that supports refreshing its content from the shell via F5 / Ctrl+R.
/// Only runs when the page's refresh command reports <see cref="ICommand.CanExecute"/> is true.
/// </summary>
public interface IRefreshableView
{
    /// <summary>Execute the page's refresh command when <see cref="ICommand.CanExecute"/> allows it.</summary>
    bool TryRefresh();

    /// <summary>Shared guard for all refreshable views: run <paramref name="command"/> only when CanExecute is true.</summary>
    static bool TryExecute(ICommand? command)
    {
        if (command is null || !command.CanExecute(null))
            return false;

        command.Execute(null);
        return true;
    }
}
