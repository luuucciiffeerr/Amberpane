using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace Amberpane.Tests;

/// <summary>
/// The settings documentation and the settings model must not drift apart. Every key the
/// documentation shows in JSON has to exist on UserPrefs or WidgetConfig, at the level the
/// document puts it - so a documented key that was renamed, or a new key nobody wrote down,
/// fails here rather than in someone's settings file.
/// </summary>
public class SettingsDocumentationTests
{
    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Amberpane.slnx")))
            dir = dir.Parent!;
        return dir?.FullName ?? throw new InvalidOperationException("repository root not found");
    }

    private static string[] JsonBlocks(string markdown)
    {
        var fence = new string((char)96, 3);
        var blocks = new System.Collections.Generic.List<string>();
        var parts = markdown.Split(fence);
        for (int i = 1; i < parts.Length; i += 2)
        {
            var block = parts[i];
            var newline = block.IndexOf('\n');
            // The language tag sits before the first line break, the body after it.
            var header = newline >= 0 ? block[..newline] : block;
            var body = newline >= 0 ? block[(newline + 1)..] : "";
            if (header.Trim().StartsWith("json", StringComparison.OrdinalIgnoreCase))
                blocks.Add(body.Trim());
        }
        return blocks.ToArray();
    }

    [Fact]
    public void Every_documented_key_exists_in_the_settings_model()
    {
        var path = Path.Combine(RepositoryRoot(), "docs", "CONFIGURATION.md");
        var markdown = File.ReadAllText(path);
        var blocks = JsonBlocks(markdown);
        Assert.True(blocks.Length >= 2, "expected the documented settings.json and prefs.json blocks");

        var missing = new System.Collections.Generic.List<string>();
        foreach (var block in blocks)
        {
            using var doc = JsonDocument.Parse(block);      // the document must be valid JSON too
            Walk(doc.RootElement, typeof(UserPrefs), typeof(WidgetConfig), "", missing);
        }

        Assert.True(missing.Count == 0,
            "documented keys with no home in the model: " + string.Join(", ", missing));
    }

    private static void Walk(JsonElement element, Type prefsType, Type configType, string path,
        System.Collections.Generic.List<string> missing)
    {
        if (element.ValueKind != JsonValueKind.Object) return;

        foreach (var property in element.EnumerateObject())
        {
            var here = path.Length == 0 ? property.Name : path + "." + property.Name;
            var target = Find(prefsType, property.Name) ?? Find(configType, property.Name);
            if (target is null)
            {
                missing.Add(here);
                continue;
            }

            if (property.Value.ValueKind == JsonValueKind.Object)
            {
                var childType = TargetType(target);
                if (childType is null || childType == typeof(string)) continue;

                if (IsKeyedCollection(target))
                {
                    // Keys are the user's own (monitor names, widget ids): only the values
                    // are ours to document.
                    foreach (var entry in property.Value.EnumerateObject())
                        Walk(entry.Value, childType, childType, here + "[.]", missing);
                }
                else
                {
                    Walk(property.Value, childType, childType, here, missing);
                }
            }
            else if (property.Value.ValueKind == JsonValueKind.Array)
            {
                JsonElement first;
                using (var enumerator = property.Value.EnumerateArray())
                {
                    if (!enumerator.MoveNext()) continue;
                    first = enumerator.Current;
                }
                if (first.ValueKind == JsonValueKind.Object)
                {
                    var childType = ElementTargetType(target);
                    if (childType is not null)
                        Walk(first, childType, childType, here, missing);
                }
            }
        }
    }

    private static System.Reflection.PropertyInfo? Find(Type type, string name) =>
        type.GetProperties()
            .FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase) &&
                                 p.GetIndexParameters().Length == 0 &&
                                 p.Name != nameof(UserPrefs.Extra));

    private static bool IsKeyedCollection(System.Reflection.PropertyInfo property)
    {
        var type = property.PropertyType;
        return type.IsGenericType &&
               type.GetGenericTypeDefinition() == typeof(System.Collections.Generic.Dictionary<,>);
    }

    private static Type? TargetType(System.Reflection.PropertyInfo property)
    {
        var type = property.PropertyType;
        if (type == typeof(string) || type == typeof(JsonElement)) return null;
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(System.Collections.Generic.Dictionary<,>))
            return type.GetGenericArguments()[1];
        return type.IsClass ? type : null;
    }

    private static Type? ElementTargetType(System.Reflection.PropertyInfo property)
    {
        var type = property.PropertyType;
        if (type.IsArray) return type.GetElementType();
        if (typeof(IEnumerable).IsAssignableFrom(type) && type.IsGenericType)
            return type.GetGenericArguments()[0];
        return null;
    }
}
