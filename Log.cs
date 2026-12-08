using System;
using System.IO;

namespace Amberpane;

/// <summary>
/// Two append-only files next to the app's data:
///   widget.log - the low-level trace (perf buckets, placement, loop errors)
///   events.log - one line per meaningful event, so a freeze or a shell restart can
///                be reconstructed afterwards: "HH:mm:ss.fff  [category] message"
///
/// events.log is capped and keeps one previous generation, so logging can never
/// grow without bound or cost more than an append.
/// </summary>
public static class Log
{
    private static readonly object Gate = new();
    private const long EventMaxBytes = 512 * 1024;

    private static string Dir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Amberpane");

    public static string LogPath => Path.Combine(Dir, "widget.log");
    public static string EventPath => Path.Combine(Dir, "events.log");

    public static void Write(string message) =>
        Append(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message, long.MaxValue);

    /// <summary>One structured event line: "2026-12-08 13:20:53.412  [layout] ...".</summary>
    public static void Event(string category, string message) =>
        Append(EventPath,
               DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  [" + category + "] " + message,
               EventMaxBytes);

    private static void Append(string path, string line, long maxBytes)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Dir);
                if (maxBytes != long.MaxValue)
                {
                    var fi = new FileInfo(path);
                    if (fi.Exists && fi.Length > maxBytes)
                    {
                        var previous = path + ".1";
                        try { File.Delete(previous); } catch { }
                        try { File.Move(path, previous); } catch { }
                    }
                }
                File.AppendAllText(path, line + Environment.NewLine);
            }
        }
        catch { }
    }
}
