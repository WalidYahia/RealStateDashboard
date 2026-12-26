using RealState.Web.Api.Mobile;
using System.Globalization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Localization;
using Microsoft.EntityFrameworkCore;
using RealState.Application;
using RealState.Application.Common;
using RealState.Application.Identity;
using RealState.Application.Interfaces;
using RealState.Infrastructure;
using RealState.Infrastructure.Persistence;
using RealState.Web.Security;
using RealState.Web.Services;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// Server secrets (Firebase key, Google Maps key, mobile JWT key) live in appsettings.Secrets.json: kept out of git but
// published with the app. It goes right after appsettings.{Environment}.json, so user secrets, environment variables
// and Azure App settings still override it.
{
    var sources = builder.Configuration.Sources;
    var after = sources.Select((s, i) => (s, i))
        .LastOrDefault(x => x.s is Microsoft.Extensions.Configuration.Json.JsonConfigurationSource j && j.Path?.StartsWith("appsettings", StringComparison.OrdinalIgnoreCase) == true).i;
    var secrets = new Microsoft.Extensions.Configuration.Json.JsonConfigurationSource { Path = "appsettings.Secrets.json", Optional = true, ReloadOnChange = true };
    secrets.ResolveFileProvider();
    sources.Insert(after + 1, secrets);
}

// Serilog: console + rolling file, configured from appsettings.
builder.Host.UseSerilog((context, services, config) => config
    .ReadFrom.Configuration(context.Configuration)
    .ReadFrom.Services(services)
    .Enrich.FromLogContext());

// Application + Infrastructure layers.
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
// The clock: moments stored in UTC, "now / today" and display in the browser's time zone (ClientTime.cs).
builder.Services.AddSingleton<RealState.Application.Interfaces.IDateTimeProvider, RealState.Web.ClientClock>();

// ASP.NET Identity with Guid keys and permission-aware claims.
builder.Services
    .AddIdentity<ApplicationUser, ApplicationRole>(options =>
    {
        // Only a minimum length is required — no character-class rules.
        options.Password.RequiredLength = 8;
        options.Password.RequiredUniqueChars = 1;
        options.Password.RequireNonAlphanumeric = false;
        options.Password.RequireDigit = false;
        options.Password.RequireLowercase = false;
        options.Password.RequireUppercase = false;
        // Email is optional; uniqueness is enforced in the user controller when one is provided.
        options.User.RequireUniqueEmail = false;
        options.SignIn.RequireConfirmedAccount = false;
    })
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddDefaultTokenProviders()
    .AddClaimsPrincipalFactory<PermissionClaimsPrincipalFactory>();

builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Account/Login";
    options.LogoutPath = "/Account/Logout";
    options.AccessDeniedPath = "/Account/AccessDenied";
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = true;

    // The static host user has no database row, so the default security-stamp validation would
    // reject its cookie. Skip validation for the host; database-backed users still get validated.
    options.Events.OnValidatePrincipal = context =>
    {
        if (context.Principal?.HasClaim(AppConstants.HostClaimType, "true") == true)
            return Task.CompletedTask;
        return ValidateAsync(context);

        static async Task ValidateAsync(Microsoft.AspNetCore.Authentication.Cookies.CookieValidatePrincipalContext context)
        {
            await SecurityStampValidator.ValidatePrincipalAsync(context);
            // Opened from the mobile app: signing out there (or HR ending the device) ends this sign-in too.
            if (context.Principal is null || await MobileWebLogin.StillSignedInAsync(context)) return;
            context.RejectPrincipal();
            await Microsoft.AspNetCore.Authentication.AuthenticationHttpContextExtensions.SignOutAsync(context.HttpContext, IdentityConstants.ApplicationScheme);
        }
    };

    // JSON endpoints (/api/…) answer 401 / 403 instead of redirecting to the login page.
    options.Events.OnRedirectToLogin = context =>
    {
        if (context.Request.Path.StartsWithSegments("/api") || MobileWebBridge.IsBridge(context.HttpContext)) context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        else context.Response.Redirect(context.RedirectUri);
        return Task.CompletedTask;
    };
    options.Events.OnRedirectToAccessDenied = context =>
    {
        if (context.Request.Path.StartsWithSegments("/api") || MobileWebBridge.IsBridge(context.HttpContext)) context.Response.StatusCode = StatusCodes.Status403Forbidden;
        else context.Response.Redirect(context.RedirectUri);
        return Task.CompletedTask;
    };
});

