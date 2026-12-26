using System.Net.Mime;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.WebUtilities;

namespace RealState.Web.Api.Mobile;

/// <summary>
/// المالية والمحاسبة and الموظفون in the mobile app: <c>/api/mobile/web/{the web path}</c> runs the website's own action — same
/// permissions, validation and journal entries — for the bearer-token user, and answers its page or popup form as JSON
/// (<see cref="MobileWebPage"/>) that the app draws natively. So a change to one of these web pages reaches the app too.
/// Files (Excel, attachments) pass through as they are. Printing: the app asks <c>POST /api/mobile/web-ticket</c> for a
/// short-lived link (<c>/api/mobile/web-open?t=…</c>) and opens the web print page in the phone's browser.
/// </summary>
public static class MobileWebBridge
{
    private const string Prefix = "/api/mobile/web";
    private const string OpenPath = "/api/mobile/web-open";
    private const string Item = "MobileWeb";
    private const string StatusItem = "MobileWeb:Status", ErrorItem = "MobileWeb:Error", InvalidItem = "MobileWeb:Invalid";
    private static readonly TimeSpan TicketLife = TimeSpan.FromMinutes(3);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>A bridge request (already signed in with the bearer token).</summary>
    public static bool IsBridge(HttpContext ctx) => ctx.Items.ContainsKey(Item);
    private static bool IsOpen(HttpContext ctx) => ctx.Items[Item] is "open";

    /// <summary>Pages the bridge may run: المالية والمحاسبة + بنود المصروفات والإيرادات + الموظفون (with an employee's monthly report).</summary>
    public static bool Allowed(string path)
    {
        var p = path.Trim('/').Split('/');
        return p.Length >= 1 && p[0].Equals("TxnCategories", StringComparison.OrdinalIgnoreCase)
            || p.Length >= 2 && p[0].Equals("Hr", StringComparison.OrdinalIgnoreCase)
                && (p[1].Equals("Employees", StringComparison.OrdinalIgnoreCase) || p[1].Equals("EmployeeReport", StringComparison.OrdinalIgnoreCase))
            || p.Length >= 2 && p[0].Equals("Accounting", StringComparison.OrdinalIgnoreCase)
                && !p[1].Equals("BalanceAdjustments", StringComparison.OrdinalIgnoreCase);   // opened from the customer / supplier statements only
    }

    public static bool IsPrint(string path, string query) =>
        Action(path) is var a && (a.StartsWith("Print", StringComparison.OrdinalIgnoreCase) || a.EndsWith("Print", StringComparison.OrdinalIgnoreCase))
        || QueryHelpers.ParseQuery(query).TryGetValue("export", out var e) && e == "print";

    /// <summary>The action segment of an MVC path (/Accounting/Safes/Movements/{id} → Movements).</summary>
    public static string Action(string path)
    {
        var p = path.Trim('/').Split('/');
        var i = p[0].Equals("Accounting", StringComparison.OrdinalIgnoreCase) || p[0].Equals("Hr", StringComparison.OrdinalIgnoreCase) ? 2 : 1;
        return p.Length > i ? p[i] : "Index";
    }

    public static void AddMobileWebBridge(this IServiceCollection services)
    {
        services.AddDataProtection();
        // Bridge posts carry a bearer token, which another site can't send for the user: no anti-forgery token needed.
        var inner = services.Last(s => s.ServiceType == typeof(IAntiforgery));
        services.AddSingleton<IAntiforgery>(sp => new BridgeAntiforgery((IAntiforgery)ActivatorUtilities.CreateInstance(sp, inner.ImplementationType!)));
    }

    /// <summary>Before UseRouting: the path is rewritten to the web page's.</summary>
    public static void UseMobileWebBridge(this IApplicationBuilder app) => app.Use(async (ctx, next) =>
    {
        if (ctx.Request.Path.Equals(OpenPath)) await OpenAsync(ctx, next);
        else if (ctx.Request.Path.StartsWithSegments(Prefix, out var rest) && rest.HasValue) await RunAsync(ctx, next, rest.Value!);
        else await next(ctx);
    });

