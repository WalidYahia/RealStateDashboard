using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;

namespace RealState.Web.Api.Mobile;

/// <summary>
/// The web build of the mobile app (the iPhone «home-screen» app), served by this site under <c>/app/</c>:
/// <list type="bullet">
/// <item><c>/app/</c>: the Flutter web build in <c>wwwroot/app</c> (built by the Mobile-App's <c>tool/build_web</c> script).</item>
/// <item><c>/firebase-messaging-sw.js</c>: the web-push service worker (shows the push, routes a tap into the app).</item>
/// <item><c>GET /api/mobile/push/web-config</c>: the Firebase web settings the app needs to receive push.</item>
/// </list>
/// Web push is configured under <c>Firebase:Web</c> (ApiKey, AppId, MessagingSenderId, VapidKey; ProjectId defaults to
/// <c>Firebase:ProjectId</c>). Without it the app runs with push off; the in-app notifications list still works.
/// </summary>
public static class MobileWebApp
{
    public const string BasePath = "/app";

    // Firebase JS SDK used by the service worker (the version firebase_core_web is built against).
    private const string FirebaseJsVersion = "13.1.0";

    private sealed record WebPushConfig(string ApiKey, string AppId, string MessagingSenderId, string ProjectId, string VapidKey);

    private static WebPushConfig? Config(IConfiguration c)
    {
        var s = c.GetSection("Firebase:Web");
        var apiKey = s["ApiKey"];
        var appId = s["AppId"];
        var sender = s["MessagingSenderId"];
        var project = s["ProjectId"] ?? c["Firebase:ProjectId"];
        var vapid = s["VapidKey"];
        if (new[] { apiKey, appId, sender, project, vapid }.Any(string.IsNullOrWhiteSpace)) return null;
        return new WebPushConfig(apiKey!, appId!, sender!, project!, vapid!);
    }

