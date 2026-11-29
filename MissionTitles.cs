using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Keen.Game2;
using Keen.VRage.Library.Localization;

namespace KemikRecovery;

internal static class MissionTitles
{
    private static readonly Lazy<Dictionary<string, HashSet<string>>> translations = new(Load);

    internal static string Display(LocKey title)
    {
        try { return title.EvaluateText() ?? title.ToString(); }
        catch (InvalidOperationException) { return title.ToString(); }
    }

    internal static void Add(HashSet<string> names, LocKey title)
    {
        string key = (string)title.TextId;
        if (string.IsNullOrWhiteSpace(key)) return;
        names.Add(key);
        names.Add(Display(title));
        if (translations.Value.TryGetValue(key, out var translated)) names.UnionWith(translated);
    }

    private static Dictionary<string, HashSet<string>> Load()
    {
        var result = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var game = Path.GetDirectoryName(typeof(GameAppComponent).Assembly.Location);
        if (string.IsNullOrEmpty(game)) return result;
        var texts = Path.Combine(game, "..", "GameData", "Vanilla", "Content", "MainMenuData", "Texts");
        foreach (var language in new[] { "en-US", "pl-PL" })
        foreach (var table in new[] { "Contracts", "SurvivalObjectives", "CreativeObjectives" })
        {
            string suffix = language == "en-US" ? "" : "_" + language;
            var path = Path.Combine(texts, language, table + suffix + ".loc-texts");
            if (!File.Exists(path)) continue;
            try
            {
                using var stream = File.OpenRead(path);
                using var doc = JsonDocument.Parse(stream, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
                foreach (var entry in doc.RootElement.EnumerateObject())
                {
                    if (entry.Value.ValueKind != JsonValueKind.String) continue;
                    if (!result.TryGetValue(entry.Name, out var names)) result.Add(entry.Name, names = new());
                    names.Add(entry.Value.GetString());
                }
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                Plugin.Log($"Could not read {Path.GetFileName(path)}: {ex.Message}");
            }
        }
        return result;
    }
}
