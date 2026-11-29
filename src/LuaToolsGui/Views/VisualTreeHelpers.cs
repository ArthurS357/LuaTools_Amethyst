using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace LuaToolsGui.Views;

/// <summary>Tree walks shared by the views' code-behind (they replaced 7 private FindDescendant and 4 FindAncestor copies).</summary>
internal static class VisualTreeHelpers
{
    /// <summary>First visual descendant of type <typeparamref name="T"/>, depth-first; never <paramref name="root"/>
    /// itself. Templates are only searched once applied, so call it after layout.</summary>
    public static T? FindDescendant<T>(DependencyObject? root) where T : DependencyObject
    {
        if (root is null) return null;
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) return match;
            if (FindDescendant<T>(child) is { } found) return found;
        }
        return null;
    }

    /// <summary><paramref name="start"/> or its nearest ancestor of type <typeparamref name="T"/>. Climbs the visual
    /// tree, and the logical tree from a ContentElement (a Run inside a TextBlock), where
    /// <see cref="VisualTreeHelper.GetParent"/> would throw.</summary>
    public static T? FindAncestor<T>(DependencyObject? start) where T : DependencyObject
    {
        for (var current = start; current is not null;
             current = current is Visual or Visual3D ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current))
        {
            if (current is T match) return match;
        }
        return null;
    }
}
