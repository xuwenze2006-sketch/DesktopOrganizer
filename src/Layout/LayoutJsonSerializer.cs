namespace DesktopOrganizer
{
    internal sealed record LayoutDeserializationResult(
        AppLayoutData Layout,
        int SerializedVersion);

    internal static class LayoutJsonSerializer
    {
        public static LayoutDeserializationResult Deserialize(string json)
        {
            using JsonDocument document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new JsonException("布局根节点必须是对象，不能将空值当作空布局恢复。");
            }
            int serializedVersion = 0;

            if (document.RootElement.TryGetProperty("FreeIcons", out _) &&
                !IsLegacyCoordinateMap(document.RootElement))
            {
                if (document.RootElement.TryGetProperty("Version", out JsonElement versionElement) &&
                    versionElement.ValueKind == JsonValueKind.Number)
                {
                    _ = versionElement.TryGetInt32(out serializedVersion);
                }

                AppLayoutData layout = JsonSerializer.Deserialize<AppLayoutData>(
                    json,
                    new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    }) ?? new AppLayoutData();
                layout.Version = serializedVersion;
                layout.SaveGeneration = Math.Max(0, layout.SaveGeneration);
                return new LayoutDeserializationResult(layout, serializedVersion);
            }

            Dictionary<string, IconPosition>? oldFormat =
                JsonSerializer.Deserialize<Dictionary<string, IconPosition>>(json);
            return new LayoutDeserializationResult(
                new AppLayoutData
                {
                    Version = 0,
                    FreeIcons = oldFormat ?? new Dictionary<string, IconPosition>()
                },
                SerializedVersion: 0);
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
