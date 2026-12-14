using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using BnbEmu.Server.Configuration;
using BnbEmu.Server.Data;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace BnbEmu.Server.Gm;

/// <summary>
/// GM 控制台 HTTP 服务（对照原 gm/GmHttpServer.kt）。
///
/// 选型：用标准库 <see cref="HttpListener"/>，不引入 ASP.NET Core——
/// 本项目是单 Server 控制台程序（Microsoft.NET.Sdk + Hosting），
/// GM 只有十余个固定路由 + 一张静态页，HttpListener 零额外包引用即可满足，
/// 与原版用 JDK 内置 jdk.httpserver 的取舍一致；上 ASP.NET Core 需改 Sdk/引框架包，
/// 对这点路由属于重型框架做轻量事情。并发上限 4（与原版固定线程池一致）。
///
/// 鉴权与绑定规则与原版一致：
/// - 配置 gm.enabled=false（默认）不启动；
/// - 默认绑 127.0.0.1，公网访问走 SSH 隧道；
/// - 绑非本机地址且未设 gm.token 时拒绝启动（不裸奔）；
/// - 设了 token 后所有 /api/ 请求须带 X-GM-Token 头（或 ?token= 查询参数，兼容前端 fetch）。
/// 静态页为 data/gm/index.html（原 classpath /gm/index.html），经 DataResource 定位。
/// 日志不记 token、不记请求 URL 查询串、不记请求体。
/// 与原版的差异仅在装配：原 object 全局单例改为构造注入实例。
/// </summary>
public sealed class GmHttpServer : IDisposable
{
    /// <summary>请求体上限（防异常大包拖垮 GM 线程；原版无上限，此处收紧）。</summary>
    private const int MaxRequestBodyBytes = 1024 * 1024;

    private readonly GmService _service;
    private readonly GmShopService? _shopService;
    private readonly GmShopImages _shopImages;
    private readonly Func<byte[]?> _indexHtmlLoader;
    private readonly ILogger _logger;
    private readonly object _gate = new();
    private HttpListener? _listener;
    private CancellationTokenSource? _stopSource;
    private int _actualPort = -1;

