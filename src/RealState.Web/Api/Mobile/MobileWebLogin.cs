using System.Collections.Concurrent;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.IdentityModel.Tokens;

namespace RealState.Web.Api.Mobile;

/// <summary>
/// Opening the website from the mobile app already signed in: the app asks <c>POST /api/mobile/web-login</c> for a random
/// code (single use, <see cref="CodeLife"/>) and opens <c>/Account/App?code=…&amp;to=/Hr/Salaries</c>, which trades it for the
/// normal web cookie (<see cref="Controllers.AccountController"/>). No password or token is ever in the link.
/// The cookie stays tied to the app's session: signing out of the app, or HR ending the device, ends it too.
/// Codes live in this server's memory (hashed): after a restart an unused one just leads to the login page.
/// </summary>
public static class MobileWebLogin
{
    public const string OpenPath = "/Account/App";
    /// <summary>Cookie property: the app session the web sign-in came from.</summary>
    public const string SessionItem = "mobile_sid";
    public static readonly TimeSpan CodeLife = TimeSpan.FromMinutes(2);

    public sealed record Entry(Guid User, Guid Session, DateTime ExpiresUtc);
    private static readonly ConcurrentDictionary<string, Entry> Codes = new();

    public static string Issue(Guid user, Guid session)
    {
        var now = DateTime.UtcNow;
        foreach (var c in Codes) if (c.Value.ExpiresUtc <= now) Codes.TryRemove(c);
        var code = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
        Codes[MobileAuth.Hash(code)] = new Entry(user, session, now + CodeLife);
        return code;
    }

    /// <summary>The code's entry without using it up (to ask before replacing another signed-in user).</summary>
    public static Entry? Peek(string? code) =>
        !string.IsNullOrEmpty(code) && Codes.TryGetValue(MobileAuth.Hash(code), out var e) && e.ExpiresUtc > DateTime.UtcNow ? e : null;

    /// <summary>Uses the code up: only the first caller gets its entry.</summary>
    public static Entry? Take(string? code) =>
        !string.IsNullOrEmpty(code) && Codes.TryRemove(MobileAuth.Hash(code), out var e) && e.ExpiresUtc > DateTime.UtcNow ? e : null;

    /// <summary>The app session is still open and its user isn't disabled or locked (read now, not from the cache).</summary>
    public static async Task<bool> IsLiveAsync(IServiceProvider sp, Entry e)
    {
        MobileAuth.Forget(sp.GetRequiredService<IMemoryCache>(), e.Session);
        return await MobileAuth.LivePrincipalAsync(sp, e.User, e.Session) is not null;
    }

    /// <summary>Cookie check on each request: false when the cookie came from an app session that has ended since.</summary>
    public static async Task<bool> StillSignedInAsync(CookieValidatePrincipalContext ctx) =>
        !ctx.Properties.Items.TryGetValue(SessionItem, out var sid) || !Guid.TryParse(sid, out var session)
        || Guid.TryParse(ctx.Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var user)
            && await MobileAuth.LivePrincipalAsync(ctx.HttpContext.RequestServices, user, session) is not null;
}

public sealed record MobileWebLoginRequest(string? Path);

[Route("api/mobile/web-login")]
public sealed class MobileWebLoginController : MobileApiController
{
    /// <summary>POST /api/mobile/web-login { path } → { url }: a link that opens this page of the site signed in, once.</summary>
    [HttpPost, Filters.SkipActivityLog]
    public IActionResult Create(MobileWebLoginRequest m)
    {
        if (SessionId is not Guid session || !Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var user))
            return Error(401, "not_signed_in", "انتهت الجلسة. سجّل الدخول مرة أخرى.");
        var to = Url.IsLocalUrl(m.Path) ? m.Path! : "/";
        Response.Headers.CacheControl = "no-store";
        return Ok(new { url = $"{MobileWebLogin.OpenPath}?code={MobileWebLogin.Issue(user, session)}&to={Uri.EscapeDataString(to)}" });
    }
}
