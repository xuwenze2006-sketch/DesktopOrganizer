namespace DesktopOrganizer;

public partial class MainWindow
{
    private sealed class DeferredIconMenu : ContextMenu { }

    private string? _lastIconMenuAnchor;

    private ContextMenu EnsureIconContextMenu(FrameworkElement icon)
    {
        if (icon.ContextMenu is { } existing && existing is not DeferredIconMenu) return existing;
        var tag = (IconTag)icon.Tag;
        var menu = CreateIconContextMenu(tag.FullPath, tag.DisplayName, tag.Group);
        TrackGroupContextMenu(menu);
        if (tag.Group is { } group)
        {
            menu.Opened += (_, _) => NotifyGroupPeekChildMenuOpened(group.Id);
            menu.Closed += (_, _) => NotifyGroupPeekChildMenuClosed(group.Id);
        }
        icon.ContextMenu = menu;
        return menu;
    }

    private FrameworkElement? GetKeyboardMenuAnchor()
    {
        if (_isClosing || _organizerPaused || _openGroupContextMenu is not null) return null;
        // An active window's focused controls own their context keys, including text editors.
        if (IsActive && Keyboard.FocusedElement is FrameworkElement focused)
            return focused is { Tag: IconTag, IsVisible: true, IsHitTestVisible: true } ? focused : null;

        // The desktop host does not activate on click. Keep the last clicked member of a multi-selection.
        if (_lastIconMenuAnchor is not null && _selectedItemNames.Contains(_lastIconMenuAnchor) &&
            FindVisibleIcon(_lastIconMenuAnchor) is { } last) return last;
        return _selectedItemNames.Select(FindVisibleIcon).FirstOrDefault(icon => icon is not null);

        FrameworkElement? FindVisibleIcon(string name) =>
            _allIconVisuals.TryGetValue(name, out var icon) && icon is { IsVisible: true, IsHitTestVisible: true }
                ? icon : null;
    }

    private bool OpenIconMenuFromKeyboard()
    {
        var icon = GetKeyboardMenuAnchor();
        if (icon is null) return false;
        var menu = EnsureIconContextMenu(icon);
        // Keep the logical return target even when the desktop deliberately does not take foreground focus.
        _lastIconMenuAnchor = ((IconTag)icon.Tag).DisplayName;
        icon.BringIntoView();
        if (IsActive) icon.Focus();
        menu.PlacementTarget = icon;
        menu.Placement = PlacementMode.Bottom;
        menu.Closed += RestoreMousePlacement;
        menu.IsOpen = true;
        menu.Items.OfType<MenuItem>().FirstOrDefault(i => i.IsEnabled && i.Visibility == Visibility.Visible)?.Focus();
        return true;

        void RestoreMousePlacement(object sender, RoutedEventArgs e)
        {
            menu.Closed -= RestoreMousePlacement;
            menu.ClearValue(ContextMenu.PlacementProperty);
            menu.ClearValue(ContextMenu.PlacementTargetProperty);
        }
    }
}
