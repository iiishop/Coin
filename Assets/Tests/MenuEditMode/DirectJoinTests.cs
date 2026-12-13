using System;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

public sealed class DirectJoinTests
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;

    // The menu lives in Assembly-CSharp, which test asmdefs cannot reference.
    private static Type MenuType(string name) =>
        Type.GetType($"Coin.Menu.Lan.{name}, Assembly-CSharp", throwOnError: true);

    private static object[] Parse(string input, bool expected)
    {
        var method = MenuType("DirectJoinAddress").GetMethod("TryParse", Static);
        object[] arguments = { input, null, null };
        Assert.That(method.Invoke(null, arguments), Is.EqualTo(expected), input);
        return arguments;
    }

    [TestCase(" 192.168.1.20:38385 ", "192.168.1.20", 38385, true)]
    [TestCase("192.168.1.20", "192.168.1.20", 38384, true)]
    [TestCase("frp-fog.com:12345", "frp-fog.com", 12345, false)]
    [TestCase("localhost", "localhost", 38384, false)]
    [TestCase("example.test.:65535", "example.test.", 65535, false)]
    [TestCase("test:1", "test", 1, false)]
    public void ParsesDirectAddress(string input, string host, int port, bool literal)
    {
        var parsed = Parse(input, true)[1];
        var type = parsed.GetType();
        Assert.That(type.GetField("Host", Instance).GetValue(parsed), Is.EqualTo(host));
        Assert.That(type.GetField("Port", Instance).GetValue(parsed), Is.EqualTo((ushort)port));
        Assert.That(type.GetField("Ipv4", Instance).GetValue(parsed),
            Is.EqualTo(literal ? IPAddress.Parse(host) : null));
    }

    [TestCase("", "地址")]
    [TestCase(":38384", "地址")]
    [TestCase("localhost:0", "端口")]
    [TestCase("localhost:65536", "端口")]
    [TestCase("localhost:+1", "端口")]
    [TestCase("localhost: 1", "端口")]
    [TestCase("localhost:", "端口")]
    [TestCase("https://localhost:38384", "IPv4")]
    [TestCase("localhost/path", "IPv4")]
    [TestCase("foo..bar", "IPv4")]
    [TestCase("foo_bar", "IPv4")]
    [TestCase("-foo.test", "IPv4")]
    [TestCase("300.2.3.4", "IPv4")]
    [TestCase("127.1", "IPv4")]
    [TestCase("[::1]:38384", "IPv4")]
    public void RejectsInvalidInputWithChineseFeedback(string input, string messageFragment)
    {
        Assert.That(Parse(input, false)[2], Does.Contain(messageFragment));
    }

    [Test]
    public void ResolvingUsesFirstIpv4AndOpensTheExistingTransport()
    {
        var lookup = new TaskCompletionSource<IPAddress[]>();
        using var client = CreateClient(host =>
        {
            Assert.That(host, Is.EqualTo("example.test"));
            return lookup.Task;
        }, registerTransport: true);
        Begin(client, "example.test:38385");
        Poll(client, 1);
        Assert.That(State(client), Is.EqualTo("Connecting"));
        lookup.SetResult(new[] { IPAddress.IPv6Loopback, IPAddress.Loopback, IPAddress.Parse("192.0.2.1") });
        LogAssert.Expect(LogType.Log, "[LAN client] joining adapter=lan route=127.0.0.1:38385 discovered=False");
        Poll(client, 2);
        Assert.That(State(client), Is.EqualTo("Connecting"));
    }

    [TestCase("failure", "域名解析失败")]
    [TestCase("timeout", "域名解析超时")]
    [TestCase("ipv6", "没有可用的 IPv4 地址")]
    public void ResolutionFailureReturnsToIdleAndPermitsRetry(string outcome, string feedback)
    {
        var lookup = new TaskCompletionSource<IPAddress[]>();
        var retry = new TaskCompletionSource<IPAddress[]>();
        using var client = CreateClient(host => host == "retry.test" ? retry.Task : lookup.Task);
        Begin(client, "example.test");
        if (outcome == "failure")
            lookup.SetException(new SocketException((int)SocketError.HostNotFound));
        if (outcome == "ipv6")
            lookup.SetResult(new[] { IPAddress.IPv6Loopback });
        LogAssert.Expect(LogType.Log, $"[LAN client] returned reason={feedback} preAdmissionLobby=0");
        Poll(client, outcome == "timeout" ? 30 : 1);
        Assert.That(State(client), Is.EqualTo("Idle"));

        Begin(client, "retry.test", 31);
        if (outcome == "timeout")
            lookup.SetResult(new[] { IPAddress.Loopback });
        Poll(client, 32);
        Assert.That(State(client), Is.EqualTo("Connecting"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void EndingAttemptBeforeDnsCompletesDropsLateResult(bool closePage)
    {
        var lookup = new TaskCompletionSource<IPAddress[]>();
        using var client = CreateClient(_ => lookup.Task);
        Begin(client, "example.test");
        if (closePage)
            client.Dispose();
        else
            client.GetType().GetMethod("Cancel", Instance).Invoke(client, new object[] { "已取消加入" });
        lookup.SetResult(new[] { IPAddress.Loopback });
        Poll(client, 1);
        Assert.That(State(client), Is.EqualTo("Idle"));
        Assert.That(client.GetType().GetField("link", Instance).GetValue(client), Is.Null);
    }

    [Test]
    public void NewDirectRequestReplacesPendingDns()
    {
        var old = new TaskCompletionSource<IPAddress[]>();
        using var client = CreateClient(_ => old.Task, registerTransport: true);
        Begin(client, "old.test:38386");
        LogAssert.Expect(LogType.Log, "[LAN client] joining adapter=lan route=127.0.0.1:38385 discovered=False");
        Begin(client, "127.0.0.1:38385", 1);
        var link = client.GetType().GetField("link", Instance);
        var replacement = link.GetValue(client);
        Assert.That(replacement, Is.Not.Null);

        old.SetResult(new[] { IPAddress.Loopback });
        Poll(client, 2);
        Assert.That(State(client), Is.EqualTo("Connecting"));
        Assert.That(link.GetValue(client), Is.SameAs(replacement));
    }

    private static IDisposable CreateClient(Func<string, Task<IPAddress[]>> resolve, bool registerTransport = false)
    {
        var adapterType = MenuType("JoinAdapters");
        var adapters = Activator.CreateInstance(adapterType, nonPublic: true);
        if (registerTransport)
        {
            var connect = MenuType("LanTransport").GetMethod("Connect", Static);
            var open = connect.CreateDelegate(typeof(Func<,>).MakeGenericType(typeof(string), connect.ReturnType));
            adapterType.GetMethod("Register", Instance).Invoke(adapters, new object[] { "lan", open });
        }
        return (IDisposable)MenuType("LobbyClient").GetConstructors(Instance)[0].Invoke(new object[] { adapters, resolve });
    }

    private static void Begin(IDisposable client, string input, double now = 0)
    {
        var address = Parse(input, true)[1];
        client.GetType().GetMethod("BeginDirect", Instance).Invoke(client, new[] { address, (object)now });
    }

    private static void Poll(IDisposable client, double now) =>
        client.GetType().GetMethod("Poll", Instance).Invoke(client, new object[] { now });

    private static string State(IDisposable client) =>
        client.GetType().GetProperty("State", Instance).GetValue(client).ToString();
}
