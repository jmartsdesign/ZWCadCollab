using System;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using ZwSoft.ZwCAD.ApplicationServices;

namespace ZWCollab
{
    public class RelayClient : IDisposable
    {
        private ClientWebSocket _ws;
        private CancellationTokenSource _cts;
        private string _machine = Environment.MachineName;
        private Timer _pingTimer;

        public event Action<JObject> OpReceived;
        public event Action<string> PeerEvent;

        public bool IsConnected => _ws != null && _ws.State == WebSocketState.Open;

        public void ConnectFromConfig(Document doc)
        {
            var cfgPath = Path.Combine(AppContext.BaseDirectory, "relay.json");
            if (!File.Exists(cfgPath))
            {
                cfgPath = Path.Combine(Path.GetDirectoryName(typeof(RelayClient).Assembly.Location), "..", "..", "config", "relay.json");
            }
            if (!File.Exists(cfgPath)) { Msg(doc, "relay.json not found."); return; }
            var cfg = JObject.Parse(File.ReadAllText(cfgPath));
            ConnectAsync(cfg["url"].ToString(), cfg["token"].ToString(), doc).Wait();
        }

        public async Task ConnectAsync(string url, string token, Document doc)
        {
            var delay = 1000;
            while (true)
            {
                try
                {
                    _ws = new ClientWebSocket();
                    await _ws.ConnectAsync(new Uri(url + "?token=" + Uri.EscapeDataString(token)), CancellationToken.None);
                    _cts = new CancellationTokenSource();
                    _pingTimer = new Timer(async _ => await Ping(), null, 5000, 5000);
                    await SendRaw(new { type = "hello", token, machine = _machine });
                    _ = ReceiveLoop(_cts.Token);
                    Msg(doc, "Connected to relay " + url);
                    return;
                }
                catch (Exception ex)
                {
                    Msg(doc, $"Relay unreachable ({ex.Message}). Retry in {delay / 1000}s.");
                    await Task.Delay(delay);
                    delay = Math.Min(delay * 2, 30000);
                }
            }
        }

        private async Task ReceiveLoop(CancellationToken ct)
        {
            var buf = new byte[64 * 1024];
            try
            {
                while (!ct.IsCancellationRequested && _ws.State == WebSocketState.Open)
                {
                    var sb = new StringBuilder();
                    WebSocketReceiveResult r;
                    do
                    {
                        r = await _ws.ReceiveAsync(new ArraySegment<byte>(buf), ct);
                        sb.Append(Encoding.UTF8.GetString(buf, 0, r.Count));
                    } while (!r.EndOfMessage);
                    var msg = JObject.Parse(sb.ToString());
                    if (msg["type"]?.ToString() == "op") OpReceived?.Invoke(msg);
                    else PeerEvent?.Invoke(sb.ToString());
                }
            }
            catch { }
        }

        private async Task Ping()
        {
            try { await SendRaw(new { type = "ping" }); } catch { }
        }

        public Task SendOp(string doc, long seq, string op, string lid, string handle, string etype, object data)
            => SendRaw(new { type = "op", doc, from = _machine, ts = DateTime.UtcNow,
                             payload = new { seq, op, lid, handle, etype, data } });

        public Task SendJoin(string doc)
            => SendRaw(new { type = "join", doc });

        public Task SendLock(string doc, string handle, int ttl, string token, bool renew = false)
            => SendRaw(new { type = "lock", doc, from = _machine, renew,
                             payload = new { handle, ttl, token } });

        public Task SendUnlock(string doc, string handle, string token)
            => SendRaw(new { type = "unlock", doc, from = _machine,
                             payload = new { handle, token } });

        private async Task SendRaw(object msg)
        {
            if (!IsConnected) return;
            var bytes = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(msg));
            await _ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None);
        }

        private static void Msg(Document d, string m) => d?.Editor.WriteMessage("\n" + m + "\n");

        public void Dispose()
        {
            _cts?.Cancel();
            _pingTimer?.Dispose();
            _ws?.Dispose();
        }
    }
}
