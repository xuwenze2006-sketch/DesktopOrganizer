using Microsoft.Win32;
using System.Windows.Automation.Peers;

namespace DesktopOrganizer;

internal static class DesktopContextMenuAppearance
{
    [ThreadStatic]
    private static Dictionary<string, ResourceDictionary>? _themes;

    private static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    internal static ContextMenu CreateMenu()
    {
        var menu = new ContextMenu();
        Apply(menu);
        return menu;
    }

    internal static void Apply(ContextMenu menu)
    {
        ApplyPopupStyle(menu, typeof(ContextMenu), SystemFonts.MenuFontFamilyKey);
        menu.Opened += (_, _) => UpdateTheme(menu);
    }

    internal static ToolTip CreateToolTip(object content)
    {
        var tip = new ToolTip
        {
            Content = content, Placement = PlacementMode.Bottom, VerticalOffset = 4,
            MaxWidth = 320, Padding = new Thickness(12, 8, 12, 8)
        };
        ApplyPopupStyle(tip, typeof(ToolTip), SystemFonts.MessageFontFamilyKey);
        tip.Opened += (_, _) => UpdateTheme(tip);
        return tip;
    }

    internal static ToolTip CreateDetailToolTip(string title, string? description, string help)
    {
        var content = new StackPanel();
        content.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        if (!string.IsNullOrWhiteSpace(description))
        {
            var detail = new TextBlock { Text = description, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
            detail.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            content.Children.Add(detail);
        }
        content.Children.Add(new TextBlock { Text = help, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
        return CreateToolTip(content);
    }

    private static void ApplyPopupStyle(Control popup, Type styleKey, ResourceKey font)
    {
        UpdateTheme(popup);
        popup.SetResourceReference(FrameworkElement.StyleProperty, styleKey);
        popup.SetResourceReference(Control.FontFamilyProperty, font);
        popup.UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(popup, TextFormattingMode.Display);
    }

    internal static MenuItem CreateItem(string header, string glyph)
    {
        var item = new MenuItem { Header = header };
        SetIcon(item, glyph);
        return item;
    }

    // The same menu can next be opened by a right click on a different part of the desktop.
    internal static void OpenBelow(ContextMenu menu, FrameworkElement target)
    {
        if (menu.IsOpen) return;
        menu.PlacementTarget = target;
        menu.Placement = PlacementMode.Bottom;
        menu.Closed += RestoreMousePlacement;
        menu.IsOpen = true;

        void RestoreMousePlacement(object sender, RoutedEventArgs e)
        {
            menu.Closed -= RestoreMousePlacement;
            menu.ClearValue(ContextMenu.PlacementProperty);
            menu.ClearValue(ContextMenu.PlacementTargetProperty);
        }
    }

    internal static void SetIcon(MenuItem item, string glyph)
    {
        item.Icon = new DecorativeGlyph
        {
            Text = glyph,
            FontFamily = IconFont,
            FontSize = 16,
            Width = 20,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Focusable = false
        };
    }

    private sealed class DecorativeGlyph : TextBlock
    {
        protected override AutomationPeer? OnCreateAutomationPeer() => null;
    }

    private static void UpdateTheme(Control popup)
    {
        string name = SystemParameters.HighContrast ? "HC" : UsesDarkApps() ? "Dark" : "Light";
        _themes ??= new();
        if (!_themes.TryGetValue(name, out var theme))
        {
            theme = new ResourceDictionary
            {
                Source = new Uri($"/PresentationFramework.Fluent;component/Themes/Fluent.{name}.xaml", UriKind.Relative)
            };
            _themes.Add(name, theme);
        }
        var merged = popup.Resources.MergedDictionaries;
        if (!merged.Contains(theme))
        {
            foreach (var previous in _themes.Values) merged.Remove(previous);
            merged.Add(theme);
        }
        popup.FontSize = popup is ToolTip ? Math.Max(13, SystemFonts.MessageFontSize) : Math.Max(14, SystemFonts.MenuFontSize);
    }

    private static bool UsesDarkApps()
    {
        try
        {
            return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", null) is 0;
        }
        catch (System.Security.SecurityException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        catch (IOException) { return false; }
    }
}
