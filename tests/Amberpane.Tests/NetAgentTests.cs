using System;
using Xunit;

namespace Amberpane.Tests;

/// <summary>
/// The user agent every outbound request carries. A server admin reading logs has to be
/// able to tell who called and where to read about it (plan 14.7).
/// </summary>
public class NetAgentTests
{
    [Fact]
    public void It_names_the_app_its_version_and_the_repository()
    {
        Assert.StartsWith("Amberpane/", NetAgent.Value);
        Assert.Contains("github.com/luuucciiffeerr/Amberpane", NetAgent.Value);
        Assert.Contains("Windows", NetAgent.Value);
    }

    [Fact]
    public void The_version_is_a_version_and_not_a_placeholder()
    {
        var version = NetAgent.Value.Split(' ')[0]["Amberpane/".Length..];
        Assert.True(Version.TryParse(version, out _), $"'{version}' is not a version");
        Assert.DoesNotContain("+", version);   // build metadata is not part of the token
    }

    [Fact]
    public void Applying_it_twice_does_not_stack_two_agents()
    {
        using var client = new System.Net.Http.HttpClient();
        NetAgent.Apply(client);
        int once = client.DefaultRequestHeaders.UserAgent.Count;
        NetAgent.Apply(client);
        Assert.Equal(once, client.DefaultRequestHeaders.UserAgent.Count);
        Assert.Equal(NetAgent.Value, client.DefaultRequestHeaders.UserAgent.ToString());
    }
}