    /// <param name="service">GM 业务层（构造注入）。</param>
    /// <param name="indexHtmlLoader">静态页字节加载器（缺省读 data/gm/index.html；测试可注入）。</param>
    /// <param name="logger">日志（可空）。</param>
    /// <param name="shopService">商城维护业务层（可空，空时 /api/shop/* 返回 404）。</param>
    /// <param name="shopImages">商城物品图片接入位（缺省读 data/gm/images/，无图占位 SVG）。</param>
    public GmHttpServer(
        GmService service,
        Func<byte[]?>? indexHtmlLoader = null,
        ILogger<GmHttpServer>? logger = null,
        GmShopService? shopService = null,
        GmShopImages? shopImages = null)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _indexHtmlLoader = indexHtmlLoader ?? LoadIndexHtml;
        _logger = logger ?? NullLogger<GmHttpServer>.Instance;
        _shopService = shopService;
        _shopImages = shopImages ?? new GmShopImages();
    }

    /// <summary>实际监听端口（未启动为 -1；配置 port=0 时为系统分配端口）。</summary>
    public int ActualPort
    {
        get
        {
            lock (_gate)
            {
                return _listener is null ? -1 : _actualPort;
            }
        }
    }

    public bool Running
    {
        get
        {
            lock (_gate)
            {
                return _listener is not null;
            }
        }
    }

    /// <summary>按配置启动；已在运行返回 true，未启用/公网无 token/绑定失败返回 false（与原版一致）。</summary>
    public bool Start(GmConfig config)
    {
        lock (_gate)
        {
            if (_listener is not null)
            {
                return true;
            }

            if (!config.Enabled)
            {
                _logger.LogInformation("[GM] 控制台未启用（Config.yaml gm.enabled=false）");
                return false;
            }

            var loopback = config.Host is "127.0.0.1" or "::1"
                           || string.Equals(config.Host, "localhost", StringComparison.OrdinalIgnoreCase);
            if (!loopback && string.IsNullOrWhiteSpace(config.Token))
            {
                _logger.LogError(
                    "[GM] 拒绝启动：绑定非本机地址 {Host} 必须先在 Config.yaml 设置 gm.token",
                    config.Host);
                return false;
            }

            try
            {
                // HttpListener 不支持 port=0 自动分配，手动探一个空闲端口（测试常用）。
                var port = config.Port == 0 ? FindFreePort() : config.Port;
                var listener = new HttpListener();
                listener.Prefixes.Add(BuildPrefix(config.Host, port));
                listener.Start();
                _listener = listener;
                _actualPort = port;
                _stopSource = new CancellationTokenSource();
                var token = config.Token;
                var stopToken = _stopSource.Token;
                _ = Task.Run(() => AcceptLoopAsync(listener, token, stopToken));
                _logger.LogInformation(
                    "[GM] 控制台已启动: http://{Host}:{Port}{Auth}",
                    config.Host, port,
                    string.IsNullOrWhiteSpace(token) ? "（无 token，仅本机）" : "（token 鉴权）");
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError("[GM] 无法绑定 {Host}:{Port}: {Message}", config.Host, config.Port, ex.Message);
                _listener = null;
                _actualPort = -1;
                return false;
            }
        }
    }

    /// <summary>停止监听并释放端口；幂等。</summary>
    public void Stop()
    {
        HttpListener? listener;
        lock (_gate)
        {
            listener = _listener;
            _listener = null;
            _actualPort = -1;
            _stopSource?.Cancel();
            _stopSource?.Dispose();
            _stopSource = null;
        }

        if (listener is not null)
        {
            try
            {
                listener.Stop();
            }
            catch (Exception ex)
            {
                _logger.LogWarning("[GM] 停止监听异常：{Message}", ex.Message);
            }

            listener.Close();
        }
    }

    public void Dispose() => Stop();

    private static string BuildPrefix(string host, int port) => host switch
    {
        // HttpListener 通配绑定写法：0.0.0.0/:: 对应 +，IPv6 字面量需方括号。
        "0.0.0.0" or "::" or "*" or "+" => $"http://+:{port}/",
        _ when host.Contains(':') => $"http://[{host}]:{port}/",
        _ => $"http://{host}:{port}/",
    };

    private static int FindFreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    private static byte[]? LoadIndexHtml()
    {
        try
        {
            // 原 classpath /gm/index.html 在目标布局为 data/gm/index.html，
            // DataResource 的旧语义映射会把 "gm/index.html" 解析到根/data/gm/index.html。
            return DataResource.Bytes("gm/index.html");
        }
        catch (Exception)
        {
            return null;
        }
    }

    private async Task AcceptLoopAsync(HttpListener listener, string token, CancellationToken stopToken)
    {
        // 并发处理上限 4，与原版固定线程池一致；超出的请求在监听队列等待。
        using var slots = new SemaphoreSlim(4);
        while (!stopToken.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (Exception) when (stopToken.IsCancellationRequested || !listener.IsListening)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning("[GM] 接受请求异常：{Message}", ex.Message);
                continue;
            }

            await slots.WaitAsync(stopToken).ConfigureAwait(false);
            _ = Task.Run(() =>
            {
                try
                {
                    Handle(context, token);
                }
                finally
                {
                    slots.Release();
                }
            });
        }
    }

    private void Handle(HttpListenerContext context, string token)
    {
        var path = context.Request.Url?.AbsolutePath ?? "/";
        try
        {
            // 与原版上下文划分一致：/api/ 前缀走 API，其余走静态页根处理（非 "/" 一律 404）。
            if (path.StartsWith("/api/", StringComparison.Ordinal))
            {
                HandleApi(context, token, path);
            }
            else
            {
                HandleRoot(context, path);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[GM] 请求处理异常：{Message}", ex.Message);
            TrySendJson(context, 500, ErrorBody(ex.Message));
        }
        finally
        {
            try
            {
                context.Response.Close();
            }
            catch (Exception)
            {
                // 客户端已断开时关闭响应可能抛异常，无需处理。
            }
        }
    }

    private void HandleRoot(HttpListenerContext context, string path)
    {
        if (path != "/")
        {
            SendText(context, 404, "text/plain; charset=utf-8", "Not Found");
            return;
        }

        if (!string.Equals(context.Request.HttpMethod, "GET", StringComparison.OrdinalIgnoreCase))
        {
            SendText(context, 405, "text/plain; charset=utf-8", "Method Not Allowed");
            return;
        }

        var html = _indexHtmlLoader();
        if (html is null)
        {
            SendText(context, 500, "text/plain; charset=utf-8", "Missing /gm/index.html resource");
            return;
        }

        context.Response.ContentType = "text/html; charset=utf-8";
        context.Response.Headers["Cache-Control"] = "no-store";
        context.Response.StatusCode = 200;
        context.Response.ContentLength64 = html.Length;
        context.Response.OutputStream.Write(html, 0, html.Length);
    }

    private void HandleApi(HttpListenerContext context, string token, string path)
    {
        try
        {
            var query = ParseQuery(context.Request.Url?.Query);
            if (!Authorized(context, token, query))
            {
                SendJson(context, 401, ErrorBody("未授权：缺少或错误的 X-GM-Token"));
                return;
            }

            var method = context.Request.HttpMethod.ToUpperInvariant();

            // 商城物品图片走二进制响应（真实图标 PNG 或占位 SVG），鉴权与 /api/ 一致，
            // 前端 img 标签以 ?token= 兼容（带不了自定义头）。
            if (method == "GET" && path == "/api/shop/image")
            {
                var image = _shopImages.GetImage(
                    QueryInt(query, "itemId", 0),
                    QueryInt(query, "origProdId", 0),
                    QueryInt(query, "cat", -1));
                context.Response.ContentType = image.ContentType;
                // 真实图标可缓存一天；占位图不缓存，套图后立即生效。
                context.Response.Headers["Cache-Control"] =
                    image.IsRealIcon ? "private, max-age=86400" : "no-store";
                context.Response.StatusCode = 200;
                context.Response.ContentLength64 = image.Bytes.Length;
                context.Response.OutputStream.Write(image.Bytes, 0, image.Bytes.Length);
                return;
            }

            var body = method == "POST"
                ? GmJson.ParseObject(ReadBody(context))
                : new Dictionary<string, object?>();

            object? result = (method, path) switch
            {
                ("GET", "/api/status") => _service.GetStatus(),
                ("GET", "/api/accounts") => new Dictionary<string, object?>
                {
                    ["ok"] = true,
                    ["accounts"] = _service.ListAccounts(),
                },
                ("GET", "/api/account") => _service.GetAccountDetail(
                    query.TryGetValue("key", out var key) ? key : ""),
                ("POST", "/api/account/gold") => _service.SetGold(
                    GmJson.Str(body, "accountKey"), GmJson.IntVal(body, "gold", 3_000_000)),
                ("POST", "/api/account/level") => _service.SetLevel(
                    GmJson.Str(body, "accountKey"),
                    GmJson.IntVal(body, "level", 1),
                    GmJson.IntVal(body, "expRemainder", 0)),
                ("POST", "/api/account/cash") => _service.SetCash(
                    GmJson.Str(body, "accountKey"), GmJson.IntVal(body, "cash", 0)),
                ("POST", "/api/account/character") => _service.SetCharacter(
                    GmJson.Str(body, "accountKey"), GmJson.IntVal(body, "bomber", 0)),
                ("POST", "/api/account/item/count") => _service.SetItemCount(
                    GmJson.Str(body, "accountKey"),
                    GmJson.IntVal(body, "itemId", 0),
                    GmJson.IntVal(body, "count", 1)),
                ("POST", "/api/account/equip") => _service.EquipItem(
                    GmJson.Str(body, "accountKey"),
                    GmJson.IntVal(body, "itemId", 0),
                    NullableInt(body, "equipSlot")),
                ("POST", "/api/account/unequip") => _service.UnequipItem(
                    GmJson.Str(body, "accountKey"),
                    GmJson.IntVal(body, "itemId", 0)),
                ("POST", "/api/account/item/give") => _service.GiveItem(
                    GmJson.Str(body, "accountKey"),
                    GmJson.IntVal(body, "itemId", 0),
                    GmJson.IntVal(body, "count", 1),
                    GmJson.Str(body, "mode", "add")),
                ("POST", "/api/account/item/delete") => _service.DeleteItem(
                    GmJson.Str(body, "accountKey"), GmJson.IntVal(body, "itemId", 0)),
                ("POST", "/api/account/bag/clear") => _service.ClearBag(
                    GmJson.Str(body, "accountKey"), GmJson.BoolVal(body, "keepExpansion", true)),
                ("GET", "/api/items") => _service.SearchItems(
                    query.TryGetValue("q", out var q) ? q : "",
                    query.TryGetValue("cat", out var cat) && int.TryParse(cat, out var catValue) ? catValue : -1,
                    query.TryGetValue("shopOnly", out var shopOnly)
                        && string.Equals(shopOnly, "true", StringComparison.OrdinalIgnoreCase),
                    query.TryGetValue("page", out var page) && int.TryParse(page, out var pageValue) ? pageValue : 1,
                    query.TryGetValue("size", out var size) && int.TryParse(size, out var sizeValue) ? sizeValue : 50),
                ("GET", "/api/room") => _service.GetRoomState(),
                ("POST", "/api/room/notice") => _service.BroadcastNotice(GmJson.Str(body, "message")),
                // 商城维护（GmShopService 未注入时为 null → 404，与未启用一致）。
                ("GET", "/api/shop/categories") => _shopService?.GetCategories(),
                ("GET", "/api/shop/items") => _shopService?.ListItems(
                    QueryInt(query, "cat", -1),
                    query.TryGetValue("q", out var shopQ) ? shopQ : "",
                    query.TryGetValue("listed", out var listed) ? listed : "all",
                    query.TryGetValue("modifiedOnly", out var modifiedOnly)
                        && string.Equals(modifiedOnly, "true", StringComparison.OrdinalIgnoreCase),
                    QueryInt(query, "page", 1),
                    QueryInt(query, "size", 48)),
                ("POST", "/api/shop/item") => _shopService?.UpdateItem(
                    GmJson.IntVal(body, "origProdId", 0),
                    NullableInt(body, "price1"),
                    NullableInt(body, "price2"),
                    NullableBool(body, "listed")),
                ("POST", "/api/shop/item/reset") => _shopService?.ResetItem(
                    GmJson.IntVal(body, "origProdId", 0)),
                ("POST", "/api/shop/batch") => _shopService?.BatchUpdate(
                    IntList(body, "origProdIds"),
                    NullableInt(body, "price1"),
                    NullableInt(body, "price2"),
                    NullableBool(body, "listed")),
                ("POST", "/api/shop/reset") => _shopService?.ResetItems(
                    IntList(body, "origProdIds")),
                ("GET", "/api/shop/by-item") => _shopService?.ListByItemId(
                    QueryInt(query, "itemId", 0)),
                _ => null,
            };

            if (result is null)
            {
                SendJson(context, 404, ErrorBody($"Not Found: {method} {path}"));
            }
            else
            {
                SendJson(context, 200, result);
            }
        }
        catch (ArgumentException ex)
        {
            SendJson(context, 400, ErrorBody(ex.Message));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[GM] API 异常：{Message}", ex.Message);
            SendJson(context, 500, ErrorBody(ex.Message));
        }
    }

    private static int QueryInt(
        IReadOnlyDictionary<string, string> query, string key, int defaultValue) =>
        query.TryGetValue(key, out var raw) && int.TryParse(raw, out var value)
            ? value
            : defaultValue;

    // 可选整数字段：缺失/null 返回 null（商城改价未传字段保持现状），非整数抛 400。
    private static int? NullableInt(IReadOnlyDictionary<string, object?> body, string key)
    {
        if (!body.TryGetValue(key, out var value) || value is null)
        {
            return null;
        }

        return value switch
        {
            long l when l is >= int.MinValue and <= int.MaxValue => (int)l,
            int i => i,
            double d when d == Math.Truncate(d) && d is >= int.MinValue and <= int.MaxValue => (int)d,
            string s when int.TryParse(s.Trim(), out var parsed) => parsed,
            _ => throw new ArgumentException($"{key} 必须是整数"),
        };
    }

    private static bool? NullableBool(IReadOnlyDictionary<string, object?> body, string key)
    {
        if (!body.TryGetValue(key, out var value) || value is null)
        {
            return null;
        }

        return value switch
        {
            bool b => b,
            string s when bool.TryParse(s.Trim(), out var parsed) => parsed,
            _ => throw new ArgumentException($"{key} 必须是布尔值"),
        };
    }

    private static List<int> IntList(IReadOnlyDictionary<string, object?> body, string key)
    {
        if (!body.TryGetValue(key, out var value) || value is null)
        {
            return [];
        }

        if (value is not List<object?> list)
        {
            throw new ArgumentException($"{key} 必须是整数数组");
        }

        var result = new List<int>(list.Count);
        foreach (var element in list)
        {
            result.Add(element switch
            {
                long l when l is >= int.MinValue and <= int.MaxValue => (int)l,
                int i => i,
                double d when d == Math.Truncate(d) => (int)d,
                _ => throw new ArgumentException($"{key} 必须是整数数组"),
            });
        }

        return result;
    }

    private static bool Authorized(
        HttpListenerContext context, string token, IReadOnlyDictionary<string, string> query)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return true;
        }

        var provided = context.Request.Headers["X-GM-Token"]
                       ?? (query.TryGetValue("token", out var queryToken) ? queryToken : null);
        if (provided is null)
        {
            return false;
        }

        // 定长时间比较，避免按字节短路泄漏 token 前缀（对应原 MessageDigest.isEqual）。
        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(provided),
            Encoding.UTF8.GetBytes(token));
    }

    private static string ReadBody(HttpListenerContext context)
    {
        using var stream = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = context.Request.InputStream.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (stream.Length + read > MaxRequestBodyBytes)
            {
                throw new ArgumentException("请求体过大");
            }

            stream.Write(buffer, 0, read);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static Dictionary<string, string> ParseQuery(string? rawQuery)
    {
        var result = new Dictionary<string, string>();
        if (string.IsNullOrEmpty(rawQuery))
        {
            return result;
        }

        var query = rawQuery.StartsWith('?') ? rawQuery[1..] : rawQuery;
        foreach (var pair in query.Split('&'))
        {
            if (pair.Length == 0)
            {
                continue;
            }

            var eq = pair.IndexOf('=');
            if (eq >= 0)
            {
                result[Decode(pair[..eq])] = Decode(pair[(eq + 1)..]);
            }
            else
            {
                result[Decode(pair)] = "";
            }
        }

        return result;

        // URLDecoder 语义：+ 表示空格，%XX 为 UTF-8 字节。
        static string Decode(string value) =>
            Uri.UnescapeDataString(value.Replace('+', ' '));
    }

    private static Dictionary<string, object?> ErrorBody(string message) => new()
    {
        ["ok"] = false,
        ["error"] = message,
    };

    private void SendJson(HttpListenerContext context, int status, object? body) =>
        SendText(context, status, "application/json; charset=utf-8", GmJson.Stringify(body));

    private void TrySendJson(HttpListenerContext context, int status, object? body)
    {
        try
        {
            SendJson(context, status, body);
        }
        catch (Exception)
        {
            // 响应可能已部分发出或客户端已断开，无法再补发错误体。
        }
    }

    private static void SendText(
        HttpListenerContext context, int status, string contentType, string body)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        context.Response.ContentType = contentType;
        context.Response.Headers["Cache-Control"] = "no-store";
        context.Response.StatusCode = status;
        context.Response.ContentLength64 = bytes.Length;
        context.Response.OutputStream.Write(bytes, 0, bytes.Length);
    }
}
