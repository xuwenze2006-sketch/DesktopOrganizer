namespace DesktopOrganizer
{
    internal sealed record LayoutDeserializationResult(
        AppLayoutData Layout,
        int SerializedVersion);

    // 新版本不能走损坏文件的备份、隔离和替换流程。
    internal sealed class NewerLayoutVersionException(string scope, int supported)
        : NotSupportedException($"{scope}格式高于当前支持的版本 {supported}。") { }

    internal static class LayoutJsonSerializer
    {
        private static readonly JsonSerializerOptions ReadOptions = new() { PropertyNameCaseInsensitive = true };
        private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

        public static (long Generation, string Json) Capture(AppLayoutData layout, long publishedGeneration)
        {
            long generation = checked(publishedGeneration + 1);
            long previous = layout.SaveGeneration;
            layout.SaveGeneration = generation;
            try
            {
                return (generation, JsonSerializer.Serialize(layout, WriteOptions));
            }
            catch
            {
                layout.SaveGeneration = previous;
                throw;
            }
        }

        public static LayoutDeserializationResult Deserialize(string json)
        {
            using JsonDocument document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new JsonException("布局根节点必须是对象，不能将空值当作空布局恢复。");
            }
            // 先查版本，再按当前字段类型绑定。新版可能已移除 FreeIcons 或改变已知字段类型。
            JsonElement root = document.RootElement;
            int version = ReadVersion(root, AppLayoutData.CurrentVersion, "根布局");
            foreach (JsonElement workspaces in Fields(root, nameof(AppLayoutData.Workspaces)))
            {
                if (workspaces.ValueKind != JsonValueKind.Array) continue;
                foreach (JsonElement workspace in workspaces.EnumerateArray())
                foreach (JsonElement snapshot in Fields(workspace, nameof(WorkspaceProfileInfo.Layout)))
                    ReadVersion(snapshot, WorkspaceLayoutState.CurrentVersion, "工作区");
            }

            if (Fields(root, nameof(AppLayoutData.FreeIcons)).Any() && !IsLegacyCoordinateMap(root))
            {
                AppLayoutData layout = root.Deserialize<AppLayoutData>(ReadOptions)!;
                layout.Version = version;
                layout.SaveGeneration = Math.Max(0, layout.SaveGeneration);
                return new LayoutDeserializationResult(layout, layout.Version);
            }

            Dictionary<string, IconPosition>? oldFormat =
                root.Deserialize<Dictionary<string, IconPosition>>();
            return new LayoutDeserializationResult(
                new AppLayoutData
                {
                    Version = 0,
                    FreeIcons = oldFormat ?? new Dictionary<string, IconPosition>()
                },
                SerializedVersion: 0);
        }

        // 保持与 ReadOptions 一致。重复字段不能让后一个较低版本掩盖前面的新版数据。
        private static IEnumerable<JsonElement> Fields(JsonElement owner, string name)
        {
            if (owner.ValueKind != JsonValueKind.Object) yield break;
            foreach (JsonProperty field in owner.EnumerateObject())
                if (field.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                    yield return field.Value;
        }

        private static int ReadVersion(JsonElement owner, int supported, string scope)
        {
            int version = 0;
            foreach (JsonElement value in Fields(owner, "Version"))
            {
                if (value.ValueKind != JsonValueKind.Number) continue;
                if (value.GetDouble() > supported)
                    throw new NewerLayoutVersionException(scope, supported);
                value.TryGetInt32(out version);
            }
            return version;
        }

        private static bool IsLegacyCoordinateMap(JsonElement root) =>
            // Legacy keys are desktop item names, including names such as "FreeIcons".
            // Check the whole map so a malformed current layout cannot fall back to legacy.
            root.EnumerateObject().All(property =>
                property.Value.ValueKind == JsonValueKind.Object &&
                property.Value.TryGetProperty("X", out JsonElement x) &&
                x.ValueKind == JsonValueKind.Number &&
                property.Value.TryGetProperty("Y", out JsonElement y) &&
                y.ValueKind == JsonValueKind.Number);
    }
}
