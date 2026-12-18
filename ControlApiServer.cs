using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MirrorDevices;

public sealed record UiNode(int Uid, string Label, int X, int Y, string Bounds, bool Clickable);

public sealed class ControlApiServer : IDisposable
{
    private readonly Func<AdbClient?> _getAdb;
    private readonly Func<string?> _getSerial;
    private readonly HttpListener _listener = new();
    private readonly CancellationTokenSource _cts = new();
    private List<UiNode> _lastNodes = [];
    private Task? _loopTask;

    public int Port { get; }

    public ControlApiServer(int port, Func<AdbClient?> getAdb, Func<string?> getSerial)
    {
        Port = port;
        _getAdb = getAdb;
        _getSerial = getSerial;
        _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
    }

    public void Start()
    {
        _listener.Start();
        _loopTask = Task.Run(() => AcceptLoopAsync(_cts.Token), _cts.Token);
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var ctx = await _listener.GetContextAsync();
                _ = Task.Run(() => HandleRequestAsync(ctx, ct), ct);
            }
            catch
            {
                if (ct.IsCancellationRequested) break;
            }
        }
    }

    private async Task HandleRequestAsync(HttpListenerContext ctx, CancellationToken ct)
    {
        try
        {
            var path = ctx.Request.Url?.AbsolutePath.TrimEnd('/').ToLowerInvariant() ?? "";
            var adb = _getAdb();
            var serial = _getSerial();

            if (path == "/status")
            {
                await WriteJsonAsync(ctx, new { ok = true, connected = serial is not null, serial, port = Port });
                return;
            }

            if (adb is null || string.IsNullOrEmpty(serial))
            {
                await WriteJsonAsync(ctx, new { ok = false, error = "No connected device" }, 400);
                return;
            }

            switch (path)
            {
                case "/snapshot":
                {
                    var xml = await adb.DumpUiXmlAsync(serial, ct);
                    _lastNodes = ParseUiNodes(xml);
                    await WriteJsonAsync(ctx, new { ok = true, count = _lastNodes.Count, nodes = _lastNodes });
                    break;
                }
                case "/screenshot":
                {
                    var png = await adb.CaptureScreenshotPngAsync(serial, ct);
                    if (png is null)
                    {
                        await WriteJsonAsync(ctx, new { ok = false, error = "Capture failed" }, 500);
                        return;
                    }
                    ctx.Response.StatusCode = 200;
                    ctx.Response.ContentType = "image/png";
                    ctx.Response.ContentLength64 = png.Length;
                    await ctx.Response.OutputStream.WriteAsync(png, ct);
                    ctx.Response.Close();
                    break;
                }
                case "/click":
                {
                    using var doc = await ReadBodyJsonAsync(ctx, ct);
                    var (ok, x, y, err) = ResolveClickTarget(doc.RootElement);
                    if (!ok)
                    {
                        await WriteJsonAsync(ctx, new { ok = false, error = err }, 400);
                        return;
                    }
                    adb.SendTap(x, y);
                    await WriteJsonAsync(ctx, new { ok = true, x, y });
                    break;
                }
                case "/swipe":
                {
                    using var doc = await ReadBodyJsonAsync(ctx, ct);
                    var r = doc.RootElement;
                    var x1 = r.GetProperty("x1").GetInt32();
                    var y1 = r.GetProperty("y1").GetInt32();
                    var x2 = r.GetProperty("x2").GetInt32();
                    var y2 = r.GetProperty("y2").GetInt32();
                    var ms = r.TryGetProperty("ms", out var msEl) ? msEl.GetInt32() : 200;
                    adb.SendSwipe(x1, y1, x2, y2, ms);
                    await WriteJsonAsync(ctx, new { ok = true });
                    break;
                }
                case "/type":
                {
                    using var doc = await ReadBodyJsonAsync(ctx, ct);
                    var text = doc.RootElement.GetProperty("text").GetString() ?? "";
                    adb.SendText(text);
                    await WriteJsonAsync(ctx, new { ok = true });
                    break;
                }
                case "/key":
                {
                    using var doc = await ReadBodyJsonAsync(ctx, ct);
                    var keyCode = ResolveKeyCode(doc.RootElement);
                    adb.SendKeyEvent(keyCode);
                    await WriteJsonAsync(ctx, new { ok = true, keyCode });
                    break;
                }
                case "/launch":
                {
                    using var doc = await ReadBodyJsonAsync(ctx, ct);
                    var pkg = doc.RootElement.GetProperty("package").GetString() ?? "";
                    if (string.IsNullOrWhiteSpace(pkg))
                    {
                        await WriteJsonAsync(ctx, new { ok = false, error = "Missing package" }, 400);
                        return;
                    }
                    await adb.LaunchPackageAsync(serial, pkg, ct);
                    await WriteJsonAsync(ctx, new { ok = true, package = pkg });
                    break;
                }
                case "/batch":
                {
                    using var doc = await ReadBodyJsonAsync(ctx, ct);
                    var steps = doc.RootElement.GetProperty("steps");
                    var executed = 0;
                    foreach (var step in steps.EnumerateArray())
                    {
                        var action = step.GetProperty("action").GetString()?.ToLowerInvariant();
                        switch (action)
                        {
                            case "click":
                            {
                                var (ok, x, y, _) = ResolveClickTarget(step);
                                if (ok) adb.SendTap(x, y);
                                break;
                            }
                            case "swipe":
                            {
                                var ms = step.TryGetProperty("ms", out var m) ? m.GetInt32() : 200;
                                adb.SendSwipe(
                                    step.GetProperty("x1").GetInt32(),
                                    step.GetProperty("y1").GetInt32(),
                                    step.GetProperty("x2").GetInt32(),
                                    step.GetProperty("y2").GetInt32(),
                                    ms);
                                break;
                            }
                            case "key":
                                adb.SendKeyEvent(ResolveKeyCode(step));
                                break;
                            case "type":
                                adb.SendText(step.GetProperty("text").GetString() ?? "");
                                break;
                            case "wait":
                                await Task.Delay(Math.Clamp(step.GetProperty("ms").GetInt32(), 10, 10000), ct);
                                break;
                        }
                        executed++;
                    }
                    await WriteJsonAsync(ctx, new { ok = true, executed });
                    break;
                }
                default:
                    await WriteJsonAsync(ctx, new { ok = false, error = "Not found" }, 404);
                    break;
            }
        }
        catch (Exception ex)
        {
            try
            {
                await WriteJsonAsync(ctx, new { ok = false, error = ex.Message }, 500);
            }
            catch
            {
            }
        }
    }

    private (bool Ok, int X, int Y, string? Error) ResolveClickTarget(JsonElement el)
    {
        if (el.TryGetProperty("uid", out var uidEl))
        {
            var uid = uidEl.GetInt32();
            var node = _lastNodes.FirstOrDefault(n => n.Uid == uid);
            return node is not null ? (true, node.X, node.Y, null) : (false, 0, 0, $"uid {uid} not found");
        }

        if (el.TryGetProperty("text", out var textEl))
        {
            var query = textEl.GetString() ?? "";
            var node = _lastNodes.FirstOrDefault(n => n.Label.Contains(query, StringComparison.OrdinalIgnoreCase));
            return node is not null ? (true, node.X, node.Y, null) : (false, 0, 0, $"text '{query}' not found in last snapshot");
        }

        if (el.TryGetProperty("x", out var xEl) && el.TryGetProperty("y", out var yEl))
        {
            return (true, xEl.GetInt32(), yEl.GetInt32(), null);
        }

        return (false, 0, 0, "Provide uid, text, or x & y");
    }

    private static int ResolveKeyCode(JsonElement el)
    {
        if (el.TryGetProperty("keyCode", out var codeEl))
        {
            return codeEl.GetInt32();
        }
        var key = el.TryGetProperty("key", out var kEl) ? kEl.GetString()?.ToLowerInvariant() : "";
        return key switch
        {
            "home" => 3,
            "back" => 4,
            "enter" => 66,
            "backspace" => 67,
            "recents" => 187,
            "power" => 26,
            "vol_up" => 24,
            "vol_down" => 25,
            "tab" => 61,
            _ => 4
        };
    }

    public static List<UiNode> ParseUiNodes(string xml)
    {
        var nodes = new List<UiNode>();
        var uid = 1;
        var matches = Regex.Matches(xml, @"<node\b[^>]*>");
        foreach (Match m in matches)
        {
            var tag = m.Value;
            var text = ExtractAttr(tag, "text");
            var desc = ExtractAttr(tag, "content-desc");
            var label = !string.IsNullOrWhiteSpace(text) ? text : desc;
            if (string.IsNullOrWhiteSpace(label)) continue;

            var bounds = ExtractAttr(tag, "bounds");
            var bm = Regex.Match(bounds, @"\[(\d+),(\d+)\]\[(\d+),(\d+)\]");
            if (!bm.Success) continue;

            var x1 = int.Parse(bm.Groups[1].Value);
            var y1 = int.Parse(bm.Groups[2].Value);
            var x2 = int.Parse(bm.Groups[3].Value);
            var y2 = int.Parse(bm.Groups[4].Value);
            var clickable = ExtractAttr(tag, "clickable") == "true";

            var cleanLabel = WebUtility.HtmlDecode(label).Replace("\r", " ").Replace("\n", " | ").Trim();
            nodes.Add(new UiNode(uid++, cleanLabel, (x1 + x2) / 2, (y1 + y2) / 2, bounds, clickable));
        }
        return nodes;
    }

    private static string ExtractAttr(string tag, string name)
    {
        var m = Regex.Match(tag, $@"\b{name}=""([^""]*)""");
        return m.Success ? m.Groups[1].Value : "";
    }

    private static async Task<JsonDocument> ReadBodyJsonAsync(HttpListenerContext ctx, CancellationToken ct)
    {
        using var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
        var body = await reader.ReadToEndAsync(ct);
        return JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
    }

    private static async Task WriteJsonAsync(HttpListenerContext ctx, object payload, int statusCode = 200)
    {
        var json = JsonSerializer.Serialize(payload);
        var bytes = Encoding.UTF8.GetBytes(json);
        ctx.Response.StatusCode = statusCode;
        ctx.Response.ContentType = "application/json; charset=utf-8";
        ctx.Response.ContentLength64 = bytes.Length;
        await ctx.Response.OutputStream.WriteAsync(bytes);
        ctx.Response.Close();
    }

    public void Dispose()
    {
        _cts.Cancel();
        try
        {
            _listener.Stop();
            _listener.Close();
        }
        catch
        {
        }
        _cts.Dispose();
    }
}
