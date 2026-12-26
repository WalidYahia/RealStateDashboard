using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RealState.Application.Activity;
using RealState.Application.Common;
using RealState.Application.Identity;
using RealState.Web.Api.Mobile;
using RealState.Web.Models;
using RealState.Web.Security;

namespace RealState.Web.Controllers;

public class AccountController : Controller
{
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IActivityLogger _activityLogger;

    public AccountController(SignInManager<ApplicationUser> signInManager, UserManager<ApplicationUser> userManager, IActivityLogger activityLogger)
    {
        _signInManager = signInManager;
        _userManager = userManager;
        _activityLogger = activityLogger;
    }

    private ActivityEntry LoginEntry(Guid? userId, string userName, Guid? tenantId) => new(
        ActivityActionType.Login, "Account", "Login", "POST",
        Path: Request.Path.Value, Description: "تسجيل الدخول",
        IpAddress: HttpContext.Connection.RemoteIpAddress?.ToString(),
        UserId: userId, UserName: userName, TenantId: tenantId);

    [HttpGet]
    [AllowAnonymous]
    public IActionResult Login(string? returnUrl = null)
        => View(new LoginViewModel { ReturnUrl = returnUrl });

    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model)
    {
        if (!ModelState.IsValid) return View(model);

        // Static host super-user (not a database account): sign in with a full-permission cookie and
        // send them to pick a tenant to operate within.
        if (HostAuth.IsHostLogin(model.UserName, model.Password))
        {
            await HostAuth.SignInAsync(HttpContext, tenantId: null, tenantName: null);
            // Not logged here: there's no tenant yet, and a host sign-in isn't any one tenant's activity. Choosing a tenant
            // (Host/SelectTenant) records «دخول المشرف العام» in that tenant's log.
            return RedirectToAction("SelectTenant", "Host");
        }

        // Users sign in with their email or phone number (the display "user name" is not a login handle).
        var user = await ResolveUserAsync(model.UserName.Trim());
        if (user is null)
        {
            ModelState.AddModelError(string.Empty, "بيانات الدخول غير صحيحة.");
            return View(model);
        }

        var result = await _signInManager.PasswordSignInAsync(
            user.UserName!, model.Password, model.RememberMe, lockoutOnFailure: true);

        if (result.Succeeded)
        {
            await _activityLogger.LogAsync(LoginEntry(user.Id, user.UserName ?? model.UserName, user.TenantId));
            return RedirectToLocal(model.ReturnUrl);
        }

        if (result.IsLockedOut)
            ModelState.AddModelError(string.Empty, "الحساب معطّل أو مقفل مؤقتًا. تواصل مع المسؤول.");
        else
            ModelState.AddModelError(string.Empty, "بيانات الدخول غير صحيحة.");

        return View(model);
    }

    /// <summary>
    /// The website opened from the mobile app (<see cref="MobileWebLogin"/>): signs the app's user in with a single-use
    /// code, then opens the page. A browser signed in as someone else is asked first, so a link can never swap the
    /// account silently. A used / expired code just opens the page (the login page when not signed in).
    /// </summary>
    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> App(string? code, string? to)
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        var target = Url.IsLocalUrl(to) ? to! : "/";
        var entry = MobileWebLogin.Peek(code);
        if (entry is null) return Redirect(target);
        if (User.Identity?.IsAuthenticated != true) return await AppSignInAsync(code, target);
        if (_userManager.GetUserId(User) == entry.User.ToString())
        {
            MobileWebLogin.Take(code);
            return Redirect(target);
        }
        var user = await _userManager.FindByIdAsync(entry.User.ToString());
        if (user is null) return Redirect(target);
        return View("AppSwitch", new AppSwitchViewModel
        {
            Code = code!, To = target, AppName = NameOf(user.FullName, user.UserName),
            CurrentName = NameOf(User.FindFirst("full_name")?.Value, User.Identity.Name)
        });
    }

    /// <summary>«المتابعة باسم …»: replaces the browser's signed-in user with the app's.</summary>
    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    [Filters.SkipActivityLog]
    [ActionName("App")]
    public Task<IActionResult> AppSwitch(string? code, string? to) => AppSignInAsync(code, Url.IsLocalUrl(to) ? to! : "/");

    private async Task<IActionResult> AppSignInAsync(string? code, string target)
    {
        var entry = MobileWebLogin.Take(code);
        var user = entry is not null && await MobileWebLogin.IsLiveAsync(HttpContext.RequestServices, entry)
            ? await _userManager.FindByIdAsync(entry.User.ToString()) : null;
        var tenants = HttpContext.RequestServices.GetRequiredService<RealState.Infrastructure.Persistence.ApplicationDbContext>().Tenants;
        if (user is null || !await tenants.AnyAsync(t => t.Id == user.TenantId && t.IsActive && !t.IsDeleted))
        {
            if (User.Identity?.IsAuthenticated == true) TempData["ErrorMessage"] = "انتهت صلاحية رابط الدخول. ارجع إلى التطبيق وافتح الموقع مرة أخرى.";
            return Redirect(target);
        }
        var props = new AuthenticationProperties { IsPersistent = false };
        props.Items[MobileWebLogin.SessionItem] = entry!.Session.ToString();
        await _signInManager.SignInAsync(user, props);
        await _activityLogger.LogAsync(LoginEntry(user.Id, user.UserName ?? "", user.TenantId) with
        {
            Action = "App", Method = Request.Method, Description = "تسجيل الدخول إلى الموقع من تطبيق الموبايل"
        });
        return Redirect(target);
    }

    private static string NameOf(string? fullName, string? userName) => string.IsNullOrWhiteSpace(fullName) ? userName ?? "" : fullName;

    /// <summary>Finds a user by email or phone number (with a username fallback for the seeded admin).</summary>
    private async Task<ApplicationUser?> ResolveUserAsync(string identifier)
    {
        ApplicationUser? user = null;
        if (identifier.Contains('@'))
            user = await _userManager.FindByEmailAsync(identifier);
        user ??= await _userManager.Users.FirstOrDefaultAsync(u => u.PhoneNumber == identifier);
        user ??= await _userManager.FindByNameAsync(identifier);
        return user;
    }

    [HttpPost]
    [Authorize]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await _signInManager.SignOutAsync();
        return RedirectToAction(nameof(Login));
    }

    [HttpGet]
    [Authorize]
    public IActionResult ChangePassword() => View(new ChangePasswordViewModel());

    [HttpPost]
    [Authorize]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangePassword(ChangePasswordViewModel model)
    {
        if (!ModelState.IsValid) return View(model);

        var user = await _userManager.GetUserAsync(User);
        if (user is null) return RedirectToAction(nameof(Login));

        var result = await _userManager.ChangePasswordAsync(user, model.CurrentPassword, model.NewPassword);
        if (result.Succeeded)
        {
            await _signInManager.RefreshSignInAsync(user);
            TempData["StatusMessage"] = "تم تغيير كلمة المرور بنجاح.";
            return RedirectToAction(nameof(ChangePassword));
        }

        foreach (var error in result.Errors)
            ModelState.AddModelError(string.Empty, error.Description);
        return View(model);
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult AccessDenied() => View();

    private IActionResult RedirectToLocal(string? returnUrl)
        // No return URL → the site root, which sends the user to the tenant's startup page (resolved on the next
        // request, once the new sign-in's permission claims are in place).
        => Url.IsLocalUrl(returnUrl) ? Redirect(returnUrl!) : RedirectToAction("Index", "Home", new { area = "" });
}
