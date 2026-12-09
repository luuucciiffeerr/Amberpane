using System;
using System.Net.Http;
using System.Reflection;

namespace Amberpane;

/// <summary>
/// The user agent every outbound request carries. Three things, in the order a server
/// admin wants them: the app and its version, the platform, and where to read about it.
/// Named per request rather than set once on a shared client so a host that gets its own
/// client cannot silently go without.
/// </summary>
internal static class NetAgent
{
    public static readonly string Value = Build();

    private static string Build()
    {
        string version = typeof(NetAgent).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? typeof(NetAgent).Assembly.GetName().Version?.ToString(3)
            ?? "0.0.0";
        // "+" build metadata after the version is not part of the token; trim at the first.
        int plus = version.IndexOf('+');
        if (plus > 0) version = version[..plus];

        return "Amberpane/" + version + " (Windows desktop dashboard; +https://github.com/luuucciiffeerr/Amberpane)";
    }

    /// <summary>Marks a client as ours. Safe to call twice.</summary>
    public static void Apply(HttpClient client)
    {
        client.DefaultRequestHeaders.UserAgent.Clear();
        client.DefaultRequestHeaders.UserAgent.ParseAdd(Value);
    }
}
