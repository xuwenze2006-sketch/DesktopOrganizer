namespace DesktopOrganizer
{
    /// <summary>桌面搜索内置视图。所有视图都只投影调用方提供的当前桌面快照。</summary>
    internal enum DesktopSmartView
    {
        All,
        Unclassified,
        RecentlyAdded,
        PendingConfirmation,
        RecentlyMoved
    }

    /// <summary>
    /// 调用方在构建索引时提供的项目元数据。搜索组件不会自行读取文件、目录或正文。
    /// </summary>
    internal sealed record DesktopSearchItemMetadata(
        IReadOnlyList<string> Tags,
        DateTimeOffset? FirstSeenUtc = null,
        DateTimeOffset? LastMovedUtc = null,
        bool IsPendingConfirmation = false);

    internal sealed record DesktopSearchRequest(
        string? Text,
        DesktopSmartView View,
        DateTimeOffset UtcNow,
        int Limit = 50,
        TimeSpan? RecentWindow = null,
        DesktopSearchFilters? Filters = null);

    internal sealed record DesktopSearchFilters(string? TypeKey = null, string? GroupId = null, string? Tag = null)
    {
        public bool IsActive => TypeKey is not null || GroupId is not null || Tag is not null;
    }

    internal sealed record DesktopSearchFilterOption(string Value, string Name, int Count);

    internal sealed record DesktopSearchFilterOptions(
        IReadOnlyList<DesktopSearchFilterOption> Types,
        IReadOnlyList<DesktopSearchFilterOption> Groups,
        IReadOnlyList<DesktopSearchFilterOption> Tags);

    internal sealed record DesktopSearchResult(
        string DisplayName,
        string Location,
        string TypeKey,
        string TypeDisplayName,
        string? GroupId,
        string? GroupName,
        IReadOnlyList<string> Tags,
        DateTimeOffset? FirstSeenUtc,
        DateTimeOffset? LastMovedUtc,
        bool IsPendingConfirmation);

    internal sealed record DesktopSearchPage(IReadOnlyList<DesktopSearchResult> Items, int TotalMatches)
    {
        public bool HasMore => Items.Count < TotalMatches;
    }

    /// <summary>
    /// 当前桌面项目的内存搜索索引。构建后会复制所需字段，既不持有可变布局集合，
    /// 也不访问文件系统；刷新桌面后由调用方用新快照重建即可。
    /// </summary>
    internal sealed class DesktopSearchIndex
    {
        private static readonly TimeSpan DefaultRecentWindow = TimeSpan.FromDays(7);
        private readonly IReadOnlyList<IndexedDesktopItem> _items;
        private DesktopSearchFilterOptions? _filterOptions;

        private DesktopSearchIndex(IReadOnlyList<IndexedDesktopItem> items)
        {
            _items = items;
        }

        public static DesktopSearchIndex Build(
            IReadOnlyDictionary<string, string> currentDesktopItems,
            IReadOnlyDictionary<string, DesktopCategoryDefinition> classifications,
            IEnumerable<GroupInfo> groups,
            IReadOnlyDictionary<string, DesktopSearchItemMetadata> metadataByItem)
        {
            ArgumentNullException.ThrowIfNull(currentDesktopItems);
            ArgumentNullException.ThrowIfNull(classifications);
            ArgumentNullException.ThrowIfNull(groups);
            ArgumentNullException.ThrowIfNull(metadataByItem);

            Dictionary<string, List<DesktopSearchGroup>> groupsByItem = BuildGroupLookup(groups);
            IReadOnlyDictionary<string, DesktopCategoryDefinition> normalizedClassifications =
                GetCaseInsensitiveLookup(classifications);
            IReadOnlyDictionary<string, DesktopSearchItemMetadata> normalizedMetadata =
                GetCaseInsensitiveLookup(metadataByItem);

            var indexedItems = new List<IndexedDesktopItem>(currentDesktopItems.Count);
            IEnumerable<KeyValuePair<string, string>> orderedItems = currentDesktopItems
                .Where(pair => !string.IsNullOrWhiteSpace(pair.Key))
                .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                .ThenBy(pair => pair.Key, StringComparer.Ordinal)
                .ThenBy(pair => pair.Value ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ThenBy(pair => pair.Value ?? string.Empty, StringComparer.Ordinal);
            var indexedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach ((string displayName, string? location) in orderedItems)
            {
                // Windows 桌面不允许仅大小写不同的两个显示名。若调用方仍传入这种
                // 非法快照，固定保留排序后的第一项，避免结果依赖字典枚举顺序。
                if (!indexedNames.Add(displayName))
                {
                    continue;
                }

                normalizedClassifications.TryGetValue(
                    displayName,
                    out DesktopCategoryDefinition? classification);
                normalizedMetadata.TryGetValue(displayName, out DesktopSearchItemMetadata? metadata);
                groupsByItem.TryGetValue(displayName, out List<DesktopSearchGroup>? itemGroups);

                IReadOnlyList<string> tags = NormalizeTags(metadata?.Tags);
                IReadOnlyList<DesktopSearchGroup> copiedGroups = itemGroups is null
                    ? Array.Empty<DesktopSearchGroup>()
                    : itemGroups.ToArray();
                indexedItems.Add(new IndexedDesktopItem(
                    displayName,
                    location ?? string.Empty,
                    classification?.Key ?? string.Empty,
                    classification?.DisplayName ?? string.Empty,
                    copiedGroups,
                    tags,
                    metadata?.FirstSeenUtc,
                    metadata?.LastMovedUtc,
                    metadata?.IsPendingConfirmation == true));
            }

            return new DesktopSearchIndex(indexedItems);
        }

        public IReadOnlyList<DesktopSearchResult> Search(DesktopSearchRequest request) => SearchPage(request).Items;

        public DesktopSearchFilterOptions GetFilterOptions()
        {
            // 按完整不可变快照生成一次；数量不受文本、智能视图或50项显示上限影响。
            if (_filterOptions is not null) return _filterOptions;
            var types = _items.GroupBy(item => item.TypeKey, StringComparer.OrdinalIgnoreCase)
                .Select(group => new DesktopSearchFilterOption(group.Key,
                    string.IsNullOrWhiteSpace(group.First().TypeDisplayName) ? "未识别类型" : group.First().TypeDisplayName,
                    group.Count()));
            var groups = _items.SelectMany(item => item.Groups).GroupBy(group => group.Id, StringComparer.OrdinalIgnoreCase)
                .Select(group => new DesktopSearchFilterOption(group.Key,
                    string.IsNullOrWhiteSpace(group.First().Name) ? "未命名分组" : group.First().Name, group.Count())).ToArray();
            var tags = _items.SelectMany(item => item.Tags).GroupBy(tag => tag, StringComparer.OrdinalIgnoreCase)
                .Select(group => new DesktopSearchFilterOption(group.Key, group.Key, group.Count()));
            return _filterOptions = new DesktopSearchFilterOptions(SortOptions(types), SortOptions(DistinguishGroups(groups)), SortOptions(tags));
        }

        private static IEnumerable<DesktopSearchFilterOption> DistinguishGroups(DesktopSearchFilterOption[] options)
        {
            // 先保留所有原名，避免自动编号与另一个合法分组原名相撞。
            var usedNames = options.Select(option => option.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var sameName in options.GroupBy(option => option.Name, StringComparer.OrdinalIgnoreCase))
            {
                if (sameName.Count() == 1) { yield return sameName.First(); continue; }
                int suffix = 1;
                foreach (var option in sameName.OrderBy(option => option.Value, StringComparer.OrdinalIgnoreCase)
                             .ThenBy(option => option.Value, StringComparer.Ordinal))
                {
                    string name;
                    do { name = $"{option.Name}（分组 {suffix++}）"; } while (!usedNames.Add(name));
                    yield return option with { Name = name };
                }
            }
        }

        private static IReadOnlyList<DesktopSearchFilterOption> SortOptions(IEnumerable<DesktopSearchFilterOption> options) =>
            Array.AsReadOnly(options.OrderBy(option => option.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(option => option.Name, StringComparer.Ordinal).ThenBy(option => option.Value, StringComparer.Ordinal).ToArray());

        // 只核实点选的行。其他文件增删、排序改变或普通内容编辑不应打断操作。
        internal bool StillMatches(DesktopSearchResult displayed, DesktopSearchRequest request,
            bool checkDisplayedFields = true)
        {
            // Build 已按不区分大小写的名称升序排列并去重。
            int low = 0, high = _items.Count - 1;
            while (low <= high)
            {
                int middle = low + (high - low) / 2;
                var item = _items[middle];
                int order = StringComparer.OrdinalIgnoreCase.Compare(item.DisplayName, displayed.DisplayName);
                if (order < 0) { low = middle + 1; continue; }
                if (order > 0) { high = middle - 1; continue; }
                var group = item.Groups.FirstOrDefault();
                var now = request.UtcNow;
                return (!checkDisplayedFields || (item.DisplayName == displayed.DisplayName && item.Location == displayed.Location &&
                    item.TypeKey == displayed.TypeKey && item.TypeDisplayName == displayed.TypeDisplayName &&
                    group?.Id == displayed.GroupId && group?.Name == displayed.GroupName &&
                    item.IsPendingConfirmation == displayed.IsPendingConfirmation &&
                    item.Tags.SequenceEqual(displayed.Tags, StringComparer.Ordinal))) &&
                    MatchesView(item, request.View, now - (request.RecentWindow ?? DefaultRecentWindow), now) &&
                    MatchesFilters(item, request.Filters) && TryScore(item, Tokenize(request.Text), out _);
            }
            return false;
        }

        public DesktopSearchPage SearchPage(DesktopSearchRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            if (request.Limit <= 0)
            {
                return new DesktopSearchPage(Array.Empty<DesktopSearchResult>(), 0);
            }

            TimeSpan recentWindow = request.RecentWindow ?? DefaultRecentWindow;
            if (recentWindow <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(request),
                    "近期时间窗口必须大于零。");
            }

            IReadOnlyList<string> tokens = Tokenize(request.Text);
            DateTimeOffset utcNow = request.UtcNow.ToUniversalTime();
            DateTimeOffset recentThreshold = utcNow - recentWindow;
            int limit = Math.Min(request.Limit, _items.Count);
            int totalMatches = 0;

            // Build 已按相同的名称/路径顺序排序；空查询没有相关度差异。
            if (tokens.Count == 0)
            {
                var results = new List<DesktopSearchResult>(limit);
                if (request.View == DesktopSmartView.All && request.Filters?.IsActive != true)
                {
                    for (int index = 0; index < limit; index++) results.Add(_items[index].ToResult());
                    return new DesktopSearchPage(results, _items.Count);
                }
                foreach (IndexedDesktopItem item in _items)
                {
                    if (!MatchesView(item, request.View, recentThreshold, utcNow) || !MatchesFilters(item, request.Filters)) continue;
                    totalMatches++;
                    if (results.Count < limit) results.Add(item.ToResult());
                }
                return new DesktopSearchPage(results, totalMatches);
            }

            // Build 的序号已包含原有名称/路径排序。最小根是当前最差项，
            // 只保留前 K 个索引，不为其余命中构造结果或评分对象。
            var best = new PriorityQueue<int, (int Score, int ReverseIndex)>(limit);
            for (int index = 0; index < _items.Count; index++)
            {
                IndexedDesktopItem item = _items[index];
                if (!MatchesView(item, request.View, recentThreshold, utcNow) || !MatchesFilters(item, request.Filters) ||
                    !TryScore(item, tokens, out int score)) continue;
                totalMatches++;
                if (best.Count < limit) best.Enqueue(index, (score, -index));
                else best.EnqueueDequeue(index, (score, -index));
            }

            var ranked = new DesktopSearchResult[best.Count];
            for (int index = ranked.Length - 1; index >= 0; index--)
            {
                ranked[index] = _items[best.Dequeue()].ToResult();
            }
            return new DesktopSearchPage(ranked, totalMatches);
        }

        private static IReadOnlyDictionary<string, TValue> GetCaseInsensitiveLookup<TValue>(
            IReadOnlyDictionary<string, TValue> source) where TValue : class
        {
            // 只在构建期间复用查找；索引仍复制字段，不持有调用方的可变字典。
            if (source is Dictionary<string, TValue> dictionary &&
                ReferenceEquals(dictionary.Comparer, StringComparer.OrdinalIgnoreCase))
            {
                return source;
            }

            return source
                .Where(pair => !string.IsNullOrWhiteSpace(pair.Key) && pair.Value != null)
                .GroupBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    group => group.Key,
                    group => group
                        .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                        .Select(pair => pair.Value)
                        .First(),
                    StringComparer.OrdinalIgnoreCase);
        }

        private static Dictionary<string, List<DesktopSearchGroup>> BuildGroupLookup(
            IEnumerable<GroupInfo> groups)
        {
            var result = new Dictionary<string, List<DesktopSearchGroup>>(
                StringComparer.OrdinalIgnoreCase);
            foreach (GroupInfo group in groups
                         .Where(group => group != null)
                         .OrderBy(group => group.Name ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                         .ThenBy(group => group.Name ?? string.Empty, StringComparer.Ordinal)
                         .ThenBy(group => group.Id ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                         .ThenBy(group => group.Id ?? string.Empty, StringComparer.Ordinal))
            {
                string groupId = group.Id ?? string.Empty;
                string groupName = group.Name ?? string.Empty;
                DesktopSearchGroup? copiedGroup = null;
                // result 的项目键与下方的分组 ID 已共同去重，无需再建成员 HashSet。
                foreach (string itemName in (group.ItemNames ?? new List<string>())
                             .Where(name => !string.IsNullOrWhiteSpace(name)))
                {
                    if (!result.TryGetValue(itemName, out List<DesktopSearchGroup>? itemGroups))
                    {
                        itemGroups = new List<DesktopSearchGroup>();
                        result[itemName] = itemGroups;
                    }

                    if (!itemGroups.Any(existing =>
                            existing.Id.Equals(groupId, StringComparison.OrdinalIgnoreCase)))
                    {
                        // 同一组的描述不可变；只在本组首次实际加入成员时创建。
                        itemGroups.Add(copiedGroup ??= new DesktopSearchGroup(groupId, groupName));
                    }
                }
            }

            return result;
        }

        private static IReadOnlyList<string> NormalizeTags(IReadOnlyList<string>? tags)
        {
            if (tags == null || tags.Count == 0)
            {
                return Array.Empty<string>();
            }

            return tags
                .Where(tag => !string.IsNullOrWhiteSpace(tag))
                .Select(tag => tag.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(tag => tag, StringComparer.OrdinalIgnoreCase)
                .ThenBy(tag => tag, StringComparer.Ordinal)
                .ToArray();
        }

        private static IReadOnlyList<string> Tokenize(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return Array.Empty<string>();
            }

            var tokens = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var token = new StringBuilder();

            void CommitToken()
            {
                if (token.Length == 0)
                {
                    return;
                }

                string value = token.ToString();
                token.Clear();
                if (seen.Add(value))
                {
                    tokens.Add(value);
                }
            }

            foreach (char character in text)
            {
                if (char.IsWhiteSpace(character))
                {
                    CommitToken();
                }
                else
                {
                    token.Append(character);
                }
            }

            CommitToken();
            return tokens;
        }

        private static bool MatchesView(
            IndexedDesktopItem item,
            DesktopSmartView view,
            DateTimeOffset recentThreshold,
            DateTimeOffset utcNow)
        {
            return view switch
            {
                DesktopSmartView.All => true,
                DesktopSmartView.Unclassified => item.Groups.Count == 0,
                DesktopSmartView.RecentlyAdded => IsRecent(
                    item.FirstSeenUtc,
                    recentThreshold,
                    utcNow),
                DesktopSmartView.PendingConfirmation => item.IsPendingConfirmation,
                DesktopSmartView.RecentlyMoved => IsRecent(
                    item.LastMovedUtc,
                    recentThreshold,
                    utcNow),
                _ => throw new ArgumentOutOfRangeException(nameof(view), view, "未知的智能视图。")
            };
        }

        private static bool MatchesFilters(IndexedDesktopItem item, DesktopSearchFilters? filters)
        {
            if (filters is null) return true;
            if (filters.TypeKey is not null && !item.TypeKey.Equals(filters.TypeKey, StringComparison.OrdinalIgnoreCase)) return false;
            if (filters.GroupId is not null)
            {
                bool found = false;
                for (int index = 0; index < item.Groups.Count; index++)
                    if (item.Groups[index].Id.Equals(filters.GroupId, StringComparison.OrdinalIgnoreCase)) { found = true; break; }
                if (!found) return false;
            }
            if (filters.Tag is not null)
            {
                for (int index = 0; index < item.Tags.Count; index++)
                    if (item.Tags[index].Equals(filters.Tag, StringComparison.OrdinalIgnoreCase)) return true;
                return false;
            }
            return true;
        }

        private static bool IsRecent(
            DateTimeOffset? timestamp,
            DateTimeOffset threshold,
            DateTimeOffset utcNow)
        {
            if (!timestamp.HasValue)
            {
                return false;
            }

            DateTimeOffset utcTimestamp = timestamp.Value.ToUniversalTime();
            return utcTimestamp >= threshold && utcTimestamp <= utcNow;
        }

        private static bool TryScore(
            IndexedDesktopItem item,
            IReadOnlyList<string> tokens,
            out int score)
        {
            score = 0;
            for (int tokenIndex = 0; tokenIndex < tokens.Count; tokenIndex++)
            {
                string token = tokens[tokenIndex];
                int tokenScore = ScoreField(item.DisplayName, token, exact: 400, prefix: 300, contains: 200);
                // 各类字段分数区间不重叠，高权重字段命中后无需扫描较低权重字段。
                if (tokenScore == 0)
                {
                    tokenScore = ScoreFields(item.Tags, token, exact: 160, prefix: 150, contains: 140);
                }
                if (tokenScore == 0)
                {
                    for (int groupIndex = 0; groupIndex < item.Groups.Count; groupIndex++)
                    {
                        tokenScore = Math.Max(tokenScore, ScoreField(
                            item.Groups[groupIndex].Name, token, exact: 130, prefix: 120, contains: 110));
                        if (tokenScore == 130) break;
                    }
                }
                if (tokenScore == 0)
                {
                    tokenScore = Math.Max(
                        ScoreField(item.TypeDisplayName, token, exact: 100, prefix: 90, contains: 80),
                        ScoreField(item.TypeKey, token, exact: 100, prefix: 90, contains: 80));
                }

                if (tokenScore == 0)
                {
                    score = 0;
                    return false;
                }

                score += tokenScore;
            }

            return true;
        }

        private static int ScoreFields(
            IReadOnlyList<string> values,
            string token,
            int exact,
            int prefix,
            int contains)
        {
            int score = 0;
            for (int index = 0; index < values.Count; index++)
            {
                score = Math.Max(score, ScoreField(values[index], token, exact, prefix, contains));
                if (score == exact)
                {
                    break;
                }
            }
            return score;
        }

        private static int ScoreField(
            string? value,
            string token,
            int exact,
            int prefix,
            int contains)
        {
            if (string.IsNullOrEmpty(value))
            {
                return 0;
            }

            if (value.Equals(token, StringComparison.OrdinalIgnoreCase))
            {
                return exact;
            }

            if (value.StartsWith(token, StringComparison.OrdinalIgnoreCase))
            {
                return prefix;
            }

            return value.Contains(token, StringComparison.OrdinalIgnoreCase) ? contains : 0;
        }

        private sealed record DesktopSearchGroup(string Id, string Name);

        private sealed record IndexedDesktopItem(
            string DisplayName,
            string Location,
            string TypeKey,
            string TypeDisplayName,
            IReadOnlyList<DesktopSearchGroup> Groups,
            IReadOnlyList<string> Tags,
            DateTimeOffset? FirstSeenUtc,
            DateTimeOffset? LastMovedUtc,
            bool IsPendingConfirmation)
        {
            public DesktopSearchResult ToResult()
            {
                DesktopSearchGroup? primaryGroup = Groups.FirstOrDefault();
                return new DesktopSearchResult(
                    DisplayName,
                    Location,
                    TypeKey,
                    TypeDisplayName,
                    primaryGroup?.Id,
                    primaryGroup?.Name,
                    Tags.ToArray(),
                    FirstSeenUtc,
                    LastMovedUtc,
                    IsPendingConfirmation);
            }
        }

    }
}
