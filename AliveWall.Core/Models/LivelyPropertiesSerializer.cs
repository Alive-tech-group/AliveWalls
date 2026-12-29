using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AliveWall.Core.Models;

public static class LivelyPropertiesSerializer
{
    public static List<LivelyProperty> Parse(string jsonText, string? wallpaperFolder = null)
    {
        var result = new List<LivelyProperty>();
        if (string.IsNullOrWhiteSpace(jsonText)) return result;

        JsonObject? root;
        try
        {
            root = JsonNode.Parse(jsonText) as JsonObject;
        }
        catch
        {
            return result;
        }

        if (root is null) return result;

        foreach (var (key, node) in root)
        {
            if (node is not JsonObject obj) continue;

            var type = GetString(obj, "type")?.Trim().ToLowerInvariant() ?? "";
            var text = GetString(obj, "text");
            if (string.IsNullOrWhiteSpace(text)) text = key;
            var help = GetString(obj, "help");

            LivelyProperty? prop = type switch
            {
                "slider" => ParseSlider(key, text, help, obj),
                "color" => new ColorProperty(key, text, NormalizeHexColor(GetString(obj, "value") ?? "#FFFFFF"), help),
                "checkbox" => new CheckboxProperty(key, text, GetBool(obj, "value"), help),
                "dropdown" => ParseDropdown(key, text, help, obj),
                "folderdropdown" => ParseFolderDropdown(key, text, help, obj, wallpaperFolder),
                "textbox" => new TextboxProperty(key, text, GetString(obj, "value") ?? "", help),
                "button" => new ButtonProperty(key, GetString(obj, "text") ?? GetString(obj, "value") ?? key, help),
                "label" => new LabelProperty(key, GetString(obj, "value") ?? GetString(obj, "text") ?? key, help),
                _ => null
            };

            if (prop is not null) result.Add(prop);
        }

        return result;
    }

    private static SliderProperty ParseSlider(string key, string text, string? help, JsonObject obj)
    {
        var min = GetDouble(obj, "min", 0.0);
        var max = GetDouble(obj, "max", 100.0);
        if (!double.IsFinite(min)) min = 0.0;
        if (!double.IsFinite(max) || max <= min) max = min + 1.0;

        var val = GetDouble(obj, "value", min);
        if (!double.IsFinite(val)) val = min;
        val = Math.Clamp(val, min, max);

        var step = GetDouble(obj, "step", GetDouble(obj, "tick", 0.0));
        if (!double.IsFinite(step) || step < 0.0) step = 0.0;

        return new SliderProperty(key, text, val, min, max, step, help);
    }

    private static DropdownProperty? ParseDropdown(string key, string text, string? help, JsonObject obj)
    {
        var arr = obj["items"] as JsonArray ?? obj["options"] as JsonArray;
        if (arr is null || arr.Count == 0) return null;

        var items = new List<string>(arr.Count);
        for (int i = 0; i < arr.Count; i++)
        {
            items.Add(arr[i]?.ToString() ?? $"Option {i + 1}");
        }

        var idx = Math.Clamp((int)Math.Round(GetDouble(obj, "value", 0)), 0, items.Count - 1);
        return new DropdownProperty(key, text, idx, items, help);
    }

    private static FolderDropdownProperty ParseFolderDropdown(string key, string text, string? help, JsonObject obj, string? wallpaperFolder)
    {
        var folder = GetString(obj, "folder") ?? "";
        var filter = GetString(obj, "filter") ?? "*.*";
        var value = GetString(obj, "value") ?? "";
        var files = new List<string>();

        if (!string.IsNullOrEmpty(wallpaperFolder) && !string.IsNullOrEmpty(folder))
        {
            try
            {
                var fullDir = Path.Combine(wallpaperFolder, folder);
                if (Directory.Exists(fullDir))
                {
                    var patterns = filter.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    if (patterns.Length == 0) patterns = ["*.*"];

                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var pattern in patterns)
                    {
                        foreach (var file in Directory.EnumerateFiles(fullDir, pattern))
                        {
                            var name = Path.GetFileName(file);
                            if (seen.Add(name)) files.Add(name);
                        }
                    }
                    files.Sort(StringComparer.OrdinalIgnoreCase);
                }
            }
            catch
            {
                // Ignore IO errors when enumerating dropdown folders
            }
        }

