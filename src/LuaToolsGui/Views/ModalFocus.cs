using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace LuaToolsGui.Views;

/// <summary>
/// In-window modal focus contract (the HealthScanOverlay pattern, reusable): <c>views:ModalFocus.IsModal="True"</c>
/// on a dialog/flyout card makes Tab, arrows and Ctrl+Tab cycle inside it, moves focus to its first tab stop when
/// it becomes visible and gives focus back to what had it before once it hides again.
/// </summary>
public static class ModalFocus
{
    public static readonly DependencyProperty IsModalProperty = DependencyProperty.RegisterAttached(
        "IsModal", typeof(bool), typeof(ModalFocus), new PropertyMetadata(false, OnIsModalChanged));

    private static readonly DependencyProperty ReturnFocusProperty = DependencyProperty.RegisterAttached(
        "ReturnFocus", typeof(IInputElement), typeof(ModalFocus), new PropertyMetadata(null));

    public static bool GetIsModal(DependencyObject element) => (bool)element.GetValue(IsModalProperty);
    public static void SetIsModal(DependencyObject element, bool value) => element.SetValue(IsModalProperty, value);

    private static void OnIsModalChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement element) return;
        element.IsVisibleChanged -= OnIsVisibleChanged;
        if (e.NewValue is not true) return;

        KeyboardNavigation.SetTabNavigation(element, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetDirectionalNavigation(element, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetControlTabNavigation(element, KeyboardNavigationMode.Cycle);
        element.IsVisibleChanged += OnIsVisibleChanged;
    }

    private static void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        var element = (UIElement)sender;
        if (e.NewValue is true)
        {
            if (Keyboard.FocusedElement is { } before && !Contains(element, before))
                element.SetValue(ReturnFocusProperty, before);
            // After layout, so the template parts and bound buttons are realized and focusable.
            element.Dispatcher.BeginInvoke(() => EnterFocus(element), DispatcherPriority.Input);
            return;
        }

        var target = element.GetValue(ReturnFocusProperty) as UIElement;
        element.ClearValue(ReturnFocusProperty);
        if (target is { IsVisible: true, IsEnabled: true }
            && (Keyboard.FocusedElement is null || Contains(element, Keyboard.FocusedElement)
                || Keyboard.FocusedElement is UIElement { IsVisible: false }))
        {
            target.Focus();
        }
    }

    internal static void EnterFocus(UIElement element)
    {
        if (!element.IsVisible || (Keyboard.FocusedElement is { } focused && Contains(element, focused))) return;
        element.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }

    // Climbs visual + logical parents, so a focused Hyperlink (a ContentElement) never throws like IsAncestorOf would.
    private static bool Contains(UIElement element, IInputElement candidate)
    {
        for (var node = candidate as DependencyObject; node is not null;
             node = node is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
        {
            if (ReferenceEquals(node, element)) return true;
        }
        return false;
    }
}
