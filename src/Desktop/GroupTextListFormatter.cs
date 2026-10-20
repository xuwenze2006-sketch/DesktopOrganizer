using System.Text;

namespace DesktopOrganizer;

internal enum GroupTextListFormat
{
    Checklist,
    Names,
    Paths
}

internal sealed record GroupTextList(string Text, int ItemCount, int SkippedCount);

internal static class GroupTextListFormatter
{
    internal static GroupTextList Create(string groupName, IReadOnlyList<GroupVirtualItem> items,
        GroupTextListFormat format)
    {
        var lines = new List<string>(items.Count);
        foreach (GroupVirtualItem item in items)
        {
            if (format == GroupTextListFormat.Paths)
            {
                if (IsCopyablePath(item.FullPath))
                {
                    lines.Add(item.FullPath);
                }
            }
            else
            {
                string name = SingleLine(item.DisplayName);
                lines.Add(format == GroupTextListFormat.Checklist ? $"- [ ] {EscapeMarkdown(name)}" : name);
            }
        }

        string text = string.Join("\r\n", lines);
        if (lines.Count > 0 && format == GroupTextListFormat.Checklist)
        {
            text = $"## {EscapeMarkdown(SingleLine(groupName))}（{lines.Count} 项）\r\n\r\n{text}";
        }
        return new GroupTextList(text, lines.Count, items.Count - lines.Count);
    }

    internal static bool IsCopyablePath(string path) =>
        !string.IsNullOrWhiteSpace(path) &&
        !path.Any(IsLineOrControlCharacter) &&
        !ShellItemLocation.TryDecode(path, out _, out _) &&
        Path.IsPathFullyQualified(path);

    private static bool IsLineOrControlCharacter(char character) =>
        char.IsControl(character) || character is '\u2028' or '\u2029';

    private static string SingleLine(string text) =>
        string.Concat(text.Select(character => IsLineOrControlCharacter(character) ? ' ' : character));

    private static string EscapeMarkdown(string text)
    {
        var escaped = new StringBuilder(text.Length);
        foreach (char character in text)
        {
            if ("\\`*_{}[]<>#|~&".Contains(character))
            {
                escaped.Append('\\');
            }
            escaped.Append(character);
        }
        return escaped.ToString();
    }
}