    private static async Task RunAsync(HttpContext ctx, RequestDelegate next, string path)
    {
        if (!Allowed(path)) { await Error(ctx, 404, "not_available", "هذه الصفحة غير متاحة في التطبيق."); return; }
        var auth = await ctx.AuthenticateAsync(MobileAuth.Scheme);
        if (!auth.Succeeded) { await Error(ctx, 401, "not_signed_in", "انتهت الجلسة. سجّل الدخول مرة أخرى."); return; }
        Enter(ctx, auth.Principal, "page", path);

        var body = ctx.Response.Body;
        using var buffer = new MemoryStream();
        ctx.Response.Body = buffer;
        try { await next(ctx); }
        finally { ctx.Response.Body = body; }

        var status = ctx.Items[StatusItem] as string;
        var error = ctx.Items[ErrorItem] as string;
        var type = ctx.Response.ContentType ?? "";
        buffer.Position = 0;
        switch (ctx.Response.StatusCode)
        {
            case 401: await Error(ctx, 401, "not_signed_in", "انتهت الجلسة. سجّل الدخول مرة أخرى."); return;
            case 403: await Error(ctx, 403, "forbidden", "ليس لديك صلاحية لهذه العملية."); return;
            case 404: await Error(ctx, 404, "not_found", "السجل غير موجود أو حُذف."); return;
            case 301 or 302 or 303 or 307 or 308:
                var to = ctx.Response.Headers.Location.ToString();
                ctx.Response.Headers.Remove("Location");
                await Write(ctx, error is not null && status is null
                    ? new { kind = "error", error }
                    : new { kind = "done", message = status, redirect = MobileWebPage.LocalUrl(to) });
                return;
        }
        if (type.StartsWith(MediaTypeNames.Text.Html, StringComparison.OrdinalIgnoreCase))
        {
            if (ctx.Response.StatusCode >= 400) { await Error(ctx, ctx.Response.StatusCode, "server_error", "حدث خطأ غير متوقع. حاول مرة أخرى."); return; }
            using var reader = new StreamReader(buffer, Encoding.UTF8);
            await Write(ctx, MobileWebPage.Convert(await reader.ReadToEndAsync(), ctx.Request.Path + ctx.Request.QueryString, ctx.Items[InvalidItem] as List<string>));
        }
        else if (type.StartsWith(MediaTypeNames.Application.Json, StringComparison.OrdinalIgnoreCase))
        {
            using var doc = await JsonDocument.ParseAsync(buffer);
            var j = doc.RootElement;
            string? S(string n) => j.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            if (j.ValueKind == JsonValueKind.Object && j.TryGetProperty("ok", out var ok))
                await Write(ctx, ok.ValueKind == JsonValueKind.True
                    ? new { kind = "done", message = status ?? S("message"), redirect = MobileWebPage.LocalUrl(S("redirect")) }
                    : (object)new { kind = "error", error = S("error") ?? error ?? "تعذّر الحفظ.", confirm = S("confirm"), confirmField = S("confirmField") });
            else await Write(ctx, new { kind = "data", data = j });
        }
        else
        {
            if (buffer.Length == 0 && ctx.Response.StatusCode == 200) { await Error(ctx, 404, "not_found", "لا يوجد محتوى."); return; }
            ctx.Response.ContentLength = ctx.Response.StatusCode == 200 ? buffer.Length : ctx.Response.ContentLength;
            await buffer.CopyToAsync(body);
        }
    }

    /// <summary>A print page opened from a ticket in the phone's browser (which isn't signed in).</summary>
    private static async Task OpenAsync(HttpContext ctx, RequestDelegate next)
    {
        Ticket? t = null;
        try { t = JsonSerializer.Deserialize<Ticket>(Protector(ctx).Unprotect(ctx.Request.Query["t"].ToString())); } catch { /* expired or altered */ }
        var user = t is null || !HttpMethods.IsGet(ctx.Request.Method) ? null : await MobileAuth.LivePrincipalAsync(ctx.RequestServices, t.User, t.Session);
        if (user is null)
        {
            ctx.Response.StatusCode = 403;
            ctx.Response.ContentType = "text/html; charset=utf-8";
            await ctx.Response.WriteAsync("<!doctype html><html lang=\"ar\" dir=\"rtl\"><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\"><body style=\"font-family:sans-serif;text-align:center;padding:40px;\">انتهت صلاحية رابط الطباعة. ارجع إلى التطبيق واضغط «طباعة» مرة أخرى.</body></html>");
            return;
        }
        var q = t!.Path.IndexOf('?');
        ctx.Request.QueryString = q < 0 ? QueryString.Empty : new QueryString(t.Path[q..]);
        if (!string.IsNullOrEmpty(t.Zone)) ctx.Request.Headers[ClientClock.Header] = t.Zone;
        Enter(ctx, user, "open", q < 0 ? t.Path : t.Path[..q]);
        ctx.Response.Headers.CacheControl = "no-store";
        ctx.Response.Headers["Referrer-Policy"] = "no-referrer";

        var body = ctx.Response.Body;
        using var buffer = new MemoryStream();
        ctx.Response.Body = buffer;
        try { await next(ctx); }
        finally { ctx.Response.Body = body; }
        buffer.Position = 0;
        if (ctx.Response.ContentType?.StartsWith(MediaTypeNames.Text.Html, StringComparison.OrdinalIgnoreCase) != true) { await buffer.CopyToAsync(body); return; }
        // The letterhead image needs a sign-in too: it gets its own ticket. Phones need a viewport to show the page readable.
        var html = Regex.Replace(Encoding.UTF8.GetString(buffer.ToArray()), "src=\"(/ReportTemplate/Background[^\"]*)\"",
            m => $"src=\"{Protect(ctx, t with { Path = System.Net.WebUtility.HtmlDecode(m.Groups[1].Value) })}\"");
        ctx.Response.ContentLength = null;
        await ctx.Response.WriteAsync(html);
    }

