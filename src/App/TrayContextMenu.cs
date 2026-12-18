namespace DesktopOrganizer;

internal sealed class TrayContextMenu(
    Action toggleControlPanel, Action togglePause, Action refresh, Action toggleAutoStart,
    Action exit, Action? restoreTrayFocus = null) : IDisposable
{
    // A notification popup may have logical menu focus while Win32 keyboard input stays on its anchor.
    // Use MenuItem's own highlight and activation path in that case, including checkable items.
    private sealed class TrayMenuItem : MenuItem
    {
        internal void Highlight(bool value) => IsHighlighted = value;
        internal void InvokeSelection() => OnClick();
    }

    private HwndSource? _host;
    private bool _disposed;

    internal ContextMenu? Menu { get; private set; }

    internal ContextMenu CreateMenu(bool controlPanelVisible, bool organizerPaused, bool autoStartEnabled)
    {
        var menu = DesktopContextMenuAppearance.CreateMenu();
        var panel = AddCommand(controlPanelVisible ? "隐藏控制栏" : "显示控制栏", "\uE90E", toggleControlPanel);
        AddCommand(organizerPaused ? "继续整理" : "暂停整理", organizerPaused ? "\uE768" : "\uE769", togglePause);
        AddCommand("刷新桌面", "\uE72C", refresh);
        menu.Items.Add(new Separator());
        var startup = AddCommand("开机自动启动", null, toggleAutoStart);
        startup.IsCheckable = true;
        startup.IsChecked = autoStartEnabled;
        menu.Items.Add(new Separator());
        AddCommand("退出 DesktopOrganizer", "\uE7E8", exit);

        menu.Opened += (_, _) =>
        {
            if (!panel.Focus()) panel.Highlight(true);
        };
        menu.Closed += (_, _) =>
        {
            if (ReferenceEquals(Menu, menu)) ReleaseHost(menu);
        };
        menu.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || !ReferenceEquals(Menu, menu)) return;
            e.Handled = true;
            Close();
            restoreTrayFocus?.Invoke();
        };
        return menu;

        TrayMenuItem AddCommand(string text, string? glyph, Action execute)
        {
            var item = new TrayMenuItem { Header = text };
            // The shared Fluent dictionary is keyed by MenuItem, not its subclasses.
            item.SetResourceReference(FrameworkElement.StyleProperty, typeof(MenuItem));
            if (glyph != null) DesktopContextMenuAppearance.SetIcon(item, glyph);
            item.Click += (_, _) =>
            {
                // WPF can raise Click after Closed. A newer menu or an explicit cancellation invalidates this one.
                if (!ReferenceEquals(Menu, menu)) return;
                Close();
                execute();
            };
            menu.Items.Add(item);
            return item;
        }
    }

    internal void Show(Int32Rect anchorPixels, PlacementMode side,
        bool controlPanelVisible, bool organizerPaused, bool autoStartEnabled)
    {
        if (_disposed || Menu?.IsOpen == true) return;
        Close();
        var menu = CreateMenu(controlPanelVisible, organizerPaused, autoStartEnabled);
        Menu = menu;
        try
        {
            // A dedicated foreground HWND gives the menu keyboard input without raising the full-screen desktop layer.
            _host = new HwndSource(new HwndSourceParameters("DesktopOrganizer.TrayMenu", 1, 1)
            {
                PositionX = anchorPixels.X,
                PositionY = anchorPixels.Y,
                WindowStyle = unchecked((int)0x80000000), // WS_POPUP
                ExtendedWindowStyle = 0x80,               // WS_EX_TOOLWINDOW
                UsesPerPixelOpacity = true
            });
            var anchor = new Border { Focusable = true };
            anchor.PreviewKeyDown += AnchorKeyDown;
            _host.SizeToContent = SizeToContent.Manual;
            _host.RootVisual = anchor;
            _host.AddHook(HostWindowProc);
            NativeMethods.ActivateTrayMenuHost(_host.Handle);
            anchor.Focus();

            var dpi = VisualTreeHelper.GetDpi(anchor);
            menu.PlacementTarget = anchor;
            menu.PlacementRectangle = new Rect(0, 0, anchorPixels.Width / dpi.DpiScaleX, anchorPixels.Height / dpi.DpiScaleY);
            menu.Placement = side;
            menu.StaysOpen = false;
            menu.IsOpen = true;
        }
        catch
        {
            Close();
            throw;
        }
    }

    private void AnchorKeyDown(object sender, KeyEventArgs e)
    {
        if (Menu is not { IsOpen: true } menu || Keyboard.Modifiers is not (ModifierKeys.None or ModifierKeys.Shift)) return;
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
            restoreTrayFocus?.Invoke();
            return;
        }

        var items = menu.Items.OfType<TrayMenuItem>().Where(i => i.IsEnabled && i.IsVisible).ToArray();
        if (items.Length == 0) return;
        var current = Array.FindIndex(items, i => i.IsHighlighted);
        if (current < 0) current = 0;
        if (e.Key is Key.Enter or Key.Space)
        {
            e.Handled = true;
            if (!e.IsRepeat) items[current].InvokeSelection();
            return;
        }
        int next;
        switch (e.Key)
        {
            case Key.Home: next = 0; break;
            case Key.End: next = items.Length - 1; break;
            case Key.Up:
            case Key.Tab when Keyboard.Modifiers == ModifierKeys.Shift:
                next = (current + items.Length - 1) % items.Length; break;
            case Key.Down:
            case Key.Tab:
                next = (current + 1) % items.Length; break;
            default: return;
        }
        e.Handled = true;
        foreach (var item in items) item.Highlight(item == items[next]);
        FocusManager.SetFocusedElement(menu, items[next]);
    }

    private IntPtr HostWindowProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // WM_ACTIVATE / WA_INACTIVE also catches Alt+Tab. Let a click finish before destroying its HWND.
        if (message == 0x0006 && (wParam.ToInt64() & 0xffff) == 0 && Menu is { IsOpen: true } menu &&
            (PresentationSource.FromVisual(menu) as HwndSource)?.Handle != lParam)
        {
            _ = menu.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                if (ReferenceEquals(Menu, menu) && menu.IsOpen) Close();
            }));
        }
        return IntPtr.Zero;
    }

    internal void Close()
    {
        if (Menu is not { } menu) return;
        Menu = null;
        menu.IsOpen = false;
        ReleaseHost(menu);
    }

    private void ReleaseHost(ContextMenu menu)
    {
        menu.ClearValue(ContextMenu.PlacementTargetProperty);
        var host = _host;
        _host = null;
        if (host == null) return;
        host.RemoveHook(HostWindowProc);
        host.Dispose();
    }

    public void Dispose()
    {
        _disposed = true;
        Close();
    }
}
