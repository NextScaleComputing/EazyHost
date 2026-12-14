using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;

namespace EazyHost.Web.Services;

public record GuacSessionTicket(
    Guid VmId,
    string UserId,
    bool IsVmConnect,
    string Hostname,
    int Port,
    string Username,
    string Password,
    string? Domain,
    string? VmGuid,
    int Width,
    int Height,
    DateTime ExpiresAt);

public class GuacamoleProxyService
{
    private readonly IConfiguration _config;
    private readonly ILogger<GuacamoleProxyService> _logger;
    private readonly ConcurrentDictionary<string, GuacSessionTicket> _tickets = new();

    public GuacamoleProxyService(IConfiguration config, ILogger<GuacamoleProxyService> logger)
    {
        _config = config;
        _logger = logger;
    }

    public string IssueTicket(GuacSessionTicket ticket)
    {
        CleanupExpired();
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .Replace("+", "-").Replace("/", "_").TrimEnd('=');
        _tickets[token] = ticket;
        return token;
    }

    public GuacSessionTicket? ConsumeTicket(string token, Guid vmId, string userId)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        if (!_tickets.TryRemove(token, out var ticket)) return null;
        if (ticket.ExpiresAt < DateTime.UtcNow || ticket.VmId != vmId || ticket.UserId != userId)
            return null;
        return ticket;
    }

    public async Task ProxyAsync(WebSocket browserWs, GuacSessionTicket ticket, CancellationToken ct)
    {
        var guacdHost = _config["Guacd:Host"] ?? "guacd";
        var guacdPort = _config.GetValue<int>("Guacd:Port", 4822);

        using var tcp = new TcpClient();
        await tcp.ConnectAsync(guacdHost, guacdPort, ct);
        await using var stream = tcp.GetStream();

        var reader = new GuacStreamReader(stream);
        await SendInstructionAsync(stream, ct, "select", "rdp");

        var argsInstr = await reader.ReadInstructionAsync(ct);
        if (argsInstr == null || argsInstr.Count == 0 || argsInstr[0] != "args")
            throw new InvalidOperationException($"Unexpected guacd response during handshake: {argsInstr?.FirstOrDefault() ?? "EOF"}");

        await SendInstructionAsync(stream, ct, "size", ticket.Width.ToString(), ticket.Height.ToString(), "96");
        await SendInstructionAsync(stream, ct, "audio");
        await SendInstructionAsync(stream, ct, "video");
        await SendInstructionAsync(stream, ct, "image", "image/png", "image/jpeg", "image/webp");

        var connectParams = BuildConnectArgs(argsInstr.Skip(1), ticket);
        await SendInstructionAsync(stream, ct, connectParams);

        var readyInstr = await reader.ReadInstructionAsync(ct);
        if (readyInstr == null || readyInstr.Count == 0 || readyInstr[0] != "ready")
            throw new InvalidOperationException($"guacd rejected connection: {string.Join(" ", readyInstr ?? new List<string>())}");

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var t1 = PumpGuacdToBrowserAsync(reader, browserWs, linkedCts.Token);
        var t2 = PumpBrowserToGuacdAsync(browserWs, stream, linkedCts.Token);
        await Task.WhenAny(t1, t2);
        linkedCts.Cancel();
    }

    private static string[] BuildConnectArgs(IEnumerable<string> argNames, GuacSessionTicket t)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["hostname"] = t.Hostname,
            ["port"] = t.Port.ToString(),
            ["username"] = t.Username,
            ["password"] = t.Password,
            ["domain"] = t.Domain ?? string.Empty,
            ["security"] = t.IsVmConnect ? "vmconnect" : "any",
            ["preconnection-blob"] = t.IsVmConnect ? (t.VmGuid ?? string.Empty) : string.Empty,
            ["ignore-cert"] = "true",
            ["width"] = t.Width.ToString(),
            ["height"] = t.Height.ToString(),
            ["dpi"] = "96",
            ["resize-method"] = "display-update",
            ["enable-wallpaper"] = "true",
            ["enable-font-smoothing"] = "true"
        };

        var result = new List<string> { "connect" };
        foreach (var name in argNames)
            result.Add(values.TryGetValue(name, out var val) ? val : string.Empty);
        return result.ToArray();
    }

    private static async Task PumpGuacdToBrowserAsync(GuacStreamReader reader, WebSocket ws, CancellationToken ct)
    {
        try
        {
            while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                var raw = await reader.ReadRawInstructionAsync(ct);
                if (raw == null) break;
                var bytes = Encoding.UTF8.GetBytes(raw);
                await ws.SendAsync(bytes, WebSocketMessageType.Text, true, ct);
            }
        }
        catch { /* connection closed */ }
    }

    private static async Task PumpBrowserToGuacdAsync(WebSocket ws, NetworkStream stream, CancellationToken ct)
    {
        var buffer = new byte[16 * 1024];
        using var ms = new MemoryStream();
        try
        {
            while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                ms.SetLength(0);
                WebSocketReceiveResult result;
                do
                {
                    result = await ws.ReceiveAsync(buffer, ct);
                    if (result.MessageType == WebSocketMessageType.Close) return;
                    if (result.Count > 0) ms.Write(buffer, 0, result.Count);
                } while (!result.EndOfMessage);

                if (ms.Length > 0)
                {
                    await stream.WriteAsync(ms.GetBuffer().AsMemory(0, (int)ms.Length), ct);
                    await stream.FlushAsync(ct);
                }
            }
        }
        catch { /* connection closed */ }
    }

    private static async Task SendInstructionAsync(NetworkStream stream, CancellationToken ct, params string[] elements)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < elements.Length; i++)
        {
            if (i > 0) sb.Append(',');
            var el = elements[i] ?? string.Empty;
            sb.Append(el.EnumerateRunes().Count()).Append('.').Append(el);
        }
        sb.Append(';');
        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        await stream.WriteAsync(bytes, ct);
        await stream.FlushAsync(ct);
    }

    private void CleanupExpired()
    {
        var now = DateTime.UtcNow;
        foreach (var kv in _tickets)
        {
            if (kv.Value.ExpiresAt < now) _tickets.TryRemove(kv.Key, out _);
        }
    }

    private sealed class GuacStreamReader
    {
        private readonly StreamReader _reader;
        private readonly char[] _buf = new char[16384];
        private int _pos;
        private int _len;

        public GuacStreamReader(NetworkStream stream)
        {
            _reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 16384, leaveOpen: true);
        }

        public async Task<List<string>?> ReadInstructionAsync(CancellationToken ct)
        {
            var elements = new List<string>();
            while (true)
            {
                var len = await ReadLengthAsync(ct);
                if (len < 0) return null;

                var val = await ReadRunesAsync(len, ct);
                if (val == null) return null;
                elements.Add(val);

                var sep = await ReadCharAsync(ct);
                if (sep == ';') return elements;
                if (sep != ',') return null;
            }
        }

        public async Task<string?> ReadRawInstructionAsync(CancellationToken ct)
        {
            var sb = new StringBuilder(256);
            while (true)
            {
                var lenStr = await ReadLengthStringAsync(ct);
                if (lenStr == null || !int.TryParse(lenStr, out var len)) return null;
                sb.Append(lenStr).Append('.');

                var val = await ReadRunesAsync(len, ct);
                if (val == null) return null;
                sb.Append(val);

                var sep = await ReadCharAsync(ct);
                if (sep < 0) return null;
                sb.Append((char)sep);
                if (sep == ';') return sb.ToString();
                if (sep != ',') return null;
            }
        }

        private async Task<int> ReadLengthAsync(CancellationToken ct)
        {
            var s = await ReadLengthStringAsync(ct);
            return s != null && int.TryParse(s, out var n) ? n : -1;
        }

        private async Task<string?> ReadLengthStringAsync(CancellationToken ct)
        {
            var sb = new StringBuilder(8);
            while (true)
            {
                var ch = await ReadCharAsync(ct);
                if (ch < 0) return null;
                if (ch == '.') return sb.ToString();
                sb.Append((char)ch);
            }
        }

        private async Task<string?> ReadRunesAsync(int runeCount, CancellationToken ct)
        {
            if (runeCount == 0) return string.Empty;
            var sb = new StringBuilder(runeCount);
            for (var i = 0; i < runeCount; i++)
            {
                var ch = await ReadCharAsync(ct);
                if (ch < 0) return null;
                var c = (char)ch;
                sb.Append(c);
                if (char.IsHighSurrogate(c))
                {
                    var low = await ReadCharAsync(ct);
                    if (low < 0) return null;
                    sb.Append((char)low);
                }
            }
            return sb.ToString();
        }

        private async ValueTask<int> ReadCharAsync(CancellationToken ct)
        {
            if (_pos < _len) return _buf[_pos++];
            _len = await _reader.ReadAsync(_buf.AsMemory(), ct);
            _pos = 0;
            return _len == 0 ? -1 : _buf[_pos++];
        }
    }
}