        if (string.IsNullOrEmpty(value) && files.Count > 0) value = files[0];
        return new FolderDropdownProperty(key, text, value, folder, filter, files, help);
    }

    public static List<LivelyProperty> ApplyOverrides(IReadOnlyList<LivelyProperty> defaults, string? overridesJson)
    {
        if (string.IsNullOrWhiteSpace(overridesJson)) return [.. defaults];

        JsonObject? overrides;
        try
        {
            overrides = JsonNode.Parse(overridesJson) as JsonObject;
        }
        catch
        {
            return [.. defaults];
        }

        if (overrides is null) return [.. defaults];

        var updated = new List<LivelyProperty>(defaults.Count);
        foreach (var prop in defaults)
        {
            if (!overrides.ContainsKey(prop.Key))
            {
                updated.Add(prop);
                continue;
            }

            updated.Add(prop switch
            {
                SliderProperty s => s with
                {
                    Value = double.IsFinite(GetDouble(overrides, s.Key, s.Value))
                        ? Math.Clamp(GetDouble(overrides, s.Key, s.Value), s.Min, s.Max)
                        : s.Value
                },
                ColorProperty c => c with { Value = NormalizeHexColor(GetString(overrides, c.Key) ?? c.Value) },
                CheckboxProperty b => b with { Value = GetBool(overrides, b.Key, b.Value) },
                DropdownProperty d => d with { Value = Math.Clamp((int)Math.Round(GetDouble(overrides, d.Key, d.Value)), 0, d.Items.Count - 1) },
                FolderDropdownProperty f => f with { Value = GetString(overrides, f.Key) ?? f.Value },
                TextboxProperty t => t with { Value = GetString(overrides, t.Key) ?? t.Value },
                _ => prop
            });
        }

        return updated;
    }

    public static string EncodeOverrides(IEnumerable<LivelyProperty> properties)
    {
        var root = new JsonObject();
        foreach (var prop in properties)
        {
            switch (prop)
            {
                case SliderProperty s: root[s.Key] = s.Value; break;
                case ColorProperty c: root[c.Key] = c.Value; break;
                case CheckboxProperty b: root[b.Key] = b.Value; break;
                case DropdownProperty d: root[d.Key] = d.Value; break;
                case FolderDropdownProperty f: root[f.Key] = f.Value; break;
                case TextboxProperty t: root[t.Key] = t.Value; break;
            }
        }
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    public static string ToJsLiteral(object? value) => value switch
    {
        bool b => b ? "true" : "false",
        int i => i.ToString(CultureInfo.InvariantCulture),
        long l => l.ToString(CultureInfo.InvariantCulture),
        float f => float.IsFinite(f) ? f.ToString(CultureInfo.InvariantCulture) : "0",
        double d => double.IsFinite(d) ? d.ToString(CultureInfo.InvariantCulture) : "0",
        string s => JsonSerializer.Serialize(s),
        null => "null",
        _ => JsonSerializer.Serialize(value.ToString())
    };

    public static string BuildPropertyUpdateJs(string key, object? value)
    {
        var qKey = JsonSerializer.Serialize(key);
        var jsVal = ToJsLiteral(value);
        return $"(function(){{var k={qKey},v={jsVal};if(window.__ALIVE_UPDATE_PROP__){{window.__ALIVE_UPDATE_PROP__(k,v);}}else if(typeof window.livelyPropertyListener==='function'){{window.livelyPropertyListener(k,v);}}}})();";
    }

    public static string BuildAllPropertiesJs(IEnumerable<LivelyProperty> properties)
    {
        var sb = new StringBuilder();
        foreach (var prop in properties)
        {
            object? val = prop switch
            {
                SliderProperty s => s.Value,
                ColorProperty c => c.Value,
                CheckboxProperty b => b.Value,
                DropdownProperty d => d.Value,
                FolderDropdownProperty f => string.IsNullOrEmpty(f.Folder) ? f.Value : $"{f.Folder}/{f.Value}".Replace('\\', '/'),
                TextboxProperty t => t.Value,
                _ => null
            };
            if (val is not null || prop is TextboxProperty)
            {
                sb.AppendLine(BuildPropertyUpdateJs(prop.Key, val));
            }
        }
        return sb.ToString();
    }

    public static string NormalizeHexColor(string raw)
    {
        var trimmed = raw.Trim().TrimStart('#');
        if (trimmed.Length == 6 && trimmed.All(IsHexDigit))
            return "#" + trimmed.ToUpperInvariant();
        if (trimmed.Length == 8 && trimmed.All(IsHexDigit))
            return "#" + trimmed[2..].ToUpperInvariant();
        if (trimmed.Length == 3 && trimmed.All(IsHexDigit))
            return "#" + string.Concat(trimmed.Select(c => $"{c}{c}")).ToUpperInvariant();
        return "#FFFFFF";
    }

    private static bool IsHexDigit(char c) =>
        c is (>= '0' and <= '9') or (>= 'a' and <= 'f') or (>= 'A' and <= 'F');

    private static string? GetString(JsonObject obj, string key)
    {
        if (!obj.TryGetPropertyValue(key, out var node) || node is null) return null;
        return node is JsonValue v && v.TryGetValue<string>(out var s) ? s : node.ToString();
    }

    private static double GetDouble(JsonObject obj, string key, double fallback)
    {
        if (!obj.TryGetPropertyValue(key, out var node) || node is null) return fallback;
        if (node is JsonValue v)
        {
            if (v.TryGetValue<double>(out var d)) return d;
            if (v.TryGetValue<int>(out var i)) return i;
            if (v.TryGetValue<string>(out var s) && double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed))
                return parsed;
        }
        return fallback;
    }

    private static bool GetBool(JsonObject obj, string key, bool fallback = false)
    {
        if (!obj.TryGetPropertyValue(key, out var node) || node is null) return fallback;
        if (node is JsonValue v)
        {
            if (v.TryGetValue<bool>(out var b)) return b;
            if (v.TryGetValue<int>(out var i)) return i != 0;
            if (v.TryGetValue<string>(out var s) && bool.TryParse(s, out var parsed)) return parsed;
        }
        return fallback;
    }
}