    private static void Enter(HttpContext ctx, System.Security.Claims.ClaimsPrincipal user, string mode, string path)
    {
        ctx.Items[Item] = mode;
        ctx.User = user;
        ctx.Request.Headers.Remove("Cookie");                       // the bearer token is the only identity here
        if (mode == "page") ctx.Request.Headers.XRequestedWith = "XMLHttpRequest";   // filters answer JSON, not redirects
        ctx.Request.Path = path;
        ctx.Response.OnStarting(() => { ctx.Response.Headers.Remove("Set-Cookie"); return Task.CompletedTask; });
    }

    /// <summary>The link of a print page, or null when the path isn't one.</summary>
    public static string? PrintLink(HttpContext ctx, string path, Guid user, Guid session)
    {
        var q = path.IndexOf('?');
        var p = q < 0 ? path : path[..q];
        if (!p.StartsWith('/') || !Allowed(p) || !IsPrint(p, q < 0 ? "" : path[q..])) return null;
        return Protect(ctx, new Ticket(user, session, path, ctx.Request.Headers[ClientClock.Header].ToString()));
    }

    private static ITimeLimitedDataProtector Protector(HttpContext ctx) =>
        ctx.RequestServices.GetRequiredService<IDataProtectionProvider>().CreateProtector("MobileWebOpen").ToTimeLimitedDataProtector();
    private static string Protect(HttpContext ctx, Ticket t) =>
        OpenPath + "?t=" + Uri.EscapeDataString(Protector(ctx).Protect(JsonSerializer.Serialize(t), TicketLife));

    private sealed record Ticket(Guid User, Guid Session, string Path, string Zone);

    private static Task Error(HttpContext ctx, int status, string code, string message)
    {
        ctx.Response.StatusCode = status;
        return Write(ctx, new { code, error = message }, status);
    }

    private static Task Write(HttpContext ctx, object value, int status = 200)
    {
        ctx.Response.StatusCode = status;
        ctx.Response.ContentLength = null;
        ctx.Response.ContentType = "application/json; charset=utf-8";
        return ctx.Response.WriteAsync(JsonSerializer.Serialize(value, Json));
    }

    /// <summary>Global filter, active on bridge requests only: pages render without the site's layout, and the status
    /// banner the web keeps for the next page is handed to the app with this answer.</summary>
    public sealed class ResultFilter(ITempDataDictionaryFactory tempData) : IAlwaysRunResultFilter
    {
        public void OnResultExecuting(ResultExecutingContext context)
        {
            var http = context.HttpContext;
            if (!IsBridge(http)) return;
            var temp = tempData.GetTempData(http);
            http.Items[StatusItem] = temp["StatusMessage"] as string;
            http.Items[ErrorItem] = temp["ErrorMessage"] as string;
            temp.Clear();
            // Mistakes found by the server: the app shows also the ones this form has no place for.
            if (HttpMethods.IsPost(http.Request.Method) && !context.ModelState.IsValid)
                http.Items[InvalidItem] = context.ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).Where(m => m.Length > 0).Distinct().ToList();
            if (context.Result is ViewResult v && !IsOpen(http))
                context.Result = new PartialViewResult { ViewName = v.ViewName, ViewData = v.ViewData, TempData = v.TempData, StatusCode = v.StatusCode };
        }

        public void OnResultExecuted(ResultExecutedContext context) { }
    }

    private sealed class BridgeAntiforgery(IAntiforgery inner) : IAntiforgery
    {
        public AntiforgeryTokenSet GetAndStoreTokens(HttpContext c) => inner.GetAndStoreTokens(c);
        public AntiforgeryTokenSet GetTokens(HttpContext c) => inner.GetTokens(c);
        public Task<bool> IsRequestValidAsync(HttpContext c) => IsBridge(c) ? Task.FromResult(true) : inner.IsRequestValidAsync(c);
        public Task ValidateRequestAsync(HttpContext c) => IsBridge(c) ? Task.CompletedTask : inner.ValidateRequestAsync(c);
        public void SetCookieTokenAndHeader(HttpContext c) => inner.SetCookieTokenAndHeader(c);
    }
}

public sealed record MobileWebTicketRequest(string Path);

[Route("api/mobile/web-ticket")]
public sealed class MobileWebTicketController : MobileApiController
{
    /// <summary>POST /api/mobile/web-ticket { path } → { url }: a link to a print page, valid for a few minutes.</summary>
    [HttpPost, Filters.SkipActivityLog]
    public IActionResult Create(MobileWebTicketRequest m)
    {
        if (SessionId is not Guid session || !Guid.TryParse(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var user))
            return Error(401, "not_signed_in", "انتهت الجلسة. سجّل الدخول مرة أخرى.");
        var url = MobileWebBridge.PrintLink(HttpContext, m.Path ?? "", user, session);
        return url is null ? Error(404, "not_available", "لا يمكن طباعة هذه الصفحة.") : Ok(new { url });
    }
}
