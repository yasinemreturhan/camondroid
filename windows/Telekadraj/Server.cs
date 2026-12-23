using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.FileProviders;

namespace Telekadraj;

public sealed record ConnectRequest(string? Id, string? Name, string? Key, string? Token, string? Sdp);

/// <summary>HTTPS endpoint for phones: serves the browser client and exchanges one SDP offer/answer.</summary>
public sealed class Server(Store store, int port)
{
    readonly ConcurrentDictionary<string, TaskCompletionSource<string?>> _pending = new();
    WebApplication? _app;

    /// <summary>(request id, phone, sdp offer)</summary>
    public event Action<string, Phone, string>? Offer;

    public void Answer(string id, string? sdp)
    {
        if (_pending.TryRemove(id, out var t)) t.TrySetResult(sdp);
    }

    public async Task Start()
    {
        var b = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        b.Logging.ClearProviders();
        b.WebHost.UseKestrelHttpsConfiguration();
        b.WebHost.ConfigureKestrel(k =>
        {
            k.Limits.MaxRequestBodySize = 256 * 1024;
            k.Listen(IPAddress.Any, port, l =>
            {
                l.Protocols = HttpProtocols.Http1AndHttp2;
                l.UseHttps(store.Certificate);
            });
        });
        var app = _app = b.Build();
        var files = new PhysicalFileProvider(Path.Combine(AppContext.BaseDirectory, "web"));
        app.Use((c, next) =>
        {
            c.Response.Headers.CacheControl = "no-store";
            c.Response.Headers["X-Frame-Options"] = "DENY";
            c.Response.Headers["Referrer-Policy"] = "no-referrer";
            return next(c);
        });
        app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
        app.UseStaticFiles(new StaticFileOptions { FileProvider = files });
        app.MapPost("/api/connect", Connect);
        await app.StartAsync();
    }

    async Task<IResult> Connect(ConnectRequest r)
    {
        if (r.Id is not { Length: >= 8 and <= 64 } || r.Sdp is not { Length: > 0 }) return Results.BadRequest();
        var name = new string((r.Name ?? "").Where(c => !char.IsControl(c)).Take(40).ToArray()).Trim();
        if (name == "") name = "Phone";

        string? token = null;
        var phone = r.Token is { } t ? store.Authenticate(r.Id, t) : null;
        if (phone is null && r.Key is { } key && store.Pair(key, r.Id, name) is { } paired) (phone, token) = paired;
        if (phone is null) return Results.Json(new { error = "unpaired" }, statusCode: 401);

        var id = Guid.NewGuid().ToString("N");
        var wait = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = wait;
        Offer?.Invoke(id, phone, r.Sdp);
        try
        {
            var sdp = await wait.Task.WaitAsync(TimeSpan.FromSeconds(10));
            return sdp is null
                ? Results.Json(new { error = "full", token }, statusCode: 409)
                : Results.Json(new { sdp, token, pc = Environment.MachineName });
        }
        catch (TimeoutException) { return Results.Json(new { error = "timeout", token }, statusCode: 504); }
        finally { _pending.TryRemove(id, out _); }
    }

    public Task Stop() => _app?.StopAsync(TimeSpan.FromSeconds(1)) ?? Task.CompletedTask;
}