    /// <summary>Static files of the app: before the site's own UseStaticFiles (Flutter has file types the default doesn't serve).</summary>
    public static void UseMobileWebApp(this WebApplication app)
    {
        var root = Path.Combine(app.Environment.WebRootPath ?? Path.Combine(app.Environment.ContentRootPath, "wwwroot"), "app");

        // /app → /app/ (the app's relative URLs need the slash); /app/ → its index.html.
        app.Use(async (ctx, next) =>
        {
            var path = ctx.Request.Path.Value ?? string.Empty;
            if (string.Equals(path, BasePath, StringComparison.OrdinalIgnoreCase))
            {
                ctx.Response.Redirect(BasePath + "/" + ctx.Request.QueryString);
                return;
            }
            if (string.Equals(path, BasePath + "/", StringComparison.OrdinalIgnoreCase))
                ctx.Request.Path = BasePath + "/index.html";
            await next();
        });

        if (!Directory.Exists(root)) return;
        var types = new FileExtensionContentTypeProvider();
        types.Mappings[".mjs"] = "text/javascript";
        types.Mappings[".wasm"] = "application/wasm";
        types.Mappings[".frag"] = "application/octet-stream";
        types.Mappings[".bin"] = "application/octet-stream";
        types.Mappings[".symbols"] = "application/octet-stream";

        // The app is ~12 MB of JS / WebAssembly: send it compressed (Brotli, else gzip) — about a third of the size,
        // so it opens much faster on a phone. Each file is compressed once and kept in memory until it changes.
        var rootFull = Path.GetFullPath(root) + Path.DirectorySeparatorChar;
        var cache = new ConcurrentDictionary<string, Lazy<Compressed>>(StringComparer.OrdinalIgnoreCase);
        app.Use(async (ctx, next) =>
        {
            var path = ctx.Request.Path.Value ?? string.Empty;
            if (!(HttpMethods.IsGet(ctx.Request.Method) || HttpMethods.IsHead(ctx.Request.Method))
                || !path.StartsWith(BasePath + "/", StringComparison.OrdinalIgnoreCase))
            {
                await next();
                return;
            }
            var accept = ctx.Request.Headers.AcceptEncoding.ToString();
            var enc = accept.Contains("br", StringComparison.OrdinalIgnoreCase) ? "br"
                : accept.Contains("gzip", StringComparison.OrdinalIgnoreCase) ? "gzip" : null;
            var rel = Uri.UnescapeDataString(path[(BasePath.Length + 1)..]);
            var full = Path.GetFullPath(Path.Combine(root, rel));
            if (enc is null || !Compressible(rel) || !full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
            {
                await next();
                return;
            }

            var fi = new FileInfo(full);
            var stamp = $"{fi.LastWriteTimeUtc.Ticks:x}-{fi.Length:x}";
            var lazy = cache.AddOrUpdate(full,
                _ => new Lazy<Compressed>(() => Compressed.Of(full, stamp)),
                (_, old) => old.IsValueCreated && old.Value.Stamp != stamp ? new Lazy<Compressed>(() => Compressed.Of(full, stamp)) : old);
            var c = lazy.Value;
            if (enc == "br" && c.Br is null) enc = "gzip";
            var body = enc == "br" ? c.Br! : c.Gzip;
            var etag = $"\"{c.Stamp}-{enc}\"";

            var h = ctx.Response.Headers;
            h.Vary = "Accept-Encoding";
            h.CacheControl = "no-cache";
            h.ETag = etag;
            if (ctx.Request.Headers.IfNoneMatch.ToString() == etag)
            {
                ctx.Response.StatusCode = StatusCodes.Status304NotModified;
                return;
            }
            ctx.Response.ContentType = types.TryGetContentType(full, out var ct) ? ct : "application/octet-stream";
            h.ContentEncoding = enc;
            ctx.Response.ContentLength = body.Length;
            if (HttpMethods.IsHead(ctx.Request.Method)) return;
            await ctx.Response.Body.WriteAsync(body, ctx.RequestAborted);
        });
        app.UseStaticFiles(new StaticFileOptions
        {
            RequestPath = BasePath,
            FileProvider = new PhysicalFileProvider(root),
            ContentTypeProvider = types,
            ServeUnknownFileTypes = true,           // e.g. assets/NOTICES
            DefaultContentType = "application/octet-stream",
            // Flutter's file names don't change between builds: always revalidate, so an update shows up at once.
            OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = "no-cache"
        });
    }

    private static readonly HashSet<string> CompressibleExt = new(StringComparer.OrdinalIgnoreCase)
    {
        ".js", ".mjs", ".wasm", ".json", ".html", ".css", ".ttf", ".otf", ".bin", ".frag", ".txt", ".svg"
    };

    private static bool Compressible(string rel)
    {
        var ext = Path.GetExtension(rel);
        return ext.Length == 0 ? rel.EndsWith("NOTICES", StringComparison.Ordinal) : CompressibleExt.Contains(ext);
    }

    private sealed record Compressed(string Stamp, byte[]? Br, byte[] Gzip)
    {
        public static Compressed Of(string file, string stamp)
        {
            var raw = File.ReadAllBytes(file);
            var br = new byte[BrotliEncoder.GetMaxCompressedLength(raw.Length)];
            // Quality 9 / 4 MB window: close to the best size, still about a second for the largest file.
            byte[]? brOut = null;
            if (BrotliEncoder.TryCompress(raw, br, out var written, quality: 9, window: 22)) { Array.Resize(ref br, written); brOut = br; }
            using var ms = new MemoryStream();
            using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true)) gz.Write(raw);
            return new Compressed(stamp, brOut, ms.ToArray());
        }
    }

    public static void MapMobileWebApp(this WebApplication app)
    {
        app.MapGet("/api/mobile/push/web-config", (IConfiguration c) =>
        {
            var cfg = Config(c);
            return cfg is null
                ? Results.NoContent()
                : Results.Json(new
                {
                    apiKey = cfg.ApiKey, appId = cfg.AppId, messagingSenderId = cfg.MessagingSenderId,
                    projectId = cfg.ProjectId, vapidKey = cfg.VapidKey
                });
        }).AllowAnonymous();

        app.MapGet("/firebase-messaging-sw.js", (HttpContext ctx, IConfiguration c) =>
        {
            ctx.Response.Headers.CacheControl = "no-cache";
            return Results.Content(ServiceWorker(Config(c)), "text/javascript; charset=utf-8");
        }).AllowAnonymous();
    }

    private static string ServiceWorker(WebPushConfig? cfg)
    {
        // Tap: focus the open app and hand it the push (it opens the request / task), or start the app with ?push=….
        // Registered before Firebase's own handler so it wins (stopImmediatePropagation).
        const string click = """
            // Syncro ERP — web push service worker (generated by the server from its Firebase:Web settings).
            self.addEventListener('notificationclick', function (event) {
              var n = event.notification;
              var msg = (n.data && (n.data.FCM_MSG || n.data)) || {};
              var d = msg.data || {};
              event.stopImmediatePropagation();
              n.close();
              var q = new URLSearchParams();
              if (d.type) q.set('push', d.type);
              ['refId', 'requestKind', 'notificationId', 'taskId', 'requestId'].forEach(function (k) { if (d[k]) q.set(k, d[k]); });
              var url = new URL('/app/' + (q.toString() ? '?' + q.toString() : ''), self.location.origin).href;
              event.waitUntil(clients.matchAll({ type: 'window', includeUncontrolled: true }).then(function (list) {
                for (var i = 0; i < list.length; i++) {
                  var c = list[i];
                  if (c.url.indexOf('/app/') >= 0 && 'focus' in c) {
                    c.postMessage({ syncroPush: true, data: d });
                    return c.focus();
                  }
                }
                return clients.openWindow(url);
              }));
            });
            self.addEventListener('install', function () { self.skipWaiting(); });
            self.addEventListener('activate', function (event) { event.waitUntil(self.clients.claim()); });

            """;
        if (cfg is null) return click + "// Web push is not configured on the server (Firebase:Web).\n";

        var json = JsonSerializer.Serialize(new
        {
            apiKey = cfg.ApiKey, appId = cfg.AppId, messagingSenderId = cfg.MessagingSenderId, projectId = cfg.ProjectId
        }, new JsonSerializerOptions { Encoder = JavaScriptEncoder.Default });
        return click + $$"""
            importScripts('https://www.gstatic.com/firebasejs/{{FirebaseJsVersion}}/firebase-app-compat.js');
            importScripts('https://www.gstatic.com/firebasejs/{{FirebaseJsVersion}}/firebase-messaging-compat.js');
            firebase.initializeApp({{json}});
            // Shows the notification of a push that arrives while the app is closed / in the background.
            firebase.messaging();
            """;
    }
}
