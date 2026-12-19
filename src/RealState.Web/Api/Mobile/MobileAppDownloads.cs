using System.Text.Json;
using System.Text.RegularExpressions;

namespace RealState.Web.Api.Mobile;

/// <summary>
/// The two «get the app» buttons in the top bar:
/// <list type="bullet">
/// <item>Android: the highest-version <c>*.apk</c> in the <c>Android</c> folder next to the published site
/// (<c>{publish}/Android/</c>; just drop the new APK there, no restart needed), downloaded from <c>GET /mobile-app/android</c>.
/// The version is read from the file name (<c>Syncro-ERP-1.2.0.apk</c>); the file date only breaks ties, because copying
/// or uploading a publish can give an older APK a newer date (that served 1.1.0 under a 1.2.0 label).</item>
/// <item>iPhone: the home-screen web app under <c>/app/</c> (see <see cref="MobileWebApp"/>).</item>
/// </list>
/// The version shown is <c>MobileApp:Version</c> when set, otherwise the one the app's web build carries
/// (<c>wwwroot/app/version.json</c>, the same pubspec version as the APK when both are built together).
/// The Android app's own «update available» notice reads <c>GET /api/mobile/app/latest</c>: the APK's version comes from
/// <c>MobileApp:AndroidVersion</c>, else from its file name (<c>Syncro-ERP-1.2.0.apk</c>), else the version above.
/// Both endpoints are anonymous: the app opens the link in the phone's browser (no sign-in there), and a phone's download
/// manager may fetch the file without the site's cookies. The APK holds no data; the app itself needs a sign-in.
/// </summary>
public static class MobileAppDownloads
{
    public const string AndroidFolder = "Android";
    public const string AndroidUrl = "/mobile-app/android";

    public sealed record Info(string? Version, FileInfo? Apk, string? AndroidVersion = null)
    {
        public string? ApkSize => Apk is null ? null : $"{Apk.Length / 1024d / 1024d:0.#} MB";
    }

    private static (DateTime Stamp, string? Version) _webVersion;

    public static Info Get(IWebHostEnvironment env, IConfiguration config)
    {
        var dir = new DirectoryInfo(Path.Combine(env.ContentRootPath, AndroidFolder));
        var apk = dir.Exists
            ? dir.EnumerateFiles("*.apk")
                .OrderByDescending(f => FileVersion(f) ?? new Version(0, 0))
                .ThenByDescending(f => f.LastWriteTimeUtc)
                .FirstOrDefault()
            : null;
        var version = config["MobileApp:Version"];
        if (string.IsNullOrWhiteSpace(version)) version = WebBuildVersion(env);
        version = string.IsNullOrWhiteSpace(version) ? null : version.Trim();
        var android = config["MobileApp:AndroidVersion"];
        android = !string.IsNullOrWhiteSpace(android) ? android.Trim()
            : apk is not null ? FileVersion(apk)?.ToString() ?? version
            : null;
        return new Info(version, apk, android);
    }

    /// <summary>1.2.0 from Syncro-ERP-1.2.0.apk; null when the name carries no version.</summary>
    private static Version? FileVersion(FileInfo f)
    {
        var m = Regex.Match(Path.GetFileNameWithoutExtension(f.Name), @"(\d+\.\d+\.\d+)");
        return m.Success && Version.TryParse(m.Groups[1].Value, out var v) ? v : null;
    }

    /// <summary>"1.2.0" from wwwroot/app/version.json (re-read only when the file changes).</summary>
    private static string? WebBuildVersion(IWebHostEnvironment env)
    {
        try
        {
            var file = new FileInfo(Path.Combine(env.WebRootPath ?? Path.Combine(env.ContentRootPath, "wwwroot"), "app", "version.json"));
            if (!file.Exists) return null;
            var cached = _webVersion;
            if (cached.Stamp == file.LastWriteTimeUtc) return cached.Version;
            using var doc = JsonDocument.Parse(File.ReadAllText(file.FullName));
            var v = doc.RootElement.TryGetProperty("version", out var p) ? p.GetString() : null;
            _webVersion = (file.LastWriteTimeUtc, v);
            return v;
        }
        catch { return null; }
    }

    /// <summary><c>GET /mobile-app/android</c>: the newest APK. <c>GET /api/mobile/app/latest</c>: its version + link.</summary>
    public static void MapMobileAppDownloads(this WebApplication app)
    {
        app.MapGet("/api/mobile/app/latest", (HttpContext ctx, IWebHostEnvironment env, IConfiguration config) =>
        {
            var info = Get(env, config);
            ctx.Response.Headers.CacheControl = "no-cache";
            return Results.Json(new
            {
                android = info.Apk is null ? null : new
                {
                    version = info.AndroidVersion,
                    url = $"{ctx.Request.Scheme}://{ctx.Request.Host}{AndroidUrl}",
                    size = info.ApkSize,
                },
                web = info.Version,
            });
        }).AllowAnonymous();

        app.MapGet(AndroidUrl, (HttpContext ctx, IWebHostEnvironment env, IConfiguration config) =>
        {
            var info = Get(env, config);
            if (info.Apk is null) return Results.NotFound("لم يتم رفع تطبيق أندرويد على الخادم بعد.");
            // Named after the APK actually sent, so the label can never disagree with what gets installed.
            var name = $"Syncro-ERP{(info.AndroidVersion is null ? "" : "-" + info.AndroidVersion)}.apk";
            ctx.Response.Headers.CacheControl = "no-cache";
            return Results.File(info.Apk.FullName, "application/vnd.android.package-archive", name, info.Apk.LastWriteTimeUtc,
                enableRangeProcessing: true);
        }).AllowAnonymous();
    }
}
