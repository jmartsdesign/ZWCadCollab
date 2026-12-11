using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

var token = Environment.GetEnvironmentVariable("ZWCOLLAB_TOKEN") ?? "change-me";
var lockTtl = int.Parse(Environment.GetEnvironmentVariable("ZWCOLLAB_LOCK_TTL") ?? "30");
var sweepMs = int.Parse(Environment.GetEnvironmentVariable("ZWCOLLAB_SWEEP_MS") ?? "5000");
var listenUrl = Environment.GetEnvironmentVariable("ZWCOLLAB_URL") ?? "http://0.0.0.0:8765";
using var registry = new LockRegistry(ttlSeconds: lockTtl, sweepMs: sweepMs);
var rooms = new ConcurrentDictionary<string, ConcurrentDictionary<WebSocket, byte>>();

registry.LockExpired += lease => _ = Broadcast(lease.Doc,
    new { type = "lock-expired", payload = new { handle = lease.Handle } });

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();
app.UseWebSockets();

app.Map("/ws", async (HttpContext ctx) =>
{
    if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
    using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
    string? doc = null;
    string machine = ctx.Connection.RemoteIpAddress?.ToString() ?? "?";
    var buf = new byte[64 * 1024];
    try
    {
        while (ws.State == WebSocketState.Open)
        {
            var sb = new StringBuilder();
            WebSocketReceiveResult r;
            do
            {
                r = await ws.ReceiveAsync(buf, ctx.RequestAborted);
                sb.Append(Encoding.UTF8.GetString(buf, 0, r.Count));
            } while (!r.EndOfMessage);

            var msg = JsonSerializer.Deserialize<JsonElement>(sb.ToString());
            var type = msg.GetProperty("type").GetString();
            switch (type)
            {
                case "hello":
                    if (msg.GetProperty("token").GetString() != token)
                    {
                        await Send(ws, new { type = "error", error = "auth" });
                        break;
                    }
                    if (msg.TryGetProperty("machine", out var m)) machine = m.GetString() ?? machine;
                    await Send(ws, new { type = "welcome", serverTime = DateTime.UtcNow });
                    break;

                case "join":
                    doc = msg.GetProperty("doc").GetString();
                    rooms.GetOrAdd(doc!, _ => new()).TryAdd(ws, 0);
                    await Broadcast(doc!, new { type = "peer-joined", from = machine }, ws);
                    break;

                case "op":
                case "presence":
                    if (doc != null)
                        await Broadcast(doc, JsonSerializer.Deserialize<JsonElement>(sb.ToString()), ws);
                    break;

                case "lock":
                {
                    var p = msg.GetProperty("payload");
                    var handle = p.GetProperty("handle").GetString()!;
                    var ttl = p.TryGetProperty("ttl", out var t) ? t.GetInt32() : 30;
                    var tk = p.GetProperty("token").GetString()!;
                    var renew = msg.TryGetProperty("renew", out var rn) && rn.GetBoolean();
                    var ok = renew
                        ? registry.Renew(doc!, handle, tk, ttl)
                        : registry.TryAcquire(doc!, handle, machine, tk, out _, ttl);
                    if (ok)
                    {
                        if (doc != null)
                            await Broadcast(doc, JsonSerializer.Deserialize<JsonElement>(sb.ToString()), ws);
                    }
                    else
                    {
                        await Send(ws, new { type = "deny", payload = new { handle, by = machine } });
                    }
                    break;
                }

                case "unlock":
                {
                    var u = msg.GetProperty("payload");
                    registry.Release(doc!, u.GetProperty("handle").GetString()!, u.GetProperty("token").GetString()!);
                    if (doc != null)
                        await Broadcast(doc, JsonSerializer.Deserialize<JsonElement>(sb.ToString()), ws);
                    break;
                }

                case "ping":
                    await Send(ws, new { type = "pong", serverTime = DateTime.UtcNow });
                    break;
            }
        }
    }
    catch { }
    finally
    {
        if (doc != null && rooms.TryGetValue(doc, out var set)) set.TryRemove(ws, out _);
    }
});

app.Run(listenUrl);

async Task Send(WebSocket ws, object msg)
{
    var b = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(msg));
    if (ws.State == WebSocketState.Open)
        await ws.SendAsync(b, WebSocketMessageType.Text, true, CancellationToken.None);
}

async Task Broadcast(string doc, object msg, WebSocket? exclude = null)
{
    if (!rooms.TryGetValue(doc, out var set)) return;
    var b = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(msg));
    foreach (var ws in set.Keys)
        if (ws != exclude && ws.State == WebSocketState.Open)
            await ws.SendAsync(b, WebSocketMessageType.Text, true, CancellationToken.None);
}
