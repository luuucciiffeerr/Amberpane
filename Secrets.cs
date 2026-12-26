using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Amberpane;

/// <summary>
/// Per-user secret storage. Values are encrypted with DPAPI for the current user, so a
/// copied file is useless on another account or machine, and they never appear in
/// `prefs.json` or in the log. The file is a small JSON map of names to base64 blobs;
/// writes go through <see cref="AppData.WriteAtomic"/> so a crash cannot truncate it.
/// </summary>
public static class Secrets
{
    public static class Keys
    {
        public const string ClaudeMonitorToken = "claude-monitor-token";
        public const string ReminderMailboxToken = "reminder-mailbox-token";
    }

    public static string FilePath => AppData.PathOf("secrets.dat");

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    public static string? Get(string key)
    {
        try
        {
            if (!File.Exists(FilePath)) return null;
            var map = Read();
            return map.TryGetValue(key, out var blob) && blob.Length > 0 ? Unprotect(blob) : null;
        }
        catch (Exception ex)
        {
            Log.Write("secret read failed for " + key + ": " + ex.GetType().Name);
            return null;
        }
    }

    public static void Set(string key, string? value)
    {
        try
        {
            var map = File.Exists(FilePath) ? Read() : new Dictionary<string, string>();
            if (string.IsNullOrEmpty(value))
            {
                if (!map.Remove(key)) return;
            }
            else
            {
                map[key] = Protect(value);
            }
            AppData.WriteAtomic(FilePath, JsonSerializer.Serialize(map, Json));
        }
        catch (Exception ex)
        {
            Log.Write("secret write failed for " + key + ": " + ex.GetType().Name);
        }
    }

    public static bool Contains(string key)
    {
        try
        {
            if (!File.Exists(FilePath)) return false;
            return Read().ContainsKey(key);
        }
        catch { return false; }
    }

    private static Dictionary<string, string> Read()
    {
        try
        {
            var text = File.ReadAllText(FilePath);
            return JsonSerializer.Deserialize<Dictionary<string, string>>(text) ?? new();
        }
        catch { return new(); }
    }

    private static string Protect(string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        var protectedBytes = ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(protectedBytes);
    }

    private static string Unprotect(string blob)
    {
        var bytes = Convert.FromBase64String(blob);
        var clear = ProtectedData.Unprotect(bytes, null, DataProtectionScope.CurrentUser);
        return Encoding.UTF8.GetString(clear);
    }
}
