using System.Diagnostics;
using System.Net.WebSockets;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Xunit;

public class RelaySmokeTests : IDisposable
{
    private readonly Process _relay;
    private readonly int _port;
    private const string Token = "test-token";

    public RelaySmokeTests()
    {
        var relayDll = Environment.GetEnvironmentVariable("RELAY_DLL")
            ?? throw new InvalidOperationException("Set RELAY_DLL to the built ZWCollab.Relay.dll path.");
        _port = FreePort();
        var psi = new ProcessStartInfo("dotnet", $"\"{relayDll}\"")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        psi.Environment["ZWCOLLAB_TOKEN"] = Token;
        psi.Environment["ZWCOLLAB_URL"] = $"http://127.0.0.1:{_port}";
        psi.Environment["ZWCOLLAB_LOCK_TTL"] = "1";
        psi.Environment["ZWCOLLAB_SWEEP_MS"] = "200";
        _relay = Process.Start(psi)!;
        WaitForPort(_port, TimeSpan.FromSeconds(15));
    }

    [Fact]
    public async Task FullFlow_AuthJoinLockOpUnlockExpiry()
    {
        using var a = await Connect(_port, Token, "PC-A");
        using var b = await Connect(_port, Token, "PC-B");

        Assert.True(await ReceiveType(a) == "welcome", "A did not get welcome");
        Assert.True(await ReceiveType(b) == "welcome", "B did not get welcome");

        using var bad = new ClientWebSocket();
        await bad.ConnectAsync(new Uri($"ws://127.0.0.1:{_port}/ws"), CancellationToken.None);
        await Send(bad, new { type = "hello", token = "wrong", machine = "PC-X" });
        Assert.True(await ReceiveType(bad) == "error", "bad token did not get error");

        await Send(a, new { type = "join", doc = "doc1" });
        await Send(b, new { type = "join", doc = "doc1" });
        // peer-joined is broadcast to everyone except the joiner, so only A sees it
        Assert.True(await ReceiveType(a) == "peer-joined", "A expected peer-joined");

        await Send(a, new { type = "lock", doc = "doc1", from = "PC-A",
                            payload = new { handle = "1A3", ttl = 30, token = "tokA" } });
        var lockMsg = await ExpectType(b, "lock");
        Assert.True(lockMsg.GetProperty("payload").GetProperty("handle").GetString() == "1A3");

        await Send(b, new { type = "lock", doc = "doc1", from = "PC-B",
                            payload = new { handle = "1A3", ttl = 30, token = "tokB" } });
        Assert.True(await ExpectType(b, "deny") != null, "B expected deny");

        await Send(a, new { type = "op", doc = "doc1", from = "PC-A",
                            payload = new { seq = 1, op = "add", lid = "L1", etype = "Line" } });
        var op = await ExpectType(b, "op");
        Assert.True(op.GetProperty("payload").GetProperty("op").GetString() == "add");

        await Send(a, new { type = "unlock", doc = "doc1", from = "PC-A",
                            payload = new { handle = "1A3", token = "tokA" } });
        Assert.True(await ExpectType(b, "unlock") != null, "B expected unlock");

        await Send(a, new { type = "lock", doc = "doc1", from = "PC-A",
                            payload = new { handle = "2B4", ttl = 1, token = "tokA" } });
        await Receive(b);
        var expired = await ExpectType(b, "lock-expired", TimeSpan.FromSeconds(5));
        Assert.True(expired.GetProperty("payload").GetProperty("handle").GetString() == "2B4");
    }

    private static async Task<string> ReceiveType(WebSocket ws, TimeSpan? timeout = null)
        => (await Receive(ws, timeout)).GetProperty("type").GetString()!;

    private static async Task<JsonElement> ExpectType(WebSocket ws, string type, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
        while (DateTime.UtcNow < deadline)
        {
            var msg = await Receive(ws, deadline - DateTime.UtcNow);
            if (msg.GetProperty("type").GetString() == type) return msg;
        }
        throw new TimeoutException($"Expected '{type}' not received.");
    }


    private static async Task<ClientWebSocket> Connect(int port, string token, string machine)
    {
        var ws = new ClientWebSocket();
        await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/ws"), CancellationToken.None);
        await Send(ws, new { type = "hello", token, machine });
        return ws;
    }

    private static async Task Send(WebSocket ws, object msg)
    {
        var b = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(msg));
        await ws.SendAsync(b, WebSocketMessageType.Text, true, CancellationToken.None);
    }

    private static async Task<JsonElement> Receive(WebSocket ws, TimeSpan? timeout = null)
    {
        using var cts = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(5));
        var buf = new byte[64 * 1024];
        var sb = new StringBuilder();
        WebSocketReceiveResult r;
        do
        {
            r = await ws.ReceiveAsync(buf, cts.Token);
            sb.Append(Encoding.UTF8.GetString(buf, 0, r.Count));
        } while (!r.EndOfMessage);
        return JsonSerializer.Deserialize<JsonElement>(sb.ToString());
    }

    private static int FreePort()
    {
        var l = new TcpListener(System.Net.IPAddress.Loopback, 0);
        l.Start();
        var port = ((System.Net.IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private static void WaitForPort(int port, TimeSpan t)
    {
        var deadline = DateTime.UtcNow + t;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                using var c = new TcpClient();
                c.Connect(System.Net.IPAddress.Loopback, port);
                return;
            }
            catch { Thread.Sleep(200); }
        }
        throw new TimeoutException($"Relay did not start on port {port}.");
    }

    public void Dispose()
    {
        try { _relay.Kill(entireProcessTree: true); } catch { }
        _relay.Dispose();
    }
}
