namespace DesktopOrganizer
{
    internal static class ItemTagPolicy
    {
        private static readonly char[] EditorSeparators = [',', '，', ';', '；', '\t', '\r', '\n'];

        public static List<string> ParseEditorText(string? text)
        {
            if (TryParseEditorText(text, out List<string> tags, out string message))
            {
                return tags;
            }
            throw new FormatException(message);
        }

        public static bool TryParseEditorText(string? text, out List<string> tags, out string message)
        {
            text ??= string.Empty;
            tags = new List<string>();
            message = string.Empty;
            var parsed = new List<string>();
            int index = 0;
            while (index < text.Length)
            {
                while (index < text.Length &&
                       (IsEditorSeparator(text[index]) || char.IsWhiteSpace(text[index])))
                {
                    index++;
                }
                if (index == text.Length) break;

                int start = index;
                if (text[index] == '"')
                {
                    int cursor = index + 1;
                    var decoded = new System.Text.StringBuilder();
                    bool encoded = false;
                    bool closed = false;
                    while (cursor < text.Length)
                    {
                        char value = text[cursor++];
                        if (value == '"')
                        {
                            if (cursor < text.Length && text[cursor] == '"')
                            {
                                cursor++;
                                decoded.Append('"');
                                encoded = true;
                            }
                            else
                            {
                                closed = true;
                                break;
                            }
                        }
                        else
                        {
                            encoded |= IsEditorSeparator(value);
                            decoded.Append(value);
                        }
                    }

                    // Plain quotes were historically literal tag content. Recognize a
                    // quoted field only when it protects a separator or escapes a quote.
                    if (encoded)
                    {
                        if (!closed)
                        {
                            message = "标签的英文双引号未闭合；请补全后再保存。";
                            return false;
                        }
                        while (cursor < text.Length && char.IsWhiteSpace(text[cursor]) &&
                               !IsEditorSeparator(text[cursor]))
                        {
                            cursor++;
                        }
                        if (cursor < text.Length && !IsEditorSeparator(text[cursor]))
                        {
                            message = "标签的结束双引号后只能输入分隔符；标签内的双引号请写成两个。";
                            return false;
                        }
                        parsed.Add(decoded.ToString());
                        index = cursor;
                        continue;
                    }
                }

                while (index < text.Length && !IsEditorSeparator(text[index])) index++;
                parsed.Add(text[start..index]);
            }

            tags = Normalize(parsed);
            return true;
        }

        private static bool IsEditorSeparator(char value) => Array.IndexOf(EditorSeparators, value) >= 0;

        public static List<string> Normalize(IEnumerable<string>? tags) =>
            (tags ?? Array.Empty<string>())
                .Where(tag => !string.IsNullOrWhiteSpace(tag))
                .Select(tag => tag.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(tag => tag, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

        public static string FormatEditorText(IEnumerable<string>? tags) =>
            string.Join("，", Normalize(tags).Select(tag =>
                tag.IndexOfAny(EditorSeparators) >= 0 || tag.Contains('"')
                    ? "\"" + tag.Replace("\"", "\"\"") + "\""
                    : tag));

        public static Dictionary<string, List<string>> NormalizeDictionary(
            IEnumerable<KeyValuePair<string, List<string>>> source)
        {
            ArgumentNullException.ThrowIfNull(source);
            var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach ((string name, List<string>? tags) in source)
            {
                if (string.IsNullOrWhiteSpace(name) || tags == null)
                {
                    continue;
                }

                List<string> normalized = Normalize(tags);
                if (normalized.Count > 0)
                {
                    result[name] = normalized;
                }
            }
            return result;
        }

        public static bool SetTags(
            Dictionary<string, List<string>> itemTags,
            string displayName,
            IEnumerable<string>? tags)
        {
            ArgumentNullException.ThrowIfNull(itemTags);
            ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
            string? existingKey = FindKey(itemTags, displayName);
            List<string> normalized = Normalize(tags);
            if (normalized.Count == 0)
            {
                return existingKey != null && itemTags.Remove(existingKey);
            }

            if (existingKey != null &&
                itemTags[existingKey].SequenceEqual(normalized, StringComparer.OrdinalIgnoreCase))
            {
                return false;
            }

            itemTags[existingKey ?? displayName] = normalized;
            return true;
        }

        public static bool AddTag(
            Dictionary<string, List<string>> itemTags,
            string displayName,
            string tag) =>
            AddTags(itemTags, displayName, [tag]);

        public static bool AddTags(
            Dictionary<string, List<string>> itemTags,
            string displayName,
            IEnumerable<string>? tags)
        {
            ArgumentNullException.ThrowIfNull(itemTags);
            List<string> additions = Normalize(tags);
            if (additions.Count == 0)
            {
                return false;
            }

            string? existingKey = FindKey(itemTags, displayName);
            var combined = existingKey == null
                ? new List<string>()
                : itemTags[existingKey].ToList();
            combined.AddRange(additions);
            return SetTags(itemTags, displayName, combined);
        }

        public static bool RemoveTags(
            Dictionary<string, List<string>> itemTags,
            string displayName,
            IEnumerable<string>? tags)
        {
            ArgumentNullException.ThrowIfNull(itemTags);
            string? existingKey = FindKey(itemTags, displayName);
            List<string> removals = Normalize(tags);
            if (existingKey == null || removals.Count == 0)
            {
                return false;
            }

            var removalSet = new HashSet<string>(removals, StringComparer.OrdinalIgnoreCase);
            List<string> existing = itemTags[existingKey];
            List<string> remaining = existing
                .Where(tag => !removalSet.Contains(tag))
                .ToList();
            return remaining.Count != existing.Count &&
                   SetTags(itemTags, existingKey, remaining);
        }

        private static string? FindKey(
            IReadOnlyDictionary<string, List<string>> itemTags,
            string displayName)
        {
            if (displayName is not null &&
                itemTags is Dictionary<string, List<string>> dictionary &&
                ReferenceEquals(dictionary.Comparer, StringComparer.OrdinalIgnoreCase))
            {
                // Alias lookups retain the dictionary's original key spelling. Other
                // comparers still use the first ordinal-ignore-case match below.
                return dictionary.ContainsKey(displayName) ? displayName : null;
            }

            return itemTags.Keys.FirstOrDefault(key =>
                key.Equals(displayName, StringComparison.OrdinalIgnoreCase));
        }
    }
}
