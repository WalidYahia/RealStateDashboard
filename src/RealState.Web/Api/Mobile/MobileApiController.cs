using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RealState.Application.Interfaces;

namespace RealState.Web.Api.Mobile;

/// <summary>
/// Base for the mobile REST API (<c>/api/mobile/…</c>): bearer-token auth (never the web cookie), JSON in / out,
/// errors as <c>{ "error": "…", "code": "…" }</c>. Times are sent as ISO-8601 with the offset of the caller's time zone
/// (header <c>X-Time-Zone</c>, IANA id; default the app's zone).
/// </summary>
[ApiController]
[Authorize(AuthenticationSchemes = MobileAuth.Scheme)]
[Produces("application/json")]
public abstract class MobileApiController : ControllerBase
{
    protected ObjectResult Error(int status, string code, string message) =>
        StatusCode(status, new ApiError(code, message));

    protected Guid? SessionId => Guid.TryParse(User.FindFirst(MobileAuth.SessionClaim)?.Value, out var id) ? id : null;

    protected bool Has(string permission) => User.HasClaim("permission", permission);

    /// <summary>A local (user-zone) time from the database → an offset-aware time for the app.</summary>
    protected DateTimeOffset? At(DateTime? local) => local is null ? null : At(local.Value);
    protected DateTimeOffset At(DateTime local)
    {
        var zone = HttpContext.RequestServices.GetRequiredService<IDateTimeProvider>().Zone;
        var unspecified = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        return new DateTimeOffset(unspecified, zone.GetUtcOffset(unspecified));
    }
}

public sealed record ApiError(string Code, string Error);
