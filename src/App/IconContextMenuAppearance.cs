using Microsoft.Win32;
using System.Windows.Automation.Peers;

namespace DesktopOrganizer;

internal static class IconContextMenuAppearance
{
    [ThreadStatic]
    private static Dictionary<string, ResourceDictionary>? _themes;

    private static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    internal static void Apply(ContextMenu menu)
    {
        UpdateTheme(menu);
        menu.SetResourceReference(FrameworkElement.StyleProperty, typeof(ContextMenu));
        menu.UseLayoutRounding = true;
        menu.SetResourceReference(Control.FontFamilyProperty, SystemFonts.MenuFontFamilyKey);
        TextOptions.SetTextFormattingMode(menu, TextFormattingMode.Display);
        menu.Opened += (_, _) => UpdateTheme(menu);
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

    private static void UpdateTheme(ContextMenu menu)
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
        var merged = menu.Resources.MergedDictionaries;
        if (!merged.Contains(theme))
        {
            foreach (var previous in _themes.Values) merged.Remove(previous);
            merged.Add(theme);
        }
        menu.FontSize = Math.Max(14, SystemFonts.MenuFontSize);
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