// Mobile app API (/api/mobile/…): bearer tokens alongside the web cookie — API controllers opt in to this scheme.
var mobileJwtKey = RealState.Web.Api.Mobile.MobileAuth.LoadSigningKey(builder.Configuration, builder.Environment);
builder.Services.AddSingleton(mobileJwtKey);
builder.Services.AddAuthentication()
    .AddJwtBearer(RealState.Web.Api.Mobile.MobileAuth.Scheme, o => RealState.Web.Api.Mobile.MobileAuth.Configure(o, mobileJwtKey));

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
builder.Services.AddMemoryCache();
builder.Services.AddHttpClient(); // PlaceSearchController (Google Places)
builder.Services.AddScoped<RealState.Web.Services.Reports.IReportTemplateService, RealState.Web.Services.Reports.ReportTemplateService>();
builder.Services.AddScoped<RealState.Web.Services.ITxnCategoryService, RealState.Web.Services.TxnCategoryService>();
builder.Services.AddScoped<RealState.Web.Services.IStartupPageService, RealState.Web.Services.StartupPageService>();
builder.Services.AddScoped<RealState.Web.Areas.Tasks.TaskNotifications>();   // task assigned / status changed → in-app + push
builder.Services.AddScoped<RealState.Web.Areas.Hr.HrRequestWorkflow>();      // vacations / leave requests / missions approval flow
// Role-oriented workspace navigation (permission-driven modules/pages/actions, KPIs on module workspaces).
builder.Services.AddScoped<RealState.Web.Navigation.INavigationService, RealState.Web.Navigation.NavigationService>();
builder.Services.AddScoped<RealState.Web.Navigation.IWorkspaceKpiService, RealState.Web.Navigation.WorkspaceKpiService>();
// In-app assistant (POST /api/assistant/chat): guide-only tools; the model comes from the «Assistant» profiles (Infrastructure).
builder.Services.AddScoped<RealState.Web.Assistant.AssistantService>();
builder.Services.AddSingleton<RealState.Web.Assistant.AppGuide>();   // Assistant/Knowledge/*.md — the bot's user guide
builder.Services.AddSingleton<RealState.Web.Assistant.IAssistantTool, RealState.Web.Assistant.ReadAppGuideTool>();
builder.Services.AddSingleton<RealState.Web.Assistant.AccountingReference>();   // Assistant/Knowledge/Accounting/*.md — accounting textbook
builder.Services.AddSingleton<RealState.Web.Assistant.IAssistantTool, RealState.Web.Assistant.ReadAccountingReferenceTool>();
builder.Services.AddSingleton<RealState.Web.Assistant.IAssistantTool, RealState.Web.Assistant.FindPagesTool>();
builder.Services.AddSingleton<RealState.Web.Assistant.IAssistantTool, RealState.Web.Assistant.ListModulesTool>();
builder.Services.AddSingleton<RealState.Web.Assistant.IAssistantTool, RealState.Web.Assistant.ExplainLedgerEntryTool>();

// One authorization policy per permission; matched by the "permission" claim.
builder.Services.AddAuthorization(options =>
{
    foreach (var permission in PermissionNames.All)
        options.AddPolicy(permission, policy => policy.RequireClaim("permission", permission));

    // Reaching the Leads section requires any of these (a lead is a customer under the hood).
    options.AddPolicy(PermissionNames.LeadsAccessPolicy, policy => policy.RequireAssertion(ctx =>
        ctx.User.HasClaim("permission", PermissionNames.CustomersView) ||
        ctx.User.HasClaim("permission", PermissionNames.LeadsControl) ||
        ctx.User.HasClaim("permission", PermissionNames.LeadsConvert)));
});

builder.Services.AddControllersWithViews(options =>
{
    // Central try/catch → friendly SweetAlert, and an audit trail for every user action.
    options.Filters.Add<RealState.Web.Filters.GlobalExceptionFilter>();
    options.Filters.Add<RealState.Web.Filters.ActivityLogFilter>();
    options.Filters.Add<RealState.Web.Filters.HostTenantFilter>();   // the host must pick a tenant before touching tenant data
    options.Filters.Add<RealState.Web.Filters.ComingSoonFilter>();   // «قريبًا» pages stay closed (NavigationCatalog Soon)
    options.Filters.Add<MobileWebBridge.ResultFilter>();             // finance / accounting pages for the mobile app
});
builder.Services.AddMobileWebBridge();

// Arabic RTL as the only supported culture, with a Latin '.' decimal separator so HTML number
// inputs (which submit/expect '.') bind correctly and money reads as "2٬000.00". Display helpers
// share this exact culture (AppCulture.Ar), so binding and formatting can't drift apart.
var arabic = RealState.Web.AppCulture.Ar;
builder.Services.Configure<RequestLocalizationOptions>(options =>
{
    options.DefaultRequestCulture = new RequestCulture(arabic);
    options.SupportedCultures = new List<CultureInfo> { arabic };
    options.SupportedUICultures = new List<CultureInfo> { arabic };
});

var app = builder.Build();
RealState.Web.ClientTime.Configure(app.Services.GetRequiredService<RealState.Application.Interfaces.IDateTimeProvider>());

// Apply migrations and seed on startup.
using (var scope = app.Services.CreateScope())
{
    var startupLogger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
    try
    {
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Database.MigrateAsync();
        await DbSeeder.SeedAsync(scope.ServiceProvider);
    }
    catch (Exception ex)
    {
        // Surface the real cause in the log stream instead of an opaque SIGABRT (exit 134).
        // Most common on Azure: the app can't reach Azure SQL — check the connection string,
        // the SQL server firewall ("Allow Azure services…" = ON) and that the database exists.
        startupLogger.LogCritical(ex, "Startup database migration/seeding failed: {Message}", ex.Message);
        throw;
    }
}

// Behind the Azure App Service reverse proxy: trust X-Forwarded-Proto/For so HTTPS redirection,
// secure cookies and generated URLs use the real (https) scheme. Must run before other middleware.
var forwardedHeaders = new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
};
forwardedHeaders.KnownNetworks.Clear();
forwardedHeaders.KnownProxies.Clear();
app.UseForwardedHeaders(forwardedHeaders);

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseMobileWebApp();   // the app's web build under /app/ (iPhone home-screen app)
app.UseStaticFiles();
app.UseRequestLocalization();
app.UseMobileWebBridge();   // /api/mobile/web/… → the website's finance / accounting pages as JSON (rewrites the path)
app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

app.MapMobileWebApp();   // /firebase-messaging-sw.js + /api/mobile/push/web-config
app.MapMobileAppDownloads();   // /mobile-app/android (the APK in {publish}/Android)

app.MapControllerRoute(
    name: "areas",
    pattern: "{area:exists}/{controller=Home}/{action=Index}/{id?}");
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");   // "/" → Home/Index → the tenant's startup page

app.Run();
