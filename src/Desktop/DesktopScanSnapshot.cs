namespace DesktopOrganizer;

/// <summary>在后台构建，交给界面线程核验位置和完整性后再接纳。读取本身不改动布局。</summary>
internal sealed record DesktopScanSnapshot(
    Dictionary<string, string> Items,
    Dictionary<string, DesktopCategoryDefinition> Categories,
    HashSet<string> ReliableCategoryNames,
    Dictionary<string, DesktopItemIdentityInfo> Identities,
    bool PhysicalScanComplete,
    bool ShellScanComplete,
    DesktopPathSnapshot Paths,
    Dictionary<string, bool> KnownFileSystemTypes)
{
    internal static DesktopScanSnapshot Read(DesktopPathResolver resolver, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        DesktopPathSnapshot paths = resolver.Refresh();
        var (items, physicalScanComplete) = DesktopDirectoryScanner.Scan(paths, cancellationToken);
        var categories = new Dictionary<string, DesktopCategoryDefinition>(items.Count, StringComparer.OrdinalIgnoreCase);
        var reliableCategoryNames = new HashSet<string>(items.Count, StringComparer.OrdinalIgnoreCase);
        var identities = new Dictionary<string, DesktopItemIdentityInfo>(items.Count, StringComparer.OrdinalIgnoreCase);
        var knownFileSystemTypes = new Dictionary<string, bool>(items.Count, StringComparer.OrdinalIgnoreCase);

        foreach ((string name, string fullPath) in items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (ShellItemLocation.TryDecode(fullPath, out string parsingName, out bool isFolder))
            {
                categories[name] = DesktopCategoryClassifier.ClassifyShellNamespace();
                reliableCategoryNames.Add(name);
                identities[name] = DesktopItemIdentityReader.FromShell(fullPath, parsingName, isFolder);
            }
            else
            {
                var identity = DesktopItemIdentityReader.ReadFile(fullPath, out FileAttributes? attributes);
                identities[name] = identity;
                if (attributes.HasValue)
                {
                    knownFileSystemTypes[fullPath] = identity.IsDirectory;
                }
                DesktopCategoryClassification classification = DesktopCategoryClassifier.ClassifyWithReliability(
                    fullPath, identity.FileId != null ? attributes : null);
                categories[name] = classification.Category;
                if (classification.IsReliable)
                {
                    reliableCategoryNames.Add(name);
                }
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new DesktopScanSnapshot(
            items,
            categories,
            reliableCategoryNames,
            identities,
            physicalScanComplete,
            ShellScanComplete: true,
            paths,
            knownFileSystemTypes);
    }

    // 位置版本和完整性由接纳方核对。普通刷新与分类确认共用相同的内容判断。
    internal bool MatchesContent(
        IReadOnlyDictionary<string, string> currentItems,
        IReadOnlyDictionary<string, DesktopCategoryDefinition> currentCategories,
        IReadOnlySet<string> currentReliableCategoryNames,
        IReadOnlyDictionary<string, DesktopItemIdentityInfo> currentIdentities)
    {
        if (currentItems.Count != Items.Count ||
            currentCategories.Count != Categories.Count ||
            currentReliableCategoryNames.Count != ReliableCategoryNames.Count ||
            currentIdentities.Count != Identities.Count)
        {
            return false;
        }

        var currentByName = GetSnapshotNameLookup(currentItems);
        foreach ((string name, string path) in Items)
        {
            if (!currentByName.TryGetValue(name, out string? currentActualName, out string? currentPath) ||
                !string.Equals(currentActualName, name, StringComparison.Ordinal) ||
                !ShellItemLocation.AreEquivalent(currentPath, path))
            {
                return false;
            }

            if (!Categories.TryGetValue(name, out DesktopCategoryDefinition? nextCategory) ||
                !currentCategories.TryGetValue(name, out DesktopCategoryDefinition? currentCategory) ||
                !string.Equals(currentCategory.Key, nextCategory.Key, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (currentReliableCategoryNames.Contains(name) !=
                ReliableCategoryNames.Contains(name))
            {
                return false;
            }
        }

        return IdentityMapsEqual(currentIdentities, Identities);
    }

    internal static bool IdentityMapsEqual(
        IReadOnlyDictionary<string, DesktopItemIdentityInfo> current,
        IReadOnlyDictionary<string, DesktopItemIdentityInfo> next)
    {
        if (current.Count != next.Count)
        {
            return false;
        }

        var currentByName = GetSnapshotNameLookup(current);
        foreach ((string name, DesktopItemIdentityInfo nextIdentity) in next)
        {
            if (!currentByName.TryGetValue(name, out string? originalName, out var currentIdentity) ||
                !string.Equals(originalName, name, StringComparison.Ordinal) ||
                !IdentityMetadataEquals(currentIdentity, nextIdentity))
            {
                return false;
            }
        }

        return true;
    }

    // 忽略大小写查找时也取回键的原始拼写，避免漏掉仅大小写变化的重命名。
    private static Dictionary<string, TValue>.AlternateLookup<ReadOnlySpan<char>> GetSnapshotNameLookup<TValue>(
        IReadOnlyDictionary<string, TValue> source)
    {
        if (source is Dictionary<string, TValue> dictionary && dictionary.Comparer == StringComparer.OrdinalIgnoreCase)
            return dictionary.GetAlternateLookup<ReadOnlySpan<char>>();

        // 其他比较器和只读集合沿用首次匹配的语义，并保留原键和值。
        var byName = new Dictionary<string, TValue>(source.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var entry in source)
            byName.TryAdd(entry.Key, entry.Value);
        return byName.GetAlternateLookup<ReadOnlySpan<char>>();
    }

    private static bool IdentityMetadataEquals(
        DesktopItemIdentityInfo first,
        DesktopItemIdentityInfo second)
    {
        return first.Kind == second.Kind &&
               DesktopItemIdentityReader.PathsEqual(first.LastKnownPath, second.LastKnownPath) &&
               string.Equals(first.FileId, second.FileId, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(first.ShellParsingName, second.ShellParsingName, StringComparison.OrdinalIgnoreCase) &&
               first.CreationTimeUtcTicks == second.CreationTimeUtcTicks &&
               first.LastWriteTimeUtcTicks == second.LastWriteTimeUtcTicks &&
               first.IsDirectory == second.IsDirectory;
    }

    internal bool HasUnreadableKnownIdentity(
        IReadOnlyDictionary<string, DesktopItemIdentityInfo> currentIdentities)
    {
        foreach ((string name, DesktopItemIdentityInfo identity) in Identities)
        {
            if (identity.Kind == DesktopItemKind.FileSystem &&
                string.IsNullOrWhiteSpace(identity.FileId) &&
                currentIdentities.TryGetValue(name, out DesktopItemIdentityInfo? previous) &&
                previous is { Kind: DesktopItemKind.FileSystem } &&
                !string.IsNullOrWhiteSpace(previous.FileId) &&
                DesktopItemIdentityReader.PathsEqual(previous.LastKnownPath, identity.LastKnownPath))
            {
                // 同名替换期间可能仍能枚举路径，不能让缺失 ID 的中间快照连接两个不同文件。
                return true;
            }
        }

        return false;
    }
}
