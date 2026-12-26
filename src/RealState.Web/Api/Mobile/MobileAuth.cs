using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using RealState.Application.Identity;
using RealState.Infrastructure.Persistence;

namespace RealState.Web.Api.Mobile;

/// <summary>
/// Bearer-token sign-in for the mobile app. The access token (JWT, short-lived) carries only the user, tenant and
/// session ids; on every request the full principal — the same claims a web sign-in gets, permissions included — is
/// rebuilt from the database (cached briefly), so permission changes, a deactivated user or a revoked device apply
/// within <see cref="PrincipalCacheTime"/> without waiting for the token to expire.
/// </summary>
public static class MobileAuth
{
    public const string Scheme = "MobileBearer";
    public const string Issuer = "RealState";
    public const string Audience = "RealState.Mobile";
    public const string SessionClaim = "sid";

    public static readonly TimeSpan AccessTokenLifetime = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan RefreshTokenLifetime = TimeSpan.FromDays(60);
    private static readonly TimeSpan PrincipalCacheTime = TimeSpan.FromMinutes(2);

    /// <summary>
    /// The signing key: <c>MobileApi:JwtSigningKey</c> (≥ 32 characters) when configured; otherwise a random key
    /// generated once and kept in App_Data/mobile-jwt.key (so tokens survive restarts on a single server).
    /// </summary>
    public static SymmetricSecurityKey LoadSigningKey(IConfiguration config, IWebHostEnvironment env)
    {
        var configured = config["MobileApi:JwtSigningKey"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            if (configured.Length < 32) throw new InvalidOperationException("MobileApi:JwtSigningKey must be at least 32 characters.");
            return new SymmetricSecurityKey(Encoding.UTF8.GetBytes(configured));
        }
        var dir = Path.Combine(env.ContentRootPath, "App_Data");
        var file = Path.Combine(dir, "mobile-jwt.key");
        if (!File.Exists(file))
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(file, Convert.ToBase64String(RandomNumberGenerator.GetBytes(64)));
        }
        return new SymmetricSecurityKey(Convert.FromBase64String(File.ReadAllText(file).Trim()));
    }

    public static void Configure(JwtBearerOptions o, SymmetricSecurityKey key)
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true, ValidIssuer = Issuer,
            ValidateAudience = true, ValidAudience = Audience,
            ValidateIssuerSigningKey = true, IssuerSigningKey = key,
            ValidateLifetime = true, ClockSkew = TimeSpan.FromMinutes(1)
        };
        o.Events = new JwtBearerEvents { OnTokenValidated = OnTokenValidatedAsync };
    }

    /// <summary>Replaces the token's few claims with the user's live principal, or fails a revoked / disabled login.</summary>
    private static async Task OnTokenValidatedAsync(TokenValidatedContext ctx)
    {
        var sub = ctx.Principal?.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
        var sid = ctx.Principal?.FindFirst(SessionClaim)?.Value;
        if (!Guid.TryParse(sub, out var userId) || !Guid.TryParse(sid, out var sessionId))
        {
            ctx.Fail("Malformed token.");
            return;
        }
        var principal = await LivePrincipalAsync(ctx.HttpContext.RequestServices, userId, sessionId);
        if (principal is null) ctx.Fail("The session was revoked or the user is disabled.");
        else ctx.Principal = principal;
    }

    private static string CacheKey(Guid sessionId) => $"mobile-principal:{sessionId}";

    /// <summary>Drops a session's cached principal (logout / revoke) so it stops working at once.</summary>
    public static void Forget(IMemoryCache cache, Guid sessionId) => cache.Remove(CacheKey(sessionId));

    internal static async Task<ClaimsPrincipal?> LivePrincipalAsync(IServiceProvider sp, Guid userId, Guid sessionId)
    {
        var cache = sp.GetRequiredService<IMemoryCache>();
        if (cache.TryGetValue(CacheKey(sessionId), out ClaimsPrincipal? cached)) return cached;

        // No principal yet in this request → the tenant filter can't apply; address the rows directly.
        var db = sp.GetRequiredService<ApplicationDbContext>();
        var live = await db.MobileSessions.IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(s => s.Id == sessionId && s.UserId == userId && !s.IsDeleted && s.RevokedAt == null);
        ClaimsPrincipal? principal = null;
        if (live)
        {
            var users = sp.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await users.FindByIdAsync(userId.ToString());
            if (user is { IsActive: true } && !await users.IsLockedOutAsync(user))
            {
                var factory = sp.GetRequiredService<IUserClaimsPrincipalFactory<ApplicationUser>>();
                var web = await factory.CreateAsync(user);
                var identity = new ClaimsIdentity(web.Claims, Scheme, ClaimTypes.Name, ClaimTypes.Role);
                identity.AddClaim(new Claim(SessionClaim, sessionId.ToString()));
                principal = new ClaimsPrincipal(identity);
            }
        }
        // A refusal is cached too (briefly), so a stolen token can't hammer the database.
        cache.Set(CacheKey(sessionId), principal, PrincipalCacheTime);
        return principal;
    }

    /// <summary>Issues a signed access token for a session.</summary>
    public static (string Token, DateTime ExpiresUtc) CreateAccessToken(SymmetricSecurityKey key, ApplicationUser user, Guid sessionId)
    {
        var expires = DateTime.UtcNow.Add(AccessTokenLifetime);
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Audience,
            Expires = expires,
            NotBefore = DateTime.UtcNow.AddSeconds(-5),
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256),
            Claims = new Dictionary<string, object>
            {
                [JwtRegisteredClaimNames.Sub] = user.Id.ToString(),
                [SessionClaim] = sessionId.ToString(),
                ["tenant_id"] = user.TenantId.ToString()
            }
        });
        return (token, expires);
    }

    /// <summary>A new opaque refresh token (returned once to the app; only its hash is stored).</summary>
    public static string NewRefreshToken() => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(48));

    public static string Hash(string refreshToken) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(refreshToken)));
}
